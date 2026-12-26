using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace RoadMovie;

[StaticConstructorOnStartup]
internal static class VehicleRestorationFrames
{
    static VehicleRestorationFrames()
    {
        foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (def.GetCompProperties<CompProperties_RestoreVehicleWreck>()?.restoration?.frameDef is { } frame)
                frame.thingClass = typeof(VehicleRestorationFrame);
        }
    }
}

[HarmonyPatch(typeof(Frame), nameof(Frame.FailConstruction))]
internal static class VehicleRestorationConstructionFailure
{
    private static bool Prefix(Frame __instance, Pawn worker)
    {
        if (__instance is not VehicleRestorationFrame frame) return true;

        frame.Destroy(DestroyMode.FailConstruction);
        worker.GetLord()?.Notify_ConstructionFailed(worker, frame, null);
        return false;
    }
}

[HarmonyPatch(typeof(ThingUtility), nameof(ThingUtility.CheckAutoRebuildOnDestroyed))]
internal static class VehicleRestorationAutoRebuild
{
    private static bool Prefix(Thing thing) => thing is not VehicleRestorationFrame;
}

public sealed class VehicleRestorationFrame : Frame
{
    private Thing wreck;

    internal void HoldWreck(Thing source) => wreck = source;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref wreck, "wreck");
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        var map = Map;
        base.Destroy(mode);
        if (wreck == null) return;

        if (map != null && mode is DestroyMode.Cancel or DestroyMode.FailConstruction)
        {
            ReturnWreck(map);
            if (mode == DestroyMode.FailConstruction)
                Messages.Message("RM_RestoreVehicleWreckFailed".Translate(), new TargetInfo(Position, map),
                    MessageTypeDefOf.NegativeEvent);
            return;
        }

        wreck.Destroy();
        wreck = null;
    }

    internal void ReturnWreck(Map map)
    {
        var source = wreck;
        wreck = null;
        GenSpawn.Spawn(source, source.Position, map, source.Rotation, WipeMode.VanishOrMoveAside);
    }
}
