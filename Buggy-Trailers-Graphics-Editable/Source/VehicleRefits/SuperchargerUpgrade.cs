using System.Runtime.CompilerServices;
using HarmonyLib;
using Vehicles;
using Vehicles.World;

namespace RoadMovie.VehicleRefits;

public sealed class SuperchargerUpgrade : Upgrade
{
    private const float TopSpeedFactor = 1.2f;
    private const float WorldSpeedFactor = 1.2f;
    private const float AccelerationFactor = 1.6f;
    private const float FuelRateFactor = 1.4f;

    // VF replays installed upgrades in PostLoadInit, including vehicles in caravans.
    private static readonly ConditionalWeakTable<VehiclePawn, Engine> Installed = new();
    private sealed class Engine
    {
        public float SpeedBeforeBoost;
        public float WorldMultiplierBeforeBoost;
    }

    public override bool UnlockOnLoad => true;

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        Installed.GetOrCreateValue(vehicle);
        RefreshMovementStats(vehicle);
    }

    public override void Refund(VehiclePawn vehicle)
    {
        Installed.Remove(vehicle);
        RefreshMovementStats(vehicle);
    }

    private static void RefreshMovementStats(VehiclePawn vehicle)
    {
        vehicle.statHandler.MarkStatDirty(VehicleStatDefOf.MoveSpeed);
        vehicle.statHandler.MarkStatDirty(VehicleStatDefOf.AccelerationRate);
    }

    [HarmonyPatch(typeof(VehicleStatWorker), nameof(VehicleStatWorker.GetValue))]
    private static class MovementStats
    {
        private static void Postfix(VehicleStatWorker __instance, VehiclePawn vehicle, ref float __result)
        {
            var stat = __instance.statDef;
            if (stat != VehicleStatDefOf.MoveSpeed && stat != VehicleStatDefOf.AccelerationRate) return;
            if (!Installed.TryGetValue(vehicle, out var engine)) return;
            if (stat == VehicleStatDefOf.MoveSpeed)
            {
                engine.SpeedBeforeBoost = __result;
                __result *= TopSpeedFactor;
            }
            else __result *= AccelerationFactor;
        }
    }

    [HarmonyPatch(typeof(CompFueledTravel), nameof(CompFueledTravel.FuelEfficiency), MethodType.Getter)]
    private static class FuelRate
    {
        private static void Postfix(CompFueledTravel __instance, ref float __result)
        {
            if (Installed.TryGetValue(__instance.Vehicle, out _)) __result *= FuelRateFactor;
        }
    }

    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.WorldSpeedMultiplier), MethodType.Getter)]
    private static class WorldSpeed
    {
        private static void Postfix(VehiclePawn __instance, ref float __result)
        {
            if (!Installed.TryGetValue(__instance, out var engine)) return;
            engine.WorldMultiplierBeforeBoost = __result;
            __result *= WorldSpeedFactor;
        }
    }

    [HarmonyPatch(typeof(VehicleCaravanTicksPerMoveUtility.VehicleSummary), MethodType.Constructor, typeof(VehiclePawn))]
    private static class CaravanSpeed
    {
        private static void Postfix(ref VehicleCaravanTicksPerMoveUtility.VehicleSummary __instance, VehiclePawn vehicle)
        {
            if (__instance.immobile || !Installed.TryGetValue(vehicle, out var engine)) return;
            // VF reads both stats before rounding cell travel time to whole ticks.
            // Apply both bonuses after that rounding so neither gets lost or counted twice.
            float speed = engine.SpeedBeforeBoost * engine.WorldMultiplierBeforeBoost;
            __instance.ticksToMove = VehicleCaravanTicksPerMoveUtility.MoveSpeedToTileSpeed(speed)
                / (TopSpeedFactor * WorldSpeedFactor);
        }
    }
}
