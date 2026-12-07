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

    public override void _Ready()
    {
        BuildEnvironment();
        var camera = new Camera3D { Name = "Camera", Fov = 40f, Near = 0.01f, Far = 20f, Current = true };
        AddChild(camera);

        BuildCounter();
        var pizza = new Pizza { Name = "Pizza" };
        AddChild(pizza);

        var hud = new Label { Position = new Vector2(24, 18) };
        hud.AddThemeFontSizeOverride("font_size", 18);
        hud.AddThemeColorOverride("font_color", new Color(0.30f, 0.20f, 0.16f));
        hud.AddThemeColorOverride("font_outline_color", new Color(1f, 0.97f, 0.90f));
        hud.AddThemeConstantOverride("outline_size", 6);
        var layer = new CanvasLayer();
        layer.AddChild(hud);
        AddChild(layer);

        AddChild(new KitchenController
        {
            Name = "Controller",
            Camera = camera,
            Pizza = pizza,
            Hud = hud,
            Toppings = Toppings is { Length: > 0 } ? Toppings : DefaultToppings(),
        });
    }

    public static ShaderMaterial Prop(Color color)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/cozy_prop.gdshader") };
        m.SetShaderParameter("albedo_color", color);
        return m;
    }

    private void BuildEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.96f, 0.88f, 0.78f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.82f, 0.76f, 0.86f), // soft lilac fill = cozy shadows
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            SsaoEnabled = true,
            SsaoRadius = 0.15f,
            SsaoIntensity = 1.2f,
            GlowEnabled = true,
            GlowIntensity = 0.4f,
        };
        AddChild(new WorldEnvironment { Environment = env });

        AddChild(new DirectionalLight3D
        {
            Name = "Sun",
            LightColor = new Color(1f, 0.92f, 0.80f),
            LightEnergy = 1.15f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 3f,
            RotationDegrees = new Vector3(-55f, 35f, 0f),
        });
    }

    private void BuildCounter()
    {
        var counter = new StaticBody3D { Name = "Counter", Position = new Vector3(0f, -0.05f, 0f) };
        counter.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.6f, 0.06f, 0.9f) },
            MaterialOverride = Prop(new Color(0.78f, 0.58f, 0.42f)),
        });
        counter.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.6f, 0.06f, 0.9f) } });
        AddChild(counter);

        // Round wooden board; its top is at y = 0, where the pizza sits.
        var board = new StaticBody3D { Name = "Board", Position = new Vector3(0f, -0.01f, 0f) };
        board.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.24f, Height = 0.02f, RadialSegments = 20 },
            MaterialOverride = Prop(new Color(0.93f, 0.80f, 0.62f)),
        });
        board.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.24f, Height = 0.02f } });
        AddChild(board);
    }

    /// <summary>Primitive stand-ins until the Meshy versions exist. Sizes are real-world.</summary>
    private static ToppingDefinition[] DefaultToppings() => new[]
    {
        new ToppingDefinition
        {
            DisplayName = "Pepperoni", Shape = ToppingShape.Disc, Size = new Vector3(0.042f, 0.0035f, 0.042f),
            MassKg = 0.005f, Tint = new Color(0.74f, 0.17f, 0.13f), CupStrength = 0.35f, BakeShrink = 0.12f,
            PlaceholderMesh = new CylinderMesh { TopRadius = 0.021f, BottomRadius = 0.021f, Height = 0.0035f, RadialSegments = 16, Rings = 1 },
        },
        new ToppingDefinition
        {
            DisplayName = "Mushroom", Shape = ToppingShape.Box, Size = new Vector3(0.032f, 0.004f, 0.026f),
            MassKg = 0.003f, Tint = new Color(0.88f, 0.80f, 0.68f), BakeShrink = 0.15f,
            PlaceholderMesh = new BoxMesh { Size = new Vector3(0.032f, 0.004f, 0.026f) },
        },
        new ToppingDefinition
        {
            DisplayName = "Black olive", Shape = ToppingShape.Disc, Size = new Vector3(0.018f, 0.008f, 0.018f),
            MassKg = 0.002f, Tint = new Color(0.17f, 0.13f, 0.16f), Bounce = 0.15f,
            PlaceholderMesh = new TorusMesh { InnerRadius = 0.0035f, OuterRadius = 0.009f, Rings = 10, RingSegments = 6 },
        },
        new ToppingDefinition
        {
            DisplayName = "Basil", Shape = ToppingShape.Box, Size = new Vector3(0.032f, 0.0015f, 0.02f),
            MassKg = 0.0006f, Tint = new Color(0.27f, 0.56f, 0.24f), AirDrag = 4f, Flutter = 0.6f, Flatten = 40f, BakeShrink = 0.2f,
            PlaceholderMesh = new SphereMesh { Radius = 0.016f, Height = 0.003f, RadialSegments = 8, Rings = 3 },
        },
        new ToppingDefinition
        {
            DisplayName = "Green pepper", Shape = ToppingShape.Box, Size = new Vector3(0.045f, 0.005f, 0.009f),
            MassKg = 0.003f, Tint = new Color(0.32f, 0.62f, 0.26f), BakeShrink = 0.08f,
            PlaceholderMesh = new BoxMesh { Size = new Vector3(0.045f, 0.005f, 0.009f) },
        },
    };
}
