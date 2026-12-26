using HarmonyLib;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie.BuggyTrailers;

[StaticConstructorOnStartup]
[HarmonyPatch(typeof(VehicleRenderer), "Draw")]
internal static class GeneratorGraphics
{
    private const string Folder = "Things/Vehicles/BuggyTrailers/Generator/";
    // The panel is visible in just three renders. Classic diagonals use their
    // end view and rotate the lens together with the trailer's body mesh.
    private static readonly Material[] Indicator = System.Array.ConvertAll(VehicleLensGraphics.Directions,
        view => view is "north" or "northEast" or "northWest"
            ? MaterialPool.MatFrom(Folder + "Indicator_" + view, ShaderDatabase.TransparentPostLight)
            : null);
    private static MaterialPropertyBlock indicatorTint;

    // Centres of the 160 px crops relative to the body centre, in VF direction order.
    private static readonly Vector2[] Centres =
    {
        new(0, 53), new(-52, 84), new(0, 138), new(52, 84),
        new(15, 67), new(-95, 59), new(95, 59), new(-15, 67)
    };
    private static readonly Material[,] Frames = new Material[8, 27];

    private static void Postfix(VehiclePawn ___vehicle, ref PreRenderResults ___results)
    {
        if (___vehicle is not BuggyTrailer trailer || trailer.Retexture?.defName != TrailerGenerator.Key + "Run") return;
        int dir = VehicleLensGraphics.Layout(trailer.VehicleGraphic, trailer.FullRotation, in ___results);
        if (Indicator[dir] != null)
            VehicleLensGraphics.Draw(in ___results, Indicator[dir], 1f, ref indicatorTint);

        // 24 fps at normal speed. The game clock also freezes the fan on pause.
        int frame = (int)((Find.TickManager.TicksGame * 24L / 60 + 16) % 27);
        Material material = Frames[dir, frame] ??= MaterialPool.MatFrom(
            $"{Folder}Fan/{VehicleLensGraphics.Directions[dir]}_{frame:00}", ShaderDatabase.Transparent);
        Vector2 centre = Centres[dir] / 128f;
        Vector3 pos = ___results.position + ___results.quaternion * new Vector3(centre.x, Altitudes.AltInc / 2f, centre.y);
        Graphics.DrawMesh(MeshPool.GridPlane(new Vector2(1.25f, 1.25f)), pos, ___results.quaternion, material, 0);
    }
}
