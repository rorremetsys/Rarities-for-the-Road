using System.Linq;
using RoadMovie.VehicleRefits;
using SmashTools;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class TrailerUpgradeTree : RefitUpgradeTree
{
    internal bool InstallingCage => Upgrading && !upgrade.Removal && BodyOf(NodeUnlocking)?.GetModExtension<CageDepth>() != null;
    private UpgradeNode generator, kitchen;
    internal bool HasKitchen => NodeUnlocked(kitchen ??= Props.def.GetNode(TrailerKitchen.Key));
    internal bool ChangingKitchen => Upgrading && NodeUnlocking?.key == TrailerKitchen.Key;
    internal bool HasGenerator => NodeUnlocked(generator ??= Props.def.GetNode(TrailerGenerator.Key));
    internal bool ChangingGenerator => Upgrading && NodeUnlocking?.key == TrailerGenerator.Key;

    public override void EventRegistration()
    {
        base.EventRegistration();
        void UpdateBody()
        {
            Vehicle.GetComp<TrailerGenerator>().UpdateBody();
            Vehicle.GetComp<TrailerKitchen>().UpdateBody();
        }
        Vehicle.AddEvent(VehicleEventDefOf.UpgradeCompleted, UpdateBody);
        Vehicle.AddEvent(VehicleEventDefOf.UpgradeRefundCompleted, UpdateBody);
        Vehicle.AddEvent(VehicleEventDefOf.UpgradeRefundEnqueued, UpdateBody);
        Vehicle.AddEvent(VehicleEventDefOf.UpgradeCanceled, UpdateBody);
    }

    protected override AcceptanceReport Check(UpgradeNode node, bool removal)
    {
        if (removal && node != null && NodeUnlocked(node) && !LastNodeUnlocked(node))
            return "RM_TrailerRemoveTurretFirst".Translate();
        AcceptanceReport result = base.Check(node, removal);
        if (!result) return result;
        var trailer = (BuggyTrailer)Vehicle;
        var body = BodyOf(node);
        bool cage = body?.GetModExtension<CageDepth>() != null;
        bool passengerBody = node.upgrades.OfType<VehicleUpgrade>().Any(u => u.roles?.Exists(
            role => role.editKey == null && role.key is BuggyTrailer.ArmorSeats or BuggyTrailer.CanvasSeats) == true);
        if (removal)
        {
            if (cage && CageSpace.Ordered(trailer, trailer.cargoToLoad) > 0)
                return "RM_TrailerClearCage".Translate();
            if (passengerBody && CageSpace.Ordered(trailer, trailer.cargoToLoad) > 0)
                return "RM_TrailerClearSeats".Translate();
            if (trailer.GetHandler(BuggyTrailer.GunnerRole) is { } gunner &&
                (gunner.thingOwner.Count > 0 || CageSpace.HasBoardingOrder(trailer, gunner)))
                return "RM_TrailerClearGunner".Translate();
        }
        else if (node.key is TrailerGenerator.Key or TrailerKitchen.Key)
        {
            if (trailer.inventory.innerContainer.Count != 0 || trailer.AllPawnsAboard.Count != 0 ||
                trailer.cargoToLoad?.Exists(order => order.CountToTransfer > 0) == true)
                return (node.key == TrailerKitchen.Key ? "RM_TrailerKitchenUnload" : "RM_TrailerGeneratorUnload").Translate();
        }
        else if (cage)
        {
            if (TrailerFreight.HasFreight(trailer)) return "RM_TrailerClearFreight".Translate();
            if (CageSpace.Ordered(trailer, trailer.cargoToLoad) > CageSpace.Limit)
                return "RM_BuggyCageFull".Translate(CageSpace.Used(trailer), CageSpace.Limit);
        }
        // VF unloads the vehicle when the mechanic starts. Recheck any new
        // arrivals before converting one of the eight passenger seats.
        else if (Upgrading && body == null && CageSpace.Ordered(trailer, trailer.cargoToLoad) >= BuggyTrailer.PassengerLimit)
            return "RM_TrailerFreeGunnerSeat".Translate();
        else if (passengerBody && CageSpace.Ordered(trailer, trailer.cargoToLoad, humanSeatsOnly: true) > BuggyTrailer.PassengerLimit)
            return "RM_TrailerSeatsFull".Translate(CageSpace.Used(trailer), BuggyTrailer.PassengerLimit);

        if (body != null && !(cage && !removal))
        {
            var change = node.upgrades.OfType<StatUpgrade>().SelectMany(u => u.vehicleStats)
                .FirstOrDefault(s => s.def == VehicleStatDefOf.CargoCapacity);
            float delta = (change?.value ?? 0f) * (removal ? -1 : 1);
            float limit = trailer.GetStatValue(VehicleStatDefOf.CargoCapacity) + delta;
            if (delta < 0 && TrailerFreight.FreightMass(trailer, passengerBody && !removal, true) > limit)
                return "RM_TrailerFreightLimit".Translate(limit.ToString("0"));
        }
        return true;
    }
}
