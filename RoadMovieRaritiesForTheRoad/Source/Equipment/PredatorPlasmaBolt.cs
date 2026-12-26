using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RoadMovie;

public sealed class PredatorPlasmaBolt : Bullet
{
    // A fast projectile can finish its flight in one off-camera update at the native 15-tick rate.
    public override int UpdateRateTicks => 1;

    protected override void Impact(Thing hitThing, bool blockedByShield = false)
    {
        Map map = Map;
        IntVec3 cell = hitThing?.OccupiedRect().ClosestCellTo(ExactPosition.ToIntVec3()) ?? Position;
        base.Impact(hitThing, blockedByShield);
        if (blockedByShield || map == null || !cell.InBounds(map)) return;

        var props = def.projectile;
        List<Thing> ignored = hitThing is Pawn { Dead: true, Corpse: { } corpse } ? [corpse] : null;
        GenExplosion.DoExplosion(cell, map, props.explosionRadius, PredatorPlasmaDefs.RM_PredatorPlasmaHeat,
            Launcher, weapon: EquipmentDef, projectile: def, intendedTarget: intendedTarget.Thing,
            chanceToStartFire: props.explosionChanceToStartFire, damageFalloff: props.explosionDamageFalloff,
            ignoredThings: ignored);
    }
}

public sealed class PredatorPlasmaHeatDamage : DamageWorker_Flame
{
    public override DamageResult Apply(DamageInfo dinfo, Thing victim)
    {
        var result = base.Apply(dinfo, victim);
        if (result.wounded && victim is Pawn { Spawned: true, Dead: false })
            victim.TryAttachFire(.45f, dinfo.Instigator);
        return result;
    }
}
