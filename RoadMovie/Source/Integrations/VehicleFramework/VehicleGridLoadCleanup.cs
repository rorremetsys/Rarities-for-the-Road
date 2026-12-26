using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Vehicles;
using Vehicles.World;
using Verse;

#if RARITIES
namespace RoadMovie.Rarities;
#else
namespace RoadMovie;
#endif

// During loading RimWorld fills components twice. The first list is replaced by
// Scribe. VF subscribes path grids to map events in their constructors, so even
// disposing the discarded grids would leave listeners pointing at freed data.
[HarmonyPatch]
internal static class VehicleGridLoadCleanup
{
    [ThreadStatic] private static bool loadingDefaults;

#if RARITIES
    private static bool Prepare() => !ModsConfig.IsActive("Korvet.RoadMovie");
#endif

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Map), nameof(Map.ConstructComponents));
        yield return AccessTools.Method(typeof(World), nameof(World.ConstructComponents));
    }

    private static void Prefix(out bool __state)
    {
        __state = loadingDefaults;
        loadingDefaults = Scribe.mode == LoadSaveMode.LoadingVars;
    }

    private static void Finalizer(bool __state) => loadingDefaults = __state;

    public static List<Type> FilterDefaults(List<Type> types)
    {
        // ExposeComponents restores the saved instance or fills in a missing
        // component on the second pass. Never mutate the shared GenTypes list.
        if (!loadingDefaults) return types;
        return types.FindAll(type => type != typeof(VehiclePathingSystem) &&
            type != typeof(WorldVehiclePathGrid) && type != typeof(WorldVehiclePathfinder));
    }
}

[HarmonyPatch]
internal static class VehicleGridComponentTypes
{
#if RARITIES
    private static bool Prepare() => !ModsConfig.IsActive("Korvet.RoadMovie");
#endif

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Map), "FillComponents");
        yield return AccessTools.Method(typeof(World), "FillComponents");
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var subclasses = AccessTools.Method(typeof(GenTypes), nameof(GenTypes.AllSubclassesNonAbstract), new[] { typeof(Type) });
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.Calls(subclasses))
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(VehicleGridLoadCleanup), nameof(VehicleGridLoadCleanup.FilterDefaults)));
        }
    }
}
