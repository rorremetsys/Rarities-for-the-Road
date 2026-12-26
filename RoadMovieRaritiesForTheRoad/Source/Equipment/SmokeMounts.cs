using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RimTankSprites;

public abstract class SmokeMounts : CompVehicleTurrets
{
    internal int SmokeCharges = -1;
    internal abstract VehicleTurret SmokeCarrier { get; }
    internal virtual bool SmokeDisabled => SmokeCarrier.ComponentDisabled;

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref SmokeCharges, "perunSmokeCharges", -1);
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        foreach (var command in base.CompGetGizmosExtra()) yield return command;
        if (SmokeCharges >= 0 && Vehicle.Spawned && Vehicle.Drafted && Vehicle.Faction == Faction.OfPlayer)
            yield return new PerunSmokeUpgrade.SmokeCommand(this);
    }
}

public sealed class CarrierMounts : SmokeMounts
{
    public CarrierMounts() => SmokeCharges = 3;
    internal override VehicleTurret SmokeCarrier => Turrets.FirstOrDefault(t => t.key == "Smoke");
    internal override bool SmokeDisabled => base.SmokeDisabled || !SmokeCarrier.IsManned;
}

// All installed layers share the same rotation, regardless of installation order.
public sealed class CarrierTurret : VehicleTurret
{
    private int nextTube;
    private bool launching;

    public CarrierTurret() { }
    public CarrierTurret(VehiclePawn vehicle) : base(vehicle) { }
    public CarrierTurret(VehiclePawn vehicle, VehicleTurret reference) : base(vehicle, reference) { }

    public override bool TurretDisabled => key == "Smoke" || base.TurretDisabled;

    public override void SetTarget(LocalTargetInfo target)
    {
        if (target.IsValid)
            foreach (var part in vehicle.CompVehicleTurrets.Turrets)
                if (part != this && part.targetInfo.IsValid) part.SetTarget(LocalTargetInfo.Invalid);
        base.SetTarget(target);
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, in TransformData transformData, bool forceDraw = false)
    {
        if (phase == DrawPhase.ParallelPreDraw && vehicle?.CompVehicleTurrets is CarrierMounts mounts)
        {
            VehicleTurret leader = null;
            foreach (var part in mounts.Turrets)
            {
                if (part.key == "Smoke") continue;
                leader ??= part;
                if (part.targetInfo.IsValid) { leader = part; break; }
            }
            if (leader != this)
            {
                UpdateRotationLock();
                TurretRotation = TurretRotationTargeted = leader?.TurretRotation ?? vehicle.FullRotation.AsAngle;
            }
        }
        base.DynamicDrawPhaseAt(phase, in transformData, forceDraw);
    }

    public override void FireTurret()
    {
        if (TurretDisabled || !targetInfo.IsValid)
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }
        if (key == "Missiles")
        {
            CurrentTurretFiring = nextTube;
            launching = true;
        }
        try { base.FireTurret(); }
        finally { launching = false; }
    }

    public override void PostTurretFire()
    {
        // VF's burst index is transient. Advance only when VF confirms a shot.
        if (launching) nextTube = (CurrentTurretFiring + 1) % def.projectileShifting.Count;
        base.PostTurretFire();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        if (key == "Missiles") Scribe_Values.Look(ref nextTube, "rmNextTube");
    }

    [HarmonyPatch(typeof(VehicleTurret), nameof(TurretLocation), MethodType.Getter)]
    private static class MountedOrigin
    {
        private static void Postfix(VehicleTurret __instance, ref Vector3 __result)
        {
            if (__instance is not CarrierTurret gun) return;
            // The inner two end caps sit 20 pixels behind the outer pair.
            if (gun.launching && gun.CurrentTurretFiring >= 2)
                __result -= (Vector3.forward * (20f / 128f)).RotatedBy(gun.TurretRotation);
        }
    }
}
