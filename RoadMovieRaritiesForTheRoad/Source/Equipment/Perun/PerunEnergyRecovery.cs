using System;
using HarmonyLib;
using RimWorld;
using RoadMovie.Integrations;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

// Both VF damage paths converge here. Run once before CE can replace the component damage pass.
[HarmonyPatch(typeof(VehicleStatHandler), nameof(VehicleStatHandler.ApplyDamage))]
internal static class PerunEnergyRecovery
{
    private const float RecoveryFraction = 0.25f;
    private const float DamagePerUnit = 10f;

    [HarmonyPriority(Priority.First)]
    private static void Prefix(VehicleStatHandler __instance, VehiclePawn ___vehicle, ref DamageInfo dinfo)
    {
        if (___vehicle.def is not PerunVehicleDef || ___vehicle.Dead || ___vehicle.Destroyed || PlcControl.Offline(___vehicle) ||
            dinfo.Instigator == ___vehicle || dinfo.Amount <= 0f || !dinfo.Def.harmsHealth || !IsEnergy(dinfo) ||
            ___vehicle.CompFueledTravel is not TeslaBattery battery ||
            __instance.GetComponent("TractionBattery") is not { Health: > 0f }) return;

        float before = battery.Fuel;
        float absorbable = dinfo.Amount * RecoveryFraction;
        float available = absorbable / DamagePerUnit;
        float recovered = Mathf.Min(available, battery.FuelCapacity - before);
        if (recovered > 0f) battery.Refuel(recovered);

        if (recovered < available && ___vehicle.CompVehicleTurrets is PerunMounts
            { Housing: { Collector: true, ComponentDisabled: false } coil })
        {
            coil.Dissipate();
            dinfo.SetAmount(dinfo.Amount - absorbable);
            return;
        }

        float stored = battery.Fuel - before;
        if (stored > 0f) dinfo.SetAmount(dinfo.Amount - Mathf.Min(absorbable, stored * DamagePerUnit));
    }

    private static bool IsEnergy(DamageInfo hit)
    {
        if (hit.Def.defName is "RM_TeslaBurn" or "RM_PredatorPlasma" or "RM_PredatorPlasmaHeat" or
            "ElectricalBurn" or "Beam" or "BeamBypassShields") return true;
        if (hit.Def != DamageDefOf.Bullet || hit.Weapon == null) return false;

        // Vanilla reports the gun, CE reports the projectile. Ignore secondary EMP and fire damage.
        string name = hit.Weapon.defName;
        return name is "Gun_ChargeRifle" or "Gun_ChargeRifle_Unique" or "Gun_ChargeLance" or
            "Gun_ChargeLance_Unique" or "Gun_ChargeBlasterHeavy" or "Gun_ChargeBlasterTurret" or
            "Gun_ChargeBlasterHeavyTurret" or "Bullet_ChargeRifle" or "Bullet_ChargeLance" or
            "Bullet_ChargeBlasterHeavy" ||
            (hit.Weapon.projectile != null && name.StartsWith("Bullet_", StringComparison.Ordinal) &&
                name.Contains("Charged", StringComparison.Ordinal));
    }
}
