using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie.BuggyTrailers;

internal static class CageLoading
{
    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.TryAddPawn), typeof(Pawn))]
    private static class Board
    {
        private static bool Prefix(VehiclePawn __instance, Pawn pawn, ref bool __result)
        {
            // Humans in a pickup can still take a place inside the cab.
            if (__instance is AshigaruPickup && !pawn.ShouldAlwaysTransferToVehiclesCargo()) return true;
            return Available(__instance, pawn, null, ref __result);
        }
    }

    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.TryAddPawn), typeof(Pawn), typeof(VehicleRoleHandler))]
    private static class AssignedBoard
    {
        private static bool Prefix(VehiclePawn __instance, Pawn pawn, VehicleRoleHandler handler, ref bool __result) =>
            Available(__instance, pawn, handler, ref __result);
    }

    private static bool Available(VehiclePawn vehicle, Pawn pawn, VehicleRoleHandler handler, ref bool result)
    {
        if (CageSpace.Fits(vehicle, pawn, into: handler)) return true;
        CageSpace.CancelRejected(vehicle, pawn);
        result = false;
        return false;
    }

    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.AddOrTransfer), typeof(Thing), typeof(int))]
    private static class Cargo
    {
        private static bool Prefix(VehiclePawn __instance, Thing __0, ref int __result)
        {
            if (!TrailerFreight.Prohibited(__instance, __0) && (__0 is not Pawn pawn || CageSpace.Fits(__instance, pawn))) return true;
            CageSpace.CancelRejected(__instance, __0);
            __result = 0;
            return false;
        }
    }

    [HarmonyPatch(typeof(Dialog_LoadCargo), "Accept")]
    private static class Manifest
    {
        private static bool Prefix(VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables)
        {
            if (___vehicle is BuggyTrailer { RestrictsFreight: true } &&
                ___transferables.Exists(t => t.CountToTransfer > 0 && TrailerFreight.Prohibited(___vehicle, t.AnyThing)))
            {
                TrailerFreight.Reject(___vehicle);
                return false;
            }
            if (CageSpace.FitsOrder(___vehicle, ___transferables)) return true;
            CageSpace.Reject(___vehicle);
            return false;
        }
    }

    [HarmonyPatch(typeof(Dialog_LoadCargo), "AddToTransferables")]
    private static class FreightSelection
    {
        private static bool Prefix(VehiclePawn ___vehicle, Thing t) => !TrailerFreight.Prohibited(___vehicle, t);
    }

    [HarmonyPatch(typeof(Dialog_LoadCargo), nameof(Dialog_LoadCargo.DrawCargoNumbers))]
    private static class CageLoadNumbers
    {
        private static bool Prefix(Rect rect, VehiclePawn ___vehicle, List<TransferableOneWay> ___transferables)
        {
            if (!CageSpace.IsCage(___vehicle)) return true;
            Widgets.Label(rect, "RM_BuggyCageSpace".Translate(CageSpace.Ordered(___vehicle, ___transferables), CageSpace.Limit));
            return false;
        }
    }

    [HarmonyPatch(typeof(HaulTargeter), nameof(HaulTargeter.BeginTargeting))]
    private static class LoadOrder
    {
        private static void Prefix(VehiclePawn vehicle, ref Action<LocalTargetInfo> action)
        {
            if (!CageSpace.Managed(vehicle) && vehicle is not BuggyTrailer { RestrictsFreight: true }) return;
            Action<LocalTargetInfo> confirm = action;
            action = target =>
            {
                if (TrailerFreight.Prohibited(vehicle, target.Thing))
                    TrailerFreight.Reject(vehicle);
                else if (target.Thing is Pawn pawn && !CageSpace.FitsOrder(vehicle, vehicle.cargoToLoad, pawn,
                    pawn.ShouldAlwaysTransferToVehiclesCargo() ? null : vehicle.GetNextAvailableHandler(pawn)))
                    CageSpace.Reject(vehicle);
                else
                    confirm(target);
            };
        }
    }

    [HarmonyPatch(typeof(Ext_Thing), nameof(Ext_Thing.TransferToVehicle), typeof(Thing), typeof(VehiclePawn))]
    private static class FreightOrder
    {
        private static bool Prefix(Thing thing, VehiclePawn vehicle)
        {
            if (!TrailerFreight.Prohibited(vehicle, thing)) return true;
            TrailerFreight.Reject(vehicle);
            return false;
        }
    }

    [HarmonyPatch(typeof(Ext_Thing), nameof(Ext_Thing.TransferToVehicle), typeof(IEnumerable<Thing>), typeof(VehiclePawn))]
    private static class FreightBatch
    {
        private static bool Prefix(ref IEnumerable<Thing> things, VehiclePawn vehicle)
        {
            if (vehicle is not BuggyTrailer { RestrictsFreight: true }) return true;
            var selection = things.ToList();
            if (selection.Exists(t => TrailerFreight.Prohibited(vehicle, t)))
            {
                TrailerFreight.Reject(vehicle);
                return false;
            }
            things = selection;
            return true;
        }
    }

    [HarmonyPatch(typeof(VehiclePawn), "PromptToBoardVehicle")]
    private static class SeatOrder
    {
        private static bool Prefix(VehiclePawn __instance, Pawn pawn, VehicleRoleHandler handler)
        {
            if (CageSpace.FitsOrder(__instance, __instance.cargoToLoad, pawn, handler)) return true;
            CageSpace.Reject(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(RoleHelper), nameof(RoleHelper.CanAddToCargo))]
    private static class CaravanCargo
    {
        private static void Postfix(VehiclePawn vehicle, Pawn pawn, ref bool __result)
        {
            if (CageSpace.IsCage(vehicle))
                __result = pawn.ShouldAlwaysTransferToVehiclesCargo() && CageSpace.Fits(vehicle, pawn);
            else if (__result)
                __result = CageSpace.Fits(vehicle, pawn);
        }
    }

    [HarmonyPatch(typeof(VehicleTabHelper_Passenger), "TransferPawn")]
    private static class SeatTransfer
    {
        private static bool Prefix(Pawn pawn, Pawn hoveredPawn, IThingHolder targetHolder)
        {
            VehiclePawn target = CageSpace.Owner(targetHolder);
            bool swap = targetHolder is VehicleRoleHandler { AreSlotsAvailable: false } && hoveredPawn != null && pawn.ParentHolder is VehicleRoleHandler;
            if (!CageSpace.Fits(target, pawn, swap ? hoveredPawn : null, targetHolder))
            {
                CageSpace.Reject(target);
                return false;
            }
            VehiclePawn source = CageSpace.Owner(pawn.ParentHolder);
            if (swap && !CageSpace.Fits(source, hoveredPawn, pawn, pawn.ParentHolder))
            {
                CageSpace.Reject(source);
                return false;
            }
            return true;
        }
    }

    // Recheck after another loader takes the last space. End only this load and
    // let vanilla cleanup release the carried pawn and its reservations.
    [HarmonyPatch(typeof(JobDriver_LoadVehicle), "ShouldFailJob")]
    private static class InterruptedHaul
    {
        private static void Postfix(JobDriver_LoadVehicle __instance, ref bool __result)
        {
            if (__instance.job.GetTarget(TargetIndex.B).Thing is not VehiclePawn vehicle) return;
            Thing thing = __instance.ToHaul;
            if (!TrailerFreight.Prohibited(vehicle, thing) && (__result || thing is not Pawn pawn || CageSpace.Fits(vehicle, pawn,
                    into: vehicle is AshigaruPickup && !pawn.ShouldAlwaysTransferToVehiclesCargo() ? vehicle.GetNextAvailableHandler(pawn) : null))) return;
            CageSpace.CancelRejected(vehicle, thing);
            __result = true;
        }
    }
}
