using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// Mouse-driven tools plus the on-screen toolbar.
///   Shape    LMB: press the ball flat with your hands   RMB drag: rolling pin
///   Sauce    LMB: hold still to pour, move to spread (spiral outwards!)
///   Cheese   LMB: sprinkle
///   Toppings LMB: drop (flick to toss)   RMB: remove   (pick in the toolbar, or Q/E)
///   Bake     LMB: into the oven
/// Keys 1-5 also switch tools, B bakes, wheel zooms, middle-drag orbits.
/// Everything you put on a pizza comes out of the pantry (GameState).
/// Clicks on the toolbar never reach the kitchen.
/// </summary>
public partial class KitchenController : Node3D
{
    public enum Tool { Dough, Sauce, Cheese, Toppings, Bake }

    public Camera3D Camera { get; set; }
    public Pizza Pizza { get; set; }
    public Label Hud { get; set; }
    public ToppingDefinition[] Toppings { get; set; }
    public GameState Game { get; set; }
    /// <summary>True while the Pizza station is on screen (no panel or popup in front).</summary>
    public bool Active { get; set; } = true;
    public Action<Station> OpenStation { get; set; }
    public event Action<PizzaReport> SlicedPizza;

    [ExportGroup("Hands")]
    [Export] public float HandRadius = 0.04f;
    [Export] public float HandPressSpeed = 0.06f; // m/s the palm sinks into the dough
    [Export] public float HandGap = 0.0045f;    // hands can't press thinner than this
    [ExportGroup("Rolling pin")]
    [Export] public float PinHalfLength = 0.2f;
    [Export(PropertyHint.Range, "0.05,0.6")] public float PinBite = 0.3f; // each pass makes the dough this much thinner
    [Export] public float PinGap = 0.003f;
    [Export] public float PinRadius = 0.022f;
    [ExportGroup("Other tools")]
    [Export] public float LadleRadius = 0.04f;
    [Export] public float LadlePourSpeed = 0.08f; // m/s: slower than this counts as "holding still" (pours)
    [Export] public float CheeseRadius = 0.035f;
    [Export] public float DropInterval = 0.14f;

    private Tool _tool = Tool.Dough;
    private int _toppingIndex;
    private Vector2 _cursor, _prevCursor, _smoothedCursor;
    private Vector2 _rollDir = new(0f, 1f);
    private float _pinSpin, _pinSpeed, _pinY, _dropTimer;
    private bool _worldLmb, _worldRmb, _lmbWas, _rmbWas, _orbiting;
    private float _camYaw, _camPitch = Mathf.DegToRad(52f), _camDist = 0.55f;
    private MeshInstance3D _ring, _pin;
    private StandardMaterial3D _ringMat;
    private readonly RandomNumberGenerator _rng = new();

    // UI
    private readonly Dictionary<Tool, Button> _toolButtons = new();
    private readonly List<Button> _toppingButtons = new();
    private HBoxContainer _toppingRow, _toolRow, _bakedRow, _emptyRow;
    private Label _hint;
    private float _outOfStockCooldown;

    private bool Lmb => _worldLmb && Input.IsMouseButtonPressed(MouseButton.Left);
    private bool Rmb => _worldRmb && Input.IsMouseButtonPressed(MouseButton.Right);

    public override void _Ready()
    {
        _rng.Randomize();
        _ringMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 1f, 1f, 0.6f),
        };
        _ring = new MeshInstance3D
        {
            Name = "ToolRing",
            Mesh = new TorusMesh { InnerRadius = 0.92f, OuterRadius = 1f, Rings = 32, RingSegments = 4 },
            MaterialOverride = _ringMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_ring);

        _pin = new MeshInstance3D
        {
            Name = "RollingPin",
            Mesh = new CylinderMesh { TopRadius = PinRadius, BottomRadius = PinRadius, Height = PinHalfLength * 2f, RadialSegments = 10, Rings = 1 },
            MaterialOverride = Main.Prop(new Color(0.86f, 0.68f, 0.47f)),
            Visible = false,
        };
        AddChild(_pin);

        BuildUi();
        SetTool(Tool.Dough);
        UpdateCamera();
    }

    // ------------------------------------------------------------------
    // Input
    // ------------------------------------------------------------------

    // Releases are seen here (before the GUI), so a drag that ends over a button can't get stuck.
    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: false } mb)
        {
            if (mb.ButtonIndex == MouseButton.Left) _worldLmb = false;
            if (mb.ButtonIndex == MouseButton.Right) _worldRmb = false;
            if (mb.ButtonIndex == MouseButton.Middle) _orbiting = false;
        }
    }

    // Presses only arrive here if no button/UI took them, i.e. the click was on the kitchen.
    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (!Active) return;
            switch (k.Keycode)
            {
                case Key.Key1: SetTool(Tool.Dough); break;
                case Key.Key2: SetTool(Tool.Sauce); break;
                case Key.Key3: SetTool(Tool.Cheese); break;
                case Key.Key4: SetTool(Tool.Toppings); break;
                case Key.Key5: SetTool(Tool.Bake); break;
                case Key.Q: SelectTopping((_toppingIndex + Toppings.Length - 1) % Toppings.Length); break;
                case Key.E: SelectTopping((_toppingIndex + 1) % Toppings.Length); break;
                case Key.B: Pizza.StartBake(); break;
            }
        }
        else if (e is InputEventMouseButton { Pressed: true } mb)
        {
            switch (mb.ButtonIndex)
            {
                case MouseButton.Left: _worldLmb = true; break;
                case MouseButton.Right: _worldRmb = true; break;
                case MouseButton.Middle: _orbiting = true; break;
                case MouseButton.WheelUp: _camDist = Mathf.Max(0.25f, _camDist * 0.92f); UpdateCamera(); break;
                case MouseButton.WheelDown: _camDist = Mathf.Min(1.4f, _camDist / 0.92f); UpdateCamera(); break;
            }
        }
        else if (e is InputEventMouseMotion mm && _orbiting)
        {
            _camYaw -= mm.Relative.X * 0.006f;
            _camPitch = Mathf.Clamp(_camPitch + mm.Relative.Y * 0.004f, Mathf.DegToRad(20f), Mathf.DegToRad(85f));
            UpdateCamera();
        }
    }

    private void UpdateCamera()
    {
        if (Camera == null) return;
        var offset = new Vector3(Mathf.Sin(_camYaw) * Mathf.Cos(_camPitch), Mathf.Sin(_camPitch), Mathf.Cos(_camYaw) * Mathf.Cos(_camPitch));
        Camera.LookAtFromPosition(offset * _camDist, new Vector3(0f, 0.01f, 0f), Vector3.Up);
    }

    private void SetTool(Tool tool)
    {
        _tool = tool;
        foreach (var (t, b) in _toolButtons) b.SetPressedNoSignal(t == tool);
    }

    private void SelectTopping(int index)
    {
        _toppingIndex = index;
        for (int i = 0; i < _toppingButtons.Count; i++) _toppingButtons[i].SetPressedNoSignal(i == index);
        SetTool(Tool.Toppings);
    }

    private void BinPizza()
    {
        if (!Pizza.HasDough || Pizza.IsBaking) return;
        Pizza.ClearBoard();
        Game.Say("Into the compost it goes. Grab another dough ball from Proofing.");
        SetTool(Tool.Dough);
    }

    private void SliceAndSell()
    {
        if (!Pizza.HasDough || Pizza.Bake < 1f) return;
        var report = PizzaGrader.Grade(Pizza, Pizza.CurrentBall, Game.Catalog);
        Game.AddSlices(report.Kind, report.Quality, Recipe.SlicesPerPizza);
        Pizza.ClearBoard();
        SetTool(Tool.Dough);
        SlicedPizza?.Invoke(report);
    }

    // Tells the player once in a while (not every frame) that something ran out.
    private void OutOfStock(string what)
    {
        if (_outOfStockCooldown > 0f) return;
        _outOfStockCooldown = 3f;
        Game.Say($"Out of {what}! Order more in the Shop.");
    }

    // ------------------------------------------------------------------
    // Tools
    // ------------------------------------------------------------------

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _prevCursor = _cursor;
        if (!TryGetCursor(out _cursor)) { _cursor = _prevCursor; return; }
        Vector2 move = _cursor - _prevCursor;
        float speed = move.Length() / dt;

        bool lmb = Lmb, rmb = Rmb;
        bool lmbDown = lmb && !_lmbWas, rmbDown = rmb && !_rmbWas;
        _lmbWas = lmb;
        _rmbWas = rmb;
        _pinSpeed = 0f;
        _outOfStockCooldown -= dt;
        if (!Active || !Pizza.HasDough || Pizza.IsBaking || Pizza.Bake >= 1f) return;

        switch (_tool)
        {
            case Tool.Dough:
                if (lmb) Pizza.Dough.Press(_cursor, HandRadius, HandPressSpeed, HandGap, dt);
                else if (rmb)
                {
                    if (move.Length() > 0.0003f)
                    {
                        Vector2 m = move.Normalized();
                        if (m.Dot(_rollDir) < 0f) m = -m; // a pin is a line: direction sign doesn't matter
                        _rollDir = _rollDir.Lerp(m, 0.35f).Normalized();
                    }
                    float push = move.Dot(_rollDir);
                    _pinSpeed = Mathf.Abs(push) / dt;
                    // A pin only works while it rolls; it climbs onto the dough it is pushed toward.
                    if (Mathf.Abs(push) > 0.0001f)
                        Pizza.Dough.Roll(_cursor, _rollDir * Mathf.Sign(push), PinHalfLength, PinRadius, PinGap, PinBite);
                    _pinSpin += move.Dot(_rollDir) / PinRadius;
                }
                break;

            case Tool.Sauce:
                if (lmb || rmb) Pizza.EnsureLocked();
                if (lmb)
                {
                    // Like a real ladle: hold still to pour a puddle, then move to spread it.
                    float still = 1f - Mathf.Clamp(speed / LadlePourSpeed, 0f, 1f);
                    if (still > 0f) PourSauce(dt * still);
                    Pizza.Sauce.Spread(_cursor, move, LadleRadius, dt);
                }
                if (rmb) PourSauce(dt);
                break;

            case Tool.Cheese:
                if (lmb)
                {
                    Pizza.EnsureLocked();
                    int budget = Mathf.FloorToInt(Game.Have(Catalog.Cheese) / Recipe.CheeseGramsPerShred);
                    if (budget <= 0) OutOfStock("mozzarella");
                    int shreds = Pizza.Cheese.Shake(_cursor, CheeseRadius, dt, budget);
                    Game.Use(Catalog.Cheese, shreds * Recipe.CheeseGramsPerShred);
                }
                break;

            case Tool.Toppings:
                if (lmb)
                {
                    Pizza.EnsureLocked();
                    _dropTimer -= dt;
                    if (lmbDown || _dropTimer <= 0f)
                    {
                        DropTopping(move / dt);
                        _dropTimer = DropInterval;
                    }
                }
                if (rmbDown) RemoveToppingUnderMouse();
                break;

            case Tool.Bake:
                if (lmbDown) Pizza.StartBake();
                break;
        }
    }

    private void PourSauce(float dt)
    {
        float have = Game.Have(Catalog.Sauce);
        if (have <= 0f) { OutOfStock("tomato sauce"); return; }
        Game.Use(Catalog.Sauce, Pizza.Sauce.Pour(_cursor, LadleRadius * 0.75f, dt, have));
    }

    private void DropTopping(Vector2 handVelocity)
    {
        var def = Toppings[_toppingIndex];
        if (Game.Have(def.DisplayName) < 1f) { OutOfStock(def.DisplayName); return; }
        Game.Use(def.DisplayName, 1f);
        var t = ToppingFactory.Create(def, Pizza, _rng);
        float yaw = _rng.Randf() * Mathf.Tau;
        var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, _rng.RandfRange(-0.4f, 0.4f));
        t.Transform = new Transform3D(basis, new Vector3(_cursor.X, 0.10f + _rng.Randf() * 0.02f, _cursor.Y));
        Pizza.ToppingsRoot.AddChild(t);
        Vector2 fling = handVelocity.LimitLength(1.2f) * 0.3f; // flick the mouse to toss it
        t.LinearVelocity = new Vector3(fling.X, -0.1f, fling.Y);
        t.AngularVelocity = new Vector3(_rng.Randfn(), _rng.Randfn(), _rng.Randfn()) * 4f;
    }

    private void RemoveToppingUnderMouse()
    {
        Vector2 mouse = GetViewport().GetMousePosition();
        Vector3 from = Camera.ProjectRayOrigin(mouse);
        var query = PhysicsRayQueryParameters3D.Create(from, from + Camera.ProjectRayNormal(mouse) * 5f);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0 && hit["collider"].As<GodotObject>() is Topping t) t.Remove();
    }

    private bool TryGetCursor(out Vector2 localXZ)
    {
        localXZ = Vector2.Zero;
        if (Camera == null || Pizza == null) return false;
        Vector2 mouse = GetViewport().GetMousePosition();
        var plane = new Plane(Vector3.Up, Pizza.GlobalPosition.Y + 0.008f);
        Vector3? hit = plane.IntersectsRay(Camera.ProjectRayOrigin(mouse), Camera.ProjectRayNormal(mouse));
        if (hit == null) return false;
        Vector3 l = Pizza.ToLocal(hit.Value);
        localXZ = new Vector2(l.X, l.Z);
        return true;
    }

    // ------------------------------------------------------------------
    // Visuals + HUD
    // ------------------------------------------------------------------

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _smoothedCursor = _smoothedCursor.Lerp(_cursor, 1f - Mathf.Exp(-25f * dt));
        bool lmb = Lmb, rmb = Rmb;

        float radius = _tool switch
        {
            Tool.Dough => HandRadius,
            Tool.Sauce => LadleRadius,
            Tool.Cheese => CheeseRadius,
            Tool.Toppings => 0.015f,
            _ => 0.12f,
        };
        _ringMat.AlbedoColor = _tool switch
        {
            Tool.Dough => new Color(1f, 0.95f, 0.85f, 0.7f),
            Tool.Sauce => new Color(0.95f, 0.3f, 0.2f, 0.7f),
            Tool.Cheese => new Color(1f, 0.9f, 0.5f, 0.7f),
            Tool.Toppings => new Color(0.6f, 0.9f, 0.5f, 0.7f),
            _ => new Color(1f, 0.6f, 0.3f, 0.7f),
        };
        float press = (lmb || rmb) ? 0.85f : 1f; // ring tightens while you press: tactile
        float y = Pizza.SurfaceHeightLocal(_smoothedCursor) + 0.002f;
        _ring.GlobalTransform = new Transform3D(Basis.FromScale(new Vector3(radius * press, radius * 0.4f, radius * press)),
            Pizza.ToGlobal(new Vector3(_smoothedCursor.X, y, _smoothedCursor.Y)));

        bool working = Active && Pizza.HasDough && Pizza.Bake < 1f && !Pizza.IsBaking;
        bool pinVisible = working && _tool == Tool.Dough && rmb && !Pizza.Dough.Locked;
        _pin.Visible = pinVisible;
        _ring.Visible = working && !pinVisible;
        if (pinVisible)
        {
            var axis = new Vector3(-_rollDir.Y, 0f, _rollDir.X);
            // Ride on top of the dough under the pin, so it visibly squashes it down.
            float top = PinGap;
            for (int i = -4; i <= 4; i++)
            {
                Vector2 p = _cursor + new Vector2(axis.X, axis.Z) * (PinHalfLength * i / 4f);
                top = Mathf.Max(top, Pizza.DoughHeightAt(p));
            }
            _pinY = Mathf.Lerp(_pinY, top, 1f - Mathf.Exp(-12f * dt));
            // Right-handed basis whose Y (the cylinder's axis) lies along the pin; then spin it as it rolls.
            var basis = new Basis(Vector3.Up, axis, Vector3.Up.Cross(axis)) * new Basis(Vector3.Up, _pinSpin);
            _pin.GlobalTransform = new Transform3D(basis, Pizza.ToGlobal(new Vector3(_smoothedCursor.X, _pinY + PinRadius, _smoothedCursor.Y)));
        }
        else _pinY = PinGap;

        _hint.Visible = Active;
        _hint.Text = HintText();
        _toolRow.Visible = working;
        _toppingRow.Visible = working && _tool == Tool.Toppings;
        _bakedRow.Visible = Active && Pizza.HasDough && Pizza.Bake >= 1f && !Pizza.IsBaking;
        _emptyRow.Visible = Active && !Pizza.HasDough;
        for (int i = 0; i < _toppingButtons.Count; i++)
            _toppingButtons[i].Text = $"{Toppings[i].DisplayName} ({Game.Have(Toppings[i].DisplayName):0})";
        if (Hud != null) Hud.Text = Active && Pizza.HasDough ? Pizza.Describe() : "";
    }

    private string HintText()
    {
        if (!Pizza.HasDough) return "The board is empty. Take a ready dough ball from the Proofing shelf.";
        if (Pizza.IsBaking) return "Baking...";
        if (Pizza.Bake >= 1f) return "Ta-da! Slice it up and put it in the display case.";
        return _tool switch
        {
            Tool.Dough when Pizza.Dough.Locked => "The dough is set now that it has sauce or toppings.",
            Tool.Dough => "LEFT-click and hold on the ball to press it flat.   RIGHT-drag across it to use the rolling pin.\nHappy with the shape? Click  Sauce.",
            Tool.Sauce => "LEFT-click and hold still to pour sauce, then move in a spiral to spread it.\nLeave a little crust bare at the edge.",
            Tool.Cheese => "LEFT-click and hold to sprinkle cheese.",
            Tool.Toppings => $"LEFT-click to drop {Toppings[_toppingIndex].DisplayName} (hold to keep dropping, flick to toss).   RIGHT-click a topping to remove it.",
            _ => "LEFT-click (or B) to bake!",
        };
    }

    private void BuildUi()
    {
        var layer = new CanvasLayer { Name = "Toolbar", Layer = 2 };
        AddChild(layer);

        var column = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        column.AddThemeConstantOverride("separation", 10);
        layer.AddChild(column);
        column.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        column.OffsetTop = -230;
        column.OffsetBottom = -18;

        _hint = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hint.AddThemeFontSizeOverride("font_size", 20);
        _hint.AddThemeColorOverride("font_color", new Color(1f, 0.96f, 0.88f));
        _hint.AddThemeColorOverride("font_outline_color", new Color(0.22f, 0.13f, 0.10f));
        _hint.AddThemeConstantOverride("outline_size", 8);
        column.AddChild(_hint);

        _emptyRow = Row();
        column.AddChild(_emptyRow);
        var goProof = CozyUi.Button("Go to Proofing", CozyUi.Crust, 52, minWidth: 220);
        goProof.Pressed += () => OpenStation?.Invoke(Station.Proofing);
        _emptyRow.AddChild(goProof);

        _bakedRow = Row();
        column.AddChild(_bakedRow);
        var sell = CozyUi.Button($"Slice & sell ({Recipe.SlicesPerPizza} slices)", CozyUi.Basil, 56, minWidth: 300);
        sell.Pressed += SliceAndSell;
        _bakedRow.AddChild(sell);

        _toppingRow = Row();
        column.AddChild(_toppingRow);
        var toppingGroup = new ButtonGroup();
        for (int i = 0; i < Toppings.Length; i++)
        {
            int index = i;
            var b = CozyButton(Toppings[i].DisplayName, new Color(0.38f, 0.55f, 0.34f), 40);
            b.ButtonGroup = toppingGroup;
            b.Pressed += () => SelectTopping(index);
            _toppingButtons.Add(b);
            _toppingRow.AddChild(b);
        }
        _toppingButtons[0].SetPressedNoSignal(true);

        var toolRow = _toolRow = Row();
        column.AddChild(toolRow);
        var toolGroup = new ButtonGroup();
        AddToolButton(toolRow, toolGroup, Tool.Dough, "1  Shape", new Color(0.80f, 0.66f, 0.46f));
        AddToolButton(toolRow, toolGroup, Tool.Sauce, "2  Sauce", new Color(0.74f, 0.24f, 0.16f));
        AddToolButton(toolRow, toolGroup, Tool.Cheese, "3  Cheese", new Color(0.86f, 0.70f, 0.30f));
        AddToolButton(toolRow, toolGroup, Tool.Toppings, "4  Toppings", new Color(0.38f, 0.55f, 0.34f));
        AddToolButton(toolRow, toolGroup, Tool.Bake, "5  Bake", new Color(0.82f, 0.45f, 0.22f));
        var spacer = new Control { CustomMinimumSize = new Vector2(24, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        toolRow.AddChild(spacer);
        var bin = CozyButton("Bin it", new Color(0.45f, 0.36f, 0.42f), 52);
        bin.ToggleMode = false;
        bin.Pressed += BinPizza;
        toolRow.AddChild(bin);
    }

    private static HBoxContainer Row()
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 10);
        return row;
    }

    private void AddToolButton(HBoxContainer row, ButtonGroup group, Tool tool, string text, Color color)
    {
        var b = CozyButton(text, color, 52);
        b.ButtonGroup = group;
        b.Pressed += () => SetTool(tool);
        _toolButtons[tool] = b;
        row.AddChild(b);
    }

    private static Button CozyButton(string text, Color color, int height) =>
        CozyUi.Button(text, color, height, toggle: true);
}
