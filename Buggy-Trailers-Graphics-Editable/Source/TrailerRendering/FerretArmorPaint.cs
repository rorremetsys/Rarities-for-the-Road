using HarmonyLib;
using Vehicles;

namespace RoadMovie.BuggyTrailers;

// VF selects a shader from the chassis pattern whenever the vehicle is painted.
// The Ferret's two plate overlays use the second colour directly, including
// in the painter. Keep the original pattern on the pawn and all other layers.
[HarmonyPatch(typeof(RGBMaterialPool))]
internal static class FerretArmorPaint
{
    private static PoliceLiveryPattern direct;

    private static void SelectMaterial(IMaterialCacheTarget target, ref PatternData data)
    {
        if (target is not GraphicOverlay overlay || overlay.VehicleDef?.defName != "RM_SpriteBuggy" ||
            overlay.data?.identifier is not ("BuggyArmor" or "BuggyRearArmorRail") ||
            data == null || data.patternDef is PoliceLiveryPattern)
            return;

        // VF looks up a texture even for direct RGB materials. This profile
        // never enters the player's list of patterns or the save file.
        direct ??= new PoliceLiveryPattern
        {
            path = PatternDefOf.Default.path,
            modContentPack = PatternDefOf.Default.modContentPack,
            properties = PatternDefOf.Default.properties
        };
        data = new PatternData(data.color, data.colorTwo, data.colorThree, direct);
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RGBMaterialPool.SetProperties))]
    private static void World(IMaterialCacheTarget target, ref PatternData patternData) =>
        SelectMaterial(target, ref patternData);

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RGBMaterialPool.PrepareUiMaterial))]
    private static void Preview(IMaterialCacheTarget target, ref PatternData data) =>
        SelectMaterial(target, ref data);
}
