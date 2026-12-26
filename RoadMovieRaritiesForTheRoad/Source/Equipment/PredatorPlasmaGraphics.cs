using UnityEngine;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie;

[StaticConstructorOnStartup]
internal static class PredatorPlasmaGraphics
{
    private const string ProjectileFolder = "Things/Projectile/Predator/";
    private static readonly Material Heat = MaterialPool.MatFrom(
        "Things/Vehicles/Predator/Turrets/PlasmaLanceHeat", ShaderDatabase.TransparentPostLight);
    private static readonly Material Aura = MaterialPool.MatFrom(
        ProjectileFolder + "PlasmaLanceAura", ShaderDatabase.TransparentPostLight);
    private static readonly Material Trail = MaterialPool.MatFrom(
        ProjectileFolder + "PlasmaLanceTrail", ShaderDatabase.TransparentPostLight);
    private static readonly Material Impact = MaterialPool.MatFrom(
        ProjectileFolder + "PlasmaLanceImpact", ShaderDatabase.TransparentPostLight);
    private static readonly MaterialPropertyBlock Tint = new();

    internal static Color ChargeColor(float charge) => Color.Lerp(new Color(.13f, .64f, 1f), Color.white, charge * charge);

    internal static void DrawMuzzle(PreRenderResults plane, float offset, float charge)
    {
        Color tip = ChargeColor(charge);
        tip.a = Mathf.Lerp(.15f, 1f, charge);
        Vector3 lens = plane.position + Vector3.up * .003f;
        Draw(plane.mesh, Matrix4x4.TRS(lens, plane.quaternion, Vector3.one), Heat, tip);

        Vector3 muzzle = lens + plane.quaternion * (Vector3.forward * offset);
        muzzle.y += .003f;
        float strength = charge * charge;
        tip.a = .94f * strength;
        DrawAura(muzzle, Mathf.Lerp(.35f, 3.4f, strength), tip);
    }

    internal static void DrawBoltAura(Vector3 position)
    {
        position.y = AltitudeLayer.Projectile.AltitudeFor() - .012f;
        DrawAura(position, 4.6f, new Color(.12f, .67f, 1f, .92f));
        position.y += .002f;
        DrawAura(position, 2.25f, new Color(.57f, .91f, 1f, .88f));
    }

    internal static void DrawTrail(Vector3 start, Vector3 end, float fade)
    {
        Vector3 direction = (end - start).Yto0();
        Vector3 center = (start + end) * .5f;
        center.y = AltitudeLayer.Projectile.AltitudeFor() - .018f;
        var transform = Matrix4x4.TRS(center, Quaternion.LookRotation(direction),
            new Vector3(Mathf.Lerp(.19f, .55f, fade), 1f, direction.magnitude + .035f));
        Draw(MeshPool.plane10, transform, Trail, new Color(.46f, .88f, 1f, fade * fade * .94f));
    }

    internal static void DrawImpact(Vector3 position, float phase)
    {
        float fade = 1f - phase;
        float size = Mathf.Lerp(2.2f, 5.3f, 1f - fade * fade * fade);
        position.y = AltitudeLayer.Projectile.AltitudeFor() + .007f;
        DrawAura(position, size * 1.25f, new Color(.14f, .69f, 1f, .84f * fade * fade));

        position.y += .003f;
        var transform = Matrix4x4.TRS(position, Quaternion.Euler(0f, 12f + 20f * phase, 0f),
            new Vector3(size, 1f, size));
        var color = new Color(Mathf.Lerp(.32f, .99f, fade), Mathf.Lerp(.71f, 1f, fade), 1f, fade * fade);
        Draw(MeshPool.plane10, transform, Impact, color);
    }

    private static void DrawAura(Vector3 position, float diameter, Color color)
    {
        var transform = Matrix4x4.TRS(position, Quaternion.identity, new Vector3(diameter, 1f, diameter));
        Draw(MeshPool.plane10, transform, Aura, color);
    }

    private static void Draw(Mesh mesh, Matrix4x4 transform, Material material, Color color)
    {
        Tint.SetColor(ShaderPropertyIDs.Color, color);
        Graphics.DrawMesh(mesh, transform, material, 0, null, 0, Tint);
    }
}
