using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

internal readonly struct VehicleMagazineReload
{
    private readonly ThingDef previousPreference;
    private readonly ThingDef chambered;
    private readonly int rounds;
    private readonly int stock;

    internal VehicleMagazineReload(VehicleTurret turret, ThingDef requested)
    {
        chambered = turret.loadedAmmo;
        previousPreference = turret.savedAmmoType;
        rounds = chambered != null && chambered == requested ? turret.shellCount : 0;
        stock = rounds > 0 ? turret.vehicle.inventory.innerContainer.TotalStackCountOfDef(requested) : 0;
        // VF decides whether to eject the belt by comparing against the preferred ammo.
        // Ejecting a same-type belt rounds the returned steel up to a whole item.
        if (chambered != null) turret.savedAmmoType = chambered;
    }

    internal void Complete(VehicleTurret turret, ThingDef requested, bool reloaded)
    {
        if (chambered == null) return;
        turret.savedAmmoType = previousPreference;
        if (!reloaded || rounds <= 0) return;
        // VF 2537 and 2553 assign just the rounds drawn from cargo to the magazine.
        int consumed = stock - turret.vehicle.inventory.innerContainer.TotalStackCountOfDef(requested);
        turret.SetMagazineCount(rounds + Mathf.CeilToInt(consumed / turret.def.chargePerAmmoCount));
    }
}
