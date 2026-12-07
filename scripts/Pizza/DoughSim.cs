using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// Plastic, volume-conserving dough.
///
/// The dough is a 2D triangle mesh lying on the board. Every triangle owns a
/// fixed VOLUME of dough, so its thickness is simply volume / area: stretch a
/// triangle and it gets thinner, squash it and it gets thicker. Nothing else
/// has to "know" about thickness, so the realistic behaviour emerges:
///   * pressing the middle pushes dough outward and a puffy rim (cornicione) forms
///   * a rolling pin thins dough down to the pin's gap and no further
///   * gluten springs back a little when you let go, then relaxes over time
///   * very thick areas slowly slump, so the dough never stacks up unrealistically
///
/// It is solved with position-based dynamics (quasi-static, no momentum), so it
/// can't explode, however hard the player pushes. Internally everything is in
/// centimeters, which keeps the tuning numbers readable.
/// </summary>
public partial class DoughSim : Node3D
{
    public const string SurfaceGroup = "pizza_surface";

    [ExportGroup("Dough ball")]
    [Export] public float BallRadiusCm = 4f;   // radius of the dough ball at its widest
    [Export] public float DoughVolumeCm3 = 260f; // ~250 g ball, a Neapolitan-sized pizza
    [Export(PropertyHint.Range, "4,24")] public int Rings = 14; // mesh resolution; 14 ≈ 630 vertices
    [Export(PropertyHint.Range, "0,0.3")] public float Lumpiness = 0.07f;

    [ExportGroup("Material behaviour")]
    [Export] public float MinThicknessCm = 0.18f;   // can't go thinner than this (it would tear)
    [Export] public float SlumpThicknessCm = 1.5f;  // above this, dough slowly flows outward under its own weight
    [Export] public float SlumpRate = 0.3f;         // 1/s: how fast over-thick flattened dough spreads
    [Export] public float BallRelaxRate = 0.004f;   // 1/s: an untouched ball sags very slowly, like real resting dough
    [Export] public float MaxThicknessCm = 2.2f;    // squashed dough (e.g. the rim) can't pile higher than this
    [Export] public float ElasticReturn = 0.5f;     // 1/s: how fast stretched gluten pulls back
    [Export] public float GlutenRelax = 4.0f;       // 1/s: how fast a stretch becomes permanent
    [Export] public float EdgeSmoothing = 0.6f;     // 1/s: surface tension that keeps the outline round
    [Export(PropertyHint.Range, "1,10")] public int AreaIterations = 4;

    [ExportGroup("Oven")]
    [Export] public float OvenSpringCenter = 0.25f; // relative rise under the toppings
    [Export] public float OvenSpringRim = 1.0f;     // relative rise of the crust

    public PizzaGrid Grid { get; set; }
    /// <summary>Top-surface height in meters (pizza-local), 0 where there is no dough.</summary>
    public float[] HeightField { get; private set; }
    public bool Locked { get; private set; }

    // --- simulation state (cm, sim-space X = local X, sim-space Y = local Z) ---
    private Vector2[] _p, _prev;
    private int[] _tri;          // 3 vertex indices per triangle, all CCW (positive signed area)
    private float[] _vol;        // dough volume per triangle (cm^3)
    private float[] _tMax;       // per-triangle thickness cap: starts at the ball's height, tightens as dough is flattened
    private float[] _vertThick;  // area-weighted thickness per vertex (cm)
    private float[] _vertWeight;
    private int[] _ea, _eb;      // edges
    private float[] _erest;      // plastic rest lengths
    private int[] _loop;         // boundary vertices, in order
    private int[] _innerOf;      // for each boundary vertex, its neighbour one ring in
    private float[] _crust;      // 0 in the middle, 1 at the rim
    private int[] _ringOf;
    private float _bake;
    private bool _meshDirty = true, _shapeDirty = true;
    private float _shapeTimer;

    // --- rendering / collision ---
    private MeshInstance3D _meshInstance;
    private readonly ArrayMesh _mesh = new();
    private ConcavePolygonShape3D _shape;
    private readonly List<Vector3> _verts = new(4096);
    private readonly List<Vector3> _normals = new(4096);
    private readonly List<Color> _colors = new(4096);

    public override void _Ready()
    {
        HeightField = new float[Grid.Count];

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
        RebuildMesh();
        RebuildCollisionAndHeights();
    }

    /// <summary>0..1. Puffs the crust up (oven spring). Only changes rendering + height field.</summary>
    public void SetBake(float bake)
    {
        _bake = bake;
        RebuildMesh();
        RasterHeights();
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (!Locked)
        {
            Solve(dt);
            _shapeTimer -= dt;
            if (_shapeDirty && _shapeTimer <= 0f)
            {
                RebuildMesh();
                RebuildCollisionAndHeights();
                _shapeDirty = false;
                _shapeTimer = 0.2f; // collision rebuilds are throttled while shaping
            }
        }
        if (_meshDirty) RebuildMesh();
    }

    // ------------------------------------------------------------------
    // Tools. All positions are pizza-local meters.
    // ------------------------------------------------------------------

    /// <summary>
    /// Palm / fingertip press. Inside the footprint the dough expands uniformly
    /// (so it thins evenly), and the expansion fades out at the edge of the hand,
    /// which piles dough up into a ring just like real hand-stretching.
    /// </summary>
    public void Press(Vector2 centerM, float radiusM, float rate, float gapM, float dt)
    {
        if (Locked) return;
        Vector2 c = centerM * 100f;
        float r = radiusM * 100f, gap = gapM * 100f;
        for (int v = 0; v < _p.Length; v++)
        {
            Vector2 d = _p[v] - c;
            float dist = d.Length();
            if (dist >= r) continue;
            float w = 1f - dist / r;
            w = w * w * (3f - 2f * w);
            _p[v] += d * (rate * dt * w * Squeeze(v, gap));
        }
    }

    /// <summary>
    /// Rolling pin. As the pin travels, dough in its contact strip is squeezed
    /// down to the pin gap: material is stretched along the roll direction by
    /// exactly the ratio thickness / gap over one pass, so faster, longer
    /// strokes roll more dough, and a stationary pin does nothing (like a real one).
    /// </summary>
    public void Roll(Vector2 centerM, Vector2 rollDir, float pinSpeedMps, float halfLengthM, float halfWidthM, float gapM, float strength, float dt)
    {
        if (Locked || rollDir.LengthSquared() < 1e-8f || pinSpeedMps <= 1e-4f) return;
        rollDir = rollDir.Normalized();
        Vector2 axis = new(-rollDir.Y, rollDir.X);
        Vector2 c = centerM * 100f;
        float hl = halfLengthM * 100f, hw = halfWidthM * 100f, gap = gapM * 100f;
        float speedCm = pinSpeedMps * 100f;
        for (int v = 0; v < _p.Length; v++)
        {
            Vector2 d = _p[v] - c;
            float across = d.Dot(rollDir), along = d.Dot(axis);
            if (Mathf.Abs(across) >= hw || Mathf.Abs(along) >= hl) continue;
            float t = _vertThick[v];
            if (t <= gap) continue;
            float w = 1f - (across / hw) * (across / hw);
            float wEnd = Mathf.Clamp((hl - Mathf.Abs(along)) / (0.15f * hl), 0f, 1f);
            // Strain rate needed to reach t/gap over the time the pin takes to cross this point.
            float k = Mathf.Min(strength * Mathf.Log(t / gap) * speedCm / (2f * hw), 30f) * w * wEnd * dt;
            _p[v] += rollDir * (across * k) + axis * (along * k * 0.1f);
        }
    }

    // How much a tool can still squash this spot: 1 when thick, 0 once at the gap.
    private float Squeeze(int v, float gapCm)
    {
        float t = _vertThick[v];
        return t <= gapCm ? 0f : Mathf.Clamp((t - gapCm) / t, 0f, 1f);
    }

    // ------------------------------------------------------------------
    // Stats for the HUD / scoring
    // ------------------------------------------------------------------

    public float DiameterCm
    {
        get
        {
            Vector2 centroid = Vector2.Zero;
            foreach (int v in _loop) centroid += _p[v];
            centroid /= _loop.Length;
            float sum = 0f;
            foreach (int v in _loop) sum += (_p[v] - centroid).Length();
            return 2f * sum / _loop.Length;
        }
    }

    /// <summary>1 = perfect circle, lower = oval or lumpy.</summary>
    public float Roundness
    {
        get
        {
            Vector2 centroid = Vector2.Zero;
            foreach (int v in _loop) centroid += _p[v];
            centroid /= _loop.Length;
            float mean = 0f, sq = 0f;
            foreach (int v in _loop) { float r = (_p[v] - centroid).Length(); mean += r; sq += r * r; }
            mean /= _loop.Length;
            float std = Mathf.Sqrt(Mathf.Max(sq / _loop.Length - mean * mean, 0f));
            return Mathf.Clamp(1f - std / Mathf.Max(mean, 1e-3f) * 5f, 0f, 1f);
        }
    }

    /// <summary>
    /// Sets how this dough ball handles, from how it was made:
    /// hydration (wetter = softer, stretchier, puffier crust), kneading (less = weak, tears
    /// sooner) and proofing (under = springy and fights back; over = slack, tears, flat crust).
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

    private (float, float, float, float, float)? _defaults;

    /// <summary>Average thickness of the middle (non-crust) part, in mm.</summary>
    public float CenterThicknessMm
    {
        get
        {
            float vol = 0f, area = 0f;
            for (int t = 0; t < _vol.Length; t++)
            {
                int a = _tri[t * 3], b = _tri[t * 3 + 1], c = _tri[t * 3 + 2];
                if (_crust[a] + _crust[b] + _crust[c] > 0f) continue;
                vol += _vol[t];
                area += Mathf.Max(Area(t), 1e-6f);
            }
            return area > 0f ? vol / area * 10f : 0f;
        }
    }

    public float RimThicknessMm
    {
        get
        {
            float s = 0f;
            foreach (int v in _loop) s += _vertThick[v];
            return s / _loop.Length * 10f;
        }
    }

    // ------------------------------------------------------------------
    // Construction
    // ------------------------------------------------------------------

    private void Build()
    {
        var rng = new RandomNumberGenerator();
        rng.Randomize();
        float spacing = BallRadiusCm / Rings;

        // Concentric rings with 6k vertices each: a hexagon-like disc with
        // near-equilateral triangles everywhere and a clean, ordered boundary.
        var pts = new List<Vector2> { Vector2.Zero };
        var ringOf = new List<int> { 0 };
        var rings = new List<int[]> { new[] { 0 } };
        for (int k = 1; k <= Rings; k++)
        {
            int n = 6 * k;
            var idx = new int[n];
            for (int i = 0; i < n; i++)
            {
                float ang = Mathf.Tau * i / n;
                float r = k * spacing;
                if (k < Rings) // organic jitter, but keep the outline round
                {
                    r += rng.RandfRange(-0.12f, 0.12f) * spacing;
                    ang += rng.RandfRange(-0.25f, 0.25f) / n;
                }
                idx[i] = pts.Count;
                pts.Add(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * r);
                ringOf.Add(k);
            }
            rings.Add(idx);
        }

        var tris = new List<int>();
        for (int i = 0; i < 6; i++) tris.AddRange(new[] { 0, rings[1][i], rings[1][(i + 1) % 6] });
        for (int k = 2; k <= Rings; k++) Zip(rings[k - 1], rings[k], tris);

        _p = pts.ToArray();
        _prev = new Vector2[_p.Length];
        _ringOf = ringOf.ToArray();
        _tri = tris.ToArray();
        _loop = rings[Rings];
        _innerOf = new int[_loop.Length];
        int[] innerRing = rings[Rings - 1];
        for (int i = 0; i < _loop.Length; i++)
            _innerOf[i] = innerRing[Mathf.RoundToInt(i * (float)innerRing.Length / _loop.Length) % innerRing.Length];

        int triCount = _tri.Length / 3;
        for (int t = 0; t < triCount; t++) // make every triangle CCW
            if (Area(t) < 0f) (_tri[t * 3 + 1], _tri[t * 3 + 2]) = (_tri[t * 3 + 2], _tri[t * 3 + 1]);

        // Volume per triangle: a domed dough ball with gentle lumps.
        _vol = new float[triCount];
        float s1 = rng.RandfRange(0f, 10f), s2 = rng.RandfRange(0f, 10f), s3 = rng.RandfRange(0f, 10f);
        float total = 0f;
        for (int t = 0; t < triCount; t++)
        {
            Vector2 c = (_p[_tri[t * 3]] + _p[_tri[t * 3 + 1]] + _p[_tri[t * 3 + 2]]) / 3f;
            float rr = Mathf.Clamp(c.Length() / BallRadiusCm, 0f, 1f);
            float dome = 0.45f + 0.55f * Mathf.Sqrt(1f - rr * rr); // upper half of a ball; the rim mesh draws the underside
            float lump = Mathf.Sin(c.X * 0.9f + s1) * Mathf.Sin(c.Y * 0.7f + s2) * 0.6f
                       + Mathf.Sin(c.X * 2.1f - c.Y * 1.7f + s3) * 0.4f;
            _vol[t] = Area(t) * dome * (1f + Lumpiness * lump);
            total += _vol[t];
        }
        float scale = DoughVolumeCm3 / total;
        for (int t = 0; t < triCount; t++) _vol[t] *= scale;
        _tMax = new float[triCount];
        for (int t = 0; t < triCount; t++)
            _tMax[t] = Mathf.Max(MaxThicknessCm, _vol[t] / Area(t) * 1.05f);

        // Unique edges with plastic rest lengths.
        var seen = new HashSet<long>();
        var ea = new List<int>();
        var eb = new List<int>();
        for (int t = 0; t < triCount; t++)
            for (int e = 0; e < 3; e++)
            {
                int a = _tri[t * 3 + e], b = _tri[t * 3 + (e + 1) % 3];
                long key = (long)Math.Min(a, b) << 32 | (uint)Math.Max(a, b);
                if (!seen.Add(key)) continue;
                ea.Add(a);
                eb.Add(b);
            }
        _ea = ea.ToArray();
        _eb = eb.ToArray();
        _erest = new float[_ea.Length];
        for (int e = 0; e < _ea.Length; e++) _erest[e] = (_p[_eb[e]] - _p[_ea[e]]).Length();

        _crust = new float[_p.Length];
        for (int v = 0; v < _p.Length; v++)
            _crust[v] = Mathf.Clamp((_ringOf[v] - (Rings - 3)) / 3f, 0f, 1f);

        _vertThick = new float[_p.Length];
        _vertWeight = new float[_p.Length];
        UpdateThickness();

        _meshDirty = _shapeDirty = true;
        _shapeTimer = 0f;
        RebuildMesh();
        RebuildCollisionAndHeights();
    }

    // Stitch two concentric rings into a triangle strip, walking both by angle.
    private static void Zip(int[] inner, int[] outer, List<int> tris)
    {
        int na = inner.Length, nb = outer.Length, a = 0, b = 0;
        while (a < na || b < nb)
        {
            bool advanceOuter = b < nb && (a >= na || (b + 1) / (float)nb <= (a + 1) / (float)na);
            if (advanceOuter)
            {
                tris.AddRange(new[] { inner[a % na], outer[b % nb], outer[(b + 1) % nb] });
                b++;
            }
            else
            {
                tris.AddRange(new[] { inner[a % na], outer[b % nb], inner[(a + 1) % na] });
                a++;
            }
        }
    }

    // ------------------------------------------------------------------
    // Solver
    // ------------------------------------------------------------------

    private void Solve(float dt)
    {
        Array.Copy(_p, _prev, _p.Length);

        // 1. Gluten elasticity: edges pull gently back toward their rest length.
        float kEdge = 1f - Mathf.Exp(-ElasticReturn * dt);
        for (int e = 0; e < _ea.Length; e++)
        {
            Vector2 d = _p[_eb[e]] - _p[_ea[e]];
            float len = d.Length();
            if (len < 1e-6f) continue;
            Vector2 corr = d * ((len - _erest[e]) / len * 0.5f * kEdge);
            _p[_ea[e]] += corr;
            _p[_eb[e]] -= corr;
        }

        // 2. Volume: thickness = volume / area must stay within [min, max];
        //    above the slump thickness it flows outward slowly.
        float kSlump = 1f - Mathf.Exp(-SlumpRate * dt);
        int triCount = _vol.Length;
        for (int it = 0; it < AreaIterations; it++)
        {
            for (int t = 0; t < triCount; t++)
            {
                float a = Area(t);
                float aMin = _vol[t] / _tMax[t];
                float aMax = _vol[t] / MinThicknessCm;
                if (a < aMin) ProjectArea(t, a, aMin, 1f);
                else if (a > aMax) ProjectArea(t, a, aMax, 1f);
                else if (it == 0)
                {
                    // Untouched ball dough rests at its own (tall) height; flattened dough slumps.
                    float rest = _tMax[t] > MaxThicknessCm ? _tMax[t] / 1.05f : SlumpThicknessCm;
                    float aSlump = _vol[t] / rest;
                    if (a < aSlump) ProjectArea(t, a, aSlump, kSlump);
                }
            }
        }

        // A ball may be tall, but once a spot has been flattened it can't
        // re-stack higher than MaxThicknessCm (it spills sideways instead).
        for (int t = 0; t < triCount; t++)
        {
            float relaxed = _tMax[t] - (_tMax[t] - MaxThicknessCm) * BallRelaxRate * dt;
            _tMax[t] = Mathf.Min(relaxed, Mathf.Max(MaxThicknessCm, _vol[t] / Mathf.Max(Area(t), 1e-6f) * 1.05f));
        }

        // 3. Surface tension on the outline keeps the edge round and smooth.
        float kSmooth = 1f - Mathf.Exp(-EdgeSmoothing * dt);
        int n = _loop.Length;
        Span<Vector2> moves = n <= 512 ? stackalloc Vector2[n] : new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 mid = (_p[_loop[(i + n - 1) % n]] + _p[_loop[(i + 1) % n]]) * 0.5f;
            moves[i] = (mid - _p[_loop[i]]) * kSmooth;
        }
        for (int i = 0; i < n; i++) _p[_loop[i]] += moves[i];

        // 4. Plasticity: whatever stretch survives becomes the new normal.
        float kCreep = 1f - Mathf.Exp(-GlutenRelax * dt);
        for (int e = 0; e < _ea.Length; e++)
        {
            float len = (_p[_eb[e]] - _p[_ea[e]]).Length();
            _erest[e] += (len - _erest[e]) * kCreep;
        }

        UpdateThickness();

        float maxMove = 0f;
        for (int v = 0; v < _p.Length; v++) maxMove = Mathf.Max(maxMove, (_p[v] - _prev[v]).LengthSquared());
        if (maxMove > 1e-8f) _meshDirty = _shapeDirty = true;
    }

    private void ProjectArea(int t, float area, float target, float stiffness)
    {
        int ia = _tri[t * 3], ib = _tri[t * 3 + 1], ic = _tri[t * 3 + 2];
        Vector2 a = _p[ia], b = _p[ib], c = _p[ic];
        Vector2 ga = new(0.5f * (b.Y - c.Y), 0.5f * (c.X - b.X));
        Vector2 gb = new(0.5f * (c.Y - a.Y), 0.5f * (a.X - c.X));
        Vector2 gc = new(0.5f * (a.Y - b.Y), 0.5f * (b.X - a.X));
        float denom = ga.LengthSquared() + gb.LengthSquared() + gc.LengthSquared();
        if (denom < 1e-12f) return;
        float lambda = (area - target) / denom * stiffness;
        _p[ia] -= ga * lambda;
        _p[ib] -= gb * lambda;
        _p[ic] -= gc * lambda;
    }

    private float Area(int t)
    {
        Vector2 a = _p[_tri[t * 3]], b = _p[_tri[t * 3 + 1]], c = _p[_tri[t * 3 + 2]];
        return 0.5f * ((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y));
    }

    private void UpdateThickness()
    {
        Array.Clear(_vertThick);
        Array.Clear(_vertWeight);
        for (int t = 0; t < _vol.Length; t++)
        {
            float a = Mathf.Max(Area(t), 1e-6f);
            float th = Mathf.Clamp(_vol[t] / a, MinThicknessCm * 0.5f, 25f); // no low cap here: an untouched ball is ~6 cm tall
            for (int k = 0; k < 3; k++)
            {
                int v = _tri[t * 3 + k];
                _vertThick[v] += th * a;
                _vertWeight[v] += a;
            }
        }
        for (int v = 0; v < _p.Length; v++)
            _vertThick[v] = _vertWeight[v] > 1e-8f ? _vertThick[v] / _vertWeight[v] : MinThicknessCm;
    }

    private float HeightCm(int v)
    {
        float puff = 1f + _bake * Mathf.Lerp(OvenSpringCenter, OvenSpringRim, _crust[v]);
        return _vertThick[v] * puff;
    }

    // ------------------------------------------------------------------
    // Mesh, collision, height field
    // ------------------------------------------------------------------

    private static Vector3 SimToMesh(Vector2 pCm, float hCm) => new(pCm.X * 0.01f, hCm * 0.01f, pCm.Y * 0.01f);

    private void RebuildMesh()
    {
        _meshDirty = false;
        _verts.Clear();
        _normals.Clear();
        _colors.Clear();

        // COLOR.r = top face (sauce can go here), COLOR.g = crust amount (browning, puff)
        for (int t = 0; t < _vol.Length; t++)
        {
            int a = _tri[t * 3], b = _tri[t * 3 + 1], c = _tri[t * 3 + 2];
            EmitTri(SimToMesh(_p[a], HeightCm(a)), SimToMesh(_p[b], HeightCm(b)), SimToMesh(_p[c], HeightCm(c)),
                Vector3.Up, new Color(1, _crust[a], 0), new Color(1, _crust[b], 0), new Color(1, _crust[c], 0));
        }

        // Side of the dough, drawn as a few rings going from the top edge down to the board.
        // Two shapes, blended per vertex by how steep the top surface is at the edge:
        //  * flattened dough (flat or raised crust at the edge): a rounded lip bulging outward
        //  * a dough ball (top surface plunging at the edge): the underside of a sphere, tucked in
        const int segments = 4;
        int n = _loop.Length;
        Vector2 centroid = Vector2.Zero;
        foreach (int v in _loop) centroid += _p[v];
        centroid /= n;
        var ringPts = new Vector3[segments + 1, n];
        var outward = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            int v = _loop[i];
            Vector2 tangent = _p[_loop[(i + 1) % n]] - _p[_loop[(i + n - 1) % n]];
            Vector2 nrm = new Vector2(tangent.Y, -tangent.X).Normalized();
            if (nrm.Dot(_p[v] - centroid) < 0f) nrm = -nrm;
            outward[i] = new Vector3(nrm.X, 0f, nrm.Y);

            float h = HeightCm(v);
            int inner = _innerOf[i];
            float slope = (HeightCm(inner) - h) / Mathf.Max((_p[inner] - _p[v]).Length(), 1e-3f);
            float ball = Mathf.SmoothStep(0.4f, 1.5f, slope);
            float rho = h / 0.866f; // sphere whose lower part reaches the board 60° below its equator

            for (int k = 0; k <= segments; k++)
            {
                float t = k / (float)segments;
                float outLip = h * (0.4f * Mathf.Sin(Mathf.Pi * t) + 0.25f * t);
                float yLip = h * 0.5f * (1f + Mathf.Cos(Mathf.Pi * t));
                float beta = -t * Mathf.Pi / 3f;
                float outBall = rho * (Mathf.Cos(beta) - 1f);
                float yBall = h + rho * Mathf.Sin(beta);
                float o = Mathf.Lerp(outLip, outBall, ball);
                float y = Mathf.Max(0f, Mathf.Lerp(yLip, yBall, ball));
                ringPts[k, i] = SimToMesh(_p[v] + nrm * o, y);
            }
        }
        var rim = new Color(0, 1, 0);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector3 o = (outward[i] + outward[j]).Normalized();
            for (int k = 0; k < segments; k++)
            {
                Vector3 hint = o + Vector3.Up * (0.5f - (k + 0.5f) / segments); // upper faces look up, lower faces down
                EmitTri(ringPts[k, i], ringPts[k, j], ringPts[k + 1, j], hint, rim, rim, rim);
                EmitTri(ringPts[k, i], ringPts[k + 1, j], ringPts[k + 1, i], hint, rim, rim, rim);
            }
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        _mesh.ClearSurfaces();
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    }

    // Flat-shaded triangle (low-poly look). Godot treats clockwise triangles as
    // front faces, so the winding is fixed up from the intended outward direction.
    private void EmitTri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color ca, Color cb, Color cc)
    {
        Vector3 cross = (b - a).Cross(c - a);
        if (cross.Dot(outward) > 0f)
        {
            (b, c) = (c, b);
            (cb, cc) = (cc, cb);
            cross = -cross;
        }
        Vector3 normal = cross.LengthSquared() > 1e-14f ? (-cross).Normalized() : outward.Normalized();
        _verts.Add(a); _verts.Add(b); _verts.Add(c);
        _normals.Add(normal); _normals.Add(normal); _normals.Add(normal);
        _colors.Add(ca); _colors.Add(cb); _colors.Add(cc);
    }

    private void RebuildCollisionAndHeights()
    {
        _shape.Data = _verts.ToArray();
        RasterHeights();
    }

    // Rasterise the top surface into the shared grid so sauce, cheese and
    // toppings can query "how high is the dough here" without raycasts.
    private void RasterHeights()
    {
        Array.Clear(HeightField);
        for (int t = 0; t < _vol.Length; t++)
        {
            int ia = _tri[t * 3], ib = _tri[t * 3 + 1], ic = _tri[t * 3 + 2];
            Vector2 ga = Grid.LocalToGrid(_p[ia] * 0.01f);
            Vector2 gb = Grid.LocalToGrid(_p[ib] * 0.01f);
            Vector2 gc = Grid.LocalToGrid(_p[ic] * 0.01f);
            float ha = HeightCm(ia) * 0.01f, hb = HeightCm(ib) * 0.01f, hc = HeightCm(ic) * 0.01f;
            float den = (gb.Y - gc.Y) * (ga.X - gc.X) + (gc.X - gb.X) * (ga.Y - gc.Y);
            if (Mathf.Abs(den) < 1e-9f) continue;

            int x0 = Math.Max(0, Mathf.FloorToInt(Mathf.Min(ga.X, Mathf.Min(gb.X, gc.X))));
            int x1 = Math.Min(Grid.Size - 1, Mathf.CeilToInt(Mathf.Max(ga.X, Mathf.Max(gb.X, gc.X))));
            int y0 = Math.Max(0, Mathf.FloorToInt(Mathf.Min(ga.Y, Mathf.Min(gb.Y, gc.Y))));
            int y1 = Math.Min(Grid.Size - 1, Mathf.CeilToInt(Mathf.Max(ga.Y, Mathf.Max(gb.Y, gc.Y))));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w1 = ((gb.Y - gc.Y) * (px - gc.X) + (gc.X - gb.X) * (py - gc.Y)) / den;
                    float w2 = ((gc.Y - ga.Y) * (px - gc.X) + (ga.X - gc.X) * (py - gc.Y)) / den;
                    float w3 = 1f - w1 - w2;
                    if (w1 < -1e-4f || w2 < -1e-4f || w3 < -1e-4f) continue;
                    int i = Grid.Index(x, y);
                    HeightField[i] = Mathf.Max(HeightField[i], w1 * ha + w2 * hb + w3 * hc);
                }
        }
    }
}
