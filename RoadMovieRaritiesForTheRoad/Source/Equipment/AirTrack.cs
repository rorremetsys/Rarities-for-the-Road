using RimTankSprites;
using RoadMovie.Integrations;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

internal struct AirTrack
{
    private const int ScanInterval = 4;
    private Thing tracking;

    internal bool Active => tracking != null;
    internal void Clear() => tracking = null;

    internal void ExposeTrack()
    {
        // Keep the current turn between scan ticks. TryIntercept revalidates
        // the target and its distance before moving or firing after a load.
        if (Scribe.mode != LoadSaveMode.Saving || tracking is { Spawned: true })
            Scribe_References.Look(ref tracking, "airDefenseTarget");
    }

    internal bool TryIntercept(VehicleTurret gun, bool enabled, bool canFire, Vector3 mount, float range,
        float interceptRange, float speed, Vector3 offset, bool tracer, int chance, ThingDef art, out Vector3 muzzle)
    {
        muzzle = default;
        var vehicle = gun.vehicle;
        if (!enabled || !vehicle.Spawned || vehicle.Faction == null || PlcControl.Offline(vehicle) ||
            !gun.ReadyToFire || vehicle.stances.stunner.Stunned)
        {
            tracking = null;
            return false;
        }
        bool scan = vehicle.IsHashIntervalTick(ScanInterval);

        if (!gun.HasAmmo)
        {
            tracking = null;
            if (scan && !ExternalReload.Required(gun)) gun.ReloadIfEmpty();
            return false;
        }

        var map = vehicle.Map;
        if (scan) tracking = InterceptorTargets.ClosestThreat(map, vehicle.Faction, mount, range);
        if (tracking == null) return false;
        bool valid = InterceptorTargets.TryTrack(tracking, map, vehicle.Faction, out var point);
        float distanceSquared = (point - mount).Yto0().sqrMagnitude;
        if (!valid || distanceSquared > range * range)
        {
            tracking = null;
            return false;
        }

        // VF exposes a world bearing on get and expects a parent-relative one on set.
        float parentBearing = gun.attachedTo?.TurretRotation ?? 0f;
        float bearing = (point - mount).AngleFlat();
        float next = Mathf.MoveTowardsAngle(gun.TurretRotation, bearing, speed);
        gun.TurretRotation = gun.TurretRotationTargeted = next - parentBearing;
        if (!canFire || !scan || distanceSquared > interceptRange * interceptRange ||
            !VehicleTurretAim.Facing(gun, point, mount)) return false;

        var target = tracking;
        tracking = null;
        muzzle = mount + offset.RotatedBy(gun.TurretRotation);
        var shot = (InterceptorFlight)ThingMaker.MakeThing(InterceptorFlight.Definition);
        shot.Launch(muzzle, target, vehicle.Faction, tracer, chance, art);
        GenSpawn.Spawn(shot, vehicle.Position, map);
        gun.EventRegistry[VehicleTurretEventDefOf.ShotFired].ExecuteEvents();
        gun.PostTurretFire();
        gun.StartTicking();
        return true;
    }
}
