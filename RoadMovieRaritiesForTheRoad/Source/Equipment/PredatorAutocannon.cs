using RoadMovie.Lighting;
using Vehicles;
using Verse;
using UnityEngine;

namespace RoadMovie;

public abstract class PredatorAimedTurret : VehicleTurret
{
    private PredatorTurretRest rest;

    protected PredatorAimedTurret() { }
    protected PredatorAimedTurret(VehiclePawn vehicle) : base(vehicle) { }
    protected PredatorAimedTurret(VehiclePawn vehicle, PredatorAimedTurret reference) : base(vehicle, reference) { }

    private PredatorRail rail;
    internal PredatorRail Rail => this is PredatorAutocannon or PredatorPlasmaLance ? rail ??= new(this) : null;
    private bool GroundBlocked => rail?.GroundBlocked == true;

    protected override bool TurretRotationTick() => GroundBlocked ? rail.Tick() : rest.Rotate(this) ?? base.TurretRotationTick();

    protected override bool TurretTargeterTick() => !GroundBlocked && base.TurretTargeterTick();

    protected override void ScanForTarget()
    {
        if (!GroundBlocked) base.ScanForTarget();
    }

    protected override void Draw()
    {
        if (rail?.Draw() != true) base.Draw();
    }

    public override void OnDestroy()
    {
        rail?.Dispose();
        base.OnDestroy();
    }

    public override void SetTarget(LocalTargetInfo target)
    {
        if (GroundBlocked && target.IsValid) return;
        rest.OnOrder(this, target);
        base.SetTarget(target);
    }

    protected bool ValidateShot()
    {
        if (!GroundBlocked && targetInfo.IsValid && (!targetInfo.HasThing || targetInfo.Thing.Map == vehicle.Map) &&
            !CheckTargetInvalid() && TargetingHelper.TargetMeetsRequirements(this, targetInfo, out _))
            return true;

        SetTarget(LocalTargetInfo.Invalid);
        return false;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        rest.ExposeData();
        Rail?.ExposeData();
    }
}

public abstract class PredatorAlternatingTurret : PredatorAimedTurret
{
    private bool rightBarrelNext;
    protected bool RightBarrelNext => rightBarrelNext;

    protected PredatorAlternatingTurret() { }
    protected PredatorAlternatingTurret(VehiclePawn vehicle) : base(vehicle) { }
    protected PredatorAlternatingTurret(VehiclePawn vehicle, PredatorAlternatingTurret reference) : base(vehicle, reference) { }

    public override void FireTurret()
    {
        if (!ValidateShot()) return;
        CurrentTurretFiring = rightBarrelNext ? 1 : 0;
        base.FireTurret();
    }

    public override void PostTurretFire()
    {
        // Advance only after VF actually launches a round. A partial reload
        // can change the parity of the ammo count without firing either barrel.
        rightBarrelNext = !rightBarrelNext;
        base.PostTurretFire();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref rightBarrelNext, "predatorRightBarrelNext");
    }
}

public sealed class PredatorAutocannon : PredatorAlternatingTurret
{
    internal const float RaisedTip = 163f;
    internal bool RightNext => RightBarrelNext;
    // Same intensity curve as Source/dorsal_flash.py, one sample per game tick.
    private static readonly float[] FlashPower = [.90f, 1f, .74f, .87f, .50f, .24f];
    private static readonly Material[,] Flashes = new Material[2, FlashPower.Length];
    private int flashTick = -1;
    private int flashSide;
    private int cadencePhase;

    public PredatorAutocannon() { }
    public PredatorAutocannon(VehiclePawn vehicle) : base(vehicle) { }
    public PredatorAutocannon(VehiclePawn vehicle, PredatorAutocannon reference) : base(vehicle, reference) { }

    // At 60 ticks/s three CE launches span five ticks (2, 2, 1).
    private bool RapidFire => CurrentFireMode.ticksBetweenShots == 1 &&
        def.projectile?.defName == "RM_Tracer30mmCE_AP";

    public override void PostTurretFire()
    {
        if (RapidFire) cadencePhase = (cadencePhase + 1) % 3;
        // Read the side before the alternating mount advances to the next sprite.
        flashSide = RightBarrelNext ? 1 : 0;
        flashTick = Find.TickManager.TicksGame;
        base.PostTurretFire();
    }

    internal bool ShortInterval => cadencePhase == 0 && RapidFire;

    public override void InitTurretMotes(Vector3 loc)
    {
        base.InitTurretMotes(loc);
        // VF supplies the actual launch position, including the firing side.
        vehicle.Map?.GetComponent<TracerLights>().Flash(vehicle, loc.ToIntVec3(), FlashPower);
    }

    protected override void Draw()
    {
        base.Draw();
        if (flashTick < 0 || vehicle is not { Spawned: true }) return;
        int frame = Find.TickManager.TicksGame - flashTick;
        if (frame < 0 || frame >= FlashPower.Length || VehicleTurretState.DrawPlane(this) is not { draw: true } plane) return;

        ref Material flash = ref Flashes[flashSide, frame];
        flash ??= MaterialPool.MatFrom($"Things/Projectile/Predator/DorsalFlash/{flashSide}_{frame}",
            ShaderDatabase.TransparentPostLight);
        // Local pixels of the 480 px Dorsal sprite. The overlay covers rows -67 through 92.
        float pixel = Graphic.drawSize.x / 480f;
        if (Rail.GroundBlocked && !Rail.Raised) return;
        var offset = new Vector3(flashSide == 0 ? -20f : 20f, 0f, Rail.Raised ? RaisedTip : 227f);
        Vector3 center = plane.position + Rail.SlideOffset + plane.quaternion * (offset * pixel) + Vector3.up * .003f;
        var transform = Matrix4x4.TRS(center, plane.quaternion, Vector3.one * (160f * pixel));
        Graphics.DrawMesh(MeshPool.plane10, transform, flash, 0);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref cadencePhase, "predatorCadencePhase");
        if (Scribe.mode == LoadSaveMode.LoadingVars && key == PredatorTurretUpgrade.DorsalTurretKey && string.IsNullOrEmpty(upgradeKey))
            upgradeKey = PredatorTurretUpgrade.DorsalUpgradeKey;
    }
}

public sealed class PredatorBowMachineGun : PredatorAlternatingTurret
{
    public PredatorBowMachineGun() { }
    public PredatorBowMachineGun(VehiclePawn vehicle) : base(vehicle) { }
    public PredatorBowMachineGun(VehiclePawn vehicle, PredatorBowMachineGun reference) : base(vehicle, reference) { }
}
