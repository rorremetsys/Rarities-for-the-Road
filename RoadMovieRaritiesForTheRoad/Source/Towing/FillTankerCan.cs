using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using SmashTools;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie;

public sealed class FloatMenuOptionProvider_FillTankerCan : FloatMenuOptionProvider
{
    protected override bool Drafted => true;
    protected override bool Undrafted => true;
    protected override bool Multiselect => false;
    protected override bool RequiresManipulation => true;

    protected override FloatMenuOption GetSingleOption(FloatMenuContext context)
    {
        var worker = context.FirstSelectedPawn;
        if (worker is not { IsColonistPlayerControlled: true } || worker is VehiclePawn) return null;

        // The hitched tanker is drawn by the tractor, so it is absent from ClickedPawns.
        foreach (var pawn in context.map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
        {
            if (pawn is not VehiclePawn host || host.Dead) continue;
            var tank = TankerTap.On(host);
            if (tank == null || tank.Faction != Faction.OfPlayer || tank.Dead) continue;
            var cells = TankerTap.Cells(host, tank);
            if (!cells.Contains(context.ClickedCell) && !host.VehicleRect().Contains(context.ClickedCell) &&
                !context.ClickedPawns.Contains(host)) continue;

            var cargo = tank.inventory.innerContainer;
            if (cargo.Count == 0) return null;
            var first = TankerTap.FirstBatch(tank);
            var type = first.def;
            int amount = Math.Min(type.stackLimit, cargo.Where(t => t == first || first.CanStackWith(t)).Sum(t => t.stackCount));
            string label = "RM_FillTankerCan".Translate(type.LabelCap, amount);
            FloatMenuOption Blocked(string key) => new(label + " — " + key.Translate(), null);
            if (!TankerTap.Available(host, tank)) return Blocked("RM_PumpPark");
            if (tank.GetComp<TankerPump>()?.Running == true || !worker.CanReserve(host)) return Blocked("RM_CanBusy");
            var stand = cells.SelectMany(c => GenAdj.CardinalDirections.Select(d => c + d))
                .Distinct().Where(c => !cells.Contains(c) && c.InBounds(context.map) && c.Standable(context.map)
                    && !host.VehicleRect().Contains(c) && !c.ContainsStaticFire(context.map))
                .OrderBy(c => c.DistanceToSquared(worker.Position))
                .FirstOrDefault(c => worker.CanReach(c, PathEndMode.OnCell, Danger.Deadly), IntVec3.Invalid);
            if (!stand.IsValid) return Blocked("NoPath");
            return new FloatMenuOption(label, () =>
            {
                var job = JobMaker.MakeJob(TowingDefOf.RM_FillTankerCan, host, tank, stand);
                job.thingDefToCarry = type;
                job.count = amount;
                worker.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
        }
        return null;
    }
}

internal static class TankerTap
{
    internal static VehiclePawn On(VehiclePawn host)
    {
        if (TankerLiquids.Applies(host)) return host;
        return host.GetComp<MountedTankerLoading>() != null &&
            FifthWheel.FifthWheelTrailer(host) is { } child && TankerLiquids.Applies(child) ? child : null;
    }

    internal static HashSet<IntVec3> Cells(VehiclePawn host, VehiclePawn tank)
    {
        var (root, heading) = host == tank ? (host.Position, host.FullRotation) : FifthWheel.TrailerPose(host);
        var size = tank.VehicleDef.Size;
        var cells = new HashSet<IntVec3>();
        foreach (var cell in new CoreLib.EntityRect(root.x, root.z, size.x, size.z, new CoreLib.Orientation(heading.AsInt)))
            cells.Add(new IntVec3(cell.x, 0, cell.y));
        return cells;
    }

    internal static Thing FirstBatch(VehiclePawn tank) => tank.inventory.innerContainer.InnerListForReading.MaxBy(t => t.stackCount);

    internal static bool Available(VehiclePawn host, VehiclePawn tank) =>
        !host.vehiclePather.Moving && !host.IsBurning() && !tank.CompUpgradeTree.Upgrading && !host.CompUpgradeTree.Upgrading;
}

public sealed class JobDriver_FillTankerCan : JobDriver
{
    private VehiclePawn Host => job.targetA.Thing as VehiclePawn;
    private VehiclePawn Tank => job.targetB.Thing as VehiclePawn;
    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    private bool Connected() =>
        Host is { Spawned: true, Dead: false } && Host.Map == pawn.Map && Host.Faction == Faction.OfPlayer &&
        Tank is { Destroyed: false, Dead: false } && Tank.Faction == Host.Faction && pawn.Faction == Host.Faction &&
        TankerTap.On(Host) == Tank && TankerTap.Available(Host, Tank) && Tank.GetComp<TankerPump>()?.Running != true &&
        pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
        Tank.inventory.innerContainer is { Count: > 0 } cargo && cargo[0].def == job.thingDefToCarry;

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => !Connected());
        yield return Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell);
        yield return Toils_General.Wait(90).WithProgressBarToilDelay(TargetIndex.C);
        yield return Toils_General.Do(Fill);
    }

    private void Fill()
    {
        var cells = TankerTap.Cells(Host, Tank);
        var inward = GenAdj.CardinalDirections.FirstOrDefault(d => cells.Contains(pawn.Position + d), IntVec3.Invalid);
        if (pawn.Position != job.targetC.Cell || !inward.IsValid)
        {
            EndJobWith(JobCondition.Incompletable);
            return;
        }
        // Place the first real stack before withdrawing any more. Vanilla
        // stacking preserves comps and rejects incompatible liquid batches.
        var cargo = Tank.inventory.innerContainer;
        var first = TankerTap.FirstBatch(Tank);
        bool Near(IntVec3 c) => c != pawn.Position && c.InHorDistOf(pawn.Position, 1.5f) && !cells.Contains(c) &&
            !Host.VehicleRect().Contains(c) && c.GetFirstItem(pawn.Map) == null && !c.ContainsStaticFire(pawn.Map);
        var spot = pawn.Position - inward;
        if (!spot.InBounds(pawn.Map) || !spot.Standable(pawn.Map)) spot = pawn.Position;
        if (!cargo.TryDrop(first, spot, pawn.Map, ThingPlaceMode.Near, Math.Min(first.stackCount, job.count),
            out var can, nearPlaceValidator: Near))
        {
            Messages.Message("RM_CanNoDrop".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
            EndJobWith(JobCondition.Incompletable);
            return;
        }
        for (int i = cargo.Count - 1; i >= 0 && can.stackCount < job.count; i--)
        {
            var batch = cargo[i];
            if (batch.def != can.def || !can.CanStackWith(batch)) continue;
            var part = cargo.Take(batch, Math.Min(job.count - can.stackCount, batch.stackCount));
            if (!can.TryAbsorbStack(part, true)) cargo.TryAdd(part, canMergeWithExistingStacks: false);
        }
        Tank.EventRegistry[VehicleEventDefOf.CargoRemoved].ExecuteEvents();
    }
}
