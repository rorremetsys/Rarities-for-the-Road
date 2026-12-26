using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie;

public sealed class PredatorTurretUpgrade : TurretUpgrade
{
    internal const string DorsalTurretKey = "PredatorDorsal";
    internal const string DorsalUpgradeKey = "PredatorDorsalMount";
    private static readonly AccessTools.FieldRef<CompUpgradeTree, HashSet<string>> InstalledNodes =
        AccessTools.FieldRefAccess<CompUpgradeTree, HashSet<string>>("upgrades");

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        if (!unlockingPostLoad && !removeTurrets.NullOrEmpty())
            foreach (string key in removeTurrets) VehicleWeaponOrders.Stop(vehicle.CompVehicleTurrets, key);
        base.Unlock(vehicle, unlockingPostLoad);
    }

    public override void Refund(VehiclePawn vehicle)
    {
        if (!turrets.NullOrEmpty())
            foreach (var turret in turrets)
            {
                if (turret.key == DorsalTurretKey)
                {
                    var tree = vehicle.CompUpgradeTree;
                    tree.ResetUnlock(tree.Props.def.GetNode(PredatorMagazineUpgrade.UpgradeKey));
                }
                VehicleWeaponOrders.Stop(vehicle.CompVehicleTurrets, turret.key);
            }
        base.Refund(vehicle);
    }

    internal static void AdoptDorsalMount(PredatorCarrier carrier)
    {
        var mount = carrier.CompVehicleTurrets.Turrets.FirstOrDefault(turret => turret.key == DorsalTurretKey);
        if (mount == null) return;
        // The original vehicle had this mount fitted at build time. Register it
        // as installed without finishing, spending or cancelling any live order.
        mount.upgradeKey = DorsalUpgradeKey;
        InstalledNodes(carrier.CompUpgradeTree).Add(DorsalUpgradeKey);
    }
}
