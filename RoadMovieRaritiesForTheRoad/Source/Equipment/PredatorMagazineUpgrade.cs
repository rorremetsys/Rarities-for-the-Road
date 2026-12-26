using System.Linq;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

public sealed class PredatorMagazineUpgrade : Upgrade
{
    internal const string UpgradeKey = "PredatorExpandedMagazines";
    public VehicleTurretDef standard;
    public VehicleTurretDef expanded;

    public override bool UnlockOnLoad => true;

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        if (DorsalTurret(vehicle) is { } turret) turret.def = expanded;
    }

    public override void Refund(VehiclePawn vehicle)
    {
        if (DorsalTurret(vehicle) is not { } turret) return;

        int surplus = turret.shellCount - standard.magazineCapacity;
        var loadedAmmo = turret.loadedAmmo;
        float charge = turret.def.chargePerAmmoCount;
        turret.def = standard;
        turret.SetMagazineCount(turret.shellCount);

        if (surplus <= 0 || loadedAmmo == null) return;

        ThingOwner<Thing> unloaded = [];
        for (int remaining = Mathf.CeilToInt(surplus * charge); remaining > 0;)
        {
            Thing stack = ThingMaker.MakeThing(loadedAmmo);
            stack.stackCount = Mathf.Min(remaining, loadedAmmo.stackLimit);
            remaining -= stack.stackCount;
            unloaded.TryAdd(stack, canMergeWithExistingStacks: false);
        }

        unloaded.TryTransferAllToContainer(vehicle.inventory.innerContainer);
        if (unloaded.Count > 0) unloaded.TryDropAllOutsideVehicle(vehicle.Map, vehicle.OccupiedRect());
        vehicle.EventRegistry[VehicleEventDefOf.CargoAdded].ExecuteEvents();
    }

    private static PredatorAutocannon DorsalTurret(VehiclePawn vehicle) =>
        vehicle.CompVehicleTurrets.Turrets.OfType<PredatorAutocannon>()
            .FirstOrDefault(turret => turret.key == PredatorTurretUpgrade.DorsalTurretKey);
}
