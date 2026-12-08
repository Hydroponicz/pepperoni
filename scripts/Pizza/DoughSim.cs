using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// Dough as a flowing, volume-conserving thickness field.
///
/// The dough is a height map on the pizza grid (h = thickness in cm per cell).
/// Tools don't move points around; they create a smooth *flow* in the dough and
/// the thickness is carried along by that flow (conservative upwind advection),
/// so dough is never created or lost and the surface stays smooth: no spikes,
/// no tearing triangles. This is how real dough behaves under a hand or a pin
/// (it's a squeeze flow):
///   * Hands: dough under the palm thins evenly and flows outward; the flow slows
///     past the edge of the hand, so dough piles into a rim, the start of a crust.
///     Moving while pressing drags dough along with the hand.
///   * Rolling pin: the strip under the pin is squeezed toward the pin height in
///     proportion to how fast you roll; dough flows out in front and behind as a
///     little bow wave that the pin then rolls over.
///   * Gluten: ~10% of each push springs back, then it relaxes into the new shape.
///   * Weight: bumps steeper than the dough can hold slowly sag. The edge only
///     creeps outward on its own if it is very tall (a resting dough ball).
/// The surface is meshed with marching squares, so the outline is smooth.
/// </summary>
public partial class DoughSim : Node3D
{
    public const string SurfaceGroup = "pizza_surface";

    [ExportGroup("Dough ball")]
    [Export] public float BallRadiusCm = 4.5f;
    [Export] public float DoughVolumeCm3 = 260f; // ~250 g ball, a Neapolitan-sized pizza
    [Export(PropertyHint.Range, "0,0.3")] public float Lumpiness = 0.05f;

    [ExportGroup("Material behaviour")]
    [Export] public float MinThicknessCm = 0.2f;  // nothing can press it thinner than this
    [Export] public float ElasticReturn = 0.5f;   // 1/s: how fast stretched gluten pulls back
    [Export] public float GlutenRelax = 4.0f;     // 1/s: how fast a stretch becomes permanent
    [Export] public float SlumpRate = 0.6f;       // 1/s: how fast too-steep dough sags
    [Export] public float SlumpYield = 0.8f;      // steepest slope (cm per cm) dough holds on its own
    [Export] public float EdgeHoldCm = 2.5f;      // edges thinner than this don't creep outward
    [Export(PropertyHint.Range, "0,1")] public float HandDrag = 0.35f; // how much dough follows a moving hand

    [ExportGroup("Look")]
    [Export(PropertyHint.Range, "1,4")] public int MeshStride = 2; // 2 = ~5.5 mm facets, nicely low-poly
    [Export] public float EdgeIsoCm = 0.08f;      // thinner than this counts as bare board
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

    private int N;
    private float _cell;                 // cell size in cm
    private float[] _h, _rest, _dh, _dist, _crust;
    private int _bx0, _by0, _bx1, _by1;  // bounding box of the dough (cells), with margin
    private float _bake;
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
        _rest = new float[Grid.Count];
        _dh = new float[Grid.Count];
        _dist = new float[Grid.Count];
        _crust = new float[Grid.Count];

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
    /// hydration (wetter = softer, flows more, puffier crust), kneading (less = weak, can't
    /// be pressed as thin) and proofing (under = springy and fights back; over = slack, flat crust).
    /// </summary>
    public void ApplyCharacter(float hydration, float knead, float proof)
    {
        _defaults ??= (ElasticReturn, SlumpRate, MinThicknessCm, OvenSpringRim, OvenSpringCenter);
        var (elastic, slump, minT, rim, center) = _defaults.Value;
        float wet = Mathf.Clamp((hydration - 0.58f) / 0.17f, 0f, 1f);
        float under = Mathf.Clamp((0.75f - proof) / 0.75f, 0f, 1f);
        float over = Mathf.Clamp((proof - 1.5f) / 1.0f, 0f, 1f);
        ElasticReturn = elastic * Mathf.Lerp(1.3f, 0.8f, wet) * (1f + 1.5f * under) * (1f - 0.5f * over);
        SlumpRate = slump * Mathf.Lerp(0.7f, 1.6f, wet) * (1f + over);
        MinThicknessCm = minT + (1f - Mathf.Clamp(knead, 0f, 1f)) * 0.25f + over * 0.1f;
        float spring = Mathf.Lerp(0.8f, 1.3f, wet) * (1f - 0.4f * under) * (1f - 0.5f * over);
        OvenSpringRim = rim * spring;
        OvenSpringCenter = center * spring;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Locked) return;
        float dt = (float)delta;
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
    /// Palm press. Dough under the hand thins evenly and flows outward; the flow
    /// fades out past the hand, so dough piles up into a rim there. If the hand is
    /// moving (<paramref name="handVelocityM"/>, m/s), dough under it is dragged along.
    /// </summary>
    public void Press(Vector2 centerM, float radiusM, float rate, float gapM, float dt, Vector2 handVelocityM = default)
    {
        if (Locked) return;
        Vector2 c = centerM * 100f;
        float r = radiusM * 100f, gap = Mathf.Max(gapM * 100f, MinThicknessCm);
        float inner = r * 0.7f, reach = r * 1.6f;

        // How much there is to squash under the palm.
        float sum = 0f;
        int count = 0;
        ForCellsInBox(c, inner, (i, p) =>
        {
            if (_h[i] < EdgeIsoCm || (p - c).LengthSquared() > inner * inner) return;
            sum += _h[i];
            count++;
        });
        if (count == 0) return;
        float avg = sum / count;
        float k = rate * Mathf.Clamp((avg - gap) / avg, 0f, 1f);
        Vector2 drag = handVelocityM * 100f * HandDrag;

        Advect(c, reach, reach, (p, hFace) =>
        {
            Vector2 d = p - c;
            float dist = d.Length();
            if (dist >= reach) return Vector2.Zero;
            float w = dist < inner ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (dist - inner) / (reach - inner));
            // Under the palm, dough that is already as thin as it can go stays put.
            float give = dist < r ? Mathf.SmoothStep(gap, gap * 1.6f, hFace) : 1f;
            float under = dist < r ? 1f : w;
            return d * (k * w * give) + drag * under;
        }, dt);
    }

    /// <summary>
    /// Rolling pin along <paramref name="rollDir"/>. Dough in the contact strip is
    /// stretched just enough that one pass at this speed takes it down to the pin
    /// gap (scaled by <paramref name="strength"/>). A stationary pin does nothing.
    /// </summary>
    public void Roll(Vector2 centerM, Vector2 rollDir, float pinSpeedMps, float halfLengthM, float halfWidthM, float gapM, float strength, float dt)
    {
        if (Locked || rollDir.LengthSquared() < 1e-8f || pinSpeedMps <= 1e-4f) return;
        rollDir = rollDir.Normalized();
        Vector2 axis = new(-rollDir.Y, rollDir.X);
        Vector2 c = centerM * 100f;
        float hl = halfLengthM * 100f, hw = halfWidthM * 100f;
        float reach = hw * 2.5f; // the bow wave in front of / behind the pin
        float gap = Mathf.Max(gapM * 100f, MinThicknessCm);
        float speed = pinSpeedMps * 100f;

        Advect(c, hl + reach, hl + reach, (p, hFace) =>
        {
            Vector2 d = p - c;
            float across = d.Dot(rollDir), along = d.Dot(axis);
            float a = Mathf.Abs(across);
            if (a >= reach || Mathf.Abs(along) >= hl) return Vector2.Zero;
            float wEnd = Mathf.Clamp((hl - Mathf.Abs(along)) / (0.15f * hl), 0f, 1f);
            // Strain rate needed to reach the gap over the time the pin takes to cross this spot.
            float k = Mathf.Min(strength * Mathf.Log(Mathf.Max(hFace, gap) / gap) * speed / (2f * hw), 25f);
            if (a < hw) return rollDir * (across * k * wEnd);
            float fade = 1f - Mathf.SmoothStep(0f, 1f, (a - hw) / (reach - hw));
            return rollDir * (Mathf.Sign(across) * hw * k * wEnd * fade);
        }, dt);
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
        Array.Copy(_h, _rest, _h.Length);
        _bx0 = _by0 = 0;
        _bx1 = _by1 = N - 1;
        UpdateBounds();
        RebuildAll(withCollision: true);
    }

    private Vector2 CellCm(int x, int y) => Grid.CellCenter(x, y) * 100f;

    /// <summary>
    /// Conservative upwind advection of thickness by a velocity field (cm/s),
    /// inside a box around <paramref name="c"/>. Each face moves dough from the
    /// upwind cell to its neighbour, so mass is exactly conserved.
    /// </summary>
    private void Advect(Vector2 c, float halfX, float halfY, Func<Vector2, float, Vector2> velocity, float dt)
    {
        float reach = Mathf.Max(halfX, halfY) + _cell;
        Vector2 g0 = Grid.LocalToGrid((c - new Vector2(reach, reach)) * 0.01f);
        Vector2 g1 = Grid.LocalToGrid((c + new Vector2(reach, reach)) * 0.01f);
        int x0 = Math.Max(0, Mathf.FloorToInt(g0.X)), y0 = Math.Max(0, Mathf.FloorToInt(g0.Y));
        int x1 = Math.Min(N - 1, Mathf.CeilToInt(g1.X)), y1 = Math.Min(N - 1, Mathf.CeilToInt(g1.Y));
        if (x0 >= x1 || y0 >= y1) return;
        float half = _cell * 0.5f;
        const float maxOut = 0.24f; // at most 24% of a cell leaves through one face per step (4 faces < 100%)
        bool moved = false;

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                Vector2 p = CellCm(x, y);
                if (x < x1) // face to the right
                {
                    int j = i + 1;
                    if (_h[i] > 1e-5f || _h[j] > 1e-5f)
                    {
                        float u = velocity(p + new Vector2(half, 0f), 0.5f * (_h[i] + _h[j])).X;
                        if (u != 0f) moved |= Flow(u > 0f ? i : j, u > 0f ? j : i, Mathf.Abs(u) * dt / _cell, maxOut);
                    }
                }
                if (y < y1) // face below
                {
                    int j = i + N;
                    if (_h[i] > 1e-5f || _h[j] > 1e-5f)
                    {
                        float v = velocity(p + new Vector2(0f, half), 0.5f * (_h[i] + _h[j])).Y;
                        if (v != 0f) moved |= Flow(v > 0f ? i : j, v > 0f ? j : i, Mathf.Abs(v) * dt / _cell, maxOut);
                    }
                }
            }

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Grid.Index(x, y);
                _h[i] = Mathf.Max(0f, _h[i] + _dh[i]);
                _dh[i] = 0f;
            }

        if (!moved) return;
        _dirty = true;
        _bx0 = Math.Min(_bx0, x0); _by0 = Math.Min(_by0, y0);
        _bx1 = Math.Max(_bx1, x1); _by1 = Math.Max(_by1, y1);
    }

    private bool Flow(int from, int to, float fraction, float maxFraction)
    {
        float amount = Mathf.Min(fraction, maxFraction) * _h[from];
        if (amount <= 1e-7f) return false;
        _dh[from] -= amount;
        _dh[to] += amount;
        return true;
    }

    /// <summary>Gluten springback + gravity sag, every physics step while shaping.</summary>
    private void Relax(float dt)
    {
        float maxChange = 0f;

        // Sag: where dough is steeper than it can hold, the excess flows downhill.
        float k = Mathf.Min(SlumpRate * dt, 1f) * 0.25f;
        float yield = SlumpYield * _cell;
        for (int y = _by0; y <= _by1; y++)
            for (int x = _bx0; x <= _bx1; x++)
            {
                int i = Grid.Index(x, y);
                if (x < _bx1) Sag(i, i + 1, yield, k);
                if (y < _by1) Sag(i, i + N, yield, k);
            }

        // Gluten: pull back toward the remembered shape, while that memory relaxes.
        float kE = 1f - Mathf.Exp(-ElasticReturn * dt);
        float kC = 1f - Mathf.Exp(-GlutenRelax * dt);
        for (int y = _by0; y <= _by1; y++)
            for (int x = _bx0; x <= _bx1; x++)
            {
                int i = Grid.Index(x, y);
                float h = Mathf.Max(0f, _h[i] + _dh[i]);
                _dh[i] = 0f;
                float diff = _rest[i] - h;
                h += diff * kE;
                _rest[i] += (h - _rest[i]) * kC;
                maxChange = Mathf.Max(maxChange, Mathf.Abs(h - _h[i]));
                _h[i] = h;
            }

        if (maxChange > 1e-5f) _dirty = true;
    }

    private void Sag(int a, int b, float yield, float k)
    {
        float ha = _h[a], hb = _h[b];
        if (ha < EdgeIsoCm && hb < EdgeIsoCm) return;
        int hi = ha >= hb ? a : b, lo = ha >= hb ? b : a;
        float tall = _h[hi], low = _h[lo];
        // Onto bare board only a tall edge spreads (a resting ball); a crust edge holds its shape.
        float excess = low < EdgeIsoCm ? tall - EdgeHoldCm : (tall - low) - yield;
        if (excess <= 0f) return;
        float amount = excess * k;
        _dh[hi] -= amount;
        _dh[lo] += amount;
    }

    private void UpdateBounds()
    {
        int x0 = N, y0 = N, x1 = -1, y1 = -1;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (_h[Grid.Index(x, y)] <= 1e-4f) continue;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
        if (x1 < 0) { _bx0 = _by0 = 0; _bx1 = _by1 = 1; return; }
        _bx0 = Math.Max(0, x0 - 3); _by0 = Math.Max(0, y0 - 3);
        _bx1 = Math.Min(N - 1, x1 + 3); _by1 = Math.Min(N - 1, y1 + 3);
    }

    private void ForCellsInBox(Vector2 cCm, float radiusCm, Action<int, Vector2> fn)
    {
        Vector2 g0 = Grid.LocalToGrid((cCm - new Vector2(radiusCm, radiusCm)) * 0.01f);
        Vector2 g1 = Grid.LocalToGrid((cCm + new Vector2(radiusCm, radiusCm)) * 0.01f);
        int x0 = Math.Max(0, Mathf.FloorToInt(g0.X)), y0 = Math.Max(0, Mathf.FloorToInt(g0.Y));
        int x1 = Math.Min(N - 1, Mathf.CeilToInt(g1.X)), y1 = Math.Min(N - 1, Mathf.CeilToInt(g1.Y));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                fn(Grid.Index(x, y), CellCm(x, y));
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
