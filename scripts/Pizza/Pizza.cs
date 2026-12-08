using Godot;

namespace Pepperoni;

/// <summary>
/// One pizza: dough + sauce + cheese + toppings, sharing one local-space grid.
/// Its origin sits on top of the board. Order of play: shape, sauce, cheese,
/// toppings, bake (the dough locks as soon as anything is put on it).
/// </summary>
public partial class Pizza : Node3D
{
    [Export] public int GridResolution = 160; // ~2.75 mm cells: shared by dough, sauce and cheese
    [Export] public float GridExtent = 0.22f; // meters from center to grid edge (44 cm square)
    [Export] public float BakeSeconds = 7f;   // a real Neapolitan bake is ~90 s; cozy-time is faster

    [Signal] public delegate void BakeFinishedEventHandler();

    public PizzaGrid Grid { get; private set; }
    public DoughSim Dough { get; private set; }
    public SauceLayer Sauce { get; private set; }
    public CheeseLayer Cheese { get; private set; }
    public Node3D ToppingsRoot { get; private set; }
    public ShaderMaterial DoughMaterial { get; private set; }
    public Shader ToppingShader { get; private set; }
    public float Bake { get; private set; }
    public bool IsBaking { get; private set; }
    public bool HasDough { get; private set; }
    public DoughBall CurrentBall { get; private set; }

    private OmniLight3D _ovenGlow;

    public override void _Ready()
    {
        Grid = new PizzaGrid(GridResolution, GridExtent);
        ToppingShader = GD.Load<Shader>("res://shaders/cozy_prop.gdshader");

        Dough = new DoughSim { Name = "Dough", Grid = Grid };
        AddChild(Dough);
        Sauce = new SauceLayer { Name = "Sauce", Grid = Grid };
        AddChild(Sauce);
        Cheese = new CheeseLayer { Name = "Cheese", Pizza = this };
        AddChild(Cheese);
        ToppingsRoot = new Node3D { Name = "Toppings" };
        AddChild(ToppingsRoot);

        DoughMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/dough.gdshader") };
        DoughMaterial.SetShaderParameter("paint_extent", GridExtent);
        DoughMaterial.SetShaderParameter("film_mm", Sauce.FilmMm);
        DoughMaterial.SetShaderParameter("sauce_map", Sauce.Texture);
        Dough.SetMaterial(DoughMaterial);

        _ovenGlow = new OmniLight3D
        {
            Name = "OvenGlow",
            Position = new Vector3(0f, 0.25f, 0f),
            LightColor = new Color(1f, 0.55f, 0.25f),
            LightEnergy = 0f,
            OmniRange = 1.2f,
        };
        AddChild(_ovenGlow);
        Visible = false; // the board starts empty: take a dough ball from the proofing shelf
    }

    /// <summary>Put a fresh dough ball on the board.</summary>
    public void LoadDough(DoughBall ball)
    {
        ClearBoard();
        CurrentBall = ball;
        Dough.ApplyCharacter(ball.Hydration, ball.Knead, ball.Proof);
        Dough.ResetDough();
        HasDough = true;
        Visible = true;
    }

    /// <summary>Top of the pizza (dough + sauce + cheese) at a local XZ point, meters.</summary>
    public float SurfaceHeightLocal(Vector2 xz) =>
        Grid.Sample(Dough.HeightField, xz)
        + Grid.Sample(Sauce.Amount, xz) * 0.001f * (1f - 0.35f * Bake)
        + Grid.Sample(Cheese.Pile, xz);

    public float DoughHeightAt(Vector2 xz) => Grid.Sample(Dough.HeightField, xz);

    public float WetnessAt(Vector3 globalPos)
    {
        Vector3 l = ToLocal(globalPos);
        var xz = new Vector2(l.X, l.Z);
        float cheese = Mathf.Clamp(Grid.Sample(Cheese.Pile, xz) / 0.003f, 0f, 1f) * 0.7f; // cheese is grippy too
        return Mathf.Max(Sauce.WetnessAt(xz), cheese);
    }

    /// <summary>Called the first time anything goes on the dough.</summary>
    public void EnsureLocked()
    {
        if (Dough.Locked) return;
        Dough.Lock();
        Sauce.SetMask(Dough.HeightField);
    }

    public void StartBake()
    {
        if (!HasDough || IsBaking || Bake >= 1f) return;
        EnsureLocked();
        IsBaking = true;
        var tw = CreateTween();
        tw.TweenMethod(Callable.From<float>(SetBake), 0f, 1f, BakeSeconds)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tw.TweenCallback(Callable.From(() =>
        {
            IsBaking = false;
            EmitSignal(SignalName.BakeFinished);
        }));
    }

    public void SetBake(float bake)
    {
        Bake = bake;
        Dough.SetBake(bake);
        DoughMaterial.SetShaderParameter("bake", bake);
        Cheese.ApplyBake(bake);
        foreach (Node n in ToppingsRoot.GetChildren())
            if (n is Topping t) t.ApplyBake(bake);
        _ovenGlow.LightEnergy = 2.5f * Mathf.Sin(Mathf.Pi * bake);
    }

    /// <summary>Empty the board (after slicing, or binning a pizza).</summary>
    public void ClearBoard()
    {
        if (IsBaking) return;
        foreach (Node n in ToppingsRoot.GetChildren()) n.QueueFree();
        Cheese.Clear();
        Sauce.Clear();
        Bake = 0f;
        DoughMaterial.SetShaderParameter("bake", 0f);
        _ovenGlow.LightEnergy = 0f;
        HasDough = false;
        CurrentBall = null;
        Visible = false;
    }

    public string Describe()
    {
        int toppings = ToppingsRoot.GetChildCount();
        string text = $"Diameter {Dough.DiameterCm:0.0} cm   Base {Dough.CenterThicknessMm:0.0} mm   Rim {Dough.RimThicknessMm:0.0} mm";
        if (Dough.Locked)
            text += $"\nSauce coverage {Sauce.Coverage * 100f:0}%   Clean crust {Sauce.CleanCrust * 100f:0}%   Cheese {Cheese.Count}   Toppings {toppings}";
        if (Bake > 0f) text += $"\nBaked {Bake * 100f:0}%";
        return text;
    }
}
