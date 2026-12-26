using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

public sealed partial class RotaryFrameTurret
{
    private const int LiftFrames = 10;
    private const int TicksPerStep = 3;
    private const int LiftDuration = LiftFrames * TicksPerStep;
    private const float AirRotationFactor = 1.25f;
    private const float ScanDegreesPerTick = .5f * AirRotationFactor;
    private const int AirBurstPause = 30;
    private bool airDefense;
    private int liftTicks;
    private int airBurstShots;
    private int airBurstResetTick;

    private int AirBurstSize => def.HasModExtension<CETurretDataDefModExtension>() ? 10 : 5;

    // Measured in the pitched Blender pass, relative to the main bearing.
    protected override Vector3 LaunchOffset => Vector3.forward * 2.04448f;
    protected override ThingDef TracerArt => def.projectile;
    protected override int Chance => 30;
    protected override float InterceptRange => 78f;
    protected override float TrackingRange => 98f;
    protected override float TrackingSpeed => def.rotationSpeed * AirRotationFactor;
    internal bool GroundBlocked => airDefense || liftTicks > 0;
    internal bool HasRadar => vehicle.CompVehicleTurrets is PerunMounts { Housing: { Radar: true } };

    internal Command_Toggle AirDefenseToggle() => new()
    {
        defaultLabel = "RM_AxeAirDefense".Translate(),
        defaultDesc = "RM_AxeAirDefenseTip".Translate(shellCount, def.magazineCapacity, InterceptRange, Chance,
            AirBurstSize, TrackingRange),
        icon = ContentFinder<Texture2D>.Get("Things/Vehicles/FieldEquipment/RimTank/Turrets/Radar"),
        isActive = () => airDefense,
        toggleAction = () => SetAirDefense(!airDefense)
    };

    private void SetAirDefense(bool enabled)
    {
        if (enabled == airDefense || enabled && !HasRadar) return;
        if (TurretTargeter.Turret == this) TurretTargeter.Instance.StopTargeting(false);
        if (queuedToFire)
            vehicle.CompVehicleTurrets.DequeueTurret(new CompVehicleTurrets.TurretData { turret = this });
        SetTarget(LocalTargetInfo.Invalid);
        TurretRotationTargeted = TurretRotation;
        ClearTrack();
        StopFiringSound();
        lastShotTick = -1;
        airDefense = enabled;
        StartTicking();
    }

    internal void RefreshRadar()
    {
        if (!HasRadar) SetAirDefense(false);
        if (GroundBlocked) StartTicking();
    }

    private bool TickLift()
    {
        if (airDefense && !HasRadar) SetAirDefense(false);
        liftTicks = Mathf.Clamp(liftTicks + (airDefense ? 1 : -1), 0, LiftDuration);
        if (airDefense && liftTicks == LiftDuration)
        {
            bool operational = vehicle.CompVehicleTurrets is PerunMounts { Housing.ComponentDisabled: false } &&
                !TurretDisabled && !vehicle.stances.stunner.Stunned;
            int tick = Find.TickManager.TicksGame;
            if (tick >= airBurstResetTick) airBurstShots = 0;
            InterceptTick(operational, canFire: airBurstShots < AirBurstSize);
            // Keep the native VF bearing as the scan phase, including across saves.
            if (operational && !TrackingThreat && !SpinningAt(tick))
                TurretRotation = TurretRotationTargeted = TurretRotation + ScanDegreesPerTick;
        }
        return GroundBlocked;
    }

    protected override void AfterIntercept(Vector3 muzzle)
    {
        // A short burst ends when the barrels stop spinning. A full burst always gets its pause.
        airBurstShots++;
        airBurstResetTick = Find.TickManager.TicksGame +
            (airBurstShots >= AirBurstSize ? AirBurstPause : SpinFrames * TicksPerFrame);
        // VF normally spawns these after PostTurretFire. Use the raised sprite's tip
        // and keep the smoke animation's random draws local to the effect.
        using (Rand.Block(vehicle.thingIDNumber ^ Find.TickManager.TicksGame))
            InitTurretMotes(muzzle);
    }

    protected override void ScanForTarget()
    {
        if (!GroundBlocked) base.ScanForTarget();
    }

    public override void SetTarget(LocalTargetInfo target)
    {
        if (!GroundBlocked || !target.IsValid) base.SetTarget(target);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        ExposeTrack();
        Scribe_Values.Look(ref airDefense, "axeAirDefense");
        Scribe_Values.Look(ref liftTicks, "axeLiftTicks");
        Scribe_Values.Look(ref airBurstShots, "axeAirBurstShots");
        Scribe_Values.Look(ref airBurstResetTick, "axeAirBurstResetTick");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            liftTicks = Mathf.Clamp(liftTicks, 0, LiftDuration);
    }
}
