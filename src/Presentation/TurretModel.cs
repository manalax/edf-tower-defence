namespace Bulwark.Presentation;

using Godot;

/// <summary>Placeholder turret mesh (base, head, twin barrels) shared by the FOB turret and Autocannons (F3.1/F3.4).</summary>
public static class TurretModel
{
    /// <summary>Builds the model under <paramref name="parent"/>; returns the head (yaw) and barrels (pitch) nodes and all meshes.</summary>
    public static (Node3D Head, Node3D Barrels, MeshInstance3D[] Meshes) Build(Node3D parent, float scale = 1f)
    {
        var metal = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.36f, 0.34f), Roughness = 0.6f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.13f, 0.13f) };
        var basis = Mesh(new CylinderMesh { TopRadius = 1.1f * scale, BottomRadius = 1.3f * scale, Height = 0.8f * scale }, metal, new Vector3(0, 0.4f * scale, 0));
        parent.AddChild(basis);
        var head = new Node3D { Name = "Head", Position = new Vector3(0, 1.2f * scale, 0) };
        parent.AddChild(head);
        var headBox = Mesh(new BoxMesh { Size = new Vector3(1.4f, 0.8f, 1.4f) * scale }, metal, Vector3.Zero);
        head.AddChild(headBox);
        var barrels = new Node3D { Name = "Barrels" };
        head.AddChild(barrels);
        var b1 = Mesh(new BoxMesh { Size = new Vector3(0.18f, 0.18f, 2.2f) * scale }, dark, new Vector3(0.28f, 0.05f, -1.4f) * scale);
        var b2 = Mesh(new BoxMesh { Size = new Vector3(0.18f, 0.18f, 2.2f) * scale }, dark, new Vector3(-0.28f, 0.05f, -1.4f) * scale);
        barrels.AddChild(b1);
        barrels.AddChild(b2);
        return (head, barrels, new[] { basis, headBox, b1, b2 });
    }

    private static MeshInstance3D Mesh(Mesh mesh, Material mat, Vector3 pos) => new() { Mesh = mesh, MaterialOverride = mat, Position = pos };

    /// <summary>Dark translucent overlay for wrecks and downed things.</summary>
    public static StandardMaterial3D WreckOverlay() => new()
    {
        AlbedoColor = new Color(0.02f, 0.02f, 0.02f, 0.65f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
}
