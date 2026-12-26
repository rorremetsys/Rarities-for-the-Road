using HarmonyLib;
using Verse;
using Verse.AI;

namespace RoadMovie;

[HarmonyPatch]
internal static class AncientVehicleWreckLimit
{
    private const float WreckChance = 0.35f;
    private static readonly ThingDef Predator = ThingDef.Named("RM_AncientCataphractAPC");
    private static readonly ThingDef Perun = ThingDef.Named("RM_AncientPerun");

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GenSpawn), nameof(GenSpawn.CanSpawnAt))]
    private static void CheckWreck(ThingDef thingDef, Map map, ref bool __result)
    {
        if (!__result || map != MapGenerator.mapBeingGenerated) return;
        if (thingDef != Predator && thingDef != Perun) return;

        // The scatterer checks each planned wreck again just before spawning it.
        // The first successful placement excludes both models across all clusters on this map.
        __result = !HasWreck(map) && (IsStart(map) ? thingDef == Model(map) : HasWreckRoll(map));
    }

    private static bool IsStart(Map map) => Find.GameInitData?.startingTile == map.Tile;

    // The chance is per map. Rechecking a location or rolling another cluster cannot improve it.
    private static int MapSeed(Map map) => Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId);
    private static bool HasWreckRoll(Map map) => Rand.ChanceSeeded(WreckChance, Gen.HashCombineInt(MapSeed(map), 731059));
    private static ThingDef Model(Map map) => Rand.ChanceSeeded(0.5f, MapSeed(map)) ? Perun : Predator;

    private static bool HasWreck(Map map) => map.listerThings.ThingsOfDef(Predator).Count != 0
        || map.listerThings.ThingsOfDef(Perun).Count != 0;

    // RimWorld skips this callback when a different step replaces AncientJunkClusters (e.g. Scarlands).
    // Paths and fog are ready now, and the scatterer has already had its chance to place the wreck.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(GenStep), nameof(GenStep.PostMapInitialized))]
    private static void FinishGeneration(GenStep __instance, Map map)
    {
        if (__instance.def?.defName != "AncientJunkClusters") return;
        if (IsStart(map) || !HasWreckRoll(map) || HasWreck(map)) return;
        using (Rand.Block(Gen.HashCombineInt(MapSeed(map), 912817)))
            PlaceWreck(map);
    }

    internal static void EnsureStartingWreck(Map map)
    {
        if (!HasWreck(map) && !PlaceWreck(map))
            Log.Warning("[Rarities for the Road] No safe space for a starting vehicle wreck.");
    }

    private static bool PlaceWreck(Map map)
    {
        var model = Model(map);
        var start = MapGenerator.PlayerStartSpotValid ? MapGenerator.PlayerStartSpot : map.Center;
        return TryPlace(map, start, model) || TryPlace(map, start, model == Perun ? Predator : Perun);
    }

    private static bool TryPlace(Map map, IntVec3 start, ThingDef model)
    {
        bool Fits(IntVec3 root)
        {
            if (!GenSpawn.CanSpawnAt(model, root, map, Rot4.North, false)) return false;
            foreach (var cell in GenAdj.OccupiedRect(root, Rot4.North, model.Size))
            {
                if (!cell.Walkable(map) || cell.Roofed(map) || cell.Fogged(map)) return false;
                foreach (var thing in cell.GetThingList(map))
                    if (thing.def.category is not (ThingCategory.Plant or ThingCategory.Filth)) return false;
            }
            return MapGenerator.PlayerStartSpotValid
                ? map.reachability.CanReach(start, root, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly)
                : map.reachability.CanReachMapEdge(root, TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly));
        }

        // CellFinder exhausts the map if its random attempts miss. Relax only the distance preferences.
        if (!CellFinder.TryFindRandomCell(map, c => !c.CloseToEdge(map, 12) && !c.InHorDistOf(start, 30) && Fits(c), out var spot)
            && !CellFinder.TryFindRandomCell(map, Fits, out spot)) return false;

        GenSpawn.Spawn(model, spot, map, Rot4.North);
        return true;
    }
}

public sealed class StartingVehicleWreck : GameComponent
{
    public StartingVehicleWreck(Game game) { }

    public override void StartedNewGame()
    {
        if (Find.CurrentMap is { } map) AncientVehicleWreckLimit.EnsureStartingWreck(map);
    }
}
