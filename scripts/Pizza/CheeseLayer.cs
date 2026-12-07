using Godot;
using System;

namespace Pepperoni;

/// <summary>
/// Shredded cheese as thousands of lightweight particles drawn with one
/// MultiMesh. Shreds tumble down with air drag, land on whatever is highest
/// (dough + sauce + earlier cheese), lie flat and pile up. In the oven they
/// spread, flatten, go glossy and brown in spots.
/// Full rigid bodies for every shred would be far too expensive; this keeps
/// the satisfying "snow falling" feel at almost no cost.
/// </summary>
public partial class CheeseLayer : Node3D
{
    [Export] public int MaxShreds = 6000;
    [Export] public float ShredsPerSecond = 140f;
    [Export] public Vector3 ShredSize = new(0.004f, 0.0022f, 0.018f);
    [Export] public float DropHeight = 0.14f;
    [Export] public float AirDrag = 3f;
    [Export] public float MaxPileM = 0.012f;
    [Export] public Color RawColor = new(0.95f, 0.89f, 0.74f);
    [Export] public Color MeltColor = new(0.97f, 0.82f, 0.50f);
    [Export] public Color BrownColor = new(0.72f, 0.42f, 0.18f);

    public Pizza Pizza { get; set; }
    public float[] Pile { get; private set; }
    public int Count => _count;

    private struct Shred
    {
        public Vector3 Pos, Vel, AngVel;
        public Basis Rot;
        public bool Landed;
        public float Rand, BaseY, BaseDoughH;
    }

    private Shred[] _s;
    private int _count;
    private float _spawnAcc;
    private MultiMesh _mm;
    private readonly RandomNumberGenerator _rng = new();

    public override void _Ready()
    {
        _rng.Randomize();
        Pile = new float[Pizza.Grid.Count];
        _s = new Shred[MaxShreds];
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new BoxMesh { Size = ShredSize },
        };
        _mm.InstanceCount = MaxShreds;
        _mm.VisibleInstanceCount = 0;
        var mmi = new MultiMeshInstance3D
        {
            Name = "Shreds",
            Multimesh = _mm,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/cheese.gdshader") },
        };
        AddChild(mmi);
    }

    public void Clear()
    {
        _count = 0;
        _mm.VisibleInstanceCount = 0;
        Array.Clear(Pile);
    }

    /// <summary>Sprinkles up to <paramref name="maxShreds"/> shreds; returns how many fell.</summary>
    public int Shake(Vector2 centerM, float radiusM, float dt, int maxShreds = int.MaxValue)
    {
        _spawnAcc += ShredsPerSecond * dt;
        int spawned = 0;
        while (_spawnAcc >= 1f && _count < MaxShreds && spawned < maxShreds)
        {
            _spawnAcc -= 1f;
            spawned++;
            float ang = _rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(_rng.Randf()) * radiusM;
            Vector3 axis = new Vector3(_rng.Randfn(), _rng.Randfn(), _rng.Randfn()).Normalized();
            _s[_count++] = new Shred
            {
                Pos = new Vector3(centerM.X + Mathf.Cos(ang) * r, DropHeight + _rng.Randf() * 0.03f, centerM.Y + Mathf.Sin(ang) * r),
                Vel = new Vector3(_rng.Randfn() * 0.05f, -0.2f, _rng.Randfn() * 0.05f),
                AngVel = new Vector3(_rng.Randfn(), _rng.Randfn(), _rng.Randfn()) * 8f,
                Rot = new Basis(axis, _rng.Randf() * Mathf.Tau),
                Rand = _rng.Randf(),
            };
        }
        if (_spawnAcc > 1f) _spawnAcc = 1f;
        _mm.VisibleInstanceCount = _count;
        return spawned;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        for (int i = 0; i < _count; i++)
        {
            ref Shred s = ref _s[i];
            if (s.Landed) continue;

            s.Vel += Vector3.Down * 9.8f * dt;
            s.Vel -= s.Vel * Mathf.Min(AirDrag * dt, 0.5f);
            s.Pos += s.Vel * dt;
            float spin = s.AngVel.Length();
            if (spin > 1e-4f) s.Rot = new Basis(s.AngVel / spin, spin * dt) * s.Rot;

            var xz = new Vector2(s.Pos.X, s.Pos.Z);
            float surface = Pizza.SurfaceHeightLocal(xz);
            if (s.Pos.Y - ShredSize.Y * 0.5f <= surface)
                Land(ref s, xz, surface);

            _mm.SetInstanceTransform(i, ShredTransform(s, 0f));
            _mm.SetInstanceColor(i, new Color(RawColor, 0f));
        }
    }

    private void Land(ref Shred s, Vector2 xz, float surface)
    {
        s.Landed = true;
        s.Pos.Y = surface + ShredSize.Y * 0.5f;
        Vector3 fwd = s.Rot.Z;
        float yaw = Mathf.Atan2(fwd.X, fwd.Z);
        s.Rot = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, (_rng.Randf() - 0.5f) * 0.3f);
        s.BaseY = s.Pos.Y;
        s.BaseDoughH = Pizza.Grid.Sample(Pizza.Dough.HeightField, xz);

        // Pile up along the shred's length so later shreds land on top.
        Vector3 along = s.Rot.Z * (ShredSize.Z * 0.35f);
        for (int k = -1; k <= 1; k++)
        {
            var p = new Vector2(s.Pos.X + along.X * k, s.Pos.Z + along.Z * k);
            if (Pizza.Grid.TryCell(p, out int cell))
                Pile[cell] = Mathf.Min(Pile[cell] + ShredSize.Y * 0.35f, MaxPileM);
        }
    }

    /// <summary>0..1 oven progress: melt, flatten, spread, gloss and brown.</summary>
    public void ApplyBake(float bake)
    {
        float melt = Mathf.SmoothStep(0.2f, 0.75f, bake);
        float brown = Mathf.SmoothStep(0.7f, 1.0f, bake);
        for (int i = 0; i < _count; i++)
        {
            ref Shred s = ref _s[i];
            if (!s.Landed) continue;
            float m = Mathf.Clamp(melt * 1.25f - s.Rand * 0.25f, 0f, 1f);
            var xz = new Vector2(s.Pos.X, s.Pos.Z);
            float rise = Pizza.Grid.Sample(Pizza.Dough.HeightField, xz) - s.BaseDoughH;
            s.Pos.Y = s.BaseY + rise - m * ShredSize.Y * 0.3f;

            Color c = RawColor.Lerp(MeltColor, m);
            if (s.Rand > 0.82f) c = c.Lerp(BrownColor, brown * (s.Rand - 0.82f) / 0.18f);
            _mm.SetInstanceTransform(i, ShredTransform(s, m));
            _mm.SetInstanceColor(i, new Color(c, m)); // alpha = gloss in cheese.gdshader
        }
    }

    private static Transform3D ShredTransform(in Shred s, float melt)
    {
        var scale = new Vector3(1f + 0.9f * melt, 1f - 0.6f * melt, 1f + 0.25f * melt);
        return new Transform3D(s.Rot * Basis.FromScale(scale), s.Pos);
    }
}
