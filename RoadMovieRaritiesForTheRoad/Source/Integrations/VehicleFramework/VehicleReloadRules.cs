using System;
using System.Linq;
using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

// Keep VF's saved countdown alive while the operator cannot work. Burst and
// cooldown timers are separate and must not be repurposed as reload progress.
[HarmonyPatch(typeof(VehicleTurret), "TurretReloadTick")]
internal static class GunnerReloadTick
{
    private static bool Prefix(VehicleTurret __instance, ref bool __result)
    {
        if (__instance.ReloadTicks <= 0 ||
            __instance.def.GetModExtension<VehicleReload>() is not { loader: VehicleLoader.Gunner } feed ||
            !__instance.ComponentDisabled && feed.Ready(__instance)) return true;
        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.Reload), typeof(ThingDef), typeof(bool))]
internal static class AutomaticMagazine
{
    private static readonly Func<VehicleTurret, ThingDef, bool> Load =
        AccessTools.MethodDelegate<Func<VehicleTurret, ThingDef, bool>>(AccessTools.Method(typeof(VehicleTurret), "ReloadInternal"));

    internal static ThingDef Available(VehicleTurret turret) =>
        turret.vehicle.inventory.innerContainer.FirstOrDefault(stack => turret.ContainsAmmoDefOrShell(stack.def))?.def;

    // Only the single-shot autoloader bypasses the seat check. Firing still
    // goes through IsManned and the normal targeting and queue checks.
    private static bool Prefix(VehicleTurret __instance, ThingDef ammoDef)
    {
        var turret = __instance;
        if (turret.def.ammunition == null || turret.def.GetModExtension<VehicleReload>()?.loader != VehicleLoader.Automatic)
            return true;
        if (turret.ComponentDisabled || turret.queuedToFire && turret.HasAmmo) return false;
        if (ammoDef == null || !turret.vehicle.inventory.innerContainer.Contains(ammoDef))
        {
            if (turret.HasAmmo) return false;
            ammoDef = Available(turret);
        }
        if (ammoDef != null && turret.ContainsAmmoDefOrShell(ammoDef) &&
            (!turret.HasAmmo || turret.loadedAmmo != ammoDef) && Load(turret, ammoDef))
            turret.ActivateTimer(true);
        return false;
    }
}

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.AutoReload))]
internal static class SpawnedReload
{
    private static bool Prefix(VehicleTurret __instance, ref bool __result)
    {
        var turret = __instance;
        if (turret.vehicle?.Spawned != true || turret.def.ammunition == null ||
            turret.def.GetModExtension<VehicleReload>() is not { } feed) return true;
        // VF uses AutoReload for initial generation and periodic AI checks.
        // Never let the second path skip a seat, a timer or a hauling job.
        __result = false;
        if (feed.loader == VehicleLoader.External || turret.ReloadTicks > 0 || turret.queuedToFire ||
            turret.shellCount >= turret.def.magazineCapacity) return false;
        var ammo = turret.HasAmmo ? turret.loadedAmmo : AutomaticMagazine.Available(turret);
        if (ammo == null) return false;
        int before = turret.shellCount;
        turret.Reload(ammo);
        __result = turret.shellCount > before;
        return false;
    }
}
