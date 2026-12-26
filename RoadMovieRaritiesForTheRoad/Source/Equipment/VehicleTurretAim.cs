using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

[HarmonyPatch]
internal static class VehicleTurretAim
{
    // Stallion has fixed fender guns. Their own sector and muzzle selection
    // apply at launch. Predator's roof launcher has no VF turret.
    private static bool RotatingMount(VehicleTurret turret) =>
        turret is not StallionMachineGun && turret.IsTargetable &&
        string.Equals(turret.def.modContentPack?.PackageIdPlayerFacing, RaritiesMod.PackageId, StringComparison.OrdinalIgnoreCase);

    internal static bool Facing(VehicleTurret turret, Vector3 point) => Facing(turret, point, turret.TurretLocation);

    internal static bool Facing(VehicleTurret turret, Vector3 point, Vector3 pivot)
    {
        float bearing = (point - pivot).AngleFlat();
        return Mathf.Abs(Mathf.DeltaAngle(turret.TurretRotation, bearing)) <= .1f;
    }

    internal static bool Track(VehicleTurret turret)
    {
        var target = turret.targetInfo;
        if (!target.IsValid || target.HasThing && target.Thing.Map != turret.vehicle.Map) return true;
        Vector3 point = target.HasThing ? target.Thing.DrawPos : target.CenterVector3;
        bool aligned = Facing(turret, point);
        turret.AlignToAngleRestricted((point - turret.TurretLocation).AngleFlat());
        return aligned;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.AlignToTargetRestricted))]
    private static bool AlignLockedTarget(VehicleTurret __instance)
    {
        // VF rounds the mount to a cell for ground targets. Use the same
        // pivot as the visible turret and the manual aiming preview.
        if (!__instance.targetInfo.IsValid || !RotatingMount(__instance)) return true;
        Track(__instance);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.SetTarget))]
    private static void ReplaceOrder(VehicleTurret __instance, LocalTargetInfo target)
    {
        // The targeter clears the previous target before confirming a new one.
        // Both actions can happen between two ticks, leaving a live burst.
        if (__instance.queuedToFire && target.IsValid && target != __instance.targetInfo && RotatingMount(__instance))
            __instance.vehicle.CompVehicleTurrets.DequeueTurret(new CompVehicleTurrets.TurretData { turret = __instance });
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CompVehicleTurrets), "ResolveTurretQueue")]
    private static void WaitForBearing(List<CompVehicleTurrets.TurretData> ___turretQueue)
    {
        foreach (var entry in ___turretQueue)
        {
            var turret = entry.turret;
            if (entry.ticksTillShot == 1 && turret is PredatorAutocannon { ShortInterval: true })
                entry.ticksTillShot--;
            if (entry.ticksTillShot > 0 || turret == null || !turret.targetInfo.IsValid || !RotatingMount(turret)) continue;
            var target = turret.targetInfo;
            if (turret.TurretDisabled || target.HasThing && target.Thing.Map != turret.vehicle.Map ||
                !TargetingHelper.TargetMeetsRequirements(turret, target, out _))
            {
                turret.SetTarget(LocalTargetInfo.Invalid);
                continue;
            }

            // VF resolves the queue before rotating. It decrements a positive
            // delay this tick, but counts even a rejected FireTurret as a shot.
            if (!Track(turret)) entry.ticksTillShot = 1;
        }
    }
}
