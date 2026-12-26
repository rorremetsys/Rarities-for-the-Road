using System.Collections.Generic;
using HarmonyLib;
using RoadMovie.Integrations;
using SmashTools;
using UnityEngine;
using VEF.Weapons;
using Vehicles;
using Verse;

namespace RoadMovie;

public sealed class PredatorBowFlamer : VehicleTurret
{
    private PredatorTurretRest rest;

    public PredatorBowFlamer() { }
    public PredatorBowFlamer(VehiclePawn vehicle) : base(vehicle) { }
    public PredatorBowFlamer(VehiclePawn vehicle, PredatorBowFlamer reference) : base(vehicle, reference) { }

    public override void SetTarget(LocalTargetInfo target)
    {
        rest.OnOrder(this, target);
        base.SetTarget(target);
    }

    protected override bool TurretRotationTick()
    {
        // VF chooses the shortest turn on a circle. Between these stops the
        // legal route can be longer than half a turn. Keep VF's angular speed.
        float half = Mathf.Repeat(angleRestricted.y - angleRestricted.x, 360f) * 0.5f;
        float center = vehicle.Rotation.AsAngle + vehicle.Angle + angleRestricted.x + half;
        float before = Mathf.Clamp(Mathf.DeltaAngle(center, TurretRotation), -half, half);
        TurretRotation = center + before;
        if (rest.Rotate(this) is bool ticking) return ticking;
        bool active = base.TurretRotationTick();
        float goal = Mathf.Clamp(Mathf.DeltaAngle(center, TurretRotationTargeted), -half, half);
        float step = Mathf.Abs(Mathf.DeltaAngle(center + before, TurretRotation));
        TurretRotation = center + Mathf.MoveTowards(before, goal, step);
        TurretRotationTargeted = center + goal;
        return active;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        rest.ExposeData();
    }

    public override void FireTurret()
    {
        // A moving target or a turn of the APC can invalidate an already queued shot.
        if (!targetInfo.IsValid || targetInfo.Thing is { Spawned: false } ||
            !TargetingHelper.TargetMeetsRequirements(this, targetInfo, out _) ||
            !AngleBetween(TurretLocation + Vector3.forward.RotatedBy(TurretRotation)))
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }
        CurrentTurretFiring = (def.magazineCapacity - shellCount) % 2;
        base.FireTurret();
    }
}

public sealed class PredatorFlameJet : FlamethrowProjectile
{
    public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
        LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
        Thing equipment = null, ThingDef targetCoverDef = null)
    {
        base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
        // VEF uses the shared aiming marker for vehicle flames. VF's physical
        // projectile origin already includes the offset of this particular nozzle.
        startingPosition = new Vector3(origin.x, startingPosition.y, origin.z);
    }
}

[HarmonyPatch(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.PostExposeData))]
internal static class PredatorBurstSave
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        VehicleTurretQueueSave.ForVehicles(instructions, AccessTools.Method(typeof(PredatorBurstSave), nameof(QueueMode)));

    private static LookMode QueueMode(LookMode mode, CompVehicleTurrets comp) =>
        comp.parent is PredatorCarrier ? LookMode.Deep : mode;
}
