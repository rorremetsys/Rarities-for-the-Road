using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using RoadMovie.Integrations;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie.Lighting;

public sealed class VehicleHeadlampLayoutDef : Def
{
    public List<VehicleLampPositions> views;
    public bool combinedRearLamps;
}

public sealed class VehicleLampPositions
{
    // x is right of the vehicle centre and y is forward, in map cells.
    public Vector2 left, right, frontLeft, frontRight, rearLeft, rearRight;
    public List<Vector2> roof;
    public bool singleBeam;
}

public sealed class CompProperties_VehicleRoadLights : CompProperties
{
    public List<VehicleRoadLightBody> bodies;

    public CompProperties_VehicleRoadLights() => compClass = typeof(VehicleRoadLights);

    public override void ResolveReferences(ThingDef parentDef)
    {
        base.ResolveReferences(parentDef);
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            foreach (var body in bodies) body.LoadGraphics();
        });
    }

    internal VehicleRoadLightBody For(string path)
    {
        foreach (var body in bodies)
            if (path == body.bodyPath || body.alternateBodyPaths?.Contains(path) == true) return body;
        return null;
    }
}

public sealed class VehicleRoadLightBody
{
    public string bodyPath;
    public List<string> alternateBodyPaths;
    public string lightFolder;
    public int lensLayer = 1, cabLightLayer = 1;
    public VehicleHeadlampLayoutDef optics;
    internal Material[] LowBeams, Brakes, Markers, CabMarkers, RoofLights;
    internal Material NearBeam;

    internal void LoadGraphics()
    {
        string folder = lightFolder == null ? bodyPath.Substring(0, bodyPath.LastIndexOf('/') + 1) : lightFolder + "/";
        LowBeams = Load(folder + "LowBeam_");
        Brakes = Load(folder + "Brake_");
        Markers = Load(folder + "Markers_");
        if (cabLightLayer != 1)
            CabMarkers = Array.ConvertAll(VehicleLensGraphics.Directions, d => d.StartsWith("south", StringComparison.Ordinal)
                ? MaterialPool.MatFrom(folder + "CabMarkers_" + d, ShaderDatabase.TransparentPostLight) : null);
        if (HasRoofLights) RoofLights = Load(folder + "RoofLights_");
        NearBeam = MaterialPool.MatFrom("Things/Effects/RoadLights/NearBeam", ShaderDatabase.TransparentPostLight);
    }

    internal bool HasRoofLights => optics.views[0].roof?.Count > 0;

    internal VehicleLampPositions Lamps(Rot8 facing)
    {
        // Select the same body pose even on the save-loading thread, before VF
        // creates its per-vehicle recoloured materials for a fitted chassis.
        if (VehicleDiagonalGraphics.Classic(facing) && VehicleDiagonalGraphics.IsProjectTexture(bodyPath))
            facing = VehicleDiagonalGraphics.End(facing);
        return optics.views[facing.AsInt];
    }

    private static Material[] Load(string prefix) => Array.ConvertAll(VehicleLensGraphics.Directions,
        direction => MaterialPool.MatFrom(prefix + direction, ShaderDatabase.TransparentPostLight));
}

public sealed partial class VehicleRoadLights : VehicleComp, IParallelRenderer
{
    // VF exposes handbrake events, but its automatic approach braking is only
    // recorded on the acceleration controller. Read the live state in both cases.
    private static readonly Func<VehiclePathFollower, bool> BrakeOrZeroSpeed = ReadBrakeState();
    private readonly VehicleLowBeams beams = new();
    private readonly VehicleSignalGlow signals = new();
    private VehicleDrawTracker tracker;
    private PreRenderResults plane;
    private MaterialPropertyBlock tint;
    private int layout;
    private VehicleRoadLightBody bodyLights;
    private bool running, braking, hazards, fault, dipped, roof;
    private bool roofRequested;
    private bool? trafficLowBeams;
    private LightMode lowMode, hazardMode;
    private double hazardPhase;
    private CompProperties_VehicleRoadLights Props => (CompProperties_VehicleRoadLights)props;
    bool IParallelRenderer.IsDirty { get; set; }

    private static Func<VehiclePathFollower, bool> ReadBrakeState()
    {
        var path = Expression.Parameter(typeof(VehiclePathFollower));
        var controller = Expression.Field(path, "controller");
        var throttle = Expression.Field(controller, "throttle");
        var decelerate = Expression.Constant(Enum.Parse(throttle.Type, "Decelerate"));
        var stopped = Expression.LessThanOrEqual(Expression.Field(controller, "moveSpeed"), Expression.Constant(.001f));
        return Expression.Lambda<Func<VehiclePathFollower, bool>>(
            Expression.OrElse(Expression.Equal(throttle, decelerate), stopped), path).Compile();
    }

    public override void EventRegistration()
    {
        base.EventRegistration();
        foreach (var ev in new[] { VehicleEventDefOf.IgnitionOn, VehicleEventDefOf.IgnitionOff,
                     VehicleEventDefOf.OutOfFuel, VehicleEventDefOf.Refueled, VehicleEventDefOf.Repaired,
                     VehicleEventDefOf.DamageTaken, VehicleEventDefOf.UpgradeCompleted, VehicleEventDefOf.UpgradeRefundCompleted,
                     VehicleEventDefOf.PositionChanged, VehicleEventDefOf.RotationChanged })
            Vehicle.AddEvent(ev, Refresh);
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (tracker != Vehicle.DrawTracker)
        {
            tracker?.RemoveRenderer(this);
            tracker = Vehicle.DrawTracker;
            tracker.AddRenderer(this);
        }
        Refresh();
    }

    internal void SetTrafficLowBeams(bool? enabled)
    {
        if (trafficLowBeams == enabled) return;
        trafficLowBeams = enabled;
        Refresh();
    }

    public override void PostMapInit() => Refresh();
    public override void PostSwapMap() => Refresh();

    public override void CompTick()
    {
        var clock = Find.TickManager;
        if (hazards && !clock.Paused)
            hazardPhase = (hazardPhase + 1d / Mathf.Max(1f, clock.TickRateMultiplier)) % 60d;
        Refresh();
    }

    private void Refresh()
    {
        if (tracker == null || !parent.Spawned || parent.Destroyed || Vehicle.Dead) return;
        // Spawn setup also runs on the save-loading worker. Reading the chassis
        // definition here avoids creating VF materials outside the render thread.
        bodyLights = Props.For(Vehicle.Retexture?.graphicData?.texPath ?? Vehicle.VehicleDef.graphicData.texPath);
        bool fitted = bodyLights != null && !PlcControl.Offline(Vehicle);
        bool empty = Vehicle.CompFueledTravel?.EmptyTank == true;
        running = fitted && Vehicle.ignition.Drafted && !empty;
        dipped = fitted && (Vehicle.Faction?.IsPlayer != true && trafficLowBeams.HasValue
            ? trafficLowBeams.Value : Enabled(lowMode, running));
        roof = fitted && roofRequested && bodyLights.HasRoofLights;
        var path = Vehicle.vehiclePather;
        bool stunned = fitted && Vehicle.stances.stunner.Stunned;
        braking = running && (!path.Moving || path.Waiting || path.curPath == null || stunned || BrakeOrZeroSpeed(path));
        // CanMoveFinal also rejects a healthy car without a driver. Only loss
        // of actual mobility from its running gear, or an empty tank, is a hazard.
        fault = fitted && (empty || stunned || (!Vehicle.CanMove &&
            Vehicle.statHandler.StatEfficiency(VehicleStatDefOf.MoveSpeed) < 1f));
        // Silencing an emergency lasts until the car is operational again,
        // including a repair made while its lights were unfitted or off-map.
        if (fitted && !fault && hazardMode == LightMode.Off && UnityData.IsInMainThread)
            hazardMode = LightMode.Automatic;
        hazards = fitted && Enabled(hazardMode, fault);
        if (!hazards) hazardPhase = 0;
        if (!LightsActive)
        {
            ClearGround();
            return;
        }
        var lamps = bodyLights.Lamps(Vehicle.FullRotation);
        Vector3 center = UnityData.IsInMainThread && path.Moving ? Vehicle.DrawPos : Vehicle.TrueCenter();
        center.y = 0;
        signals.Update(Vehicle, center, lamps, SteadyBrake, MarkerStrength);
        if (dipped || roof) beams.Update(Vehicle, center, lamps, dipped, roof);
        else beams.Clear();
    }

    private void ClearGround()
    {
        beams.Clear();
        signals.Clear();
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref hazardPhase, "roadHazardPhase", 0d);
        Scribe_Values.Look(ref lowMode, "roadLowBeamMode", LightMode.Automatic);
        Scribe_Values.Look(ref hazardMode, "roadHazardMode", LightMode.Automatic);
        Scribe_Values.Look(ref roofRequested, "roadRoofLights");
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        ClearGround();
        tracker?.RemoveRenderer(this);
        tracker = null;
        trafficLowBeams = null;
        plane = default;
        base.PostDeSpawn(map, mode);
    }

    public override void Notify_Killed(Map previousMap, DamageInfo? dinfo = null)
    {
        ClearGround();
        base.Notify_Killed(previousMap, dinfo);
    }

    public override void PostDestroy(DestroyMode mode, Map previousMap)
    {
        ClearGround();
        base.PostDestroy(mode, previousMap);
    }

    private bool LightsActive => running || dipped || hazards || roof;
    // A combination stop/turn lens follows the flasher while both functions are on.
    private bool SteadyBrake => braking && !(hazards && bodyLights.optics.combinedRearLamps);

    private float MarkerStrength => hazards
        ? Mathf.Lerp(running || dipped ? .18f : 0f, 1f, .5f - .5f * Mathf.Cos((float)hazardPhase * (2f * Mathf.PI / 60f)))
        : running || dipped ? .18f : 0f;

    public void DynamicDrawPhaseAt(DrawPhase phase, in TransformData transformData, bool forceDraw = false)
    {
        if (!LightsActive || Vehicle.Dead || bodyLights?.LowBeams == null || phase == DrawPhase.EnsureInitialized) return;
        if (phase == DrawPhase.ParallelPreDraw || !plane.valid)
        {
            var body = Vehicle.VehicleGraphic;
            plane = body.ParallelGetPreRenderResults(in transformData, forceDraw, Vehicle);
            layout = VehicleLensGraphics.Layout(body, transformData.orientation, in plane);
        }
        if (phase != DrawPhase.Draw) return;
        if (plane.draw)
        {
            bool cab = bodyLights.cabLightLayer != 1 && layout is 2 or 5 or 6;
            int layer = cab ? bodyLights.cabLightLayer : bodyLights.lensLayer;
            if (dipped)
            {
                beams.DrawNear(plane.position, bodyLights.NearBeam, bodyLights.optics.views[layout], ref tint);
                VehicleLensGraphics.Draw(in plane, bodyLights.LowBeams[layout], 1f, ref tint, layer);
            }
            if (roof) VehicleLensGraphics.Draw(in plane, bodyLights.RoofLights[layout], 1f, ref tint, layer);
            if (SteadyBrake) VehicleLensGraphics.Draw(in plane, bodyLights.Brakes[layout], 1f, ref tint, bodyLights.lensLayer);
            VehicleLensGraphics.Draw(in plane, bodyLights.Markers[layout], MarkerStrength, ref tint, bodyLights.lensLayer);
            if (cab) VehicleLensGraphics.Draw(in plane, bodyLights.CabMarkers[layout], MarkerStrength, ref tint, layer);
        }
        plane = default;
    }
}
