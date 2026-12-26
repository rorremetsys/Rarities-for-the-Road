using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie;

// Keep VF's paint, positioning and diagonal handling for every frame.
internal abstract class VehicleOverlayFrame : GraphicDataOverlay
{
    internal abstract bool Visible(VehiclePawn vehicle);

    [HarmonyPatch(typeof(GraphicOverlay), nameof(GraphicOverlay.DynamicDrawPhaseAt))]
    private static class DrawFrame
    {
        private static bool Prefix(GraphicOverlay __instance, DrawPhase __0) =>
            __0 == DrawPhase.EnsureInitialized || __instance.data is not VehicleOverlayFrame frame || frame.Visible(__instance.Vehicle);
    }
}

internal sealed class PumpLid : VehicleOverlayFrame
{
    public bool open;
    internal override bool Visible(VehiclePawn vehicle) => open == (vehicle?.GetComp<TankerPump>()?.HoseAttached == true);
}
