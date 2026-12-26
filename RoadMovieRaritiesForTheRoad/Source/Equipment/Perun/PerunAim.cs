using HarmonyLib;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

[StaticConstructorOnStartup]
internal static class StormRange
{
    internal const float Minimum = 12f;

    static StormRange()
    {
        var harmony = new Harmony("Korvet.Perun.StormRange");
        harmony.Patch(AccessTools.Method(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.CompTick)),
            prefix: new HarmonyMethod(typeof(StormRange), nameof(CanOperateWeapons)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(RimWorld.Building_Turret), "IsStunned"),
            postfix: new HarmonyMethod(typeof(StormRange), nameof(StationaryTurretStun)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(VehicleTurret), nameof(VehicleTurret.WarmupTicks)),
            postfix: new HarmonyMethod(typeof(StormRange), nameof(StormWarmup)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(VehicleTurret), nameof(VehicleTurret.MinRange)),
            postfix: new HarmonyMethod(typeof(StormRange), nameof(DisplayRange)));
        harmony.Patch(AccessTools.Method(typeof(VehicleTurret), nameof(VehicleTurret.InRange)),
            prefix: new HarmonyMethod(typeof(StormRange), nameof(CheckRange)));
    }

    private static bool CanOperateWeapons(CompVehicleTurrets __instance) =>
        __instance.parent.Map?.GetComponent<TeslaEffects>().WeaponsDisabled(__instance.parent) != true;

    private static void StationaryTurretStun(RimWorld.Building_Turret __instance, ref bool __result)
    {
        if (!__result) __result = __instance.Map?.GetComponent<TeslaEffects>().WeaponsDisabled(__instance) == true;
    }

    private static void StormWarmup(VehicleTurret __instance, ref int __result)
    {
        if (__instance is TeslaTurret { StormMode: true }) __result = 120;
    }

    private static void DisplayRange(VehicleTurret __instance, ref float __result)
    {
        if (__instance is TeslaTurret { StormMode: true }) __result = Minimum;
    }

    private static bool CheckRange(VehicleTurret __instance, LocalTargetInfo target, ref bool __result)
    {
        if (__instance is not TeslaTurret gun) return true;
        var point = target.Thing?.DrawPos ?? target.CenterVector3;
        float distance = (point - gun.TurretLocation).Yto0().sqrMagnitude;
        __result = target.IsValid && distance >= gun.MinRange * gun.MinRange && distance <= gun.MaxRange * gun.MaxRange;
        return false;
    }
}
