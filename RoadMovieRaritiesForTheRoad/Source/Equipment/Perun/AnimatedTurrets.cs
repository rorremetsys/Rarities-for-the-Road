using System;
using RoadMovie;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.Sound;

namespace RimTankSprites;

public abstract class FramedTurret : VehicleTurret
{
    private Material[] frames;

    protected FramedTurret() { }
    protected FramedTurret(VehiclePawn vehicle) : base(vehicle) { }
    protected FramedTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    protected virtual string FramePath => null;
    protected virtual string FrameName(int index) => $"{FramePath}{index:00}";
    protected virtual int FrameCount => 0;
    protected virtual int FrameIndex => 0;

    public override Material Material => frames == null ? base.Material : frames[FrameIndex];

    public override void ResolveGraphics(PatternData patternData, bool forceRegen = false)
    {
        base.ResolveGraphics(patternData, forceRegen);
        if (FrameCount == 0 || NoGraphic || (frames != null && !forceRegen)) return;

        ReleaseFrames();
        var baseMaterial = base.Material;
        string path = GraphicData.texPath;
        string folder = path[..(path.LastIndexOf('/') + 1)];
        frames = new Material[FrameCount];
        for (int i = 0; i < frames.Length; i++)
        {
            string framePath = folder + FrameName(i);
            var material = new Material(baseMaterial);
            material.mainTexture = ContentFinder<Texture2D>.Get(framePath);
            material.SetTexture("_MaskTex", ContentFinder<Texture2D>.Get(framePath + "_m"));
            frames[i] = material;
        }
    }

    public override void OnDestroy()
    {
        ReleaseFrames();
        base.OnDestroy();
    }

    private void ReleaseFrames()
    {
        if (frames == null) return;
        foreach (var frame in frames) UnityEngine.Object.Destroy(frame);
        frames = null;
    }
}

public sealed partial class RotaryFrameTurret : InterceptorTurret
{
    private const int TicksPerFrame = 2;
    private int firstShotTick;
    private int lastShotTick = -1;
    private Sustainer firingSound;

    public RotaryFrameTurret() { }
    public RotaryFrameTurret(VehiclePawn vehicle) : base(vehicle) { }
    public RotaryFrameTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    private const int SpinFrames = 6;
    protected override string FrameName(int index) => index < SpinFrames ?
        $"RotaryFrames/Spin{index:00}" : $"RotaryFrames/Lift{index - SpinFrames:00}";
    protected override int FrameCount => SpinFrames * 2 + LiftFrames - 1;
    protected override int FrameIndex
    {
        get
        {
            int tick = Find.TickManager?.TicksGame ?? 0;
            int spin = SpinningAt(tick) ? (tick - firstShotTick) / TicksPerFrame % SpinFrames : 0;
            if (liftTicks == 0) return spin;
            int lift = (liftTicks + TicksPerStep - 1) / TicksPerStep;
            return SpinFrames + lift - 1 + (liftTicks == LiftDuration ? spin : 0);
        }
    }

    public override void ResetPrefireTimer()
    {
        if (TargetLocked && targetInfo.IsValid && VehicleTurretAim.Track(this)) base.ResetPrefireTimer();
    }

    protected override bool TurretTargeterTick() => !GroundBlocked && (!VehicleTurretAim.Track(this) || base.TurretTargeterTick());

    public override void FireTurret()
    {
        if (!GroundBlocked && targetInfo.IsValid && (!targetInfo.HasThing || targetInfo.Thing.Map == vehicle.Map) && VehicleTurretAim.Track(this))
            base.FireTurret();
    }

    public override void RegisterEvents()
    {
        base.RegisterEvents();
        this.AddEvent(VehicleTurretEventDefOf.Dequeued, StopFiringSound);
    }

    public override void PostTurretFire()
    {
        base.PostTurretFire();
        int tick = Find.TickManager.TicksGame;
        if (!SpinningAt(tick)) firstShotTick = tick;
        lastShotTick = tick;

        if (firingSound is not { Ended: false } &&
            def.GetModExtension<RotaryBurstAudio>()?.sound is { } sound && vehicle.Spawned)
            firingSound = sound.TrySpawnSustainer(SoundInfo.InMap(new TargetInfo(vehicle), MaintenanceType.PerTick));
    }

    public override bool Tick()
    {
        bool ticking = base.Tick();
        if (GroundBlocked) ticking |= TickLift();
        if (firingSound == null) return ticking;

        if (vehicle.Spawned && (queuedToFire || airDefense && SpinningAt(Find.TickManager.TicksGame)) && firingSound is { Ended: false })
        {
            firingSound.Maintain();
            return true;
        }

        StopFiringSound();
        return ticking;
    }

    public override void OnDestroy()
    {
        StopFiringSound();
        base.OnDestroy();
    }

    private void StopFiringSound()
    {
        if (firingSound is { Ended: false }) firingSound.End();
        firingSound = null;
    }

    private bool SpinningAt(int tick) => lastShotTick >= 0 && tick >= lastShotTick &&
        tick - lastShotTick < Math.Max(SpinFrames * TicksPerFrame, CurrentFireMode.ticksBetweenShots + 1);
}

public sealed class RotaryBurstAudio : DefModExtension
{
    public SoundDef sound;
}
