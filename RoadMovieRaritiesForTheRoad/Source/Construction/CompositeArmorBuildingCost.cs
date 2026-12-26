using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RoadMovie;

[HarmonyPatch(typeof(CostListCalculator), nameof(CostListCalculator.CostListAdjusted),
    typeof(BuildableDef), typeof(ThingDef), typeof(bool))]
internal static class CompositeArmorBuildingCost
{
    private const string PlateDefName = "RM_CompositeArmorPlate";
    private const int UnitsPerPlate = 10;

    private static void Postfix(BuildableDef entDef, ThingDef stuff, List<ThingDefCountClass> __result)
    {
        if (stuff?.defName != PlateDefName || !entDef.MadeFromStuff ||
            entDef is not (TerrainDef or ThingDef { category: ThingCategory.Building })) return;

        var cost = __result?.Find(entry => entry.thingDef == stuff);
        if (cost == null) return;

        // Assign the complete count so repeated reads of the native cached list are idempotent.
        var fixedPlates = entDef.CostList?.Find(entry => entry.thingDef == stuff)?.count ?? 0;
        cost.count = fixedPlates + Mathf.Max(1, Mathf.CeilToInt(entDef.CostStuffCount / (float)UnitsPerPlate));
    }
}
