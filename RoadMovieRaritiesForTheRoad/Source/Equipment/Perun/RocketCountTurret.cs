using RimWorld;
using RoadMovie;
using RoadMovie.Integrations;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

public abstract class InterceptorTurret : FramedTurret
{
    private AirTrack track;

    protected override bool TurretRotationTick() => track.Active || base.TurretRotationTick();

    protected InterceptorTurret() { }
    protected InterceptorTurret(VehiclePawn vehicle) : base(vehicle) { }
    protected InterceptorTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    protected abstract Vector3 LaunchOffset { get; }
    protected abstract int Chance { get; }
    protected virtual float InterceptRange => MaxRange;
    protected virtual float TrackingRange => InterceptRange;
    protected virtual float TrackingSpeed => def.rotationSpeed;
    protected virtual bool Tracer => true;
    protected virtual ThingDef TracerArt => null;
    protected bool TrackingThreat => track.Active;

    internal void ClearTrack() => track.Clear();

    protected void ExposeTrack() => track.ExposeTrack();

    protected void InterceptTick(bool enabled, bool canFire = true)
    {
        if (track.TryIntercept(this, enabled, canFire, TurretLocation, TrackingRange, InterceptRange,
            TrackingSpeed, LaunchOffset, Tracer, Chance, TracerArt, out var muzzle))
            AfterIntercept(muzzle);
    }

    protected virtual void AfterIntercept(Vector3 muzzle) => ActivateBurstTimer();

    internal Command_Action ReloadCommand()
    {
        if (ExternalReload.Required(this))
            return new Command_Action
            {
                defaultLabel = "RM_PerunInterceptReload".Translate(shellCount, def.magazineCapacity),
                defaultDesc = "RM_OutsideReload".Translate(savedAmmoType?.label ?? "RM_AnyVehicleAmmo".Translate().ToString()),
                icon = ContentFinder<Texture2D>.Get("UI/Gizmos/Reload"),
                action = () => ExternalReload.SelectAmmo(this)
            };
        if (shellCount >= def.magazineCapacity) return null;
        var reload = new Command_Action
        {
            defaultLabel = "RM_PerunInterceptReload".Translate(shellCount, def.magazineCapacity),
            defaultDesc = (this is RotaryFrameTurret ? "RM_AxeReload" : Tracer ? "RM_PerunQuadReload" : "RM_PerunInterceptReloadTooltip").Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Gizmos/Reload"),
            action = () => Reload(FindAmmo())
        };
        if (TurretDisabled || ReloadTicks > 0 || FindAmmo() == null)
            reload.Disable("RM_PerunInterceptReloadUnavailable".Translate());
        return reload;
    }

    private ThingDef FindAmmo()
    {
        foreach (var stack in vehicle.inventory.innerContainer)
            if (ContainsAmmoDefOrShell(stack.def)) return stack.def;
        return null;
    }
}

public abstract class DefenseTurret : InterceptorTurret
{
    private bool defenseEnabled = true;

    protected DefenseTurret() { }
    protected DefenseTurret(VehiclePawn vehicle) : base(vehicle) { }
    protected DefenseTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    private bool Radar => attachedTo is PerunHousing { Radar: true };
    protected override int Chance => Tracer ? (Radar ? 30 : 15) : (Radar ? 80 : 60);

    // A fixed cab mount has no parent. A turret-mounted weapon needs its parent back after a refit.
    private bool Mounted => parentKey.NullOrEmpty() || attachedTo != null;

    internal void InterceptTick() => InterceptTick(defenseEnabled && Mounted);

    internal Command_Toggle DefenseToggle() => new()
    {
        defaultLabel = "RM_PerunInterceptLabel".Translate(),
        defaultDesc = !Mounted ? "RM_PerunNeedsMainMount".Translate() :
            "RM_PerunInterceptTooltip".Translate(shellCount, def.magazineCapacity, MaxRange, Chance),
        icon = GizmoIcon,
        isActive = () => defenseEnabled,
        toggleAction = () => defenseEnabled = !defenseEnabled
    };

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref defenseEnabled, "interceptionEnabled", true);
    }
}

public sealed class RocketCountTurret : DefenseTurret
{
    protected override bool Tracer => false;
    private static readonly float[] TubeColumns = [-.129f, .335f, -.275f, .482f];

    public RocketCountTurret() { }
    public RocketCountTurret(VehiclePawn vehicle) : base(vehicle) { }
    public RocketCountTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    protected override string FramePath => "RocketCounts/Ammo";
    protected override int FrameCount => 17;
    protected override int FrameIndex => Mathf.Clamp(shellCount, 0, FrameCount - 1);

    protected override Vector3 LaunchOffset
    {
        get
        {
            // The next sprite empties this exact chamber.
            int spent = def.magazineCapacity - Mathf.Clamp(shellCount, 1, FrameCount - 1);
            return new Vector3(TubeColumns[spent % 4], 0, .199f - .078f * (spent / 4));
        }
    }
}

public sealed class QuadTurret : DefenseTurret
{
    // Four openings on the original 224 px upper turret, measured from its pivot.
    private static readonly Vector3[] Barrels =
    [
        new(-7, 0, 89), new(4, 0, 83), new(6, 0, 89), new(-5, 0, 83)
    ];

    public QuadTurret() { }
    public QuadTurret(VehiclePawn vehicle) : base(vehicle) { }
    public QuadTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    protected override Vector3 LaunchOffset =>
        Barrels[(def.magazineCapacity - shellCount) % Barrels.Length] / 128f;
}
