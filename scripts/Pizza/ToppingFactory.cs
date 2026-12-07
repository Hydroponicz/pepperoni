using Godot;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// Builds a Topping body from a definition. Every mesh (placeholder or Meshy
/// .glb) is re-skinned with the shared cozy_prop shader, keeping the asset's
/// own albedo texture. That's the single biggest trick for keeping AI-made
/// assets consistent: they all get the same lighting, palette tint and bake
/// response no matter how Meshy textured them.
/// </summary>
public static class ToppingFactory
{
    private const float MinColliderThickness = 0.006f; // thinner than this tunnels / jitters

    public static Topping Create(ToppingDefinition def, Pizza pizza, RandomNumberGenerator rng)
    {
        float s = rng.RandfRange(def.RandomScale.X, def.RandomScale.Y);
        var body = new Topping
        {
            Name = def.DisplayName,
            Def = def,
            Pizza = pizza,
            Mass = def.MassKg,
            ContactMonitor = true,
            MaxContactsReported = 6,
            ContinuousCd = true,
            CanSleep = false,
            LinearDamp = def.AirDrag,
            AngularDamp = 1.5f,
            FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic,
            PhysicsMaterialOverride = new PhysicsMaterial { Friction = def.Friction, Bounce = def.Bounce, Rough = true },
        };

        float colliderHeight;
        Shape3D shape;
        switch (def.Shape)
        {
            case ToppingShape.Sphere:
                shape = new SphereShape3D { Radius = def.Size.X * 0.5f * s };
                colliderHeight = def.Size.X * s;
                break;
            case ToppingShape.Box:
                var size = new Vector3(Mathf.Max(def.Size.X, 0.004f), Mathf.Max(def.Size.Y, MinColliderThickness), Mathf.Max(def.Size.Z, 0.004f)) * s;
                shape = new BoxShape3D { Size = size };
                colliderHeight = size.Y;
                break;
            default:
                colliderHeight = Mathf.Max(def.Size.Y * s, MinColliderThickness);
                shape = new CylinderShape3D { Radius = def.Size.X * 0.5f * s, Height = colliderHeight };
                break;
        }
        body.AddChild(new CollisionShape3D { Shape = shape });

        // Visual sits on the bottom of the (slightly thicker) collider.
        var pivot = new Node3D { Name = "Pivot", Scale = Vector3.One * s };
        pivot.Position = new Vector3(0f, -(colliderHeight - def.Size.Y * s) * 0.5f, 0f);
        body.AddChild(pivot);

        var geoms = new List<GeometryInstance3D>();
        pivot.AddChild(BuildVisual(def, pizza.ToppingShader, geoms));
        body.Setup(pivot, geoms);
        return body;
    }

    private static Node3D BuildVisual(ToppingDefinition def, Shader shader, List<GeometryInstance3D> geoms)
    {
        Node3D visual = def.VisualScene != null
            ? def.VisualScene.Instantiate<Node3D>()
            : new MeshInstance3D { Mesh = def.PlaceholderMesh ?? new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.004f } };

        var meshes = new List<MeshInstance3D>();
        Collect(visual, meshes);
        foreach (var mi in meshes)
        {
            var mat = new ShaderMaterial { Shader = shader };
            Color baseColor = Colors.White;
            if (mi.GetActiveMaterial(0) is BaseMaterial3D src)
            {
                baseColor = src.AlbedoColor;
                if (src.AlbedoTexture != null) mat.SetShaderParameter("albedo_tex", src.AlbedoTexture);
            }
            mat.SetShaderParameter("albedo_color", baseColor * def.Tint);

            Aabb box = mi.GetAabb(); // mesh-local: what the shader's VERTEX sees
            Vector3 c = box.GetCenter();
            mat.SetShaderParameter("cup_center", new Vector2(c.X, c.Z));
            mat.SetShaderParameter("cup_radius", Mathf.Max(box.Size.X, box.Size.Z) * 0.5f);
            mat.SetShaderParameter("cup_strength", def.CupStrength);
            mi.MaterialOverride = mat;
            geoms.Add(mi);
        }

        if (def.VisualScene != null && def.AutoFit) Fit(visual, meshes, def.Size);
        return visual;
    }

    // Scale + center a Meshy model so its footprint matches the real-world size.
    private static void Fit(Node3D root, List<MeshInstance3D> meshes, Vector3 targetSize)
    {
        if (meshes.Count == 0) return;
        Aabb total = default;
        bool first = true;
        foreach (var mi in meshes)
        {
            Aabb b = RelativeTransform(mi, root) * mi.GetAabb();
            total = first ? b : total.Merge(b);
            first = false;
        }
        float footprint = Mathf.Max(total.Size.X, total.Size.Z);
        if (footprint < 1e-6f) return;
        float k = targetSize.X / footprint;
        root.Scale = Vector3.One * k;
        root.Position = -total.GetCenter() * k;
    }

    private static Transform3D RelativeTransform(Node3D node, Node3D root)
    {
        Transform3D t = Transform3D.Identity;
        Node n = node;
        while (n != null && n != root && n is Node3D n3)
        {
            t = n3.Transform * t;
            n = n.GetParent();
        }
        return t;
    }

    private static void Collect(Node n, List<MeshInstance3D> into)
    {
        if (n is MeshInstance3D mi) into.Add(mi);
        foreach (Node child in n.GetChildren()) Collect(child, into);
    }
}
