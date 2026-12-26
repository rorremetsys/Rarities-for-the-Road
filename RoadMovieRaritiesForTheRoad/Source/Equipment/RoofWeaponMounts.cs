using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RoadMovie;
using RoadMovie.Integrations;
using Vehicles;
using Verse;

namespace RimTankSprites;

// Werebull has a fixed cab socket. The MGS socket follows its main gun.
public sealed class RoofWeaponMounts : CompVehicleTurrets
{
    private DefenseTurret Interceptor => (GetTurret("Upper") ?? GetTurret("RM_ChemfuelRoofGun")) as DefenseTurret;

    public override void PostGeneration()
    {
        base.PostGeneration();
        AdoptFactoryGun();
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        if (Scribe.mode == LoadSaveMode.PostLoadInit) AdoptFactoryGun();
    }

    private void AdoptFactoryGun()
    {
        // Newly built and pre-refit MGS hulls already carry this gun. Keep its magazine,
        // queued orders and identity. An intentionally empty socket stays empty.
        if (GetTurret("Upper") is { def.defName: "RM_MGSHeavyMG" } gun && gun.upgradeKey.NullOrEmpty())
            VehicleWeaponOrders.Adopt(Vehicle, gun, "RM_MGSHeavyMount");
    }

    public override void CompTick()
    {
        if (PlcControl.Offline(Vehicle))
        {
            Interceptor?.ClearTrack();
            return;
        }
        base.CompTick();
        if (Vehicle.Spawned) Interceptor?.InterceptTick();
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        foreach (var command in base.CompGetGizmosExtra()) yield return command;
        if (Vehicle.Faction != Faction.OfPlayer || PlcControl.Offline(Vehicle) || Interceptor is not { } gun) yield break;
        yield return gun.DefenseToggle();
        if (gun.ReloadCommand() is { } reload) yield return reload;
    }
}

// VF 1.7 resolves a saved upgrade by socket key alone. Multiple weapons sharing
// one socket would inherit the first node's aim offset and restrictions on load.
[HarmonyPatch(typeof(CompVehicleTurrets), "FindTurretReference")]
internal static class SavedRoofWeapon
{
    private static bool Prefix(CompVehicleTurrets __instance, VehicleTurret turret, ref VehicleTurret __result)
    {
        if (__instance is not (PerunMounts or RoofWeaponMounts) ||
            turret.key is not ("Upper" or "RM_ChemfuelRoofGun") || turret.upgradeKey.NullOrEmpty()) return true;
        var node = turret.vehicle.CompUpgradeTree.Props.def.GetNode(turret.upgradeKey);
        if (node?.upgrades == null) return true;
        foreach (var upgrade in node.upgrades)
            if (upgrade is TurretUpgrade { turrets: { } weapons })
                foreach (var weapon in weapons)
                    if (weapon.key == turret.key && weapon.def == turret.def)
                    {
                        __result = weapon;
                        return false;
                    }
        return true;
    }
}
