using System.Linq;
using Vehicles;
using Verse;

namespace RoadMovie;

internal static class VehicleWeaponOrders
{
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
