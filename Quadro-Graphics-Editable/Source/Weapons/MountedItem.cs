using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.Quadro;

// The original item stays in the vehicle until removal. Only the CE adapter handles magazines.
public interface IMountedItem
{
    ThingDef Item { get; }
    void BeforeReturn(VehiclePawn vehicle, Thing item);
}

public sealed class PackedEquipment : Upgrade, IMountedItem
{
    public ThingDef item;
    public ThingDef Item => item;
    public override bool UnlockOnLoad => false;
    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad) { }
    public void BeforeReturn(VehiclePawn vehicle, Thing installed) { }
    public override void Refund(VehiclePawn vehicle) => MountedWeaponHolder.Release(vehicle);
}

internal static class MountedItems
{
    internal static IMountedItem For(UpgradeNode node) => node?.upgrades?.OfType<IMountedItem>().FirstOrDefault();

    internal static bool Accepts(this IMountedItem install, Thing item) => item is { Destroyed: false } &&
        (item is MinifiedThing packed
            ? packed.InnerThing is { Destroyed: false } building && building.def == install.Item
            : item.def.category == ThingCategory.Item && item.def == install.Item);
}

public sealed class MountedWeaponHolder : ThingComp, IThingHolder
{
    private ThingOwner<Thing> stored;
    public ThingOwner<Thing> Stored => stored ??= new ThingOwner<Thing>(this, oneStackOnly: true);
    public ThingOwner GetDirectlyHeldThings() => Stored;
    public void GetChildHolders(List<IThingHolder> children) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(children, Stored);

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Deep.Look(ref stored, "quadroMountedWeapon", this);
    }

    public static void Release(VehiclePawn vehicle)
    {
        var holder = vehicle.GetComp<MountedWeaponHolder>().Stored;
        if (holder.FirstOrDefault() is not Thing item) return;
        var source = vehicle.CompUpgradeTree.Props.def.nodes.Select(MountedItems.For)
            .FirstOrDefault(install => install != null && install.Accepts(item));
        source?.BeforeReturn(vehicle, item);
        if (!vehicle.Spawned || !holder.TryDrop(item, vehicle.Position, vehicle.Map, ThingPlaceMode.Near, out _))
            vehicle.inventory.innerContainer.TryAddOrTransfer(item);
    }
}

[HarmonyPatch(typeof(CompUpgradeTree), nameof(CompUpgradeTree.FinishUnlock))]
internal static class TakeMountedItem
{
    private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node)
    {
        if (__instance.upgrade is not { Removal: false } || MountedItems.For(node) is not { Item: not null } install)
            return true;
        if (__instance.NodeUnlocked(node) || __instance.NodeUnlocking != node || !__instance.StoredCostSatisfied)
            return false;
        var item = __instance.upgradeContainer.FirstOrDefault(install.Accepts);
        return item != null && __instance.Vehicle.GetComp<MountedWeaponHolder>().Stored.TryAddOrTransfer(item);
    }
}

// VF normally creates new things for every refunded ingredient. Return only ordinary materials that way.
[HarmonyPatch(typeof(CompUpgradeTree), "RefundIngredients")]
internal static class RefundMountMaterials
{
    private static void Prefix(ref UpgradeNode node)
    {
        if (MountedItems.For(node)?.Item is ThingDef item)
            node = new UpgradeNode { ingredients = node.ingredients.Where(cost => cost.thingDef != item).ToList() };
    }
}

[HarmonyPatch(typeof(Ext_Vehicles), nameof(Ext_Vehicles.RefundMaterials),
    typeof(VehiclePawn), typeof(Map), typeof(DestroyMode), typeof(float))]
internal static class SalvageMountedItem
{
    private static void Prefix(VehiclePawn vehicle, DestroyMode mode)
    {
        if (vehicle.GetComp<MountedWeaponHolder>() == null ||
            mode is not (DestroyMode.Deconstruct or DestroyMode.Refund or DestroyMode.Cancel)) return;
        MountedWeaponHolder.Release(vehicle);
        var tree = vehicle.CompUpgradeTree;
        var install = MountedItems.For(tree.NodeUnlocking);
        if (install != null && tree.upgradeContainer.FirstOrDefault(install.Accepts) is Thing staged)
            vehicle.inventory.innerContainer.TryAddOrTransfer(staged);
    }
}

[HarmonyPatch(typeof(CompUpgradeTree), "Vehicles.IRefundable.get_Refunds")]
internal static class SkipReplacementItems
{
    private static void Postfix(CompUpgradeTree __instance, ref IEnumerable<(ThingDef thingDef, float count)> __result)
    {
        if (__instance.Vehicle.GetComp<MountedWeaponHolder>() == null) return;
        var items = __instance.Props.def.nodes.Select(node => MountedItems.For(node)?.Item).ToHashSet();
        if (MountedItems.For(__instance.NodeUnlocking) is IMountedItem staged &&
            __instance.upgradeContainer.FirstOrDefault(staged.Accepts) is Thing item) items.Add(item.def);
        __result = __result.Where(refund => !items.Contains(refund.thingDef));
    }
}
