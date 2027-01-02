using HarmonyLib;
using Vehicles;

namespace RoadMovie.BuggyTrailers;

// VF selects a shader from the chassis pattern whenever the vehicle is painted.
// Use the second colour directly on Ferret and Werebull armour in the painter
// and on the map. Preserve the original pattern on the pawn and other layers.
[HarmonyPatch(typeof(RGBMaterialPool))]
internal static class VehicleArmorPaint
{
    private static PoliceLiveryPattern direct;

    private static bool UsesArmorColor(GraphicOverlay overlay) => overlay.VehicleDef?.defName switch
    {
        "RM_SpriteBuggy" => overlay.data?.identifier is "BuggyArmor" or "BuggyRearArmorRail",
        "RM_ChemfuelTruck" => overlay.data?.identifier is
            "RM_ChemfuelRearArmor" or "RM_ChemfuelFrontArmor" or "RM_ChemfuelPlowArt",
        _ => false
    };

    private static void SelectMaterial(IMaterialCacheTarget target, ref PatternData data)
    {
        if (target is not GraphicOverlay overlay || data == null ||
            data.patternDef is PoliceLiveryPattern || !UsesArmorColor(overlay))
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
