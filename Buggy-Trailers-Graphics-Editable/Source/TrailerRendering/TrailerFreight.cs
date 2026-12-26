using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

internal static class TrailerFreight
{
    private static bool IsFreight(Thing thing) => thing is not Pawn p || CageSpace.Cost(p) == 0;

    internal static bool Prohibited(VehiclePawn vehicle, Thing thing) =>
        vehicle is BuggyTrailer trailer && thing != null &&
        (trailer.BlocksFreight || (thing is Pawn && trailer.HasKitchen) || (trailer.ReservesCage && IsFreight(thing)));

    internal static bool HasFreight(VehiclePawn vehicle) =>
        vehicle.inventory.innerContainer.InnerListForReading.Exists(IsFreight) ||
        HasFreight(vehicle.cargoToLoad);

    internal static bool HasFreight(List<TransferableOneWay> orders) =>
        orders?.Exists(order => order.CountToTransfer > 0 && IsFreight(order.AnyThing)) == true;

    internal static void Reject(VehiclePawn trailer)
    {
        string key = trailer switch
        {
            BuggyTrailer { ChangingKitchen: true } => "RM_TrailerKitchenRefit",
            BuggyTrailer { HasKitchen: true } => "RM_TrailerKitchenNoPassengers",
            BuggyTrailer { BlocksFreight: true } => "RM_TrailerGeneratorNoCargo",
            _ => "RM_TrailerCageNoFreight"
        };
        Messages.Message(key.Translate(), trailer, MessageTypeDefOf.RejectInput, historical: false);
    }

    // Other bonuses and VF's per-vehicle settings can raise the platform's
    // capacity. Cages and generators must still contribute zero to a caravan.
    [HarmonyPatch(typeof(VehicleStatWorker), nameof(VehicleStatWorker.TransformValue))]
    private static class ZeroFreightCapacity
    {
        private static void Postfix(VehicleStatWorker __instance, VehiclePawn vehicle, ref float __result)
        {
            if (__instance.statDef == VehicleStatDefOf.CargoCapacity &&
                (CageSpace.IsCage(vehicle) || vehicle is BuggyTrailer { HasGenerator: true })) __result = 0f;
        }
    }

    internal static float FreightMass(VehiclePawn vehicle, bool passengerBody, bool includeOrders, bool cage = false)
    {
        bool Freight(Thing t) => cage ? IsFreight(t) : !passengerBody || t is not Pawn p || !p.RaceProps.Humanlike;
        float mass = 0f;
        foreach (Thing t in vehicle.inventory.innerContainer)
            if (Freight(t)) mass += t.GetStatValue(StatDefOf.Mass) * t.stackCount;
        if (includeOrders && vehicle.cargoToLoad != null)
            foreach (var order in vehicle.cargoToLoad)
                if (order.CountToTransfer > 0 && order.AnyThing is { } t && Freight(t))
                    mass += t.GetStatValue(StatDefOf.Mass) * order.CountToTransfer;
        return mass;
    }

    // VF keeps carried prisoners and animals in the inventory. Their places in
    // the cage are already accounted for separately from merchandise.
    [HarmonyPatch(typeof(MassUtility), nameof(MassUtility.InventoryMass))]
    private static class PassengerMass
    {
        private static bool Prefix(Pawn p, ref float __result)
        {
            if (p is not BuggyTrailer trailer || !CageSpace.Managed(trailer)) return true;
            __result = FreightMass(trailer, true, false, trailer.HasCage);
            return false;
        }
    }

    [HarmonyPatch(typeof(MassUtility), nameof(MassUtility.UnboundedEncumbrancePercent))]
    private static class EmptyFreightBudget
    {
        private static bool Prefix(Pawn pawn, ref float __result)
        {
            if (pawn is not BuggyTrailer { HasCage: true } || MassUtility.Capacity(pawn) > 0f) return true;
            __result = MassUtility.GearAndInventoryMass(pawn) > 0f ? float.PositiveInfinity : 0f;
            return false;
        }
    }

    // Caravan transfers and inventory drag-and-drop can bypass AddOrTransfer.
    [HarmonyPatch(typeof(ThingOwner), nameof(ThingOwner.GetCountCanAccept))]
    private static class InventoryAcceptance
    {
        private static bool Prefix(ThingOwner __instance, Thing item, ref int __result)
        {
            if (__instance.Owner is not Pawn_InventoryTracker { pawn: BuggyTrailer trailer } ||
                Scribe.mode != LoadSaveMode.Inactive ||
                (!Prohibited(trailer, item) && (item is not Pawn p || CageSpace.Fits(trailer, p)))) return true;
            __result = 0;
            return false;
        }
    }
}
