using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Motorization;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.Ashigaru;

public sealed class AshigaruHitchProperties : CompProperties_TrailerMount
{
    internal const string ChassisKey = "RM_AshigaruMonsterChassis";
    private UpgradeNode chassis;

    internal bool Raised(VehiclePawn vehicle)
    {
        CompUpgradeTree tree = vehicle.CompUpgradeTree;
        chassis ??= tree?.Props.def.GetNode(ChassisKey);
        return chassis != null && tree.NodeUnlocked(chassis);
    }

    internal bool BlocksTowing(VehiclePawn vehicle) =>
        Raised(vehicle) || vehicle.CompUpgradeTree?.NodeUnlocking?.key == ChassisKey;
}

[StaticConstructorOnStartup]
internal static class AshigaruChassis
{
    static AshigaruChassis()
    {
        WheelMovement.PreparePathProfile();
        new Harmony("korvet.roadmovie.ashigaru.chassis").PatchAll(typeof(AshigaruChassis).Assembly);
    }

    private static bool TrailerInUse(VehiclePawn_Tractor tractor) =>
        tractor.TrailerMount.TryGetTrailer(out _) || tractor.CurJobDef == VehicleJobDefOf.RTC_ConnectToTrailer;

    [HarmonyPatch(typeof(CompTrailerMount), nameof(CompTrailerMount.Accepts))]
    private static class AcceptTrailer
    {
        private static bool Prefix(CompTrailerMount __instance, ref AcceptanceReport __result)
        {
            if (__instance.props is not AshigaruHitchProperties hitch || !hitch.BlocksTowing(__instance.Vehicle)) return true;
            __result = new AcceptanceReport("RM_AshigaruNoHitch".Translate());
            return false;
        }
    }

    // Outside callers also ask RimThunder about the socket type directly.
    [HarmonyPatch(typeof(CompTrailerMount), nameof(CompTrailerMount.CanTowVehicle))]
    private static class HitchCompatibility
    {
        private static void Postfix(VehiclePawn_Tractor tractor, ref bool __result)
        {
            if (__result && tractor.TrailerMount.props is AshigaruHitchProperties hitch && hitch.BlocksTowing(tractor))
                __result = false;
        }
    }

    // The stock and lifted chassis have different near wheels. Their bed walls
    // still occlude real occupants at the same world-space height.
    [HarmonyPatch(typeof(GraphicOverlay), nameof(GraphicOverlay.DynamicDrawPhaseAt))]
    private static class StockBedWall
    {
        private static bool Prefix(GraphicOverlay __instance) =>
            __instance.data.identifier != "PickupNearWall" ||
            __instance.Vehicle is not VehiclePawn_Tractor { TrailerMount.props: AshigaruHitchProperties hitch } tractor || !hitch.Raised(tractor);
    }

    [HarmonyPatch]
    private static class QueueRefit
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CompUpgradeTree), nameof(CompUpgradeTree.StartUnlock));
            yield return AccessTools.Method(typeof(CompUpgradeTree), nameof(CompUpgradeTree.RemoveUnlock));
        }

        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node)
        {
            if (__instance.Vehicle is not VehiclePawn_Tractor { TrailerMount.props: AshigaruHitchProperties } tractor) return true;
            bool chassisOrder = node.key == AshigaruHitchProperties.ChassisKey;
            if (__instance.Upgrading && (chassisOrder || __instance.NodeUnlocking.key == AshigaruHitchProperties.ChassisKey))
                return Reject(__instance.Vehicle, "RM_AshigaruRefitBusy");
            if (!chassisOrder) return true;
            if (TrailerInUse(tractor)) return Reject(tractor, "RM_AshigaruUnhitchFirst");
            bool raising = !WheelMovement.For(tractor).Wide;
            return WheelMovement.FitsAtRest(tractor, raising) || Reject(tractor, raising ? "RM_AshigaruNeedsClearance" : "RM_AshigaruUnparkFirst");
        }
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(CompUpgradeTree.FinishUnlock))]
    private static class CompleteRefit
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node)
        {
            if (node.key != AshigaruHitchProperties.ChassisKey ||
                __instance.Vehicle is not VehiclePawn_Tractor { TrailerMount.props: AshigaruHitchProperties } tractor) return true;
            bool raising = __instance.upgrade?.Removal != true;
            string reason = TrailerInUse(tractor) ? "RM_AshigaruUnhitchFirst" : WheelMovement.FitsAtRest(tractor, raising) ? null :
                raising ? "RM_AshigaruNeedsClearance" : "RM_AshigaruUnparkFirst";
            if (reason == null) return true;
            if (__instance.NodeUnlocking == node) __instance.ClearUpgrade();
            return Reject(tractor, reason);
        }
    }

    private static bool Reject(VehiclePawn vehicle, string key)
    {
        Messages.Message(key.Translate(), vehicle, MessageTypeDefOf.RejectInput, historical: false);
        return false;
    }
}
