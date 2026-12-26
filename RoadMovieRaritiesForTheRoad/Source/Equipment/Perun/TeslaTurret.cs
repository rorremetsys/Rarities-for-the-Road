using System.Collections.Generic;
using RimWorld;
using RoadMovie;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

public sealed class TeslaPulse : DefModExtension
{
    public float arcRadius;
    public float arcChance;
    public int arcDamage;
    public int stunTicks;
    public int arcStunTicks;
    public float shotCost;
    public float drivingReserve;
    public float lightningEnergy;
    public int stormCapacity;
    public float stormMultiplier;

    public override IEnumerable<string> ConfigErrors()
    {
        if (arcRadius <= 0f || arcChance is < 0f or > 1f || arcDamage <= 0 || stunTicks <= 0 || arcStunTicks <= 0)
            yield return "Tesla pulse requires positive radius, damage and stun durations, and a probability from 0 to 1.";
        if (shotCost <= 0f || drivingReserve is < 0f or >= 1f || lightningEnergy <= 0f ||
            stormCapacity < 1 || stormMultiplier <= 1f)
            yield return "Tesla requires a positive cost and capacity, a driving reserve below 100% and a storm multiplier above one.";
    }
}

public sealed class TeslaTurret : PredatorAimedTurret
{
    public TeslaTurret() { }
    public TeslaTurret(VehiclePawn vehicle) : base(vehicle) { }
    public TeslaTurret(VehiclePawn vehicle, TeslaTurret reference) : base(vehicle, reference) { }

    private PerunHousing Housing => (vehicle?.CompVehicleTurrets as PerunMounts)?.Housing;
    internal bool CanUseStorm => Housing?.Collector == true;
    internal TeslaPulse Pulse => def.GetModExtension<TeslaPulse>();
    public int StormCharges => Housing?.stormCharges ?? 0;
    public bool StormMode => currentFireMode == 1;
    internal bool HasEnergy => StormMode ? CanUseStorm && StormCharges > 0 :
        Housing != null && vehicle.CompFueledTravel is { Props.ElectricPowered: true } battery &&
        battery.Fuel >= battery.FuelCapacity * Pulse.drivingReserve + Pulse.shotCost;

    // The two selectable energy bars replace the stock fire-mode button.
    public override IEnumerable<SubGizmo> SubGizmos
    {
        get { if (autoTargeting) yield return SubGizmo_AutoTarget(this); }
    }

    public void SelectStormMode(bool storm)
    {
        if (storm == StormMode || storm && !CanUseStorm) return;
        if (queuedToFire)
            vehicle.CompVehicleTurrets.DequeueTurret(new CompVehicleTurrets.TurretData { turret = this });
        SetTarget(LocalTargetInfo.Invalid);
        CurrentFireMode = def.fireModes[storm ? 1 : 0];
    }

    public override void RegisterEvents()
    {
        base.RegisterEvents();
        targeting = TargetLock.None;
        this.RemoveEvent(VehicleTurretEventDefOf.ShotFired, ConsumeChamberedShot);
        shellCount = 0;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        VehicleTurretState.ExposeAim(this, "teslaWarmup", "teslaLocked");
    }

    public override bool Tick()
    {
        // Clear a stale lock before VF tries to align with a despawned pawn.
        if ((targetInfo.IsValid || TargetLocked) &&
            (TurretDisabled || !targetInfo.IsValid || targetInfo.HasThing && targetInfo.Thing.Map != vehicle.Map))
            SetTarget(LocalTargetInfo.Invalid);
        return base.Tick();
    }

    public override void ResetPrefireTimer()
    {
        if (TargetLocked && targetInfo.IsValid && VehicleTurretAim.Track(this)) base.ResetPrefireTimer();
    }

    protected override bool TurretTargeterTick()
    {
        if (targetInfo.IsValid && StormMode && !InRange(targetInfo)) SetTarget(LocalTargetInfo.Invalid);
        return !VehicleTurretAim.Track(this) || base.TurretTargeterTick();
    }

    protected override void Draw()
    {
        base.Draw();
        if (!vehicle.Spawned || VehicleTurretState.DrawPlane(this) is not { draw: true } plane) return;
        bool focusing = TargetLocked && targetInfo.IsValid && ReadyToFire && WarmupTicks > 0;
        if (!focusing || !VehicleTurretAim.Facing(this, AimPoint)) return;

        float progress = Mathf.Clamp01(1f - PrefireTickCount / (float)WarmupTicks);
        TeslaGraphics.Focus(plane, AimPoint, progress, StormMode);
    }

    private Vector3 AimPoint => targetInfo.Thing?.DrawPos ?? targetInfo.CenterVector3;

    public override void FireTurret()
    {
        if (!vehicle.Spawned || TurretDisabled || !ValidateShot())
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }

        var pulse = Pulse;
        // VF resolves the queue before the turret tick. Check and pay at commit,
        // so cancellation, a lost target and a saved warm-up are all free.
        if (!HasEnergy || !InRange(targetInfo) || !VehicleTurretAim.Facing(this, AimPoint))
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }
        bool charged = StormMode;
        float multiplier = charged ? pulse.stormMultiplier : 1f;
        if (charged) Housing.stormCharges--;
        else vehicle.CompFueledTravel.ConsumeFuel(pulse.shotCost);
        var map = vehicle.Map;
        var primary = targetInfo.Thing;
        var impact = AimPoint;
        var origin = TurretLocation + (Vector3.forward * def.projectileOffset).RotatedBy(TurretRotation);
        var arcs = new List<Pawn>();
        // Collect first. A fatal hit can remove a pawn from the map's live list.
        if (!charged && primary != null)
        {
            var center = primary.Position;
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == primary || pawn == vehicle || pawn.Dead || pawn.Downed || pawn.IsPrisoner ||
                    !pawn.Position.InHorDistOf(center, pulse.arcRadius) || !pawn.HostileTo(vehicle) ||
                    !GenSight.LineOfSight(center, pawn.Position, map, skipFirstCell: true)) continue;
                if (Rand.Chance(pulse.arcChance)) arcs.Add(pawn);
            }
        }

        // Instant discharge. VF still owns the queue, cooldown, sound and shot events.
        EventRegistry[VehicleTurretEventDefOf.ShotFired].ExecuteEvents();
        PostTurretFire();
        var effects = map.GetComponent<TeslaEffects>();
        effects.Flash(origin, impact, true, charged);
        if (charged)
        {
            StormImpact.Apply(this, map, impact, primary, origin, multiplier);
            return;
        }
        if (primary == null) return;
        TeslaDamage.Apply(this, primary, Mathf.RoundToInt(ProjectileDef.projectile.GetDamageAmount(null) * multiplier), pulse.stunTicks, origin);
        foreach (Pawn pawn in arcs)
        {
            if (pawn.Map != map || pawn.Dead) continue;
            effects.Flash(impact, pawn.DrawPos, false);
            TeslaDamage.Apply(this, pawn, Mathf.RoundToInt(pulse.arcDamage * multiplier), pulse.arcStunTicks, impact);
        }
    }
}
