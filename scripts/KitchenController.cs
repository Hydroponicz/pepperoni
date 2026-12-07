using Godot;

namespace Pepperoni;

/// <summary>
/// Mouse-driven tools.
///   1 Shape    LMB press/stretch with your hands, RMB drag = rolling pin
///   2 Sauce    LMB spread with the ladle (spiral outwards!), RMB pour more
///   3 Cheese   LMB shake cheese
///   4 Toppings LMB drop (fling by moving the mouse), RMB remove, Q/E choose
///   5 Bake     LMB or B to bake
///   R reset, mouse wheel zoom, middle-drag orbit
/// </summary>
public partial class KitchenController : Node3D
{
    public enum Tool { Shape, Sauce, Cheese, Toppings, Bake }

    public Camera3D Camera { get; set; }
    public Pizza Pizza { get; set; }
    public Label Hud { get; set; }
    public ToppingDefinition[] Toppings { get; set; }

    [Export] public float HandRadius = 0.035f;
    [Export] public float HandRate = 0.9f;      // 1/s expansion under the palm
    [Export] public float HandGap = 0.0045f;    // hands can't press thinner than this
    [Export] public float PinHalfLength = 0.2f;
    [Export] public float PinHalfWidth = 0.015f;
    [Export] public float PinRate = 2.5f;
    [Export] public float PinGap = 0.003f;
    [Export] public float LadleRadius = 0.04f;
    [Export] public float CheeseRadius = 0.035f;
    [Export] public float DropInterval = 0.14f;

    private Tool _tool = Tool.Shape;
    private int _toppingIndex;
    private Vector2 _cursor, _prevCursor, _smoothedCursor;
    private Vector2 _rollDir = new(0f, 1f);
    private float _pinSpin, _dropTimer;
    private bool _lmbWas, _rmbWas, _orbiting;
    private float _camYaw, _camPitch = Mathf.DegToRad(52f), _camDist = 0.62f;
    private MeshInstance3D _ring, _pin;
    private StandardMaterial3D _ringMat;
    private readonly RandomNumberGenerator _rng = new();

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
            Mesh = new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.022f, Height = PinHalfLength * 2f, RadialSegments = 10, Rings = 1 },
            MaterialOverride = Main.Prop(new Color(0.86f, 0.68f, 0.47f)),
            Visible = false,
        };
        AddChild(_pin);
        UpdateCamera();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            switch (k.Keycode)
            {
                case Key.Key1: _tool = Tool.Shape; break;
                case Key.Key2: _tool = Tool.Sauce; break;
                case Key.Key3: _tool = Tool.Cheese; break;
                case Key.Key4: _tool = Tool.Toppings; break;
                case Key.Key5: _tool = Tool.Bake; break;
                case Key.Q: _toppingIndex = (_toppingIndex + Toppings.Length - 1) % Toppings.Length; break;
                case Key.E: _toppingIndex = (_toppingIndex + 1) % Toppings.Length; break;
                case Key.B: Pizza.StartBake(); break;
                case Key.R: Pizza.ResetPizza(); break;
            }
        }
        else if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) _camDist = Mathf.Max(0.25f, _camDist * 0.92f);
            if (mb.ButtonIndex == MouseButton.WheelDown) _camDist = Mathf.Min(1.4f, _camDist / 0.92f);
            if (mb.ButtonIndex == MouseButton.Middle) _orbiting = mb.Pressed;
            UpdateCamera();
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

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _prevCursor = _cursor;
        if (!TryGetCursor(out _cursor)) { _cursor = _prevCursor; return; }
        Vector2 move = _cursor - _prevCursor;

        bool lmb = Input.IsMouseButtonPressed(MouseButton.Left);
        bool rmb = Input.IsMouseButtonPressed(MouseButton.Right);
        bool lmbDown = lmb && !_lmbWas, rmbDown = rmb && !_rmbWas;
        _lmbWas = lmb;
        _rmbWas = rmb;
        if (Pizza.IsBaking) return;

        switch (_tool)
        {
            case Tool.Shape:
                if (lmb) Pizza.Dough.Press(_cursor, HandRadius, HandRate, HandGap, dt);
                else if (rmb)
                {
                    if (move.Length() > 0.0003f)
                    {
                        Vector2 m = move.Normalized();
                        if (m.Dot(_rollDir) < 0f) m = -m; // a pin is a line: direction sign doesn't matter
                        _rollDir = _rollDir.Lerp(m, 0.35f).Normalized();
                    }
                    float speed = Mathf.Clamp(move.Length() / dt / 0.25f, 0f, 1f);
                    Pizza.Dough.Roll(_cursor, _rollDir, PinHalfLength, PinHalfWidth, PinRate * (0.35f + speed), PinGap, dt);
                    _pinSpin += move.Dot(_rollDir) / 0.022f;
                }
                break;

            case Tool.Sauce:
                if (lmb || rmb) Pizza.EnsureLocked();
                if (lmb) Pizza.Sauce.Spread(_cursor, move, LadleRadius, dt);
                if (rmb) Pizza.Sauce.Pour(_cursor, LadleRadius * 0.75f, dt);
                break;

            case Tool.Cheese:
                if (lmb)
                {
                    Pizza.EnsureLocked();
                    Pizza.Cheese.Shake(_cursor, CheeseRadius, dt);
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

    private void DropTopping(Vector2 handVelocity)
    {
        var def = Toppings[_toppingIndex];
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

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _smoothedCursor = _smoothedCursor.Lerp(_cursor, 1f - Mathf.Exp(-25f * dt));
        bool lmb = Input.IsMouseButtonPressed(MouseButton.Left);
        bool rmb = Input.IsMouseButtonPressed(MouseButton.Right);

        float radius = _tool switch
        {
            Tool.Shape => HandRadius,
            Tool.Sauce => LadleRadius,
            Tool.Cheese => CheeseRadius,
            Tool.Toppings => 0.015f,
            _ => 0.12f,
        };
        Color color = _tool switch
        {
            Tool.Shape => new Color(1f, 0.95f, 0.85f, 0.7f),
            Tool.Sauce => new Color(0.95f, 0.3f, 0.2f, 0.7f),
            Tool.Cheese => new Color(1f, 0.9f, 0.5f, 0.7f),
            Tool.Toppings => new Color(0.6f, 0.9f, 0.5f, 0.7f),
            _ => new Color(1f, 0.6f, 0.3f, 0.7f),
        };
        _ringMat.AlbedoColor = color;
        float press = (lmb || rmb) ? 0.85f : 1f; // ring tightens while you press: tactile
        float y = Pizza.SurfaceHeightLocal(_smoothedCursor) + 0.002f;
        _ring.GlobalTransform = new Transform3D(Basis.FromScale(new Vector3(radius * press, radius * 0.4f, radius * press)),
            Pizza.ToGlobal(new Vector3(_smoothedCursor.X, y, _smoothedCursor.Y)));

        bool pinVisible = _tool == Tool.Shape && rmb && !Pizza.Dough.Locked;
        _pin.Visible = pinVisible;
        _ring.Visible = !pinVisible;
        if (pinVisible)
        {
            var axis = new Vector3(-_rollDir.Y, 0f, _rollDir.X);
            // Right-handed basis whose Y (the cylinder's axis) lies along the pin; then spin it as it rolls.
            var basis = new Basis(Vector3.Up, axis, Vector3.Up.Cross(axis)) * new Basis(Vector3.Up, _pinSpin);
            _pin.GlobalTransform = new Transform3D(basis, Pizza.ToGlobal(new Vector3(_smoothedCursor.X, PinGap + 0.022f, _smoothedCursor.Y)));
        }

        if (Hud != null)
        {
            string tool = _tool == Tool.Toppings ? $"Toppings: {Toppings[_toppingIndex].DisplayName}  (Q/E)" : _tool.ToString();
            string hint = _tool switch
            {
                Tool.Shape => Pizza.Dough.Locked ? "The dough is set. Press R to start a new pizza." : "LMB: press & stretch    RMB drag: rolling pin",
                Tool.Sauce => "LMB: spread with the ladle (spiral outwards)    RMB: pour more",
                Tool.Cheese => "LMB: sprinkle cheese",
                Tool.Toppings => "LMB: drop (flick to toss)    RMB: remove",
                _ => Pizza.IsBaking ? "Baking..." : "LMB or B: into the oven!",
            };
            Hud.Text = $"[{(int)_tool + 1}] {tool}\n{hint}\n\n{Pizza.Describe()}";
        }
    }
}
