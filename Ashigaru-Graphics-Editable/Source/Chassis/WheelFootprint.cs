using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using CoreLib;
using HarmonyLib;
using RimWorld;
using SmashTools;
using Unity.Collections;
using Unity.Mathematics;
using Vehicles;
using Verse;
using Verse.AI;

namespace RoadMovie.Ashigaru;

// Route only geometry and navigation to the VF path profile. The vehicle's
// identity, rendering, roles, stat settings and Scribe references keep their own Def.
[HarmonyPatch]
internal static class WheelFootprint
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var method in AccessTools.GetDeclaredMethods(typeof(Ext_Vehicles)))
            if (method.Name is "VehicleRect" or "MinRect" or "MaxRect" or "PadForHitbox" or "LocationRestrictedBySize"
                or "DrivableFast" or "CanTraverseTerrainAt" or "Standable" or "StandableRect" or "StandableUnknownOrientation"
                && method.GetParameters() is { Length: > 0 } args && Array.Exists(args, p => p.ParameterType == typeof(VehiclePawn)))
                yield return method;
        foreach (var method in AccessTools.GetDeclaredMethods(typeof(VehicleReachabilityUtility)))
            if (Array.Exists(method.GetParameters(), p => p.ParameterType == typeof(VehiclePawn))) yield return method;
        foreach (string name in new[] { "RecacheComponents", "StartPath", "EntityRectAt", "VehicleFootPrint" })
            yield return AccessTools.Method(typeof(VehiclePathFollower), name);
        yield return AccessTools.Method(typeof(VehiclePositionManager), nameof(VehiclePositionManager.ClaimPosition), new[] { typeof(VehiclePawn), typeof(IntVec3), typeof(Rot8) });
        yield return AccessTools.Method(typeof(VehiclePathingSystem), nameof(VehiclePathingSystem.RequestGridsFor), new[] { typeof(VehiclePawn) });
        yield return AccessTools.Method(typeof(PathSettings), nameof(PathSettings.For), new[] { typeof(VehiclePawn) });
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code) =>
        code.MethodReplacer(AccessTools.PropertyGetter(typeof(VehiclePawn), nameof(VehiclePawn.VehicleDef)),
            AccessTools.Method(typeof(WheelMovement), nameof(WheelMovement.PathDef)));
}

[HarmonyPatch(typeof(GenAdj), nameof(GenAdj.OccupiedRect), new[] { typeof(Thing) })]
internal static class WheelMapRect
{
    private static void Postfix(Thing t, ref CellRect __result)
    {
        if (WheelMovement.For(t)?.Wide == true)
            __result = GenAdj.OccupiedRect(t.Position, t.Rotation, WheelMovement.Profile.size);
    }
}

[HarmonyPatch(typeof(Thing), nameof(Thing.RotatedSize), MethodType.Getter)]
internal static class WheelRotatedSize
{
    private static void Postfix(Thing __instance, ref IntVec2 __result)
    {
        if (WheelMovement.For(__instance)?.Wide == true) __result = WheelMovement.Profile.size;
    }
}

// The pathfinder stops at the 5x5 wheels. Verse's Touch check otherwise uses the
// stock 2x5 Def and interrupts a pawn that arrived alongside the raised truck.
[HarmonyPatch(typeof(GenAdj), nameof(GenAdj.AdjacentTo8WayOrInside), typeof(IntVec3), typeof(Thing))]
internal static class WheelTouchArea
{
    private static void Postfix(IntVec3 root, Thing t, ref bool __result)
    {
        if (!__result && WheelMovement.For(t)?.Wide == true)
            __result = root.AdjacentTo8WayOrInside(t.Position, t.Rotation, WheelMovement.Profile.size);
    }
}

[HarmonyPatch(typeof(PathingHelper), nameof(PathingHelper.AnyVehicleBlockingPathAt))]
internal static class CarLookAhead
{
    private static void Postfix(IntVec3 cell, VehiclePawn vehicle, ref VehiclePawn __result)
    {
        if (__result == null || WheelMovement.For(vehicle) is not { Wide: true } movement) return;
        if (movement.CanOverrun(__result) || movement.Touching(__result.thingIDNumber) && vehicle.OccupiedRect().Contains(cell))
            __result = null;
    }
}

[HarmonyPatch(typeof(Ext_Vehicles), nameof(Ext_Vehicles.DrivableFast), new[] { typeof(VehiclePawn), typeof(int) })]
internal static class CarDrivableCell
{
    private static void Postfix(VehiclePawn vehicle, int index, ref bool __result)
    {
        if (__result || WheelMovement.For(vehicle) is not { Wide: true } movement) return;
        var map = vehicle.Map;
        var cell = map.cellIndices.IndexToCell(index);
        var car = map.GetDetachedMapComponent<VehiclePositionManager>().ClaimedBy(cell);
        if (car != null && (movement.CanOverrun(car) || movement.Touching(car.thingIDNumber) && vehicle.OccupiedRect().Contains(cell)))
            __result = map.GetCachedMapComponent<VehiclePathingSystem>()[WheelMovement.Profile].VehiclePathGrid.WalkableFast(index);
    }
}

// VF searches for an empty spawn site, then Verse can move an impassable pawn's
// neighbour. During a load, both original vehicles must keep their saved cells.
[HarmonyPatch(typeof(GenSpawn), nameof(GenSpawn.Spawn), new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(Rot4), typeof(WipeMode), typeof(bool), typeof(bool) })]
internal static class RestoreWheelContact
{
    private static readonly AccessTools.FieldRef<Pawn_PathFollower, Pawn> PawnOf = AccessTools.FieldRefAccess<Pawn_PathFollower, Pawn>("pawn");

    [HarmonyPriority(Priority.Last)]
    private static void Prefix(Thing newThing, ref IntVec3 loc, Map map, bool respawningAfterLoad)
    {
        if (!respawningAfterLoad || map == null || newThing is not VehiclePawn vehicle) return;
        var wheels = WheelMovement.For(vehicle);
        if (loc != vehicle.Position && (wheels != null || WheelMovement.LowCars.Contains(vehicle.def)))
        {
            foreach (var other in map.GetDetachedMapComponent<VehiclePositionManager>().AllClaimants)
                if (SavedPair(vehicle, other) && vehicle.OccupiedRect().Overlaps(other.OccupiedRect()))
                {
                    loc = vehicle.Position;
                    break;
                }
        }
        if (wheels?.Wide == true) loc = WheelMovement.BoundedCenter(vehicle, map, loc);
    }

    private static bool SavedPair(VehiclePawn a, VehiclePawn b) =>
        WheelMovement.For(a)?.Touching(b.thingIDNumber) == true || WheelMovement.For(b)?.Touching(a.thingIDNumber) == true;

    private static bool Recover(Pawn_PathFollower pather, bool error, Thing spawned, bool loading)
    {
        if (loading && spawned is VehiclePawn incoming && PawnOf(pather) is VehiclePawn present && SavedPair(incoming, present)) return true;
        return pather.TryRecoverFromUnwalkablePosition(error);
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var recover = AccessTools.Method(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.TryRecoverFromUnwalkablePosition));
        foreach (var op in code)
        {
            if (op.Calls(recover))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)5);
                yield return CodeInstruction.Call(typeof(RestoreWheelContact), nameof(Recover));
            }
            else yield return op;
        }
    }
}

[HarmonyPatch(typeof(VehiclePathFollower), "TryEnterNextPathCell")]
internal static class RecheckWheelPassage
{
    private static bool Prefix(VehiclePathFollower __instance, VehiclePawn ___vehicle, LocalTargetInfo ___destination)
    {
        if (WheelMovement.For(___vehicle) is not { Wide: true } movement || __instance.curPath == null ||
            !__instance.nextCell.IsValid || __instance.nextCell == ___vehicle.Position || movement.CanEnter(__instance.nextCell)) return true;
        if (___destination.IsValid && movement.TryReplan(__instance.nextCell, ___destination.Cell))
        {
            __instance.StopDead();
            __instance.StartPath(___destination, PathEndMode.OnCell);
            return false;
        }
        __instance.PatherFailed();
        if (___vehicle.Faction == Faction.OfPlayer)
            Messages.Message("RM_AshigaruPassageBlocked".Translate(), ___vehicle, MessageTypeDefOf.RejectInput, false);
        return false;
    }
}

[HarmonyPatch(typeof(VehiclePathFollower), "UpdateVehiclePosition")]
internal static class WheelContact
{
    private static void Prefix(VehiclePawn ___vehicle, out IntVec3 __state) => __state = ___vehicle.Position;

    private static void Postfix(VehiclePawn ___vehicle, IntVec3 __state)
    {
        if (___vehicle.Position != __state && WheelMovement.For(___vehicle) is { Wide: true } movement) movement.Moved();
    }
}

// VF stores a single primary claimant per cell, together with each actor's
// complete EntityRect. When the primary leaves, promote the surviving occupant.
[HarmonyPatch(typeof(VehiclePositionManager), nameof(VehiclePositionManager.ReleaseClaimed))]
internal static class WheelClaimRelease
{
    private static void Prefix(VehiclePositionManager __instance, VehiclePawn vehicle, out EntityRect __state) =>
        __state = WheelMovement.For(vehicle)?.Wide == true || WheelMovement.LowCars.Contains(vehicle.def) ? __instance.ClaimedRect(vehicle) : default;

    private static void Postfix(VehiclePositionManager __instance, VehiclePawn vehicle, EntityRect __state,
        ConcurrentDictionary<IntVec3, VehiclePawn> ___occupiedCells, NativeArray<int> ___thingIdGrid)
    {
        if (__state.size.x == 0 || !vehicle.Spawned) return;
        var map = vehicle.Map;
        foreach (var survivor in __instance.AllClaimants)
        {
            if (survivor == vehicle || !survivor.Spawned || WheelMovement.For(survivor)?.Wide != true &&
                (WheelMovement.For(vehicle)?.Wide != true || !WheelMovement.LowCars.Contains(survivor.def))) continue;
            var rect = __instance.ClaimedRect(survivor);
            int reach = Math.Max(rect.size.x, rect.size.y) + Math.Max(__state.size.x, __state.size.y);
            if (Math.Abs(rect.position.x - __state.position.x) > reach || Math.Abs(rect.position.y - __state.position.y) > reach) continue;
            foreach (int2 q in rect)
            {
                IntVec3 cell = new(q.x, 0, q.y);
                if (!cell.InBounds(map) || __instance.ClaimedBy(cell) != null) continue;
                foreach (var p in __state)
                    if (q.Equals(p))
                    {
                        if (___occupiedCells.TryAdd(cell, survivor)) ___thingIdGrid[map.cellIndices.CellToIndex(cell)] = survivor.thingIDNumber;
                        break;
                    }
            }
        }
    }
}
