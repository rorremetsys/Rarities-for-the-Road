using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimTankSprites;
using RoadMovie.Integrations;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace RoadMovie;

internal static class ExternalReload
{
    private static SmokeMounts Smoke(VehicleTurret turret) =>
        turret.vehicle.CompVehicleTurrets is SmokeMounts mounts && mounts.SmokeCarrier == turret ? mounts : null;

    internal static int WorkTicks(VehicleTurret turret) =>
        Smoke(turret) != null ? 3 * GenTicks.TicksPerRealSecond : turret.MaxTicks;

    internal static bool Required(VehicleTurret turret) => turret.def.ammunition != null &&
        turret.def.GetModExtension<VehicleReload>()?.loader == VehicleLoader.External;

    internal static bool CanService(Pawn pawn, VehiclePawn vehicle) =>
        pawn.Spawned && !pawn.Downed && !pawn.Dead && !pawn.InMentalState && !pawn.IsPrisoner &&
        pawn is not VehiclePawn && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
        vehicle is { Spawned: true, Dead: false } && vehicle.Map == pawn.Map &&
        vehicle.Faction == Faction.OfPlayer && pawn.Faction == vehicle.Faction &&
        !vehicle.IsForbidden(pawn) && !vehicle.vehiclePather.Moving && !vehicle.IsBurning() &&
        vehicle.CompUpgradeTree?.Upgrading != true;

    internal static bool Waiting(VehicleTurret turret) => Smoke(turret) is { } smoke
        ? smoke.SmokeCharges is >= 0 and < PerunSmokeUpgrade.Capacity && !turret.ComponentDisabled
        : Required(turret) && !turret.ComponentDisabled &&
        !turret.queuedToFire && !turret.targetInfo.IsValid && turret.ReloadTicks <= 0 &&
        turret.shellCount < turret.def.magazineCapacity;

    internal static bool Accepts(VehicleTurret turret, ThingDef ammo) =>
        Smoke(turret) != null ? ammo == ThingDefOf.Chemfuel :
        (turret.savedAmmoType == null || turret.savedAmmoType == ammo) &&
        (turret.shellCount == 0 || turret.loadedAmmo == ammo) && turret.ContainsAmmoDefOrShell(ammo);

    internal static int Needed(VehicleTurret turret, int available) =>
        Smoke(turret) is { } smoke
            ? PerunSmokeUpgrade.Cost(PerunSmokeUpgrade.Loadable(smoke.SmokeCharges, available))
            : Math.Min(available, Mathf.CeilToInt((turret.def.magazineCapacity - turret.shellCount) * turret.def.chargePerAmmoCount));

    internal static Thing Supply(Pawn pawn, VehicleTurret turret, bool forced)
    {
        if (pawn.inventory != null)
            foreach (var item in pawn.inventory.innerContainer)
                if (Accepts(turret, item.def) && Needed(turret, item.stackCount) > 0) return item;
        foreach (var item in turret.vehicle.inventory.innerContainer)
            if (Accepts(turret, item.def) && Needed(turret, item.stackCount) > 0) return item;

        Thing closest = null;
        float distance = float.MaxValue;
        IEnumerable<ThingDef> options = Smoke(turret) != null ? [ThingDefOf.Chemfuel] : turret.def.ammunition.AllowedThingDefs;
        foreach (ThingDef ammo in options)
        {
            if (!Accepts(turret, ammo) || pawn.Map.listerThings.ThingsOfDef(ammo).Count == 0) continue;
            var stack = GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(ammo),
                PathEndMode.ClosestTouch, TraverseParms.For(pawn), distance,
                item => !item.IsForbidden(pawn) && !item.IsBurning() && Needed(turret, item.stackCount) > 0 &&
                    pawn.CanReserve(item, 1, -1, null, forced));
            if (stack == null) continue;
            closest = stack;
            distance = pawn.Position.DistanceTo(stack.Position);
        }
        return closest;
    }

    // The pawn has already performed the work. Do not run VF's seated reload
    // a second time or let it consume other stacks from the vehicle.
    internal static bool Finish(Pawn pawn, VehicleTurret turret, Thing item, int requested)
    {
        var holder = item?.holdingOwner;
        if (holder == null || holder != pawn.carryTracker.innerContainer && holder != pawn.inventory?.innerContainer &&
            holder != turret.vehicle.inventory.innerContainer || !Waiting(turret) || !Accepts(turret, item.def)) return false;
        int count = Needed(turret, Math.Min(requested, item.stackCount));
        if (count <= 0) return false;
        var paid = holder.Take(item, count);
        if (paid == null) return false;
        if (Smoke(turret) is { } smoke)
            smoke.SmokeCharges += PerunSmokeUpgrade.Loadable(smoke.SmokeCharges, paid.stackCount);
        else
        {
            turret.loadedAmmo = paid.def;
            turret.SetMagazineCount(turret.shellCount + Mathf.CeilToInt(paid.stackCount / turret.def.chargePerAmmoCount));
        }
        paid.Destroy();
        if (holder == turret.vehicle.inventory.innerContainer)
            turret.vehicle.EventRegistry[VehicleEventDefOf.CargoRemoved].ExecuteEvents();
        turret.EventRegistry[VehicleTurretEventDefOf.Reload].ExecuteEvents();
        turret.def.reloadSound?.PlayOneShot(turret.vehicle);
        return true;
    }

    internal static void SelectAmmo(VehicleTurret turret)
    {
        var choices = new List<FloatMenuOption>
        {
            new("RM_AnyVehicleAmmo".Translate(), () => turret.savedAmmoType = null)
        };
        // Perun's upper mounts do not expose VF's normal unload sub-gizmo.
        if (turret.loadedAmmo != null && turret.shellCount > 0 && !turret.queuedToFire)
            choices.Add(new FloatMenuOption("RM_UnloadVehicleAmmo".Translate(turret.loadedAmmo.LabelCap),
                turret.TryClearChamber));
        foreach (var ammo in turret.def.ammunition.AllowedThingDefs.OrderBy(a => a.label))
            choices.Add(new FloatMenuOption(ammo.LabelCap, () => turret.savedAmmoType = ammo));
        Find.WindowStack.Add(new FloatMenu(choices));
    }
}

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.SubGizmo_ReloadFromInventory))]
internal static class VehicleReloadButton
{
    private static void Postfix(VehicleTurret turret, ref VehicleTurret.SubGizmo __result)
    {
        if (ExternalReload.Required(turret))
        {
            __result = new VehicleTurret.SubGizmo(__result.drawGizmo, () => true, () => ExternalReload.SelectAmmo(turret),
                "RM_OutsideReload".Translate(turret.savedAmmoType?.label ?? "RM_AnyVehicleAmmo".Translate().ToString()));
        }
        else if (turret.ReloadTicks > 0 &&
            turret.def.GetModExtension<VehicleReload>() is { loader: VehicleLoader.Gunner } feed && !feed.Ready(turret))
            __result = new VehicleTurret.SubGizmo(__result.drawGizmo, () => false, __result.onClick,
                "RM_ReloadNeedsGunner".Translate());
    }
}

public sealed class WorkGiver_ReloadVehicle : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Pawn);

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) =>
        pawn.Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).OfType<VehiclePawn>();

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not VehiclePawn vehicle || vehicle.CompVehicleTurrets?.Turrets is not { Count: > 0 } turrets ||
            !ExternalReload.CanService(pawn, vehicle) || !pawn.CanReserve(vehicle, 1, -1, null, forced)) return null;
        foreach (var turret in turrets)
        {
            if (!ExternalReload.Waiting(turret)) continue;
            var source = ExternalReload.Supply(pawn, turret, forced);
            if (source == null || !pawn.CanReach(vehicle, PathEndMode, MaxPathDanger(pawn))) continue;
            var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RM_ReloadVehicle"), vehicle, source);
            job.count = ExternalReload.Needed(turret, source.stackCount);
            return job;
        }
        return null;
    }
}

public sealed class JobDriver_ReloadVehicle : JobDriver
{
    private int turretId = -1;
    private int requested;
    private bool fetch;
    private VehiclePawn Vehicle => job.targetA.Thing as VehiclePawn;
    private Thing Ammo => job.targetB.Thing;
    private VehicleTurret Mount => Vehicle?.CompVehicleTurrets?.Turrets.FirstOrDefault(t => t.uniqueID == turretId);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref turretId, "rmMountId", -1);
        Scribe_Values.Look(ref requested, "rmRequestedAmmo");
        Scribe_Values.Look(ref fetch, "rmFetchAmmo");
    }

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!ExternalReload.CanService(pawn, Vehicle) || Ammo.DestroyedOrNull()) return false;
        var turret = Vehicle.CompVehicleTurrets?.Turrets.FirstOrDefault(t =>
            ExternalReload.Waiting(t) && ExternalReload.Accepts(t, Ammo.def));
        if (turret == null) return false;
        turretId = turret.uniqueID;
        requested = job.count;
        fetch = Ammo.Spawned;
        return pawn.Reserve(Vehicle, job, errorOnFailed: errorOnFailed) &&
            (!fetch || pawn.Reserve(Ammo, job, errorOnFailed: errorOnFailed));
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => !ExternalReload.CanService(pawn, Vehicle) || Mount is not { } mount ||
            !ExternalReload.Waiting(mount) || Ammo.DestroyedOrNull() || !ExternalReload.Accepts(mount, Ammo.def));
        if (fetch)
        {
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.B);
            yield return Toils_Haul.StartCarryThing(TargetIndex.B);
        }
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(Mount is { } turret ? ExternalReload.WorkTicks(turret) : 1, TargetIndex.A)
            .WithProgressBarToilDelay(TargetIndex.A).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            if (!ExternalReload.Finish(pawn, Mount, Ammo, requested)) EndJobWith(JobCondition.Incompletable);
        });
    }
}
