using System;
using HarmonyLib;
using UnityEngine;
using Vehicles;

namespace RoadMovie.Integrations;

// VF's PatternProperties colors override the player's paint. Seed the editable
// swatches only when the player switches to this pattern in the gallery.
[HarmonyPatch(typeof(Dialog_VehiclePainter), "DrawSamplePortraits")]
internal static class PimpedLeopardPalette
{
    private static readonly Action<Dialog_VehiclePainter, Color, Color, Color> SetColors =
        AccessTools.Method(typeof(Dialog_VehiclePainter), "SetColors")
            .CreateDelegate<Action<Dialog_VehiclePainter, Color, Color, Color>>();

    private static void Prefix(PatternDef ___selectedPattern, out PatternDef __state) => __state = ___selectedPattern;

    private static void Postfix(Dialog_VehiclePainter __instance, PatternDef ___selectedPattern, PatternDef __state)
    {
        if (___selectedPattern != __state && ___selectedPattern?.defName == "RM_PimpedLeopard")
            SetColors(__instance, new Color32(255, 93, 170, 255), new Color32(15, 9, 18, 255), new Color32(200, 17, 99, 255));
    }
}
