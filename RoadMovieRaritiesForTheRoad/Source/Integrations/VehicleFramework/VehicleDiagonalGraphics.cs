using System;
using HarmonyLib;
using SmashTools;
using SmashTools.Rendering;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie.Integrations;

[HarmonyPatch(typeof(Graphic_Rgb), nameof(Graphic_Rgb.ParallelGetPreRenderResults))]
internal static class VehicleDiagonalGraphics
{
    private static readonly string[] TextureRoots =
    {
        "Things/Vehicles/Akira/", "Things/Vehicles/Angel/",
        "Things/Vehicles/RimBuggy/", "Things/Vehicles/RimRaiderBuggy/", "Things/Vehicles/BuggyTrailers/",
        "Things/Vehicles/Ashigaru/", "Things/Vehicles/Quadro/", "Things/Vehicles/Predator/",
        "Things/Vehicles/Stallion/", "Things/Vehicles/ChemfuelTruck/",
        "Things/Vehicles/FieldEquipment/", "Things/Vehicles/Brubaker/", "Things/Vehicles/RimAPC/",
        "Things/Vehicles/RimMGS/", "Things/Vehicles/Pazik/", "Things/Vehicles/Michel/"
    };

    internal static bool IsProjectTexture(string path)
    {
        if (path != null)
            foreach (string root in TextureRoots)
                if (path.StartsWith(root, StringComparison.Ordinal)) return true;
        return false;
    }

    internal static bool Classic(Rot8 facing) => facing.IsDiagonal && !RaritiesSettings.FullDiagonals;

    internal static Rot8 End(Rot8 facing) => facing == Rot8.NorthEast || facing == Rot8.NorthWest ? Rot8.North : Rot8.South;

    private static bool Prefix(Graphic_Rgb __instance, in TransformData transformData, bool forceDraw, Thing thing,
        float extraRotation, ref PreRenderResults __result)
    {
        Rot8 facing = transformData.orientation;
        if (!Classic(facing) || !IsProjectTexture(__instance.path))
            return true;

        // VF reverses both angles when it draws an end view on a diagonal.
        var pose = new TransformData(transformData.position, End(facing), transformData.rotation - facing.AsRotationAngle);
        __result = __instance.ParallelGetPreRenderResults(in pose, forceDraw, thing, -extraRotation);
        return false;
    }
}
