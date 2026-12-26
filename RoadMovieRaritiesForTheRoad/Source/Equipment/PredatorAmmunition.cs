using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.Sound;

namespace RoadMovie;

[DefOf]
internal static class PredatorAmmunition
{
    public static ThingDef RM_PredatorRocketRound;
    public static ThingDef RM_PredatorBomblet, RM_PredatorPressureWave;
    internal static IEnumerable<ThingDef> Rounds => DefDatabase<ThingDef>.AllDefsListForReading.Where(round =>
        round.projectileWhenLoaded?.thingClass is { } projectile && typeof(PredatorRocket).IsAssignableFrom(projectile));

    static PredatorAmmunition() => DefOfHelper.EnsureInitializedInCtor(typeof(PredatorAmmunition));
}

public sealed class PredatorAntiTankRocket : PredatorRocket
{
    public override int UpdateRateTicks => intendedTarget.HasThing ? 1 : base.UpdateRateTicks;

    protected override void TickInterval(int delta)
    {
        if (intendedTarget.Thing is { } target)
        {
            if (!target.Spawned || target.Map != Map || target is Pawn { Dead: true })
                usedTarget = intendedTarget = DestinationCell;
            else if (DestinationCell != target.Position)
                destination = target.Position.ToVector3Shifted();
        }
        base.TickInterval(delta);
    }

    protected override void Impact(Thing hitThing, bool blockedByShield = false)
    {
        if (!blockedByShield)
        {
            Thing target = hitThing ?? intendedTarget.Thing;
            if (target?.Spawned != true || target.Map != Map || !target.OccupiedRect().Contains(Position))
                target = (Thing)Position.GetFirstPawn(Map) ?? Position.GetEdifice(Map);
            if (target != null)
            {
                var hit = new DamageInfo(DamageDef, DamageAmount, ArmorPenetration, origin.AngleToFlat(destination),
                    launcher, weapon: equipmentDef ?? def, intendedTarget: intendedTarget.Thing);
                if (target is VehiclePawn vehicle) vehicle.statHandler.RegisterImpacter(hit, Position);
                var entry = new BattleLogEntry_RangedImpact(launcher, target, intendedTarget.Thing, equipmentDef, def, targetCoverDef);
                Find.BattleLog.Add(entry);
                target.TakeDamage(hit).AssociateWithLog(entry);
            }
            GenClamor.DoClamor(this, 12f, ClamorDefOf.Impact);
            FleckMaker.Static(Position, Map, FleckDefOf.ExplosionFlash, 2f);
            FleckMaker.ThrowMicroSparks(ExactPosition, Map);
            def.projectile.soundExplode.PlayOneShot(this);
        }
        Destroy();
    }
}

public sealed class PredatorClusterRocket : PredatorRocket
{
    private const float ReleaseDistance = 26f;
    private const float InnerScatterRadius = 5.8f;
    private const float ScatterRadius = 24f;
    private const int BombletCount = 12;
    private const int InnerBomblets = 5;
    private bool opened;
    private Graphic openGraphic;

    public override int UpdateRateTicks => opened ? base.UpdateRateTicks : 1;
    public override Material DrawMat => opened
        ? (openGraphic ??= GraphicDatabase.Get<Graphic_Single>("Things/Projectile/Predator/RocketOpen",
            ShaderDatabase.CutoutComplex, def.graphicData.drawSize, def.graphicData.color)).MatSingleFor(this)
        : base.DrawMat;

    protected override void TickInterval(int delta)
    {
        base.TickInterval(delta);
        if (!Spawned || opened || (destination - ExactPosition).MagnitudeHorizontalSquared() > ReleaseDistance * ReleaseDistance) return;
        opened = true;
        Vector3 release = Vector3.MoveTowards(destination.Yto0(), origin.Yto0(), ReleaseDistance);
        IntVec3 target = DestinationCell;
        var bomblet = PredatorAmmunition.RM_PredatorBomblet;
        var cells = GenRadial.RadialCellsAround(target, ScatterRadius, false).Where(c => c.InBounds(Map)).ToList();
        cells.Shuffle();
        var near = cells.Where(c => c.InHorDistOf(target, InnerScatterRadius)).Take(InnerBomblets).ToList();
        var far = cells.Where(c => !c.InHorDistOf(target, InnerScatterRadius)).Take(BombletCount - near.Count);
        foreach (IntVec3 cell in near.Concat(far))
        {
            var piece = (PredatorBomblet)GenSpawn.Spawn(bomblet, release.ToIntVec3(), Map);
            piece.Release(launcher, release, DrawPos.Yto0(), cell);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref opened, "predatorCassetteOpened");
    }
}

public sealed class PredatorThermobaricRocket : PredatorRocket
{
    private const int WaveInterval = 20;

    protected override void Explode()
    {
        int impactTick = Find.TickManager.TicksGame;
        for (int i = 1; i < 3; i++)
        {
            var wave = (PredatorPressureWave)GenSpawn.Spawn(PredatorAmmunition.RM_PredatorPressureWave, Position, Map);
            wave.Arm(this, origin, equipment, impactTick + i * WaveInterval);
        }
        base.Explode();
    }
}

public sealed class PredatorPressureWave : Projectile_Explosive
{
    private int detonationTick;

    public override int UpdateRateTicks => 1;

    internal void Arm(Projectile source, Vector3 flightOrigin, Thing weapon, int dueTick)
    {
        landed = true;
        launcher = source.Launcher;
        equipment = weapon;
        equipmentDef = source.EquipmentDef;
        intendedTarget = source.intendedTarget;
        origin = flightOrigin;
        destination = Position.ToVector3Shifted();
        detonationTick = dueTick;
    }

    protected override void TickInterval(int delta)
    {
        if (Find.TickManager.TicksGame >= detonationTick) Explode();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref detonationTick, "predatorPressureWaveTick");
    }
}

public sealed class PredatorBomblet : Projectile_Explosive
{
    private Vector3 releaseOffset;
    public override Vector3 DrawPos => ExactPosition + releaseOffset * (1f - DistanceCoveredFraction);
    public override Quaternion ExactRotation => Quaternion.LookRotation((destination - origin - releaseOffset).Yto0());

    internal void Release(Thing source, Vector3 ground, Vector3 visible, IntVec3 cell)
    {
        releaseOffset = visible - ground;
        Launch(source, ground, cell, cell, ProjectileHitFlags.IntendedTarget);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref releaseOffset, "predatorBombletOffset");
    }
}
