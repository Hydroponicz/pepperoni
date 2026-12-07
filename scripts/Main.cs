using Godot;

namespace Pepperoni;

/// <summary>
/// Builds the kitchen in code so the project runs with an empty Main.tscn.
/// As Meshy assets arrive, move pieces into real scenes: e.g. replace the
/// placeholder counter/board here, and give ToppingDefinitions a VisualScene.
/// </summary>
public partial class Main : Node3D
{
    /// <summary>Leave empty to use the built-in placeholder toppings.</summary>
    [Export] public ToppingDefinition[] Toppings = System.Array.Empty<ToppingDefinition>();

    [ExportGroup("Look (tweak in the Inspector, then run)")]
    [Export] public Color BackgroundColor = new(0.23f, 0.16f, 0.14f);
    [Export] public Color AmbientColor = new(0.55f, 0.55f, 0.75f); // cool fill vs. warm lamp
    [Export(PropertyHint.Range, "0,2")] public float AmbientEnergy = 0.3f;
    [Export(PropertyHint.Range, "0,4")] public float LampEnergy = 1.3f;
    [Export(PropertyHint.Range, "0,2")] public float WindowEnergy = 0.35f;
    [Export(PropertyHint.Range, "0.2,2")] public float Exposure = 0.9f;
    [Export(PropertyHint.Range, "0.5,2")] public float Contrast = 1.12f;
    [Export(PropertyHint.Range, "0,2")] public float Saturation = 1.08f;
    [Export(PropertyHint.Range, "0,1")] public float Vignette = 0.45f;

    public override void _Ready()
    {
        BuildEnvironment();
        var camera = new Camera3D { Name = "Camera", Fov = 40f, Near = 0.01f, Far = 20f, Current = true };
        AddChild(camera);

        BuildCounter();
        var pizza = new Pizza { Name = "Pizza" };
        AddChild(pizza);

        var hud = new Label { Position = new Vector2(24, 92) }; // pizza stats, below the top bar
        hud.AddThemeFontSizeOverride("font_size", 18);
        hud.AddThemeColorOverride("font_color", new Color(0.30f, 0.20f, 0.16f));
        hud.AddThemeColorOverride("font_outline_color", new Color(1f, 0.97f, 0.90f));
        hud.AddThemeConstantOverride("outline_size", 6);
        var layer = new CanvasLayer { Layer = 1 };
        layer.AddChild(hud);
        AddChild(layer);

        var toppings = Toppings is { Length: > 0 } ? Toppings : DefaultToppings();
        var game = new GameState { Name = "Game" };
        game.Init(new Catalog(toppings));
        AddChild(game);
        var customers = new CustomerManager { Name = "Customers", Game = game };
        AddChild(customers);

        var kitchen = new KitchenController
        {
            Name = "Controller",
            Camera = camera,
            Pizza = pizza,
            Hud = hud,
            Toppings = toppings,
            Game = game,
        };
        AddChild(kitchen);

        AddChild(new GameUi { Name = "GameUi", Game = game, Customers = customers, Kitchen = kitchen, Pizza = pizza });
    }

    public static ShaderMaterial Prop(Color color)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/cozy_prop.gdshader") };
        m.SetShaderParameter("albedo_color", color);
        return m;
    }

    private void BuildEnvironment()
    {
        // Darker, warm surroundings + cool ambient + one warm lamp over the board:
        // the pizza sits in a pool of light, which gives contrast and focus.
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = BackgroundColor,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = AmbientColor,
            AmbientLightEnergy = AmbientEnergy,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = Exposure,
            SsaoEnabled = true,
            SsaoRadius = 0.08f,
            SsaoIntensity = 2.0f,
            GlowEnabled = true,
            GlowIntensity = 0.25f,
            GlowHdrThreshold = 1.2f, // only real highlights glow, no haze
            AdjustmentEnabled = true,
            AdjustmentContrast = Contrast,
            AdjustmentSaturation = Saturation,
        };
        AddChild(new WorldEnvironment { Environment = env });

        // Cool daylight from a window: soft fill and long shadows.
        AddChild(new DirectionalLight3D
        {
            Name = "Window",
            LightColor = new Color(0.80f, 0.86f, 1.0f),
            LightEnergy = WindowEnergy,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 3f,
            RotationDegrees = new Vector3(-40f, 35f, 0f),
        });

        // Warm pendant lamp straight over the board: the cozy key light.
        AddChild(new SpotLight3D
        {
            Name = "Lamp",
            Position = new Vector3(0.05f, 0.85f, 0.05f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            LightColor = new Color(1.0f, 0.80f, 0.58f),
            LightEnergy = LampEnergy,
            SpotRange = 2.0f,
            SpotAngle = 32f,
            SpotAngleAttenuation = 1.6f,
            ShadowEnabled = true,
        });

        // Vignette on its own layer, under the HUD.
        var vignette = new ColorRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vignette.gdshader") },
        };
        vignette.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ((ShaderMaterial)vignette.Material).SetShaderParameter("strength", Vignette);
        var layer = new CanvasLayer { Layer = 0 };
        layer.AddChild(vignette);
        AddChild(layer);
    }

    private void BuildCounter()
    {
        // Darker walnut counter so the cream dough pops against it.
        var counter = new StaticBody3D { Name = "Counter", Position = new Vector3(0f, -0.05f, 0f) };
        counter.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.6f, 0.06f, 0.9f) },
            MaterialOverride = Wood(new Color(0.42f, 0.27f, 0.18f), 0.7f, 18f),
        });
        counter.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.6f, 0.06f, 0.9f) } });
        AddChild(counter);

        // Round wooden board, mid-tone; its top is at y = 0, where the pizza sits.
        var board = new StaticBody3D { Name = "Board", Position = new Vector3(0f, -0.01f, 0f) };
        board.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.24f, Height = 0.02f, RadialSegments = 20 },
            MaterialOverride = Wood(new Color(0.74f, 0.53f, 0.34f), 0.6f, 45f),
        });
        board.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.24f, Height = 0.02f } });
        AddChild(board);

        // Back wall: muted sage, so the scene isn't floating in a void.
        AddChild(new MeshInstance3D
        {
            Name = "Wall",
            Mesh = new BoxMesh { Size = new Vector3(3f, 1.6f, 0.05f) },
            Position = new Vector3(0f, 0.6f, -0.5f),
            MaterialOverride = Prop(new Color(0.40f, 0.47f, 0.38f)),
        });
    }

    private static ShaderMaterial Wood(Color color, float grain, float scale)
    {
        var m = Prop(color);
        m.SetShaderParameter("grain_strength", grain);
        m.SetShaderParameter("grain_scale", scale);
        return m;
    }

    /// <summary>Primitive stand-ins until the Meshy versions exist. Sizes are real-world.</summary>
    private static ToppingDefinition[] DefaultToppings() => new[]
    {
        new ToppingDefinition
        {
            DisplayName = "Pepperoni", PackSize = 50f, PackPrice = 6f, SliceBonus = 0.5f, IsMeat = true, Shape = ToppingShape.Disc, Size = new Vector3(0.042f, 0.0035f, 0.042f),
            MassKg = 0.005f, Tint = new Color(0.74f, 0.17f, 0.13f), CupStrength = 0.35f, BakeShrink = 0.12f,
            PlaceholderMesh = new CylinderMesh { TopRadius = 0.021f, BottomRadius = 0.021f, Height = 0.0035f, RadialSegments = 16, Rings = 1 },
        },
        new ToppingDefinition
        {
            DisplayName = "Mushroom", PackSize = 40f, PackPrice = 4f, SliceBonus = 0.25f, Shape = ToppingShape.Box, Size = new Vector3(0.032f, 0.004f, 0.026f),
            MassKg = 0.003f, Tint = new Color(0.88f, 0.80f, 0.68f), BakeShrink = 0.15f,
            PlaceholderMesh = new BoxMesh { Size = new Vector3(0.032f, 0.004f, 0.026f) },
        },
        new ToppingDefinition
        {
            DisplayName = "Black olive", PackSize = 60f, PackPrice = 3f, SliceBonus = 0.25f, Shape = ToppingShape.Disc, Size = new Vector3(0.018f, 0.008f, 0.018f),
            MassKg = 0.002f, Tint = new Color(0.17f, 0.13f, 0.16f), Bounce = 0.15f,
            PlaceholderMesh = new TorusMesh { InnerRadius = 0.0035f, OuterRadius = 0.009f, Rings = 10, RingSegments = 6 },
        },
        new ToppingDefinition
        {
            DisplayName = "Basil", PackSize = 30f, PackPrice = 2.5f, Shape = ToppingShape.Box, Size = new Vector3(0.032f, 0.0015f, 0.02f),
            MassKg = 0.0006f, Tint = new Color(0.27f, 0.56f, 0.24f), AirDrag = 4f, Flutter = 0.6f, Flatten = 40f, BakeShrink = 0.2f,
            PlaceholderMesh = new SphereMesh { Radius = 0.016f, Height = 0.003f, RadialSegments = 8, Rings = 3 },
        },
        new ToppingDefinition
        {
            DisplayName = "Green pepper", PackSize = 40f, PackPrice = 3f, SliceBonus = 0.25f, Shape = ToppingShape.Box, Size = new Vector3(0.045f, 0.005f, 0.009f),
            MassKg = 0.003f, Tint = new Color(0.32f, 0.62f, 0.26f), BakeShrink = 0.08f,
            PlaceholderMesh = new BoxMesh { Size = new Vector3(0.045f, 0.005f, 0.009f) },
        },
    };
}
