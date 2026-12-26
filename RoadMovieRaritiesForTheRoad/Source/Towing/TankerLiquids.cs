using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie;

public sealed class TankerLiquids : DefModExtension
{
    public List<ThingDef> liquids = new();

    internal static bool Applies(VehiclePawn vehicle) => vehicle.def.HasModExtension<TankerLiquids>();

    // The inventory and live hauling orders are the only sources of the lock.
    // Cancelling a job must never release the lock on a partly filled tank.
    internal static bool Allows(VehiclePawn vehicle, ThingDef type)
    {
        var rule = vehicle.def.GetModExtension<TankerLiquids>();
        if (rule == null) return true;
        if (type?.category != ThingCategory.Item || (!rule.liquids.Contains(type) &&
            (type.ingestible == null || (type.ingestible.foodType & FoodTypeFlags.Fluid) == 0))) return false;

        foreach (var item in vehicle.inventory.innerContainer)
            if (item.def != type) return false;
        if (Conflicts(vehicle.cargoToLoad, type)) return false;
        return vehicle.ParentHolder is not Pawn_InventoryTracker { pawn: VehiclePawn truck } ||
            truck.GetComp<MountedTankerLoading>() is not { } loading || loading.OrderedTanker != vehicle ||
            !Conflicts(loading.Orders, type);
    }

    private static bool Conflicts(List<TransferableOneWay> orders, ThingDef type)
    {
        if (orders == null) return false;
        foreach (var line in orders)
            if (line.CountToTransfer > 0 && line.things.Any(t => !t.DestroyedOrNull() && t.def != type)) return true;
        return false;
    }

    internal static bool AcceptsBatch(VehiclePawn vehicle, IEnumerable<Thing> items)
    {
        if (!Applies(vehicle)) return true;
        ThingDef chosen = null;
        foreach (var item in items)
        {
            if (item.DestroyedOrNull()) return false;
            chosen ??= item.def;
            if (item.def != chosen) return false;
        }
        return chosen == null || Allows(vehicle, chosen);
    }

    internal static bool AcceptsOrder(VehiclePawn vehicle, List<TransferableOneWay> lines) =>
        !Applies(vehicle) || AcceptsBatch(vehicle, lines.Where(l => l.CountToTransfer > 0).SelectMany(l => l.things));

    internal static void RestrictChoice(VehiclePawn vehicle, List<TransferableOneWay> lines)
    {
        if (!Applies(vehicle)) return;
        var chosen = lines.FirstOrDefault(l => l.CountToTransfer > 0)?.ThingDef;
        foreach (var line in lines)
            line.interactive = chosen == null || line.ThingDef == chosen || line.CountToTransfer > 0;
    }

    internal static bool Reject()
    {
        Messages.Message("RM_TankerOneLiquid".Translate(), MessageTypeDefOf.RejectInput, historical: false);
        return false;
    }
}
