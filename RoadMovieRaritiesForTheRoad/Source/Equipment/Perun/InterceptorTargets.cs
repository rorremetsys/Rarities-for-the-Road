using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;

namespace RimTankSprites;

internal static class InterceptorTargets
{
    // VF caches DrawPos during rendering. Before the first frame it is the
    // landing pad, and off screen it can stay stale for the entire approach.
    private delegate (Vector3 position, float rotation, DynamicShadowData shadow) LandingPose(
        LaunchProtocol protocol, Vector3 origin, float rotation, DynamicShadowData shadow);

    private static readonly LandingPose AnimateLanding =
        AccessTools.Method(typeof(LaunchProtocol), "AnimateLanding").CreateDelegate<LandingPose>();
    private static readonly Func<VehicleSkyfaller, Vector3> LandingOrigin =
        AccessTools.PropertyGetter(typeof(VehicleSkyfaller), "RootPos").CreateDelegate<Func<VehicleSkyfaller, Vector3>>();

    internal static Vector3 Position(Thing target)
    {
        if (target is not VehicleSkyfaller_Arriving arrival) return target.DrawPos;
        var vehicle = arrival.vehicle;
        return AnimateLanding(vehicle.CompVehicleLauncher.launchProtocol, LandingOrigin(arrival),
            0f, DynamicShadowData.CreateFrom(vehicle)).position;
    }

    private static readonly Type CeProjectile = AccessTools.TypeByName("CombatExtended.ProjectileCE");
    private static readonly Type CeExplosive = AccessTools.TypeByName("CombatExtended.CompProperties_ExplosiveCE");
    private static readonly FieldInfo CeLauncher =
        CeProjectile == null ? null : AccessTools.Field(CeProjectile, "launcher");
    private static readonly FieldInfo CeLanded =
        CeProjectile == null ? null : AccessTools.Field(CeProjectile, "landed");
    private static readonly FieldInfo CeTarget = CeProjectile?.GetField("intendedTarget");
    private static readonly FieldInfo CeHoming = CeProjectile?.GetField("homingAcceleration");
    private static readonly AccessTools.FieldRef<Projectile, bool> Landed =
        AccessTools.FieldRefAccess<Projectile, bool>("landed");

    private static readonly ThingDef[] IncomingDefs = DefDatabase<ThingDef>.AllDefsListForReading
        .Where(def => typeof(IActiveTransporter).IsAssignableFrom(def.thingClass) &&
                      typeof(Skyfaller).IsAssignableFrom(def.thingClass) ||
                      typeof(VehicleSkyfaller_Arriving).IsAssignableFrom(def.thingClass) ||
                      typeof(VehicleSkyfaller_FlyOver).IsAssignableFrom(def.thingClass))
        .ToArray();

    internal static Thing ClosestThreat(Map map, Faction owner, Vector3 mount, float radius)
    {
        var rockets = map.listerThings.ThingsOfDef(InterceptorFlight.Definition);
        var closestDistance = radius * radius;
        Thing closest = null;
        foreach (var projectile in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile))
            Consider(projectile);
        foreach (var def in IncomingDefs)
            foreach (var incoming in map.listerThings.ThingsOfDef(def))
                Consider(incoming);
        return closest;

        void Consider(Thing target)
        {
            if (!TryTrack(target, map, owner, out var position)) return;
            var distance = (position - mount).Yto0().sqrMagnitude;
            if (distance > closestDistance ||
                distance == closestDistance && closest != null && target.thingIDNumber >= closest.thingIDNumber)
                return;
            foreach (var rocket in rockets)
                if (((InterceptorFlight)rocket).Tracks(target)) return;
            closest = target;
            closestDistance = distance;
        }
    }

    internal static bool TryTrack(Thing target, Map map, Faction owner, out Vector3 position)
    {
        position = default;
        if (owner == null || target is not { Spawned: true } || target.Map != map || !target.def.destroyable)
            return false;

        bool hostile;
        switch (target)
        {
            case VehicleSkyfaller_Crashing:
                return false;
            case VehicleSkyfaller_Arriving or VehicleSkyfaller_FlyOver:
                var aircraft = ((VehicleSkyfaller)target).vehicle;
                hostile = aircraft?.Faction?.HostileTo(owner) == true &&
                    aircraft.AllPawnsAboard.All(pawn => MayInterceptPawn(pawn, owner));
                break;
            case Skyfaller { innerContainer.Count: > 0 } skyfaller
                when skyfaller is IActiveTransporter && skyfaller.innerContainer[0] is ActiveTransporter transport:
                hostile = HostilePayload(transport, owner);
                break;
            default:
                hostile = HostileRound(target, owner);
                break;
        }
        if (!hostile) return false;
        position = Position(target);
        return position.InBounds(map);
    }

    private static bool HostilePayload(ActiveTransporter transport, Faction owner)
    {
        bool hasHostileOwner = transport.Faction?.HostileTo(owner) == true;
        if (transport.Faction != null && !hasHostileOwner) return false;
        if (transport.Contents == null) return false;
        foreach (var thing in transport.Contents.innerContainer)
        {
            if (thing is not Pawn pawn || pawn.Dead) continue;
            if (!MayInterceptPawn(pawn, owner)) return false;
            hasHostileOwner = true;
        }
        return hasHostileOwner;
    }

    private static bool MayInterceptPawn(Pawn pawn, Faction owner) =>
        pawn.Dead || !pawn.IsPrisoner && pawn.Faction?.HostileTo(owner) == true;

    internal static void BreakLock(VehiclePawn vehicle)
    {
        // Keep the projectile in flight. Both VEF guidance and vanilla impact
        // resolution must lose the moving Thing reference, including after loading.
        LocalTargetInfo lastSeen = vehicle.Position;
        foreach (var thing in vehicle.Map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile))
        {
            if (thing is Projectile round)
            {
                if (round.intendedTarget.Thing != vehicle && round.usedTarget.Thing != vehicle) continue;
                if (Landed(round) || round.Launcher?.HostileTo(vehicle) != true) continue;
                if (!IsRocket(round) && round.TryGetComp<VEF.Weapons.CompGuidedProjectile>() == null &&
                    round.TryGetComp<VEF.Weapons.CompHomingProjectile>() == null) continue;
                if (round.intendedTarget.Thing == vehicle) round.intendedTarget = lastSeen;
                if (round.usedTarget.Thing == vehicle) round.usedTarget = lastSeen;
            }
            else if (CeProjectile?.IsInstanceOfType(thing) == true &&
                     CeTarget?.GetValue(thing) is LocalTargetInfo target && target.Thing == vehicle &&
                     CeLanded?.GetValue(thing) is not true && CeLauncher.GetValue(thing) is Thing launcher &&
                     launcher.HostileTo(vehicle) && (CeHoming?.GetValue(thing) is > 0f || IsRocket(thing)))
            {
                CeTarget.SetValue(thing, lastSeen);
                CeHoming?.SetValue(thing, 0f);
            }
        }
    }

    private static bool IsRocket(Thing thing) => thing is RoadMovie.PredatorRocket or VEF.Weapons.Projectile_TopAttackMissile ||
        thing.def.defName.Contains("Rocket", StringComparison.OrdinalIgnoreCase) ||
        thing.def.defName.Contains("Missile", StringComparison.OrdinalIgnoreCase);

    private static bool HostileRound(Thing target, Faction owner)
    {
        var data = target.def.projectile;
        if (data == null) return false;
        bool explosiveOrOverhead = data.flyOverhead || data.explosionRadius > 0f;
        if (target is Projectile round)
            return !Landed(round) && (explosiveOrOverhead || round is Projectile_Explosive) &&
                round.Launcher?.Faction?.HostileTo(owner) == true;
        if (CeLauncher == null || !CeProjectile.IsInstanceOfType(target) || CeLanded?.GetValue(target) is true)
            return false;
        // Some CE rockets carry their blast in a comp instead of ProjectileProperties.
        return (explosiveOrOverhead || CeExplosive != null && target.def.comps?.Any(CeExplosive.IsInstanceOfType) == true) &&
            CeLauncher.GetValue(target) is Thing { Faction: { } faction } && faction.HostileTo(owner);
    }

    internal static void Intercept(Thing target, Map map, IntVec3 impact, int damage)
    {
        if (target is not VehicleSkyfaller aircraft)
        {
            target.Destroy();
            return;
        }

        var vehicle = aircraft.vehicle;
        // Use the aircraft's saved VF health, including earlier damage and repairs.
        // Mosquito has a 60 HP engine. Other aircraft can define their own durability.
        var stats = vehicle.statHandler;
        var part = stats.GetComponent("Engine") ?? stats.components.MaxBy(component => component.MaxHealth);
        if (part != null)
        {
            stats.SetComponentHealth(part.props.key, part.Health - damage);
            if (part.Health > 0f) return;
        }

        var launcher = vehicle.CompVehicleLauncher;
        var crashDef = launcher.Props.skyfallerCrashing;
        var rotation = aircraft.Rotation;
        var worldFlight = (aircraft as VehicleSkyfaller_FlyOver)?.aerialVehicle;
        aircraft.Destroy();
        if (worldFlight is { Destroyed: false })
            worldFlight.ClearAndDestroy();
        launcher.launchProtocol.Release();
        if (crashDef == null || !GenAdj.OccupiedRect(impact, rotation, vehicle.def.Size).FullyContainedWithin(CellRect.WholeMap(map)))
        {
            launcher.inFlight = false;
            vehicle.DestroyVehicleAndPawns();
            return;
        }

        var crash = (VehicleSkyfaller_Crashing)VehicleSkyfallerMaker.MakeSkyfaller(crashDef, vehicle);
        crash.rotCrashing = rotation;
        GenSpawn.Spawn(crash, impact, map, rotation);
    }
}
