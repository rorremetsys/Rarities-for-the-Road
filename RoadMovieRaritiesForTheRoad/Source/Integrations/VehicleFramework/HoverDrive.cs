using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

public sealed class CompProperties_HoverDrive : CompProperties
{
    public bool hasRamp = true;

    public CompProperties_HoverDrive() => compClass = typeof(HoverDrive);
}

public sealed class HoverDrive : VehicleComp
{
    private const int Travel = 24;
    private const float Clearance = .24f;
    private float lift;
    private float obstacleLift;
    private float nozzleTravel;
    private int ramp;
    private int hold;
    private Material frame;
    private string lastPath;
    private Material original;
    private string frameFolder;

    private bool HasRamp => ((CompProperties_HoverDrive)props).hasRamp;

    public override bool TickByRequest => false;
    internal float Height => PlcControl.Offline(Vehicle) ? 0f :
        (.48f + Mathf.SmoothStep(0f, Clearance, obstacleLift)) * lift / Travel;
    internal string Pose => ramp > 0 ? ramp < 9 ? "Opening" : "Open" :
        !PlcControl.Offline(Vehicle) && nozzleTravel > 0 ? nozzleTravel < 16 ? "Starting" : "Running" : null;

    private float Efficiency(string tag)
    {
        float total = 0f;
        int count = 0;
        foreach (var part in Vehicle.statHandler.components)
        {
            if (part.props.tags?.Contains(tag) != true) continue;
            total += part.Efficiency;
            count++;
        }
        return count > 0 ? total / count : 0f;
    }

    // VF caps MoveSpeed at the mean of the two priority lift motors.
    // Operational fans cannot compensate for an immobile set of nozzles.
    [HarmonyPatch(typeof(VehicleStatHandler), nameof(VehicleStatHandler.StatEfficiency))]
    private static class NozzleLimit
    {
        private static void Postfix(VehiclePawn ___vehicle, VehicleStatDef statDef, ref float __result)
        {
            if (statDef != VehicleStatDefOf.MoveSpeed || ___vehicle.GetComp<HoverDrive>() is not { } drive) return;
            // A moving vehicle's acceleration controller can query speed before
            // VF rebinds the saved components to their definitions.
            if (Scribe.mode == LoadSaveMode.PostLoadInit && ___vehicle.statHandler.components is not [{ props: not null }, ..]) return;
            __result = Mathf.Min(__result, drive.Efficiency("RM_MotorWheel"));
        }
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (respawningAfterLoad) Vehicle.statHandler.MarkAllDirty();
    }

    public override void EventRegistration()
    {
        base.EventRegistration();
        if (!HasRamp) return;
        Vehicle.AddEvent(VehicleEventDefOf.PawnEntered, Transfer);
        Vehicle.AddEvent(VehicleEventDefOf.PawnExited, Transfer);
    }

    private void Transfer()
    {
        if (Vehicle.Spawned && !Vehicle.vehiclePather.Moving) hold = 72;
    }

    public override void CompTick()
    {
        if (!Vehicle.Spawned) return;
        bool online = !PlcControl.Offline(Vehicle);
        if (!online) obstacleLift = lift = nozzleTravel = 0f;
        if (Vehicle.vehiclePather.Moving) hold = 0;
        bool powered = online && hold == 0 && Vehicle.ignition.Drafted && !Vehicle.CompFueledTravel.EmptyTank;
        if (hold > 0) hold--;
        if (nozzleTravel == 0f && (hold > 0 || ramp > 0))
        {
            ramp = Mathf.Clamp(ramp + (hold > 0 ? 1 : -1), 0, 16);
            return;
        }

        // The four pivots share the same 0 / 45 / 90 degree sprite sequence.
        // Return to rest even if all drives fail during boarding or a turn.
        float fans = powered ? Efficiency("RM_ElectricMotor") : 0f;
        float pivots = fans > 0f ? Efficiency("RM_MotorWheel") : 0f;
        nozzleTravel = pivots > 0f ? Mathf.MoveTowards(nozzleTravel, Travel, pivots) : Mathf.Max(0f, nozzleTravel - 1f);
        lift = Mathf.MoveTowards(lift, nozzleTravel * fans, 1f);
        var pather = Vehicle.vehiclePather;
        bool over = lift > 0f && (AboveObstacle(Vehicle.Position) ||
            pather.Moving && pather.nextCell.IsValid && AboveObstacle(pather.nextCell));
        obstacleLift = Mathf.MoveTowards(obstacleLift, over ? 1f : 0f, over ? 1f / 8f : 1f / 14f);
        if (lift >= Travel / 2 && Vehicle.IsHashIntervalTick(5)) ThrowDust();
    }

    private bool AboveObstacle(IntVec3 root)
    {
        var size = Vehicle.VehicleDef.Size;
        var map = Vehicle.Map;
        foreach (var point in new CoreLib.EntityRect(root.x, root.z, size.x, size.z, new CoreLib.Orientation(Vehicle.FullRotation.AsInt)))
        {
            var cell = new IntVec3(point.x, 0, point.y);
            if (cell.InBounds(map) && map.edificeGrid[cell] is { } building && LowObstacle(building.def)) return true;
        }
        return false;
    }

    private static bool LowObstacle(ThingDef def) =>
        def.category == ThingCategory.Building && def.passability == Traversability.PassThroughOnly &&
        !def.holdsRoof && (def.IsFence || def.fillPercent is > 0f and <= .55f && def.pathCost > 0);

    internal static bool ClearsObstacle(VehicleDef model, ThingDef def) =>
        LowObstacle(def) && model.HasComp(typeof(HoverDrive));

    private void ThrowDust()
    {
        Vector3 center = Vehicle.DrawPos;
        Map map = Vehicle.Map;
        if (!center.ShouldSpawnMotesAt(map)) return;
        // Alternate opposing nozzles. Stagger the plumes even when several APCs are parked.
        int tick = Find.TickManager.TicksGame + Vehicle.thingIDNumber;
        float end = (tick / 5 & 1) == 0 ? 1f : -1f;
        float heading = Vehicle.FullRotation.AsAngle;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 motor = new Vector3(side * 1.79f, 0, side * end > 0 ? 1.72f : -2.30f).RotatedBy(heading);
            float swirl = Mathf.Sin(tick * .37f + side);
            var puff = FleckMaker.GetDataStatic(center + motor, map, FleckDefOf.DustPuffThick, 1.98f + .36f * swirl);
            // Counter the warm tint baked into the vanilla DustPuff texture.
            puff.instanceColor = new Color(.725f, .837f, 1f, .87f * lift / Travel);
            puff.solidTimeOverride = .14f;
            puff.velocityAngle = heading + side * 90f - end * 25f + swirl * 19f;
            puff.velocitySpeed = 2.1f + .45f * swirl;
            puff.rotationRate = 55f * side;
            map.flecks.CreateFleck(puff);
        }
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref lift, "rmHoverLift");
        Scribe_Values.Look(ref obstacleLift, "rmHoverObstacleLift");
        Scribe_Values.Look(ref nozzleTravel, "rmNozzleTravel");
        Scribe_Values.Look(ref ramp, "rmRampPosition");
        Scribe_Values.Look(ref hold, "rmRampHold");
    }

    public override void Notify_ColorChanged()
    {
        base.Notify_ColorChanged();
        lastPath = null;
    }

    internal Material Frame(Material source, string direction)
    {
        if (Pose is not { } pose) return source;
        string body = Vehicle.VehicleDef.graphicData.texPath;
        frameFolder ??= body[..(body.LastIndexOf('/') + 1)];
        string path = frameFolder + pose + "_" + direction;
        if (lastPath == path && original == source && frame.color == source.color) return frame;
        if (frame != null) Object.Destroy(frame);
        original = source;
        frame = new Material(source);
        frame.mainTexture = ContentFinder<Texture2D>.Get(path);
        frame.SetTexture("_MaskTex", ContentFinder<Texture2D>.Get(path + "m"));
        lastPath = path;
        return frame;
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        if (frame != null) Object.Destroy(frame);
        lastPath = null;
        frame = original = null;
        base.PostDeSpawn(map, mode);
    }

    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.DynamicDrawPhaseAt))]
    private static class LiftChassis
    {
        private static void Prefix(VehiclePawn __instance, ref Vector3 drawLoc)
        {
            if (__instance.GetComp<HoverDrive>() is { } drive) drawLoc.z += drive.Height;
        }
    }

    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.TurretLocation), MethodType.Getter)]
    private static class LiftMount
    {
        private static void Postfix(VehicleTurret __instance, ref Vector3 __result)
        {
            if (__instance.vehicle?.GetComp<HoverDrive>() is { } drive) __result.z += drive.Height;
        }
    }

    // VF applies mod extensions and terrain tags after PostDefDatabase. Finalize
    // hover costs after both, before VF groups vehicles into shared path grids.
    [HarmonyPatch(typeof(PathingHelper), nameof(PathingHelper.LoadTerrainDefaults))]
    private static class HoverCosts
    {
        private static void Postfix()
        {
            foreach (var model in DefDatabase<VehicleDef>.AllDefsListForReading)
            {
                if (!model.HasComp(typeof(HoverDrive))) continue;
                var props = model.properties;
                foreach (var terrain in DefDatabase<TerrainDef>.AllDefsListForReading)
                    if (VehiclePathGrid.TerrainCostAt(model, terrain) < VehiclePathGrid.ImpassableCost)
                        props.customTerrainCosts[terrain] = 0;
                foreach (var thing in DefDatabase<ThingDef>.AllDefsListForReading)
                    if (LowObstacle(thing) || VehiclePathGrid.ThingCostOf(model, thing) is > 0 and < VehiclePathGrid.ImpassableCost)
                        props.customThingCosts[thing] = 0;
            }
        }
    }

    // Hostile VF drivers normally ram every edifice in their next footprint,
    // even when the cost grid permits passage. Filter only that collision read.
    [HarmonyPatch(typeof(VehiclePathFollower), "SetupMoveIntoNextCell")]
    private static class HoverCollision
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.operand is MethodInfo { Name: "get_Item" } getter && getter.DeclaringType == typeof(EdificeGrid))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(HoverCollision), nameof(Contact)));
                }
            }
        }

        private static Building Contact(Building building, VehiclePathFollower follower) =>
            building != null && ClearsObstacle(follower.vehicle.VehicleDef, building.def) ? null : building;
    }

    // Only change VF's choice among already filtered edge cells. Keep the native
    // spawn, recovery, lord transfer and all fallbacks when the ramp is blocked.
    [HarmonyPatch(typeof(Ext_Vehicles), nameof(Ext_Vehicles.SpawnPawnNearVehicle))]
    private static class RearExit
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.operand is MethodInfo { Name: "TryRandomElement" })
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(RearExit), nameof(Choose)));
                }
                else yield return instruction;
            }
        }

        private static bool Choose(IEnumerable<IntVec3> cells, out IntVec3 result, VehiclePawn vehicle)
        {
            if (vehicle.GetComp<HoverDrive>() is { HasRamp: true })
            {
                var rear = vehicle.Position - vehicle.Rotation.FacingCell * (vehicle.def.size.z / 2 + 1);
                result = cells.OrderBy(c => c.DistanceToSquared(rear)).FirstOrDefault(IntVec3.Invalid);
                return result.IsValid;
            }
            return cells.TryRandomElement(out result);
        }
    }
}
