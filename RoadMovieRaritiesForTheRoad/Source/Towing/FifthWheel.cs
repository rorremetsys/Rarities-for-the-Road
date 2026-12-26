using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Motorization;
using HarmonyLib;
using RimWorld;
using SmashTools;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie;

internal static class FifthWheel
{
    internal static VehiclePawn FifthWheelTrailer(VehiclePawn tractor) =>
        tractor?.GetComp<CompTrailerMount>() is { } mount && mount.TryGetTrailer(out var trailer) ? trailer : null;

    internal static (IntVec3 center, Rot8 heading) TrailerPose(VehiclePawn tractor)
    {
        var facing = tractor.FullRotation;
        if (tractor.GetComp<CompTrailerMount>() is not { } front ||
            !front.TryGetTrailer(out var trailer) || trailer.GetComp<CompTrailerMount>() is not { } rear)
            return (tractor.Position, facing);

        var tail = front.LatestRot;
        if (!tail.IsValid || tail == facing.Opposite) tail = facing;
        if (front.Props.flipWhenTrailer) tail = tail.Opposite;
        var offset = front.GetPivot(facing) - rear.GetPivot(tail);
        return (tractor.Position + new IntVec3(UnityEngine.Mathf.FloorToInt(.5f + offset.x), 0, UnityEngine.Mathf.FloorToInt(.5f + offset.z)), tail);
    }

    [HarmonyPatch(typeof(CompTrailerMount), nameof(CompTrailerMount.Accepts))]
    private static class RatedHitch
    {
        private static void Postfix(ThingComp __instance, Thing __0, ref AcceptanceReport __result)
        {
            if (__result && __instance.parent is VehiclePawn tractor && __0 is VehiclePawn trailer && Rated(tractor))
                __result = trailer.CompUpgradeTree?.Upgrading == true &&
                    (trailer.GetComp<TrailerRefrigerator>() != null || trailer.GetComp<TankerPump>() != null)
                    ? new AcceptanceReport("RM_RefitInProgress".Translate())
                    : Check(tractor, trailer);
        }
    }

    // The nominal Motorization approach can overlap the front of a long trailer.
    // A tractor already one cell farther forward can finish the native approach there.
    [HarmonyPatch(typeof(VehiclePathFollower), nameof(VehiclePathFollower.StartPath))]
    private static class HitchApproach
    {
        private static void Prefix(VehiclePathFollower __instance, ref LocalTargetInfo __0, ref PathEndMode __1)
        {
            if (__1 != PathEndMode.Touch || __0.HasThing || __instance.vehicle is not VehiclePawn_Tractor tractor ||
                tractor.jobs.curDriver is not JobDriver_ConnectToTrailer { TrailerPawn: { Spawned: true } trailer } ||
                !Rated(tractor) || trailer.Map != tractor.Map) return;

            var anchor = CarrierUtility.RearCell(trailer);
            if (__0.Cell != anchor || tractor.Position != anchor + trailer.FullRotation.FacingCell) return;

            var trailerBody = trailer.VehicleRect();
            if (tractor.VehicleRect().Overlaps(trailerBody) ||
                !tractor.VehicleRect(anchor, tractor.Rotation).Overlaps(trailerBody)) return;

            __0 = tractor.Position;
            __1 = PathEndMode.OnCell;
        }
    }

    // RimThunder stores the trailer as a pawn inside the tractor's inventory.
    // VF's load curve and its tooltip must use only the freight carried on the tractor.
    [HarmonyPatch]
    private static class TractorCargoCurve
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VehicleStatPart_WeightUsage), "Modifier");
            yield return AccessTools.Method(typeof(VehicleStatPart_WeightUsage), nameof(VehicleStatPart_WeightUsage.ExplanationPart));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var inventoryMass = AccessTools.Method(typeof(MassUtility), nameof(MassUtility.InventoryMass));
            var onboardMass = AccessTools.Method(typeof(TractorCargoCurve), nameof(OnboardMass));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(inventoryMass))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    instruction.operand = onboardMass;
                }
                yield return instruction;
            }
        }

        private static float OnboardMass(Pawn pawn, VehicleStatPart_WeightUsage part) =>
            part.usageCurve != null && pawn is VehiclePawn tractor ? OnboardCargo(tractor) : MassUtility.InventoryMass(pawn);
    }

    // VF unloads inventory passengers after idling. Motorization also stores the
    // hitched trailer as a pawn in that inventory and detaches it with its own order.
    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.DisembarkAllFromInventory))]
    private static class InventoryPassengerDismount
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var passenger = AccessTools.Method(typeof(InventoryPassengerDismount), nameof(Passenger));
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Isinst && Equals(instruction.operand, typeof(Pawn)))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = passenger;
                }
                yield return instruction;
            }
        }

        private static Pawn Passenger(Thing thing, VehiclePawn tractor) =>
            thing is VehiclePawn_Trailer && tractor.Spawned && FifthWheelTrailer(tractor) == thing ? null : thing as Pawn;
    }

    internal static bool Rated(VehiclePawn tractor) => tractor.VehicleDef.vehicleStats.StatListContains(TowingDefOf.RM_TowingCapacity);

    // RimThunder stores its fifth-wheel trailer in the tractor's inventory.
    // Only freight on the tractor consumes its own payload allowance.
    internal static float OnboardCargo(VehiclePawn tractor)
    {
        float mass = MassUtility.InventoryMass(tractor);
        if (mass > 0f && Rated(tractor) && FifthWheelTrailer(tractor) is { } trailer && tractor.inventory.innerContainer.Contains(trailer))
            mass = Math.Max(0f, mass - trailer.GetStatValue(StatDefOf.Mass) * trailer.stackCount);
        return mass;
    }

    // Read the live inventory even when a transfer and a tow check happen in the same tick.
    internal static float LoadedMass(VehiclePawn trailer) => VehicleStatDefOf.Mass.Worker.GetValue(trailer);

    internal static AcceptanceReport Check(VehiclePawn tractor, VehiclePawn trailer)
    {
        float limit = tractor.GetStatValue(TowingDefOf.RM_TowingCapacity);
        float mass = LoadedMass(trailer);
        if (mass <= limit || UnityEngine.Mathf.Approximately(mass, limit)) return true;
        return "RM_RatedTowOverload".Translate(trailer.LabelShort, mass.ToString("0.##"), tractor.LabelShort, limit.ToString("0.##"));
    }

    internal static float RemainingFifthWheelCapacity(VehiclePawn tractor, VehiclePawn trailer) =>
        tractor.GetStatValue(TowingDefOf.RM_TowingCapacity) - LoadedMass(trailer);

    internal static AcceptanceReport MountedLoad(VehiclePawn tractor)
    {
        if (Rated(tractor) && FifthWheelTrailer(tractor) is { } trailer)
            return Check(tractor, trailer);
        return true;
    }

    // The map pather and VF's world caravan summary both consult CanMove.
    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.CanMove), MethodType.Getter)]
    private static class LoadedTractor
    {
        private static void Postfix(VehiclePawn __instance, ref bool __result)
        {
            if (__result && __instance.inventory?.innerContainer.Count > 0) __result = MountedLoad(__instance);
        }
    }
}
