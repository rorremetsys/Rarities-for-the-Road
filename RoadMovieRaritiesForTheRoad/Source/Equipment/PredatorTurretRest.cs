using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

internal struct PredatorTurretRest
{
    private const int Delay = 16 * 60;
    private int returnAt;

    internal void OnOrder(VehicleTurret turret, LocalTargetInfo target)
    {
        if (target.IsValid || turret.targetInfo.IsValid || TurretTargeter.Turret == turret)
            returnAt = Find.TickManager.TicksGame + Delay;
    }

    // During targeting VF owns rotation. While idle the return value tells VF
    // whether this mount still needs ticks, even when its gunner has left.
    internal bool? Rotate(VehicleTurret turret)
    {
        if (TurretTargeter.Turret == turret || turret.queuedToFire ||
            turret.targetInfo.IsValid && !turret.TurretDisabled)
        {
            returnAt = Find.TickManager.TicksGame + Delay;
            return null;
        }

        // Reading the bearing first applies VF's latest hull turn. VF also
        // overwrites the desired angle on this read, so obtain home afterwards.
        float bearing = turret.TurretRotation;
        turret.FlagForAlignment();
        float home = turret.TurretRotationTargeted;
        if (Mathf.Abs(Mathf.DeltaAngle(bearing, home)) < 0.001f)
        {
            returnAt = 0;
            return false;
        }
        int now = Find.TickManager.TicksGame;
        if (returnAt == 0) returnAt = now + Delay;
        if (now >= returnAt && !turret.ComponentDisabled)
            bearing = Mathf.MoveTowardsAngle(bearing, home, turret.def.rotationSpeed);
        turret.TurretRotation = bearing;
        turret.TurretRotationTargeted = bearing;
        return true;
    }

    internal void ExposeData() => Scribe_Values.Look(ref returnAt, "predatorTurretReturnAt");
}
