using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Vehicles;
using Verse;

namespace RoadMovie.VehicleRefits;

public sealed class StyledUpgradeNode : UpgradeNode
{
    public StyleCategoryDef style;

    internal bool AvailableTo(VehiclePawn vehicle)
    {
        if (style == null) return true;
        // A newly generated NPC vehicle can arrive with a preset finish. Colony refit orders still use the local style.
        if (!vehicle.Spawned && vehicle.ParentHolder == null && vehicle.Faction is { IsPlayer: false } &&
            !vehicle.IsWorldPawn() && !vehicle.CompUpgradeTree.Upgrading) return true;
        if (Find.IdeoManager.classicMode)
            return Find.IdeoManager.selectedStyleCategories.Contains(style);
        return vehicle.Faction?.ideos?.PrimaryIdeo?.thingStyleCategories.Any(s => s.category == style) == true;
    }
}

public class RefitUpgradeTree : CompUpgradeTree
{
    private Faction orderingFaction;

    protected static RetextureDef BodyOf(UpgradeNode node) =>
        node.upgrades?.OfType<VehicleUpgrade>().FirstOrDefault(u => u.retextureDef != null)?.retextureDef;

    public override void CompTickRare()
    {
        base.CompTickRare();
        if (Vehicle.Spawned && Upgrading && !Allow(NodeUnlocking, upgrade.Removal))
            ClearUpgrade();
    }

    public override void OnDestroy()
    {
        if (Vehicle.Spawned && NodeUnlocking is StyledUpgradeNode)
            ClearUpgrade();
        base.OnDestroy();
    }

    protected virtual AcceptanceReport Check(UpgradeNode node, bool removal)
    {
        if (node is null) return false;
        if (Upgrading && NodeUnlocking != node) return "RM_RefitInProgress".Translate();
        if (Upgrading && orderingFaction != null && Vehicle.Faction != orderingFaction) return false;
        if (removal) return NodeUnlocked(node) && LastNodeUnlocked(node);
        if (node is StyledUpgradeNode styled && !styled.AvailableTo(Vehicle))
            return "RM_RefitStyleRequired".Translate(styled.style.LabelCap);
        if (NodeUnlocked(node) || Disabled(node)) return "VF_DisabledFromOtherNode".Translate();
        if (!PrerequisitesMet(node)) return "VF_MissingPrerequisiteUpgrade".Translate();
        return true;
    }

    private bool Allow(UpgradeNode node, bool removal)
    {
        AcceptanceReport result = Check(node, removal);
        if (!result && !result.Reason.NullOrEmpty())
            Messages.Message(result.Reason, Vehicle, MessageTypeDefOf.RejectInput, historical: false);
        return result.Accepted;
    }

    private bool Queue(UpgradeNode node, bool removal)
    {
        if (!Upgrading)
        {
            if (!Allow(node, removal)) return false;
            orderingFaction = node is StyledUpgradeNode && !removal ? Vehicle.Faction : null;
            return true;
        }
        Messages.Message("RM_RefitInProgress".Translate(), Vehicle, MessageTypeDefOf.RejectInput, historical: false);
        return false;
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        if (Scribe.mode == LoadSaveMode.Saving && !Upgrading) orderingFaction = null;
        Scribe_References.Look(ref orderingFaction, "refitOrderingFaction");
        if (Scribe.mode == LoadSaveMode.PostLoadInit && NodeUnlocking is StyledUpgradeNode && !upgrade.Removal)
            orderingFaction ??= Vehicle.Faction;
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(PrerequisitesMet))]
    private static class StylePrerequisite
    {
        private static void Postfix(CompUpgradeTree __instance, UpgradeNode node, ref bool __result)
        {
            if (__result && node is StyledUpgradeNode styled)
                __result = styled.AvailableTo(__instance.Vehicle);
        }
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(StartUnlock))]
    private static class InstallOrder
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node) =>
            __instance is not RefitUpgradeTree tree || tree.Queue(node, false);
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(RemoveUnlock))]
    private static class RemovalOrder
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node) =>
            __instance is not RefitUpgradeTree tree || tree.Queue(node, true);
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(FinishUnlock))]
    private static class Installation
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node) =>
            __instance is not RefitUpgradeTree tree || tree.Allow(node, tree.upgrade?.Removal == true);
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(ResetUnlock))]
    private static class Removal
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node) =>
            __instance is not RefitUpgradeTree tree || tree.Allow(node, true);
    }

    // With custom shaders disabled VF clears cosmetic skins at the end of Scribe.
    // An installed body has to survive even that reset, including on a hitched pawn.
    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.ExposeData))]
    private static class InstalledBodyAfterScribe
    {
        private static void Postfix(VehiclePawn __instance)
        {
            if (VehicleMod.settings.main.useCustomShaders || Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.PostLoadInit)
                || __instance.CompUpgradeTree is not RefitUpgradeTree tree) return;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (__instance.Destroyed) return;
                var body = tree.Props.def.nodes.Where(tree.NodeUnlocked).Select(BodyOf).FirstOrDefault(r => r != null);
                if (__instance.Retexture != body) __instance.SetRetexture(body);
            });
        }
    }
}

[StaticConstructorOnStartup]
internal static class RefitPatches
{
    static RefitPatches() => new Harmony("korvet.roadmovie.vehiclerefits").PatchAll(typeof(RefitPatches).Assembly);
}
