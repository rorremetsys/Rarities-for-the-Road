using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

internal static class TeslaDamage
{
    private static readonly Action<VehicleStatHandler, bool> SetVehicleStunOverride =
        AccessTools.PropertySetter(typeof(VehicleStatHandler), nameof(VehicleStatHandler.OverrideStunPatch))
            .CreateDelegate<Action<VehicleStatHandler, bool>>();

    internal static void Apply(TeslaTurret gun, Thing target, float amount, int stunTicks, Vector3 origin,
        BodyPartRecord stormCore = null)
    {
        var projectile = gun.ProjectileDef.projectile;
        var map = gun.vehicle.Map;
        if (target.Map != map || target.Destroyed) return;
        var pawn = target as Pawn;
        bool water = false;
        foreach (var cell in target.OccupiedRect())
        {
            if (!cell.InBounds(map) || !cell.GetTerrain(map).IsWater) continue;
            water = true;
            break;
        }
        float damage = water ? amount * 1.5f : amount;
        float penetration = projectile.GetArmorPenetration();
        if (stormCore != null)
        {
            damage *= 1.5f;
            penetration = Mathf.Max(penetration, 2f);
        }
        target.TakeDamage(new DamageInfo(projectile.damageDef, damage, penetration,
            (target.DrawPos - origin).AngleFlat(), gun.vehicle, hitPart: stormCore, weapon: gun.ProjectileDef, intendedTarget: target));
        if (target.Map != map || pawn?.Dead == true) return;
        var handler = pawn?.stances?.stunner ?? target.TryGetComp<CompStunnable>()?.StunHandler;
        if (target is VehiclePawn vehicle)
        {
            // VF permits an external stun only while this vehicle's EMP override is active.
            bool previous = vehicle.statHandler.OverrideStunPatch;
            SetVehicleStunOverride(vehicle.statHandler, true);
            try
            {
                handler.StunFor(stunTicks, gun.vehicle, false);
            }
            finally
            {
                SetVehicleStunOverride(vehicle.statHandler, previous);
            }
        }
        else handler?.StunFor(stunTicks, gun.vehicle, false);
        if (target is Building_Turret tower && tower.AttackVerb is { state: VerbState.Bursting } burst)
            burst.Reset();
        if (target is VehiclePawn or Building_Turret)
            map.GetComponent<TeslaEffects>().DisableWeapons(target, stunTicks);
    }
}
