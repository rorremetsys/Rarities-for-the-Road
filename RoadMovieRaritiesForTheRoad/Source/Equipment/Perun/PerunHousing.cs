using RoadMovie;
using RoadMovie.Integrations;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RimTankSprites;

public sealed class PerunHousing : VehicleTurret
{
    public PerunHousing() { }
    public PerunHousing(VehiclePawn vehicle) : base(vehicle) { }
    public PerunHousing(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    public override bool TurretDisabled => true;
    internal bool Radar => def.defName == "RM_PerunRadarHousing";
    internal bool Collector => def.defName == "RM_PerunTeslaHousing";
    private static TeslaPulse Pulse => DefDatabase<VehicleTurretDef>.GetNamed("RM_RimTankTeslaCannon").GetModExtension<TeslaPulse>();
    internal int stormCharges;
    private const int DissipationTicks = 15;
    private int dissipateUntil;
    internal Vector3 SpherePosition => TurretLocation + TeslaGraphics.SphereOffset.RotatedBy(TurretRotation);

    internal void Dissipate() => dissipateUntil = Find.TickManager.TicksGame + DissipationTicks;

    internal void Follow(VehicleTurret gun)
    {
        UpdateRotationLock();
        TurretRotation = TurretRotationTargeted = gun?.TurretRotation ?? vehicle.FullRotation.AsAngle;
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, in TransformData transformData, bool forceDraw = false)
    {
        if (phase == DrawPhase.ParallelPreDraw && vehicle?.CompVehicleTurrets is PerunMounts mounts)
            Follow(mounts.Gun);
        base.DynamicDrawPhaseAt(phase, in transformData, forceDraw);
    }

    protected override void Draw()
    {
        base.Draw();
        if (!vehicle.Spawned || VehicleTurretState.DrawPlane(this) is not { draw: true } plane) return;
        if (vehicle.CompVehicleTurrets is PerunMounts { SmokeCharges: >= 0 } mounts)
            PerunSmokeUpgrade.Draw(plane, Collector, mounts.SmokeCharges);
        if (PlcControl.Offline(vehicle)) return;
        int remaining = dissipateUntil - Find.TickManager.TicksGame;
        if (stormCharges == 0 && remaining <= 0) return;
        bool charging = ((PerunMounts)vehicle.CompVehicleTurrets).Gun is TeslaTurret
        { StormMode: true, TargetLocked: true, ReadyToFire: true };
        TeslaGraphics.Sphere(plane, stormCharges / (float)Pulse.stormCapacity, charging,
            Mathf.Clamp01(remaining / (float)DissipationTicks));
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref stormCharges, "teslaStormCharges");
        Scribe_Values.Look(ref dissipateUntil, "teslaDissipateUntil");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            stormCharges = Collector ? Mathf.Clamp(stormCharges, 0, Pulse.stormCapacity) : 0;
    }

    internal bool CanAbsorb(Map map)
    {
        if (!Collector || !vehicle.Spawned || vehicle.Map != map || vehicle.Dead || ComponentDisabled || PlcControl.Offline(vehicle) ||
            vehicle.CompFueledTravel is not { Props.ElectricPowered: true } battery ||
            (battery.Fuel >= battery.FuelCapacity && stormCharges >= Pulse.stormCapacity)) return false;
        var cell = SpherePosition.ToIntVec3();
        return cell.InBounds(map) && !cell.Roofed(map);
    }

    internal void Absorb()
    {
        if (!Collector || PlcControl.Offline(vehicle)) return;
        var battery = vehicle.CompFueledTravel;
        // FullTank is based on the player's grid target. Lightning fills the
        // physical pack first, even when that target is set below capacity.
        float missing = battery.FuelCapacity - battery.Fuel;
        if (missing > 0f) battery.Refuel(Mathf.Min(missing, Pulse.lightningEnergy));
        else if (stormCharges < Pulse.stormCapacity) stormCharges++;
    }
}
