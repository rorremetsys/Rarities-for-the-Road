using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie;

[HarmonyPatch]
internal static class TankerCargoPatches
{
    [HarmonyPostfix, HarmonyPatch(typeof(ThingOwner), nameof(ThingOwner.GetCountCanAccept))]
    private static void CheckContainer(ThingOwner __instance, Thing item, ref int __result)
    {
        if (__result > 0 && __instance.Owner is Pawn_InventoryTracker { pawn: VehiclePawn vehicle } &&
            vehicle.inventory.innerContainer == __instance && !TankerLiquids.Allows(vehicle, item.def)) __result = 0;
    }

    // VF can despawn pawns and consume an order even when the container rejects the transfer.
    [HarmonyPrefix, HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.AddOrTransfer), typeof(Thing), typeof(int))]
    private static bool BeforeTransfer(VehiclePawn __instance, Thing thing) => TankerLiquids.Allows(__instance, thing.def);

    [HarmonyPostfix, HarmonyPatch(typeof(Dialog_LoadCargo), "AddItemsToTransferables")]
    private static void FilterCargo(VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables)
    {
        if (TankerLiquids.Applies(___vehicle))
            ___transferables.RemoveAll(line => !TankerLiquids.Allows(___vehicle, line.ThingDef));
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Dialog_LoadCargo), "CountToTransferChanged")]
    private static void UpdateChoice(VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables) =>
        TankerLiquids.RestrictChoice(___vehicle, ___transferables);

    [HarmonyPrefix, HarmonyPatch(typeof(Dialog_LoadCargo), "Accept")]
    private static bool ValidateOrder(VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables) =>
        TankerLiquids.AcceptsOrder(___vehicle, ___transferables) || TankerLiquids.Reject();

    [HarmonyPrefix, HarmonyPatch(typeof(Dialog_LoadCargo), "PackInstantly")]
    private static bool ValidateInstantLoad(VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables) =>
        ValidateOrder(___vehicle, ___transferables);

    // This separate VF command targets only pawns.
    [HarmonyPrefix, HarmonyPatch(typeof(VehiclePawn), "StartHaulTargeting")]
    private static bool CheckPawnTargeting(VehiclePawn __instance) => !TankerLiquids.Applies(__instance) || TankerLiquids.Reject();

    [HarmonyPrefix, HarmonyPatch(typeof(Ext_Thing), nameof(Ext_Thing.TransferToVehicle), typeof(IEnumerable<Thing>), typeof(VehiclePawn))]
    private static bool CheckSelection(ref IEnumerable<Thing> things, VehiclePawn vehicle)
    {
        if (!TankerLiquids.Applies(vehicle)) return true;
        // Validate the complete selection before VF cancels other vehicles' orders.
        things = things.ToList();
        return TankerLiquids.AcceptsBatch(vehicle, things) || TankerLiquids.Reject();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Ext_Thing), nameof(Ext_Thing.TransferToVehicle), typeof(Thing), typeof(VehiclePawn))]
    private static bool CheckItem(Thing thing, VehiclePawn vehicle) => TankerLiquids.Allows(vehicle, thing.def) || TankerLiquids.Reject();
}
