using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimTankSprites;

internal static class StormImpact
{
    internal const float Radius = 8f;
    internal const int StunTicks = 30 * 60;
    internal static void Apply(TeslaTurret gun, Map map, Vector3 impact, Thing primary, Vector3 origin, float multiplier)
    {
        var center = impact.ToIntVec3();
        var targets = new HashSet<Thing>();
        foreach (var cell in GenRadial.RadialCellsAround(center, Radius, true))
        {
            if (!cell.InBounds(map)) continue;
            foreach (var thing in cell.GetThingList(map))
                if (thing is Pawn { Dead: false } or Building { def: { useHitPoints: true } }) targets.Add(thing);
        }
        if (primary != null) targets.Add(primary);

        float amount = gun.ProjectileDef.projectile.GetDamageAmount(null) * multiplier;
        foreach (var target in targets)
        {
            // Conduct the surge through a mechanoid's chassis. Keep the normal
            // injury roll for vehicles and other targets caught in the blast.
            var core = target is Pawn { RaceProps.IsMechanoid: true } mech and not Vehicles.VehiclePawn
                ? mech.RaceProps.body.corePart : null;
            TeslaDamage.Apply(gun, target, amount, StunTicks, origin, core);
        }
    }
}
