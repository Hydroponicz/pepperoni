using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// Dough as a thickness field on the pizza grid (cm per cell).
///
/// Dough is a stiff, sticky paste: it keeps its shape unless something pushes it.
/// Tools act like real solid surfaces pressing down on it:
///   * Hand: a palm descends onto the dough. Dough above the palm is squeezed out
///     sideways (a pressure-driven flow, so it's smooth) and rises around the hand,
///     no higher than a gentle slope away from it: that's the rim (cornicione).
///   * Rolling pin: the strip under the pin is pressed to the pin (minus a little
///     springback). The squeezed-out volume makes the sheet longer: it is added at
///     the dough's edges ahead of and behind the pin (and a little out of the pin's
///     ends), then pressed out onto the board to the sheet's thickness. A pass
///     thins it by about a third and the sheet grows in the rolling direction.
///   * Gluten: rolled dough springs back a bit, so you need several passes.
///   * Between touches, small ripples even out and the outline is pulled smooth
///     (surface tension), but the shape and the rim stay.
/// Volume is exactly conserved. The surface is meshed with marching squares.
/// </summary>
public partial class DoughSim : Node3D
{
    public const string SurfaceGroup = "pizza_surface";

    [ExportGroup("Dough ball")]
    [Export] public float BallRadiusCm = 4.5f;
    [Export] public float DoughVolumeCm3 = 260f; // ~250 g ball, a Neapolitan-sized pizza
    [Export(PropertyHint.Range, "0,0.3")] public float Lumpiness = 0.05f;

    [ExportGroup("Material behaviour")]
    [Export] public float MinThicknessCm = 0.2f;   // nothing can press it thinner than this
    [Export(PropertyHint.Range, "0,0.6")] public float Springback = 0.12f; // share of a pin squeeze that bounces back
    [Export] public float RimSlope = 0.8f;         // how steeply dough can pile up beside a tool (cm per cm)
    [Export] public float PalmLag = 0.6f;          // cm the palm can sink ahead of the dough giving way
    [Export(PropertyHint.Range, "0,0.6")] public float LateralSpread = 0.3f; // share of rolled dough that goes out of the pin's ends
    [Export] public float Leveling = 1.0f;         // how fast small ripples even out
    [Export] public float EdgeTension = 2.0f;      // how fast the outline smooths (pulls in points, fills notches)
    [Export(PropertyHint.Range, "1,16")] public int SqueezeIterations = 8;

    [ExportGroup("Look")]
    [Export(PropertyHint.Range, "1,4")] public int MeshStride = 2; // 2 = ~5.5 mm facets, nicely low-poly
    [Export] public float EdgeIsoCm = 0.05f;      // thinner than this counts as bare board
    [Export] public float CrustWidthCm = 1.4f;

    [ExportGroup("Oven")]
    [Export] public float OvenSpringCenter = 0.25f; // relative rise under the toppings
    [Export] public float OvenSpringRim = 1.0f;     // relative rise of the crust

    public PizzaGrid Grid { get; set; }
    /// <summary>Top-surface height in meters (pizza-local), 0 where there is no dough.</summary>
    public float[] HeightField { get; private set; }
    public bool Locked { get; private set; }

    public float DiameterCm { get; private set; }
    public float CenterThicknessMm { get; private set; }
    public float RimThicknessMm { get; private set; }
    /// <summary>1 = perfect circle, lower = oval or lumpy.</summary>
    public float Roundness { get; private set; }

    private const float NoCeiling = 1e9f;
    private const float FlowRate = 0.22f; // per squeeze iteration; must stay below 0.25

    private int N;
    private float _cell;                 // cell size in cm
    private float[] _h, _c, _p, _dh, _dist, _crust;
    private byte[] _mask;
    private float[] _lineEx = new float[256];
    private readonly List<float> _samples = new(1024);
    private int _bx0, _by0, _bx1, _by1;  // bounding box of the dough (cells), with margin
    private int _cx0, _cy0, _cx1, _cy1;  // box of cells whose ceiling was set
    private float _hMax;
    private float _bake, _time, _palmH, _palmTime = -1f;
    private bool _dirty = true;
    private float _meshTimer;
    private (float, float, float, float, float)? _defaults;

    private MeshInstance3D _meshInstance;
    private readonly ArrayMesh _mesh = new();
    private ConcavePolygonShape3D _shape;
    private readonly List<Vector3> _verts = new(16384);
    private readonly List<Vector3> _normals = new(16384);
    private readonly List<Color> _colors = new(16384);

    public override void _Ready()
    {
        N = Grid.Size;
        _cell = Grid.CellSize * 100f;
        HeightField = new float[Grid.Count];
        _h = new float[Grid.Count];
        _c = new float[Grid.Count];
        _p = new float[Grid.Count];
        _dh = new float[Grid.Count];
        _dist = new float[Grid.Count];
        _crust = new float[Grid.Count];
        _mask = new byte[Grid.Count];
        Array.Fill(_c, NoCeiling);
        ResetCeilingBox();

        _meshInstance = new MeshInstance3D { Name = "DoughMesh", Mesh = _mesh };
        AddChild(_meshInstance);
        var body = new StaticBody3D { Name = "DoughBody" };
        body.AddToGroup(SurfaceGroup);
        _shape = new ConcavePolygonShape3D { BackfaceCollision = true };
        body.AddChild(new CollisionShape3D { Shape = _shape });
        AddChild(body);

        Build();
    }

    public void SetMaterial(Material material) => _meshInstance.MaterialOverride = material;

    public void ResetDough()
    {
        Locked = false;
        _bake = 0f;
        Build();
    }

    /// <summary>Freeze the shape (once sauce goes on) and bake final collision + height field.</summary>
    public void Lock()
    {
        if (Locked) return;
        Locked = true;
        RebuildAll(withCollision: true);
    }

    /// <summary>0..1. Puffs the crust up (oven spring). Only changes rendering + height field.</summary>
    public void SetBake(float bake)
    {
        _bake = bake;
        RebuildAll(withCollision: false);
    }

    /// <summary>
    /// Sets how this dough ball handles, from how it was made:
    /// hydration (wetter = softer, evens out faster, puffier crust), kneading (less = weak,
    /// can't be pressed as thin) and proofing (under = springy and fights back; over = slack, flat crust).
    /// </summary>
    public void ApplyCharacter(float hydration, float knead, float proof)
    {
        _defaults ??= (Springback, Leveling, MinThicknessCm, OvenSpringRim, OvenSpringCenter);
        var (spring, level, minT, rim, center) = _defaults.Value;
        float wet = Mathf.Clamp((hydration - 0.58f) / 0.17f, 0f, 1f);
        float under = Mathf.Clamp((0.75f - proof) / 0.75f, 0f, 1f);
        float over = Mathf.Clamp((proof - 1.5f) / 1.0f, 0f, 1f);
        Springback = Mathf.Clamp(spring * Mathf.Lerp(1.3f, 0.8f, wet) * (1f + 1.5f * under) * (1f - 0.5f * over), 0f, 0.6f);
        Leveling = level * Mathf.Lerp(0.7f, 1.6f, wet) * (1f + over);
        MinThicknessCm = minT + (1f - Mathf.Clamp(knead, 0f, 1f)) * 0.25f + over * 0.1f;
        float puff = Mathf.Lerp(0.8f, 1.3f, wet) * (1f - 0.4f * under) * (1f - 0.5f * over);
        OvenSpringRim = rim * puff;
        OvenSpringCenter = center * puff;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Locked) return;
        float dt = (float)delta;
        _time += dt;
        Relax(dt);
        _meshTimer -= dt;
        if (_dirty && _meshTimer <= 0f)
        {
            RebuildAll(withCollision: false);
            _meshTimer = 1f / 30f; // the mesh doesn't need to update at physics rate
        }
    }

    // ------------------------------------------------------------------
    // Tools (positions in pizza-local meters)
    // ------------------------------------------------------------------

    /// <summary>
    /// Palm press. The palm sinks at <paramref name="speedMps"/> (but no thinner than the gap),
    /// and the dough under it flows out sideways into a rim around the hand.
    /// </summary>
    public void Press(Vector2 centerM, float radiusM, float speedMps, float gapM, float dt)
    {
        if (Locked) return;
        Vector2 c = centerM * 100f;
        float r = radiusM * 100f, gap = Mathf.Max(gapM * 100f, MinThicknessCm);

        // How high is the dough under the palm?
        float sum = 0f;
        int count = 0;
        float contact = r * 0.8f;
        Box(c, contact, contact, out int x0, out int y0, out int x1, out int y1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                if (_h[i] < EdgeIsoCm || (CellCm(x, y) - c).LengthSquared() > contact * contact) continue;
                sum += _h[i];
                count++;
            }
        if (count == 0) return;
        float top = sum / count;

        // A new press starts on top of the dough; then the palm sinks, riding up over thicker dough.
        if (_time - _palmTime > 0.1f) _palmH = top;
        _palmTime = _time;
        _palmH = Mathf.Max(gap, Mathf.Min(_palmH, top + PalmLag) - speedMps * 100f * (1f - Springback) * dt);

        // Ceiling: the slightly rounded palm, then a slope rising away from it.
        float H = _palmH, dome = 0.1f * Mathf.Min(H, 1f);
        float reach = r + Mathf.Clamp((_hMax - H - dome) / RimSlope, 0f, 6f) + _cell * 2f;
        Box(c, reach, reach, out x0, out y0, out x1, out y1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float d = (CellCm(x, y) - c).Length();
                float t = d / r;
                SetCeiling(x, y, d < r ? H + dome * t * t : H + dome + RimSlope * (d - r));
            }
        Squeeze(_cx0, _cy0, _cx1, _cy1);
        ResetCeilingBox();
    }

    /// <summary>
    /// Rolling pin moving along <paramref name="moveDir"/> (signed: the way it is being pushed).
    /// It rests on the dough just ahead of it and presses the strip under it a third thinner
    /// (<paramref name="bite"/>), down to the gap at most. The sheet grows longer to make room.
    /// Returns the height of the pin's underside in meters, or -1 if it isn't touching dough.
    /// </summary>
    public float Roll(Vector2 centerM, Vector2 moveDir, float halfLengthM, float pinRadiusM, float gapM, float bite)
    {
        if (Locked || moveDir.LengthSquared() < 1e-12f) return -1f;
        Vector2 rd = moveDir.Normalized(), ax = new(-rd.Y, rd.X);
        Vector2 c = centerM * 100f;
        float hl = halfLengthM * 100f, R = pinRadiusM * 100f, w = 0.6f * R;
        float gap = Mathf.Max(gapM * 100f, MinThicknessCm);
        Box(c, hl + 1.5f * R, hl + 1.5f * R, out int x0, out int y0, out int x1, out int y1);

        // The pin sits on the thickest dough it is rolling onto.
        _samples.Clear();
        for (int pass = 0; pass < 2 && _samples.Count == 0; pass++)
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = Grid.Index(x, y);
                    if (_h[i] < EdgeIsoCm) continue;
                    Vector2 d = CellCm(x, y) - c;
                    float lead = d.Dot(rd);
                    if (Mathf.Abs(d.Dot(ax)) >= hl) continue;
                    bool ahead = pass == 0 ? lead > 0.3f * R && lead < 1.5f * R : Mathf.Abs(lead) < 1.5f * R;
                    if (ahead) _samples.Add(_h[i]);
                }
        if (_samples.Count == 0) return -1f;
        _samples.Sort();
        float b = Mathf.Max(gap, _samples[(int)((_samples.Count - 1) * 0.9f)] * (1f - bite));

        // Press the strip under the pin. Remember how much came out of each line along the pin.
        int lines = Mathf.CeilToInt(2f * hl / _cell) + 2;
        if (_lineEx.Length < lines) _lineEx = new float[lines];
        Array.Clear(_lineEx, 0, lines);
        int kMin = int.MaxValue, kMax = -1;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Vector2 d = CellCm(x, y) - c;
                float lead = d.Dot(rd), along = d.Dot(ax);
                if (Mathf.Abs(lead) >= w || Mathf.Abs(along) >= hl) continue;
                int i = Grid.Index(x, y);
                float ceiling = b + R - Mathf.Sqrt(R * R - lead * lead);
                float ex = (_h[i] - ceiling) * (1f - Springback);
                if (ex <= 0f) continue;
                _h[i] -= ex;
                int k = Math.Clamp(Mathf.FloorToInt((along + hl) / _cell), 0, lines - 1);
                _lineEx[k] += ex;
                kMin = Math.Min(kMin, k);
                kMax = Math.Max(kMax, k);
            }
        if (kMax < 0) return b * 0.01f;

        // Where the squeezed dough goes: the sheet gets longer at both ends along the roll
        // (more at the nearer end), and a little goes out of the pin's ends.
        float sideL = 0f, sideR = 0f;
        for (int k = kMin; k <= kMax; k++)
        {
            float e = _lineEx[k];
            if (e <= 0f) continue;
            Vector2 p = c + ax * ((k + 0.5f) * _cell - hl);
            int front = March(p, rd, out float dF), back = March(p, -rd, out float dB);
            if (front < 0 && back < 0)
            {
                if (Grid.TryCell(p * 0.01f, out int home)) _h[home] += e;
                continue;
            }
            if (front < 0) { front = back; dF = dB; }
            if (back < 0) { back = front; dB = dF; }
            float main = e * (1f - LateralSpread), wF = dB / (dF + dB);
            Deposit(front, main * wF, b);
            Deposit(back, main * (1f - wF), b);
            float dl = k - kMin + 0.5f, dr = kMax - k + 0.5f;
            sideR += e * LateralSpread * dl / (dl + dr);
            sideL += e * LateralSpread * dr / (dl + dr);
        }
        DepositSide(c, rd, ax, w, sideR, b);
        DepositSide(c, rd, -ax, w, sideL, b);

        // The added dough is pressed out onto the board, no thicker than the sheet there.
        if (_cx1 >= _cx0) Squeeze(_cx0, _cy0, _cx1, _cy1);
        ResetCeilingBox();
        _dirty = true;
        return b * 0.01f;
    }

    // ------------------------------------------------------------------
    // Simulation
    // ------------------------------------------------------------------

    private void Build()
    {
        Array.Clear(_h);
        var rng = new RandomNumberGenerator();
        rng.Randomize();
        float s1 = rng.RandfRange(0f, 10f), s2 = rng.RandfRange(0f, 10f), s3 = rng.RandfRange(0f, 10f);
        float R = BallRadiusCm;
        // A dome whose side view is a half-ellipse: reads as a dough ball sitting on the board.
        float H = 3f * DoughVolumeCm3 / (2f * Mathf.Pi * R * R);
        float total = 0f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector2 p = CellCm(x, y);
                float rr = p.Length() / R;
                if (rr >= 1f) continue;
                float lump = Mathf.Sin(p.X * 0.9f + s1) * Mathf.Sin(p.Y * 0.7f + s2) * 0.6f
                           + Mathf.Sin(p.X * 2.1f - p.Y * 1.7f + s3) * 0.4f;
                float h = H * Mathf.Sqrt(1f - rr * rr) * (1f + Lumpiness * lump);
                _h[Grid.Index(x, y)] = h;
                total += h;
            }
        float scale = DoughVolumeCm3 / (total * _cell * _cell);
        for (int i = 0; i < _h.Length; i++) _h[i] *= scale;
        _palmTime = -1f;
        UpdateBounds();
        RebuildAll(withCollision: true);
    }

    private Vector2 CellCm(int x, int y) => Grid.CellCenter(x, y) * 100f;

    /// <summary>Grid cells covering a box of half-size (hx, hy) cm around c (cm).</summary>
    private void Box(Vector2 c, float hx, float hy, out int x0, out int y0, out int x1, out int y1)
    {
        Vector2 g0 = Grid.LocalToGrid((c - new Vector2(hx, hy)) * 0.01f);
        Vector2 g1 = Grid.LocalToGrid((c + new Vector2(hx, hy)) * 0.01f);
        x0 = Math.Max(0, Mathf.FloorToInt(g0.X)); y0 = Math.Max(0, Mathf.FloorToInt(g0.Y));
        x1 = Math.Min(N - 1, Mathf.CeilToInt(g1.X)); y1 = Math.Min(N - 1, Mathf.CeilToInt(g1.Y));
    }

    private void SetCeiling(int x, int y, float ceiling)
    {
        int i = Grid.Index(x, y);
        if (ceiling >= _c[i]) return;
        _c[i] = ceiling;
        _cx0 = Math.Min(_cx0, x); _cy0 = Math.Min(_cy0, y);
        _cx1 = Math.Max(_cx1, x); _cy1 = Math.Max(_cy1, y);
    }

    private void ResetCeilingBox()
    {
        for (int y = Math.Max(0, _cy0); y <= Math.Min(N - 1, _cy1); y++)
            for (int x = Math.Max(0, _cx0); x <= Math.Min(N - 1, _cx1); x++)
                _c[Grid.Index(x, y)] = NoCeiling;
        _cx0 = _cy0 = int.MaxValue;
        _cx1 = _cy1 = -1;
    }

    /// <summary>
    /// Dough above the ceiling is under pressure and flows to where there is room,
    /// through the dough (thicker dough flows more easily). Smooth, and exactly conservative.
    /// </summary>
    private void Squeeze(int x0, int y0, int x1, int y1)
    {
        // One cell of margin, so dough can leave the pressed area.
        x0 = Math.Max(0, x0 - 1); y0 = Math.Max(0, y0 - 1);
        x1 = Math.Min(N - 1, x1 + 1); y1 = Math.Min(N - 1, y1 + 1);
        for (int it = 0; it < SqueezeIterations; it++)
        {
            bool any = false;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = Grid.Index(x, y);
                    float p = _h[i] - _c[i];
                    _p[i] = p > 0f ? p : 0f;
                    any |= p > 0f;
                }
            if (!any) break;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = Grid.Index(x, y);
                    if (x < x1) PressureFace(i, i + 1);
                    if (y < y1) PressureFace(i, i + N);
                }
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = Grid.Index(x, y);
                    _h[i] = Mathf.Max(0f, _h[i] + _dh[i]);
                    _dh[i] = 0f;
                }
        }
        _dirty = true;
        _bx0 = Math.Min(_bx0, Math.Max(0, x0 - 2)); _by0 = Math.Min(_by0, Math.Max(0, y0 - 2));
        _bx1 = Math.Max(_bx1, Math.Min(N - 1, x1 + 2)); _by1 = Math.Max(_by1, Math.Min(N - 1, y1 + 2));
    }

    private void PressureFace(int a, int b)
    {
        float dp = _p[a] - _p[b];
        if (dp == 0f) return;
        int from = dp > 0f ? a : b, to = dp > 0f ? b : a;
        float donor = _h[from];
        float mobility = Mathf.Clamp(donor / 0.6f, 0.25f, 1f);
        float q = Mathf.Min(FlowRate * mobility * Mathf.Abs(dp), 0.2f * donor);
        _dh[from] -= q;
        _dh[to] += q;
    }

    /// <summary>Walks from p (cm) along dir until it leaves the dough; returns the last dough cell (or -1).</summary>
    private int March(Vector2 p, Vector2 dir, out float dist)
    {
        int last = -1;
        float d = 0f, step = _cell * 0.5f;
        for (int n = 0; n < 4 * N; n++)
        {
            d += step;
            Vector2 g = Grid.LocalToGrid((p + dir * d) * 0.01f);
            int gx = Mathf.FloorToInt(g.X), gy = Mathf.FloorToInt(g.Y);
            if (!Grid.InBounds(gx, gy)) break;
            int i = Grid.Index(gx, gy);
            if (_h[i] < EdgeIsoCm)
            {
                if (last >= 0 || d > 2f * _cell) break; // allow starting in a small gap
                continue;
            }
            last = i;
        }
        dist = d;
        return last;
    }

    /// <summary>Adds dough at the edge cell (spread over its neighbours) and lets it be pressed out to the sheet's thickness.</summary>
    private void Deposit(int edge, float volume, float sheet)
    {
        if (volume <= 0f) return;
        int ex = edge % N, ey = edge / N;
        float target = Mathf.Max(_h[edge], sheet);
        float wsum = 0f;
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int x = ex + ox, y = ey + oy;
                if (Grid.InBounds(x, y) && _h[Grid.Index(x, y)] >= EdgeIsoCm) wsum += 1f / (1 + ox * ox + oy * oy);
            }
        if (wsum <= 0f) { _h[edge] += volume; return; }
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int x = ex + ox, y = ey + oy;
                if (!Grid.InBounds(x, y)) continue;
                int i = Grid.Index(x, y);
                if (_h[i] >= EdgeIsoCm) _h[i] += volume / (1 + ox * ox + oy * oy) / wsum;
            }
        for (int oy = -4; oy <= 4; oy++)
            for (int ox = -4; ox <= 4; ox++)
            {
                int x = ex + ox, y = ey + oy;
                if (Grid.InBounds(x, y)) SetCeiling(x, y, target);
            }
    }

    private void DepositSide(Vector2 c, Vector2 rd, Vector2 dir, float w, float volume, float sheet)
    {
        if (volume <= 0f) return;
        Span<int> ends = stackalloc int[3];
        int n = 0;
        for (int k = -1; k <= 1; k++)
        {
            int e = March(c + rd * (k * w), dir, out _);
            if (e >= 0) ends[n++] = e;
        }
        if (n == 0)
        {
            if (Grid.TryCell(c * 0.01f, out int home)) _h[home] += volume;
            return;
        }
        for (int k = 0; k < n; k++) Deposit(ends[k], volume / n, sheet);
    }

    /// <summary>Between touches: small ripples even out and the outline is pulled smooth.</summary>
    private void Relax(float dt)
    {
        float maxChange = 0f;
        int x0 = _bx0, y0 = _by0, x1 = _bx1, y1 = _by1;
        float iso = EdgeIsoCm;

        // 1) Leveling: a bi-Laplacian flow between dough cells. Ripples a few mm wide fade in
        //    a fraction of a second; a 1.5 cm rim would take minutes, so the shape stays.
        float k = Mathf.Min(Leveling * dt, 0.02f); // explicit stability limit
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                if (_h[i] < iso) { _p[i] = 0f; continue; }
                float sum = 0f;
                int n = 0;
                if (x > 0 && _h[i - 1] >= iso) { sum += _h[i - 1]; n++; }
                if (x < N - 1 && _h[i + 1] >= iso) { sum += _h[i + 1]; n++; }
                if (y > 0 && _h[i - N] >= iso) { sum += _h[i - N]; n++; }
                if (y < N - 1 && _h[i + N] >= iso) { sum += _h[i + N]; n++; }
                _p[i] = sum - n * _h[i];
            }
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                if (_h[i] < iso) continue;
                if (x < x1 && _h[i + 1] >= iso) LevelFace(i, i + 1, k);
                if (y < y1 && _h[i + N] >= iso) LevelFace(i, i + N, k);
            }
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                if (_dh[i] == 0f) continue;
                float h = Mathf.Max(0f, _h[i] + _dh[i]);
                maxChange = Mathf.Max(maxChange, Mathf.Abs(h - _h[i]));
                _h[i] = h;
                _dh[i] = 0f;
            }

        // 2) Surface tension on the outline: points poking out are pulled back into the
        //    dough, notches fill in from their neighbours. Uses a snapshot of which cells are dough.
        float f = Mathf.Min(EdgeTension * dt, 0.5f);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                _mask[i] = (byte)(_h[i] >= iso ? 1 : 0);
            }
        for (int y = Math.Max(1, y0); y <= Math.Min(N - 2, y1); y++)
            for (int x = Math.Max(1, x0); x <= Math.Min(N - 2, x1); x++)
            {
                int i = Grid.Index(x, y);
                int occ9 = _mask[i - N - 1] + _mask[i - N] + _mask[i - N + 1] + _mask[i - 1] + _mask[i]
                         + _mask[i + 1] + _mask[i + N - 1] + _mask[i + N] + _mask[i + N + 1];
                float occ = occ9 / 9f;
                int n4 = _mask[i - 1] + _mask[i + 1] + _mask[i - N] + _mask[i + N];
                if (n4 == 0) continue;
                if (_mask[i] == 1 && occ < 0.45f)
                {
                    float give = _h[i] * f * (0.45f - occ) / 0.45f * 2f;
                    give = Mathf.Min(give, _h[i]);
                    float share = give / n4;
                    _h[i] -= give;
                    if (_mask[i - 1] == 1) _h[i - 1] += share;
                    if (_mask[i + 1] == 1) _h[i + 1] += share;
                    if (_mask[i - N] == 1) _h[i - N] += share;
                    if (_mask[i + N] == 1) _h[i + N] += share;
                    maxChange = Mathf.Max(maxChange, give);
                }
                else if (_mask[i] == 0 && occ > 0.55f)
                {
                    float avg = (_mask[i - 1] * _h[i - 1] + _mask[i + 1] * _h[i + 1] + _mask[i - N] * _h[i - N] + _mask[i + N] * _h[i + N]) / n4;
                    float per = f * (occ - 0.55f) / 0.45f * 2f * avg / n4;
                    float got = Pull(i, i - 1, per) + Pull(i, i + 1, per) + Pull(i, i - N, per) + Pull(i, i + N, per);
                    maxChange = Mathf.Max(maxChange, got);
                }
            }

        if (maxChange > 1e-4f) _dirty = true;
    }

    private void LevelFace(int a, int b, float k)
    {
        float q = k * (_p[b] - _p[a]); // flux a -> b
        q = Mathf.Clamp(q, -0.1f * _h[b], 0.1f * _h[a]);
        _dh[a] -= q;
        _dh[b] += q;
    }

    private float Pull(int to, int from, float amount)
    {
        if (_mask[from] == 0) return 0f;
        float a = Mathf.Min(amount, 0.3f * _h[from]);
        _h[from] -= a;
        _h[to] += a;
        return a;
    }

    private void UpdateBounds()
    {
        int x0 = N, y0 = N, x1 = -1, y1 = -1;
        float hMax = 0f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float h = _h[Grid.Index(x, y)];
                if (h <= 1e-4f) continue;
                hMax = Mathf.Max(hMax, h);
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
        _hMax = hMax;
        if (x1 < 0) { _bx0 = _by0 = 0; _bx1 = _by1 = 1; return; }
        _bx0 = Math.Max(0, x0 - 3); _by0 = Math.Max(0, y0 - 3);
        _bx1 = Math.Min(N - 1, x1 + 3); _by1 = Math.Min(N - 1, y1 + 3);
    }

    // ------------------------------------------------------------------
    // Derived data: crust, height field, stats, mesh, collision
    // ------------------------------------------------------------------

    private void RebuildAll(bool withCollision)
    {
        _dirty = false;
        UpdateBounds();
        UpdateCrustAndStats();
        RebuildMesh();
        if (withCollision) _shape.Data = _verts.ToArray();
    }

    private float Puff(float crust) => 1f + _bake * Mathf.Lerp(OvenSpringCenter, OvenSpringRim, crust);

    private void UpdateCrustAndStats()
    {
        // Distance to the edge of the dough (two-pass chamfer), in cells.
        const float big = 1e6f, diag = 1.41421f;
        for (int i = 0; i < _h.Length; i++) _dist[i] = _h[i] >= EdgeIsoCm ? big : 0f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int i = Grid.Index(x, y);
                if (_dist[i] == 0f) continue;
                float d = _dist[i];
                d = Mathf.Min(d, DistAt(x - 1, y) + 1f);
                d = Mathf.Min(d, DistAt(x, y - 1) + 1f);
                d = Mathf.Min(d, DistAt(x - 1, y - 1) + diag);
                d = Mathf.Min(d, DistAt(x + 1, y - 1) + diag);
                _dist[i] = d;
            }
        for (int y = N - 1; y >= 0; y--)
            for (int x = N - 1; x >= 0; x--)
            {
                int i = Grid.Index(x, y);
                if (_dist[i] == 0f) continue;
                float d = _dist[i];
                d = Mathf.Min(d, DistAt(x + 1, y) + 1f);
                d = Mathf.Min(d, DistAt(x, y + 1) + 1f);
                d = Mathf.Min(d, DistAt(x + 1, y + 1) + diag);
                d = Mathf.Min(d, DistAt(x - 1, y + 1) + diag);
                _dist[i] = d;
            }

        int cells = 0, centerCells = 0, rimCells = 0;
        float centerSum = 0f, rimSum = 0f;
        Vector2 centroid = Vector2.Zero;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int i = Grid.Index(x, y);
                float edgeCm = _dist[i] * _cell;
                _crust[i] = _dist[i] > 0f ? 1f - Mathf.SmoothStep(0f, CrustWidthCm, edgeCm) : 0f;
                bool dough = _h[i] >= EdgeIsoCm;
                HeightField[i] = dough ? _h[i] * Puff(_crust[i]) * 0.01f : 0f;
                if (!dough) continue;
                cells++;
                centroid += CellCm(x, y);
                if (edgeCm > CrustWidthCm) { centerSum += _h[i]; centerCells++; }
                else if (edgeCm > 0.3f) { rimSum += _h[i]; rimCells++; }
            }

        if (cells == 0) { DiameterCm = CenterThicknessMm = RimThicknessMm = Roundness = 0f; return; }
        float area = cells * _cell * _cell;
        DiameterCm = 2f * Mathf.Sqrt(area / Mathf.Pi);
        CenterThicknessMm = (centerCells > 0 ? centerSum / centerCells : DoughVolumeCm3 / area) * 10f;
        RimThicknessMm = rimCells > 0 ? rimSum / rimCells * 10f : 0f;

        // Roundness from how much the edge's distance to the centre varies.
        centroid /= cells;
        float mean = 0f, sq = 0f;
        int edge = 0;
        for (int y = _by0; y <= _by1; y++)
            for (int x = _bx0; x <= _bx1; x++)
            {
                int i = Grid.Index(x, y);
                if (_dist[i] <= 0f || _dist[i] > 1.01f) continue; // edge cells only
                float r = (CellCm(x, y) - centroid).Length();
                mean += r;
                sq += r * r;
                edge++;
            }
        if (edge == 0) { Roundness = 1f; return; }
        mean /= edge;
        float std = Mathf.Sqrt(Mathf.Max(sq / edge - mean * mean, 0f));
        Roundness = Mathf.Clamp(1f - std / Mathf.Max(mean, 1e-3f) * 5f, 0f, 1f);
    }

    private float DistAt(int x, int y) => Grid.InBounds(x, y) ? _dist[Grid.Index(x, y)] : 0f;

    private struct Corner
    {
        public Vector2 P;    // cm
        public float F;      // raw thickness, for finding the edge
        public float H;      // displayed height, cm
        public float Crust;
    }

    // Marching-squares mesh: every quad is clipped to where the dough is at least
    // EdgeIsoCm thick, with edge points interpolated, so the outline is smooth.
    private void RebuildMesh()
    {
        _verts.Clear();
        _normals.Clear();
        _colors.Clear();
        int s = Math.Max(1, MeshStride);
        int vx0 = Math.Max(0, (_bx0 / s - 1) * s), vy0 = Math.Max(0, (_by0 / s - 1) * s);
        int vx1 = Math.Min(N, (_bx1 / s + 2) * s), vy1 = Math.Min(N, (_by1 / s + 2) * s);

        Span<Corner> quad = stackalloc Corner[4];
        Span<Corner> poly = stackalloc Corner[8];
        for (int y = vy0; y + s <= vy1; y += s)
            for (int x = vx0; x + s <= vx1; x += s)
            {
                quad[0] = CornerAt(x, y);
                quad[1] = CornerAt(x + s, y);
                quad[2] = CornerAt(x + s, y + s);
                quad[3] = CornerAt(x, y + s);
                if (quad[0].F < EdgeIsoCm && quad[1].F < EdgeIsoCm && quad[2].F < EdgeIsoCm && quad[3].F < EdgeIsoCm) continue;

                int n = 0;
                for (int k = 0; k < 4; k++)
                {
                    Corner a = quad[k], b = quad[(k + 1) % 4];
                    bool ina = a.F >= EdgeIsoCm, inb = b.F >= EdgeIsoCm;
                    if (ina) poly[n++] = a;
                    if (ina != inb)
                    {
                        float t = (EdgeIsoCm - a.F) / (b.F - a.F);
                        poly[n++] = new Corner { P = a.P.Lerp(b.P, t), F = EdgeIsoCm, H = 0f, Crust = 1f };
                    }
                }
                for (int k = 1; k + 1 < n; k++) EmitTri(poly[0], poly[k], poly[k + 1]);
            }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        _mesh.ClearSurfaces();
        if (_verts.Count > 0) _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    }

    // A mesh vertex sits on the corner shared by up to four cells; it takes their average.
    private Corner CornerAt(int cx, int cy)
    {
        float f = 0f, h = 0f, crust = 0f;
        int count = 0;
        for (int dy = -1; dy <= 0; dy++)
            for (int dx = -1; dx <= 0; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (!Grid.InBounds(x, y)) { count++; continue; }
                int i = Grid.Index(x, y);
                f += _h[i];
                h += _h[i] * Puff(_crust[i]);
                crust += _h[i] >= EdgeIsoCm ? _crust[i] : 1f;
                count++;
            }
        Vector2 p = (new Vector2(cx, cy) / N - new Vector2(0.5f, 0.5f)) * (2f * Grid.Extent * 100f);
        return new Corner { P = p, F = f / count, H = h / count, Crust = crust / count };
    }

    // Flat-shaded triangle facing up (low-poly look). Godot treats clockwise
    // triangles as front faces, so the winding is fixed up from the up direction.
    private void EmitTri(Corner ca, Corner cb, Corner cc)
    {
        Vector3 a = new(ca.P.X * 0.01f, ca.H * 0.01f, ca.P.Y * 0.01f);
        Vector3 b = new(cb.P.X * 0.01f, cb.H * 0.01f, cb.P.Y * 0.01f);
        Vector3 c = new(cc.P.X * 0.01f, cc.H * 0.01f, cc.P.Y * 0.01f);
        Vector3 cross = (b - a).Cross(c - a);
        if (cross.LengthSquared() < 1e-16f) return;
        if (cross.Dot(Vector3.Up) > 0f)
        {
            (b, c) = (c, b);
            (cb, cc) = (cc, cb);
            cross = -cross;
        }
        Vector3 normal = (-cross).Normalized();
        _verts.Add(a); _verts.Add(b); _verts.Add(c);
        _normals.Add(normal); _normals.Add(normal); _normals.Add(normal);
        // COLOR.r = top face (sauce can go here), COLOR.g = crust amount (browning)
        _colors.Add(new Color(1f, ca.Crust, 0f));
        _colors.Add(new Color(1f, cb.Crust, 0f));
        _colors.Add(new Color(1f, cc.Crust, 0f));
    }
}
