using Godot;
using System;

namespace Pepperoni;

/// <summary>
/// Sauce as a thin fluid layer, stored as millimeters of sauce per grid cell.
///
/// * Pouring drops a gaussian puddle.
/// * The ladle drags sauce along with it (where it moves) and pushes any sauce
///   thicker than a thin film outward from its center (pressure). That
///   combination produces the classic "spiral outward" spreading feel.
/// * Sauce stays on the dough: anything pushed past the edge is held back at
///   the rim, which is forgiving and still reads as "the crust holds it in".
/// The amount field is uploaded as a float texture that the dough shader reads
/// for colour, gloss and a tiny bit of displacement.
/// </summary>
public partial class SauceLayer : Node
{
    [Export] public float FilmMm = 0.6f;          // a nice thin coat
    [Export] public float PourRateMm = 9f;        // mm/s at the centre of the pour
    [Export(PropertyHint.Range, "0,1")] public float Carry = 0.8f;
    [Export] public float DragFollow = 0.9f;      // how much sauce follows the ladle's motion
    [Export] public float PressureSpread = 0.012f; // m/s outward per mm of excess sauce
    [Export] public float Smoothing = 6f;         // 1/s, local levelling under the ladle

    public PizzaGrid Grid { get; set; }
    public float[] Amount { get; private set; }
    public ImageTexture Texture { get; private set; }

    private float[] _scratch;
    private bool[] _mask;
    private bool[] _rimMask;
    private byte[] _bytes;
    private Image _image;
    private bool _dirty = true;

    public override void _Ready()
    {
        Amount = new float[Grid.Count];
        _scratch = new float[Grid.Count];
        _mask = new bool[Grid.Count];
        _rimMask = new bool[Grid.Count];
        _bytes = new byte[Grid.Count * 4];
        _image = Image.CreateEmpty(Grid.Size, Grid.Size, false, Image.Format.Rf);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    public override void _Process(double delta)
    {
        if (!_dirty) return;
        _dirty = false;
        Buffer.BlockCopy(Amount, 0, _bytes, 0, _bytes.Length);
        _image.SetData(Grid.Size, Grid.Size, false, Image.Format.Rf, _bytes);
        Texture.Update(_image);
    }

    public void Clear()
    {
        Array.Clear(Amount);
        Array.Clear(_mask);
        Array.Clear(_rimMask);
        _dirty = true;
    }

    /// <summary>Which cells are dough (from DoughSim.HeightField) and which are the outer ~1.4 cm "crust" band.</summary>
    public void SetMask(float[] doughHeights)
    {
        int n = Grid.Size;
        for (int i = 0; i < Grid.Count; i++) _mask[i] = doughHeights[i] > 0f;
        const int rimCells = 4;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = Grid.Index(x, y);
                _rimMask[i] = false;
                if (!_mask[i]) continue;
                for (int dy = -rimCells; dy <= rimCells && !_rimMask[i]; dy++)
                    for (int dx = -rimCells; dx <= rimCells; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (dx * dx + dy * dy > rimCells * rimCells) continue;
                        if (!Grid.InBounds(xx, yy) || !_mask[Grid.Index(xx, yy)]) { _rimMask[i] = true; break; }
                    }
            }
    }

    /// <summary>Pours up to <paramref name="maxMl"/> millilitres; returns how much went on the dough.</summary>
    public float Pour(Vector2 centerM, float radiusM, float dt, float maxMl = float.MaxValue)
    {
        float sigma = radiusM * 0.5f;
        float cellMl = Grid.CellSize * Grid.CellSize * 1000f; // 1 mm over 1 m² = 1 L
        // Measure first so we never pour more than the pantry has.
        float wantMm = 0f;
        ForCells(centerM, radiusM, (i, d) =>
        {
            if (_mask[i]) wantMm += PourRateMm * dt * Mathf.Exp(-d * d / (2f * sigma * sigma));
        });
        if (wantMm <= 0f || maxMl <= 0f) return 0f;
        float scale = Mathf.Min(1f, maxMl / (wantMm * cellMl));
        ForCells(centerM, radiusM, (i, d) =>
        {
            if (!_mask[i]) return;
            Amount[i] += PourRateMm * dt * scale * Mathf.Exp(-d * d / (2f * sigma * sigma));
        });
        _dirty = true;
        return wantMm * scale * cellMl;
    }

    /// <summary>Ladle at <paramref name="centerM"/> that moved by <paramref name="moveM"/> since last tick.</summary>
    public void Spread(Vector2 centerM, Vector2 moveM, float radiusM, float dt)
    {
        Array.Copy(Amount, _scratch, Amount.Length);
        float[] src = Amount, dst = _scratch;

        ForCells(centerM, radiusM, (i, dist) =>
        {
            float a = src[i];
            if (a <= 1e-5f) return;
            float w = 1f - dist / radiusM;
            w = w * w * (3f - 2f * w);
            float take = a * Carry * w;
            Vector2 pos = CellCenterOf(i);
            Vector2 outward = dist > 1e-5f ? (pos - centerM) / dist : Vector2.Zero;
            float excess = Mathf.Max(0f, a - FilmMm);
            Vector2 disp = moveM * (DragFollow * w) + outward * (excess * PressureSpread * w * dt);
            dst[i] -= take;
            Splat(dst, pos + disp, take, i);
        });

        // Gentle levelling (mass-conserving flux between neighbours) under the ladle.
        float k = Mathf.Clamp(Smoothing * dt, 0f, 0.25f);
        ForCells(centerM, radiusM, (i, dist) =>
        {
            float w = 1f - dist / radiusM;
            int x = i % Grid.Size, y = i / Grid.Size;
            Flux(dst, i, x + 1, y, k * w);
            Flux(dst, i, x, y + 1, k * w);
        });

        Amount = dst;
        _scratch = src;
        _dirty = true;
    }

    public float WetnessAt(Vector2 xz) => Mathf.Clamp(Grid.Sample(Amount, xz) / (FilmMm * 1.5f), 0f, 1f);

    /// <summary>Fraction of the inner pizza (excluding crust band) with a proper coat of sauce.</summary>
    public float Coverage
    {
        get
        {
            int inner = 0, covered = 0;
            for (int i = 0; i < Amount.Length; i++)
            {
                if (!_mask[i] || _rimMask[i]) continue;
                inner++;
                if (Amount[i] >= FilmMm * 0.5f) covered++;
            }
            return inner > 0 ? covered / (float)inner : 0f;
        }
    }

    /// <summary>Fraction of the crust band left clean. Pizzaioli leave ~1.5 cm bare.</summary>
    public float CleanCrust
    {
        get
        {
            int rim = 0, clean = 0;
            for (int i = 0; i < Amount.Length; i++)
            {
                if (!_rimMask[i]) continue;
                rim++;
                if (Amount[i] < FilmMm * 0.3f) clean++;
            }
            return rim > 0 ? clean / (float)rim : 1f;
        }
    }

    // ------------------------------------------------------------------

    private Vector2 CellCenterOf(int i) => Grid.CellCenter(i % Grid.Size, i / Grid.Size);

    private void ForCells(Vector2 centerM, float radiusM, Action<int, float> fn)
    {
        Vector2 g = Grid.LocalToGrid(centerM);
        int r = Mathf.CeilToInt(radiusM / Grid.CellSize) + 1;
        int cx = Mathf.FloorToInt(g.X), cy = Mathf.FloorToInt(g.Y);
        for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (!Grid.InBounds(x, y)) continue;
                float d = (Grid.CellCenter(x, y) - centerM).Length();
                if (d < radiusM) fn(Grid.Index(x, y), d);
            }
    }

    private void Splat(float[] dst, Vector2 target, float amount, int sourceIndex)
    {
        Vector2 g = Grid.LocalToGrid(target) - new Vector2(0.5f, 0.5f);
        int x0 = Mathf.FloorToInt(g.X), y0 = Mathf.FloorToInt(g.Y);
        float fx = g.X - x0, fy = g.Y - y0;
        Deposit(dst, x0, y0, amount * (1 - fx) * (1 - fy), sourceIndex);
        Deposit(dst, x0 + 1, y0, amount * fx * (1 - fy), sourceIndex);
        Deposit(dst, x0, y0 + 1, amount * (1 - fx) * fy, sourceIndex);
        Deposit(dst, x0 + 1, y0 + 1, amount * fx * fy, sourceIndex);
    }

    private void Deposit(float[] dst, int x, int y, float amount, int sourceIndex)
    {
        if (Grid.InBounds(x, y) && _mask[Grid.Index(x, y)]) dst[Grid.Index(x, y)] += amount;
        else dst[sourceIndex] += amount; // off the dough: the edge holds it back
    }

    private void Flux(float[] f, int i, int x, int y, float k)
    {
        if (!Grid.InBounds(x, y)) return;
        int j = Grid.Index(x, y);
        if (!_mask[i] || !_mask[j]) return;
        float flow = (f[i] - f[j]) * k * 0.5f;
        f[i] -= flow;
        f[j] += flow;
    }
}
