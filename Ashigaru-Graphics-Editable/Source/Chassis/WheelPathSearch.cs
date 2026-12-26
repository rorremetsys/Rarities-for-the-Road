using System;
using CoreLib.PathFinding;
using HarmonyLib;
using SmashTools;
using SmashTools.PathFinder;
using Unity.Collections;
using Vehicles;
using Verse;
using PathRequest = SmashTools.PathFinder.PathRequest;

namespace RoadMovie.Ashigaru;

// Hand a private, immutable occupancy snapshot to VF's normal path search.
// Asynchronous searches hold the snapshot until VF finishes or cancels them.
internal sealed class WheelPathSearch : IDisposable
{
    [ThreadStatic] private static WheelPathSearch current;
    private readonly WheelPathSearch previous;
    private readonly WheelMovement movement;
    private NativeArray<int> cells;

    private WheelPathSearch(WheelMovement movement)
    {
        this.movement = movement;
        previous = current;
        current = this;
    }

    internal static WheelPathSearch Begin(PathSettings settings) =>
        WheelMovement.For(settings.vehicle) is { Wide: true } movement ? new WheelPathSearch(movement) : null;

    internal static void Filter(in PathSettings settings, ref PathRequest request)
    {
        var search = current;
        if (search == null || search.movement.Truck != settings.vehicle) return;
        var truck = search.movement.Truck;
        var map = truck.Map;
        var manager = map.GetDetachedMapComponent<VehiclePositionManager>();
        if (manager.AllClaimants.Count < 2) return;
        var cells = search.cells = new NativeArray<int>(map.cellIndices.NumGridCells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        for (int i = 0; i < cells.Length; i++) cells[i] = -1;
        foreach (var other in manager.AllClaimants)
        {
            if (other == truck || !other.Spawned || search.movement.CanOverrun(other)) continue;
            bool separating = search.movement.Touching(other.thingIDNumber);
            foreach (var p in manager.ClaimedRect(other))
            {
                IntVec3 cell = new(p.x, 0, p.y);
                if (separating && truck.OccupiedRect().Contains(cell)) continue;
                if (cell.InBounds(map)) cells[map.cellIndices.CellToIndex(cell)] = other.thingIDNumber;
            }
        }
        request.entityCost = new EntityConfig(truck.thingIDNumber, cells.AsReadOnly(), VehiclePathGrid.ImpassableCost);
    }

    internal void TransferTo(ref IPathPromise promise)
    {
        if (!cells.IsCreated || promise == null) return;
        promise = new SearchPromise(promise, cells);
        cells = default;
    }

    public void Dispose()
    {
        current = previous;
        if (cells.IsCreated) cells.Dispose();
    }

    private sealed class SearchPromise(IPathPromise inner, NativeArray<int> buffer) : IPathPromise
    {
        public bool IsCompleted => inner.IsCompleted;
        public Path GetPath() => inner.GetPath();
        public void Cancel() { inner.Cancel(); Release(); }
        public void Dispose() { inner.Dispose(); Release(); }
        private void Release()
        {
            if (buffer.IsCreated) buffer.Dispose();
            buffer = default;
        }
    }
}

[HarmonyPatch(typeof(PathFinderManager), "MakeRequest")]
internal static class WheelSearchRequest
{
    private static void Postfix(in PathSettings settings, ref PathRequest __result) => WheelPathSearch.Filter(in settings, ref __result);
}

[HarmonyPatch(typeof(PathFinderManager), nameof(PathFinderManager.FindPath))]
internal static class WheelSearchImmediate
{
    private static void Prefix(PathSettings settings, out WheelPathSearch __state) => __state = WheelPathSearch.Begin(settings);
    private static void Finalizer(WheelPathSearch __state) => __state?.Dispose();
}

[HarmonyPatch(typeof(PathFinderManager), nameof(PathFinderManager.RequestPath))]
internal static class WheelSearchAsync
{
    private static void Prefix(PathSettings settings, out WheelPathSearch __state) => __state = WheelPathSearch.Begin(settings);
    private static void Postfix(ref IPathPromise __result, WheelPathSearch __state) => __state?.TransferTo(ref __result);
    private static void Finalizer(WheelPathSearch __state) => __state?.Dispose();
}
