using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie;

public sealed class CompProperties_MountedTankerLoading : CompProperties
{
    public List<VehicleDef> trailers;
    public CompProperties_MountedTankerLoading() => compClass = typeof(MountedTankerLoading);
}

public sealed class MountedTankerLoading : VehicleComp
{
    internal VehiclePawn Truck => (VehiclePawn)parent;
    internal VehiclePawn OrderedTanker => orderedTanker;
    private VehiclePawn orderedTanker;
    private List<TransferableOneWay> orders = new();
    internal List<TransferableOneWay> Orders => orders;

    private VehiclePawn Attached => FifthWheel.FifthWheelTrailer(Truck);
    private bool OwnsTrailer(VehiclePawn tanker) => tanker != null && Truck.Faction == Faction.OfPlayer &&
        tanker.Faction == Truck.Faction && !Truck.Dead && !tanker.Dead && !tanker.Destroyed &&
        ((CompProperties_MountedTankerLoading)props).trailers.Contains(tanker.VehicleDef);

    internal bool CanLoad(VehiclePawn tanker) => Truck.Spawned && OwnsTrailer(tanker) && Attached == tanker;

    public override string CompInspectStringExtra() => Attached?.GetComp<TankerGauge>()?.Readout();

    public static float FreeCargoMass(VehiclePawn truck, VehiclePawn tanker) => Math.Max(0f,
        Math.Min(tanker.GetStatValue(VehicleStatDefOf.CargoCapacity) - MassUtility.GearAndInventoryMass(tanker),
            FifthWheel.RemainingFifthWheelCapacity(truck, tanker)));

    internal int UnitsThatFit(Thing item)
    {
        if (orderedTanker == null || !TankerLiquids.Allows(orderedTanker, item.def)) return 0;
        float mass = item.GetStatValue(StatDefOf.Mass);
        return mass <= 0 ? int.MaxValue : (int)Math.Min(int.MaxValue, Math.Floor((double)FreeCargoMass(Truck, orderedTanker) / mass + 0.00001));
    }

    internal bool TryOrder(VehiclePawn tanker, List<TransferableOneWay> selected)
    {
        if (!CanLoad(tanker) || orderedTanker != null || selected.Count == 0 ||
            selected.Any(o => !o.HasAnyThing || o.CountToTransfer <= 0) || !TankerLiquids.AcceptsOrder(tanker, selected)) return false;
        orderedTanker = tanker;
        orders = selected;
        return true;
    }

    internal bool Deliver(Thing item)
    {
        if (!CanLoad(orderedTanker)) return false;
        var line = TransferableUtility.TransferableMatchingDesperate(item, orders, TransferAsOneMode.PodsOrCaravanPacking);
        if (line == null) return false;
        int count = Math.Min(Math.Min(line.CountToTransfer, item.stackCount), UnitsThatFit(item));
        if (count <= 0) return false;
        int moved = orderedTanker.AddOrTransfer(item, count);
        if (moved <= 0) return false;
        line.AdjustTo(line.CountToTransfer - moved);
        if (line.CountToTransfer == 0) orders.Remove(line);
        if (orders.Count == 0) orderedTanker = null;
        return true;
    }

    internal int Unassigned(Pawn hauler, TransferableOneWay line) =>
        Math.Max(0, line.CountToTransfer - JobDriverLoadVehicleBase.Search.CountAlreadyBeingPacked(hauler, new HaulingLine(Truck, line)));

    // VF's default counter groups all jobs of one Def. Two Werebulls can order the same stock.
    private sealed class HaulingLine(VehiclePawn truck, TransferableOneWay line) : ISharedJobSearch
    {
        public ThingDef ThingDef => line.ThingDef;
        public bool IsMatchingThing(Thing thing) => line.things.Contains(thing);
        public bool ShouldConsiderPawn(Pawn pawn) => pawn.CurJobDef == TowingDefOf.RM_LoadMountedTanker &&
            pawn.CurJob.targetB.Thing == truck && IsMatchingThing(pawn.CurJob.targetA.Thing);
    }

    internal Thing FindFreight(Pawn hauler)
    {
        var eligible = new HashSet<Thing>();
        foreach (var line in orders)
            if (line.HasAnyThing && Unassigned(hauler, line) > 0)
                foreach (var item in line.things)
                    if (item is { Spawned: true } && UnitsThatFit(item) > 0) eligible.Add(item);
        return eligible.Count > 0 ? JobDriverLoadVehicleBase.Search.FindNearestThing(hauler, eligible.Contains) : null;
    }

    public void Cancel()
    {
        foreach (var dialog in Find.WindowStack.Windows.OfType<Dialog_MountedTankerCargo>().Where(d => d.Loading == this).ToList())
            dialog.Close();
        if (orderedTanker == null && orders.Count == 0) return;
        orderedTanker = null;
        orders.Clear();
        if (Truck.Map is { } map)
            foreach (var pawn in map.mapPawns.AllPawnsSpawned.Where(p => p.jobs?.curDriver is JobDriver_LoadMountedTanker && p.CurJob.targetB.Thing == Truck).ToList())
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
    }

    public override IEnumerable<Gizmo> CompCaravanGizmos()
    {
        var trailer = Attached;
        if (OwnsTrailer(trailer) && trailer.GetComp<TrailerRefrigerator>()?.Switch(Truck) is { } toggle)
            yield return toggle;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        VehiclePawn tanker = Attached;
        if (!CanLoad(tanker)) yield break;
        if (tanker.GetComp<TankerPump>() is { } pump)
            foreach (var command in pump.Commands(Truck)) yield return command;
        if (tanker.GetComp<TrailerRefrigerator>()?.Switch(Truck) is { } toggle)
            yield return toggle;
        if (orderedTanker == tanker)
            yield return new Command_Action
            {
                defaultLabel = "RM_CancelTankerLoading".Translate(),
                defaultDesc = "RM_TankerLoadingRemaining".Translate(orders.Sum(o => o.CountToTransfer)),
                icon = TexCommand.ClearPrioritizedWork,
                action = Cancel
            };
        else
            yield return new Command_Action
            {
                defaultLabel = "RM_LoadMountedTanker".Translate(),
                defaultDesc = "RM_LoadMountedTankerDesc".Translate(),
                icon = tanker.VehicleDef.LoadCargoIcon,
                action = () => Find.WindowStack.Add(new Dialog_MountedTankerCargo(this, tanker))
            };
    }

    public override void CompTick()
    {
        if (orders.Count == 0) return;
        if (!CanLoad(orderedTanker)) { Cancel(); return; }
        if (!Truck.IsHashIntervalTick(60)) return;
        foreach (var line in orders)
            line.things.RemoveAll(t => t.DestroyedOrNull() || t.MapHeld != Truck.Map || t.ParentHolder is Pawn_InventoryTracker { pawn: VehiclePawn });
        if (orders.RemoveAll(o => !o.HasAnyThing || !o.things.Any(item => UnitsThatFit(item) > 0)) > 0)
        {
            Messages.Message("RM_TankerLoadingStopped".Translate(), Truck, MessageTypeDefOf.RejectInput, historical: false);
            if (orders.Count == 0) Cancel();
        }
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        Attached?.GetComp<TankerPump>()?.Disconnect();
        Cancel();
        base.PostDeSpawn(map, mode);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_References.Look(ref orderedTanker, "rmLoadingTanker");
        Scribe_Collections.Look(ref orders, "rmTankerCargoOrder", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) orders ??= new();
    }
}
