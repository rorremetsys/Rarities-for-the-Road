using System;
using System.Collections.Generic;
using RimWorld;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie;

[DefOf]
internal static class TowingDefOf
{
    public static JobDef RM_LoadMountedTanker;
    public static JobDef RM_FillTankerCan;
    public static JobDef RM_ConnectTankerHose;
    public static VehicleDef RM_ChemfuelTruck;
    public static VehicleStatDef RM_TowingCapacity;
    static TowingDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(TowingDefOf));
}

public sealed class WorkGiver_LoadMountedTanker : WorkGiver_CarryToVehicle<TransferableOneWay>
{
    public override JobDef JobDef => TowingDefOf.RM_LoadMountedTanker;
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) => pawn.Map.listerThings.ThingsOfDef(TowingDefOf.RM_ChemfuelTruck);

    protected override bool JobAvailable(Pawn pawn, VehiclePawn vehicle)
    {
        var loading = vehicle.GetComp<MountedTankerLoading>();
        return loading != null && loading.CanLoad(loading.OrderedTanker) && !vehicle.vehiclePather.Moving && !vehicle.IsBurning();
    }

    protected override List<TransferableOneWay> GetThingsToLoad(VehiclePawn vehicle, Pawn pawn) => vehicle.GetComp<MountedTankerLoading>().Orders;
    protected override Thing FindThingToPack(VehiclePawn vehicle, Pawn pawn, List<TransferableOneWay> things) =>
        vehicle.GetComp<MountedTankerLoading>().FindFreight(pawn);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        Job job = base.JobOnThing(pawn, t, forced);
        if (job != null) job.targetC = ((VehiclePawn)t).GetComp<MountedTankerLoading>().OrderedTanker;
        return job;
    }
}

public sealed class JobDriver_LoadMountedTanker : JobDriver_LoadVehicle
{
    private MountedTankerLoading Loading => Vehicle?.GetComp<MountedTankerLoading>();
    private VehiclePawn Tanker => job.targetC.Thing as VehiclePawn;
    protected override List<TransferableOneWay> ThingsToLoad => Loading.Orders;

    // VF's inventory-packing branch checks the carrier's cargo bay (which contains the entire
    // trailer). Its hand-carry branch walks to the same real carrier and exposes a delivery hook.
    protected override bool ShouldHaulItems => true;
    protected override bool ShouldFailJob() => Loading is not { } loading || !loading.CanLoad(Tanker) || loading.OrderedTanker != Tanker ||
        Vehicle.Faction != pawn.Faction || Vehicle.vehiclePather.Moving || Vehicle.IsBurning() || ToHaul.DestroyedOrNull() ||
        TransferableUtility.TransferableMatchingDesperate(ToHaul, loading.Orders, TransferAsOneMode.PodsOrCaravanPacking) == null;
    protected override bool IsUsableCarrier(Pawn carrier, bool allowColonists = true) => carrier == Vehicle && !ShouldFailJob();
    protected override int CountLeftToTransfer() => Math.Min(Loading.Unassigned(pawn, Transferable), Loading.UnitsThatFit(ToHaul));
    protected override bool AddItemToVehicle(VehiclePawn vehicle, Thing thing) => !ShouldFailJob() && Loading.Deliver(thing);
}
