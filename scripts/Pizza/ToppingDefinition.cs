using Godot;

namespace Pepperoni;

public enum ToppingShape { Disc, Sphere, Box }

/// <summary>
/// Everything about one kind of topping. Make a .tres per topping in the editor
/// and drop your Meshy .glb into VisualScene; with AutoFit on it is scaled to
/// the real-world Size, so Meshy's arbitrary export scale doesn't matter.
/// </summary>
[GlobalClass]
public partial class ToppingDefinition : Resource
{
    [Export] public string DisplayName = "Topping";

    [ExportGroup("Visual")]
    [Export] public PackedScene VisualScene;     // Meshy .glb (optional)
    [Export] public Mesh PlaceholderMesh;        // used when VisualScene is empty
    [Export] public Color Tint = Colors.White;
    [Export] public bool AutoFit = true;
    [Export] public Vector2 RandomScale = new(0.92f, 1.08f);

    [ExportGroup("Physics (real-world units)")]
    [Export] public ToppingShape Shape = ToppingShape.Disc;
    /// <summary>Disc: X = diameter, Y = thickness. Sphere: X = diameter. Box: full size. Meters.</summary>
    [Export] public Vector3 Size = new(0.04f, 0.004f, 0.04f);
    [Export] public float MassKg = 0.004f;
    [Export(PropertyHint.Range, "0,1")] public float Friction = 0.9f;
    [Export(PropertyHint.Range, "0,1")] public float Bounce = 0.05f;
    [Export] public float AirDrag = 0.4f;   // leaves: high
    [Export] public float Flutter = 0f;     // leaves: random sideways drift while falling
    [Export(PropertyHint.Range, "0,1")] public float DryGrip = 0.3f; // how sticky bare dough is (sauce = 1)
    [Export] public float Flatten = 25f;    // how eagerly it rolls over to lie flat

    [ExportGroup("Shop")]
    [Export] public float PackSize = 40f;    // pieces per pack
    [Export] public float PackPrice = 4f;
    [Export] public float SliceBonus = 0f;   // extra price per slice for this topping
    [Export] public bool IsMeat = false;     // decides Veggie vs Supreme

    [ExportGroup("Oven")]
    [Export] public float CupStrength = 0f; // pepperoni curls into little cups
    [Export(PropertyHint.Range, "0,0.5")] public float BakeShrink = 0.05f;
}
