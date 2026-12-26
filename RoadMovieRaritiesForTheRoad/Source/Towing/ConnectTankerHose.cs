using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie;

public sealed class WorkGiver_ConnectTankerHose : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Pawn);

    // A mounted trailer has no map claimant. Check the two actual work
    // positions below, even if the cab itself cannot be reached.
    public override bool AllowUnreachable => true;
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) =>
        pawn.Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).OfType<VehiclePawn>()
            .Where(v => TankerTap.On(v)?.GetComp<TankerPump>()?.Pending == true);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not VehiclePawn host || pawn is VehiclePawn || pawn.Faction != Faction.OfPlayer ||
            host.Map != pawn.Map || host.IsForbidden(pawn) || TankerTap.On(host) is not { } tank ||
            tank.GetComp<TankerPump>() is not { Pending: true } pump || !pump.Awaiting(host) ||
            !pawn.CanReserve(host)) return null;

        var cells = TankerTap.Cells(host, tank);
        bool Reachable(IntVec3 c) => c.InBounds(pawn.Map) && !cells.Contains(c) && !host.VehicleRect().Contains(c) &&
            c.Standable(pawn.Map) && !c.IsForbidden(pawn) && !c.ContainsStaticFire(pawn.Map) &&
            pawn.CanReserveAndReach(c, PathEndMode.OnCell, forced ? Danger.Deadly : MaxPathDanger(pawn));

        var destination = pump.Destination;
        var site = (pump.Port != null ? pump.Port.OccupiedRect().ExpandedBy(1).EdgeCells :
            GenAdj.AdjacentCellsAndInside.Select(offset => destination + offset))
            .OrderBy(c => c.DistanceToSquared(destination)).FirstOrDefault(Reachable, IntVec3.Invalid);

        // Valve banks sit above the rear axles on both sides. Prefer the
        // side facing the connection, then the closest reachable socket.
        var (root, heading) = host == tank ? (host.Position, host.FullRotation) : FifthWheel.TrailerPose(host);
        var rotation = Quaternion.AngleAxis(heading.AsAngle, Vector3.up);
        var forward = rotation * Vector3.forward;
        var right = rotation * Vector3.right;
        bool BesideValves(IntVec3 c)
        {
            var local = (c - root).ToVector3();
            return Vector3.Dot(local, forward) is >= -3.8f and <= -1.5f &&
                Mathf.Abs(Vector3.Dot(local, right)) >= 1.5f;
        }
        var valve = cells.SelectMany(c => GenAdj.CardinalDirections.Select(offset => c + offset))
            .Distinct().Where(BesideValves).OrderBy(c => c.DistanceToSquared(destination))
            .ThenBy(c => c.DistanceToSquared(pawn.Position)).FirstOrDefault(Reachable, IntVec3.Invalid);
        if (!site.IsValid || !valve.IsValid)
        {
            if (forced) JobFailReason.Is("RM_HoseBlocked".Translate());
            return null;
        }
        return JobMaker.MakeJob(TowingDefOf.RM_ConnectTankerHose, host, valve, site);
    }
}

public sealed class JobDriver_ConnectTankerHose : JobDriver
{
    private int requestId;
    private VehiclePawn Host => job.targetA.Thing as VehiclePawn;
    private TankerPump Pump => Host is { Spawned: true } host ? TankerTap.On(host)?.GetComp<TankerPump>() : null;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref requestId, "rmHoseJob");
    }

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (Pump is not { Pending: true } pump || !pump.Awaiting(Host)) return false;
        if (requestId != 0 && requestId != pump.RequestId) return false;
        requestId = pump.RequestId;
        return pawn.Reserve(Host, job, errorOnFailed: errorOnFailed) &&
            pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed) &&
            (job.targetC == job.targetB || pawn.Reserve(job.targetC, job, errorOnFailed: errorOnFailed));
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => Pump is not { } pump || pump.RequestId != requestId || !pump.Awaiting(Host) ||
            pawn.Map != Host.Map || pawn.Faction != Host.Faction || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation));
        yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
        yield return Toils_General.Wait(60).WithProgressBarToilDelay(TargetIndex.B)
            .FailOn(() => pawn.Position != job.targetB.Cell);
        yield return Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell);
        yield return Toils_General.Wait(60).WithProgressBarToilDelay(TargetIndex.C)
            .FailOn(() => pawn.Position != job.targetC.Cell);
        yield return Toils_General.Do(() =>
        {
            if (pawn.Position != job.targetC.Cell || Pump?.Connect(Host, requestId) != true)
                EndJobWith(JobCondition.Incompletable);
        });
    }
}
