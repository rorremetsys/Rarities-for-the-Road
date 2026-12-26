using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie.Quadro;

// VF counts physical ThingDefs. Packed equipment exposes the wrapper's def while its inner
// building identifies the ingredient. Other packed buildings must never satisfy this ingredient.
internal static class PackedIngredient
{
    internal static IMountedItem Required(CompUpgradeTree tree) =>
        tree?.upgrade is { Removal: false } &&
        MountedItems.For(tree.NodeUnlocking) is { Item.category: ThingCategory.Building } install
            ? install : null;

    internal static bool IsStaged(CompUpgradeTree tree, IMountedItem install) =>
        tree.upgradeContainer.Any(install.Accepts);
}

[HarmonyPatch(typeof(CompUpgradeTree), nameof(CompUpgradeTree.StoredCostSatisfied), MethodType.Getter)]
internal static class PackedEquipmentCost
{
    private static void Postfix(CompUpgradeTree __instance, ref bool __result)
    {
        if (PackedIngredient.Required(__instance) is not IMountedItem install) return;
        __result = PackedIngredient.IsStaged(__instance, install) && __instance.NodeUnlocking.ingredients.All(cost =>
            cost.thingDef == install.Item || __instance.upgradeContainer.TotalStackCountOfDef(cost.thingDef) >= cost.count);
    }
}

[HarmonyPatch(typeof(UpgradeNode), nameof(UpgradeNode.MaterialsRequired))]
internal static class PackedEquipmentMaterials
{
    private static void Postfix(UpgradeNode __instance, VehiclePawn vehicle, ref IEnumerable<ThingDefCountClass> __result)
    {
        var tree = vehicle.CompUpgradeTree;
        if (tree?.NodeUnlocking == __instance && PackedIngredient.Required(tree) is IMountedItem install &&
            PackedIngredient.IsStaged(tree, install))
            __result = __result.Where(cost => cost.thingDef != install.Item);
    }
}

public sealed class WorkGiver_BringPackedEquipment : WorkGiver_BringUpgradeMaterial
{
    public override JobDef JobDef => DefDatabase<JobDef>.GetNamed("RM_QuadroHaulPackedLauncher");

    protected override bool JobAvailable(Pawn pawn, VehiclePawn vehicle) =>
        PackedIngredient.Required(vehicle.CompUpgradeTree) is IMountedItem install &&
        !PackedIngredient.IsStaged(vehicle.CompUpgradeTree, install) && base.JobAvailable(pawn, vehicle);

    protected override Thing FindThingToPack(VehiclePawn vehicle, Pawn pawn, List<ThingDefCountClass> things) =>
        JobDriverLoadVehicleBase.Search.FindNearestThing(pawn, PackedIngredient.Required(vehicle.CompUpgradeTree).Accepts);
}

public sealed class JobDriver_BringPackedEquipment : JobDriver
{
    private CompUpgradeTree Tree => (TargetB.Thing as VehiclePawn)?.CompUpgradeTree;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(TargetA, job, 1, 1, null, errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
        this.FailOn(() => PackedIngredient.Required(Tree) is not IMountedItem install ||
            !install.Accepts(TargetA.Thing) || PackedIngredient.IsStaged(Tree, install) ||
            TargetB.Thing.Faction != pawn.Faction);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch)
            .FailOnDespawnedNullOrForbidden(TargetIndex.A);
        job.count = 1;
        yield return Toils_Haul.StartCarryThing(TargetIndex.A);
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
        yield return Toils_General.Do(() => Tree.AddToContainer(pawn.carryTracker.CarriedThing, 1));
    }
}
