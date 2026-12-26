using System;
using System.Linq;
using CombatExtended;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.Quadro.CE;

public sealed class WeaponInstall : TurretUpgrade, IMountedItem
{
    public ThingDef Item => turrets[0].def.GetModExtension<MountedWeaponProfile>().RequiredItem;

    private static CompAmmoUser Magazine(Thing item) => item.GetInnerIfMinified() is Building_TurretGunCE launcher
        ? launcher.CompAmmo : item.TryGetComp<CompAmmoUser>();

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        base.Unlock(vehicle, unlockingPostLoad);
        if (unlockingPostLoad || vehicle.GetComp<MountedWeaponHolder>().Stored.FirstOrDefault() is not Thing item) return;
        var magazine = Magazine(item);
        var turret = vehicle.CompVehicleTurrets.GetTurret(turrets[0].key);
        if (magazine?.UseAmmo != true || magazine.CurrentAmmo == null || magazine.CurMagCount <= 0 ||
            turret.def.ammunition?.Allows(magazine.CurrentAmmo) != true) return;
        turret.TryClearChamber();
        int rounds = Math.Min(magazine.CurMagCount, turret.def.magazineCapacity);
        turret.loadedAmmo = turret.savedAmmoType = magazine.CurrentAmmo;
        turret.shellCount = rounds;
        magazine.CurMagCount -= rounds;
    }

    public override void Refund(VehiclePawn vehicle)
    {
        MountedWeaponHolder.Release(vehicle);
        base.Refund(vehicle);
    }

    public void BeforeReturn(VehiclePawn vehicle, Thing item)
    {
        var turret = vehicle.CompVehicleTurrets.GetTurret(turrets[0].key);
        var magazine = Magazine(item);
        if (turret?.loadedAmmo is AmmoDef ammo && magazine?.UseAmmo == true &&
            (magazine.CurMagCount == 0 || magazine.CurrentAmmo == ammo))
        {
            int rounds = Math.Min(turret.shellCount, magazine.MissingToFullMagazine);
            magazine.SelectedAmmo = magazine.CurrentAmmo = ammo;
            magazine.CurMagCount += rounds;
            turret.shellCount -= rounds;
            if (turret.shellCount == 0) turret.loadedAmmo = null;
        }
    }
}
