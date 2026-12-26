using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RimWorld.Planet;
using SmashTools;
using Unity.Jobs;
using Vehicles;
using Vehicles.World;
using Verse;
using Waylith.UnityCompat;

#if RARITIES
namespace RoadMovie.Rarities;
#else
namespace RoadMovie;
#endif

// Exit to desktop bypasses Game.Dispose and VF's OnGameDisposing handler.
// Waylith raises this event after accepting the exit, before freeing native tiles.
internal static class VehicleWorldGridShutdown
{
    internal static void Register()
    {
        var app = UnityRuntime.Current.App;
        app.ShuttingDown -= OnShutdown;
        app.ShuttingDown += OnShutdown;
    }

    private static void OnShutdown()
    {
        // WorldGenerator assigns the finished world to the game on its worker.
        // Wait before reading the component list or joining the grid it creates.
        bool generated = FinishWorldGeneration();
        var world = Find.World;
        var grid = world?.components == null ? null : world.GetComponent<WorldVehiclePathGrid>();
        if (grid != null) FinishGridWork(grid);
        if ((!generated && LongEventHandler.AnyEventNowOrWaiting) || Current.CreatingWorld != null) return;
        if (Current.Game is { } game)
        {
            // The site selection page owns a completed world without any maps.
            bool preview = Current.ProgramState == ProgramState.Entry && game.InitData != null && game.Maps.Count == 0;
            if ((!preview && Current.ProgramState != ProgramState.Playing) || game.World?.components == null) return;
            // Game.Dispose joins VF's pathfinder and releases the maps and planet layers.
            // The ordinary scene change also clears VF's grid and detached components.
            game.Dispose();
            DisposeWorldGrid(grid);
            DetachedMapComponentCache<VehiclePositionManager>.ClearAll();
            var glow = typeof(DetachedMapComponent).Assembly.GetType("SmashTools.Rendering.GlowGridExtender");
            if (glow != null)
                GenGeneric.InvokeStaticMethodOnGenericType(typeof(DetachedMapComponentCache<>), glow, "ClearAll");
        }
        // Shared pools (including GlowGrid) also survive a prior return to the main menu.
        UnityData.DisposeStaticResources();
    }

    private static bool FinishWorldGeneration()
    {
        if (Current.ProgramState != ProgramState.Entry || !LongEventHandler.AnyEventNowOrWaiting) return false;
        // RimWorld has no public join for the dedicated thread started by
        // Page_CreateWorldParams. Never wait on unrelated loading or scene work.
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var handler = typeof(LongEventHandler);
        var active = handler.GetField("currentEvent", flags)?.GetValue(null);
        if (active?.GetType().GetField("eventTextKey")?.GetValue(active) is not "GeneratingWorld" ||
            handler.GetField("eventThread", flags)?.GetValue(null) is not Thread worker ||
            worker == Thread.CurrentThread) return false;
        worker.Join();
        return true;
    }

    // Only some VF builds implement IDisposable on WorldVehiclePathGrid.
    private static void DisposeWorldGrid(WorldComponent grid) => (grid as IDisposable)?.Dispose();

    private static void FinishGridWork(WorldVehiclePathGrid grid)
    {
        // VF has no public join operation. Look up the active implementation only at shutdown.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(WorldVehiclePathGrid);
        if (type.GetField("handle", flags)?.GetValue(grid) is JobHandle handle)
        {
            // Current VF combines the coastal, path cost and region jobs into one dependency.
            if (!handle.IsCompleted) handle.Complete();
            return;
        }

        // Workshop VF clears curTask and disposes its token source from the worker itself.
        // Keep the original task until it has stopped reading the world, even after cancellation.
        if (type.GetField("curTask", flags)?.GetValue(grid) is not Task { IsCompleted: false } task) return;
        if (type.GetProperty("Recalculating", flags)?.GetValue(grid) is true &&
            type.GetField("cts", flags)?.GetValue(grid) is CancellationTokenSource source)
        {
            try { source.Cancel(); }
            catch (ObjectDisposedException) { } // The worker already reached its finally block.
        }
        task.GetAwaiter().GetResult();
    }
}
