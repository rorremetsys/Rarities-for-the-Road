using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie;

internal static class VehicleWeaponOrders
{
    private static readonly AccessTools.FieldRef<CompUpgradeTree, HashSet<string>> InstalledNodes =
        AccessTools.FieldRefAccess<CompUpgradeTree, HashSet<string>>("upgrades");

    internal static void Adopt(VehiclePawn vehicle, VehicleTurret turret, string upgradeKey)
    {
        turret.upgradeKey = upgradeKey;
        InstalledNodes(vehicle.CompUpgradeTree).Add(upgradeKey);
    }

    internal static void Stop(CompVehicleTurrets mounts, string key)
    {
        var turret = mounts.Turrets.FirstOrDefault(candidate => candidate.key == key);
        if (turret == null) return;
        // VF unloads the magazine on removal. Clear its order first so the
        // removed mount cannot fire while the upgrade tree refunds the refit.
        if (TurretTargeter.Turret == turret) TurretTargeter.Instance.StopTargeting(false);
        if (turret.queuedToFire) mounts.DequeueTurret(new CompVehicleTurrets.TurretData { turret = turret });
        turret.SetTarget(LocalTargetInfo.Invalid);
        turret.StopTicking();
    }
}
