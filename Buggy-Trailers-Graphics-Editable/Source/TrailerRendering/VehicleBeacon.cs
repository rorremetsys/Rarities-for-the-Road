using System.Collections.Generic;
using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;
using Verse.Glow;

namespace RoadMovie.BuggyTrailers;

public sealed class LightbarArtwork
{
    public string overlayPath;
    public string flashTexPath;
    internal Material[,] Materials { get; set; }
}

public sealed class CompProperties_VehicleBeacon : CompProperties
{
    public string iconPath;
    public string activeIconPath;
    public string flashTexPath;
    public string upgradeKey;
    public string overlayIdentifier;
    public List<LightbarArtwork> alternateArtwork;
    internal Material[,] FlashMaterials { get; private set; }
    internal Texture2D Icon { get; private set; }
    internal Texture2D ActiveIcon { get; private set; }
    public float glowRadius = 12f;
    public ColorInt redLight = new ColorInt(214, 40, 44, 0);
    public ColorInt blueLight = new ColorInt(38, 84, 214, 0);
    public CompProperties_VehicleBeacon() => compClass = typeof(VehicleBeacon);

    public override void ResolveReferences(ThingDef parentDef)
    {
        base.ResolveReferences(parentDef);
        LongEventHandler.ExecuteWhenFinished(LoadGraphics);
    }

    private void LoadGraphics()
    {
        Icon = ContentFinder<Texture2D>.Get(iconPath);
        ActiveIcon = activeIconPath.NullOrEmpty() ? Icon : ContentFinder<Texture2D>.Get(activeIconPath);
        FlashMaterials = LoadFlashes(flashTexPath);
        if (alternateArtwork != null)
            foreach (LightbarArtwork bar in alternateArtwork)
                bar.Materials = LoadFlashes(bar.flashTexPath);
    }

    internal Material[,] FlashesFor(string overlayPath)
    {
        if (alternateArtwork != null)
            foreach (LightbarArtwork bar in alternateArtwork)
                if (bar.overlayPath == overlayPath) return bar.Materials;
        return FlashMaterials;
    }

    private static Material[,] LoadFlashes(string prefix)
    {
        string[] directions = VehicleLensGraphics.Directions;
        var materials = new Material[directions.Length, 3];
        for (int d = 0; d < directions.Length; d++)
            for (int pulse = 1; pulse <= 2; pulse++)
            {
                string path = prefix + (pulse == 1 ? "Red_" : "Blue_") + directions[d];
                materials[d, pulse] = MaterialPool.MatFrom(path, ShaderDatabase.TransparentPostLight);
            }
        return materials;
    }
}

public sealed class VehicleBeacon : VehicleComp, IParallelRenderer
{
    // Keep the saved phase on the same 216-unit timeline when tuning playback.
    private const int HalfCycle = 108;
    private const int Fade = 36;
    private const int GroundStep = 4;
    private const int NormalTicksPerCycle = 120;
    private const double PhasePerNormalTick = 2d * HalfCycle / NormalTicksPerCycle;
    private bool lightsEnabled;
    private double phaseTicks = -Fade;
    private VehicleDrawTracker registeredTracker;
    private PreRenderResults results;
    private Material[,] flashes;
    private int layout;
    private MaterialPropertyBlock lensTint;
    private Map lightMap;
    private int? lightHandle;
    private IntVec3 lightPosition;
    private int lightStep;
    private UpgradeNode requiredNode;
    private CompProperties_VehicleBeacon Props => (CompProperties_VehicleBeacon)props;
    private bool Installed => Props.upgradeKey.NullOrEmpty() || (requiredNode != null && Vehicle.CompUpgradeTree.NodeUnlocked(requiredNode));
    public bool LightsEnabled => lightsEnabled;
    bool IParallelRenderer.IsDirty { get; set; }

    public override void EventRegistration()
    {
        base.EventRegistration();
        if (!Props.upgradeKey.NullOrEmpty())
            Vehicle.AddEvent(VehicleEventDefOf.UpgradeRefundCompleted, UpdateMapLight);
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (!Props.upgradeKey.NullOrEmpty())
            requiredNode = Vehicle.CompUpgradeTree?.Props.def.GetNode(Props.upgradeKey);
        var tracker = Vehicle.DrawTracker;
        if (registeredTracker != tracker)
        {
            registeredTracker?.RemoveRenderer(this);
            registeredTracker = tracker;
            registeredTracker.AddRenderer(this);
        }
        UpdateMapLight();
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        RemoveMapLight();
        registeredTracker?.RemoveRenderer(this);
        registeredTracker = null;
        results = default;
        base.PostDeSpawn(map, mode);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref lightsEnabled, "emergencyLightsEnabled", false);
        Scribe_Values.Look(ref phaseTicks, "emergencyLightPhase", -Fade);
    }

    public void SetEnabled(bool enabled)
    {
        bool next = enabled && Installed;
        if (next != lightsEnabled) phaseTicks = -Fade;
        lightsEnabled = next;
        results = default;
        UpdateMapLight();
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!Installed || parent.Faction != Faction.OfPlayer) yield break;
        yield return new Command_Toggle
        {
            defaultLabel = "RM_VehicleBeaconSwitch".Translate(),
            defaultDesc = "RM_VehicleBeaconDesc".Translate(),
            icon = LightsEnabled ? Props.ActiveIcon : Props.Icon,
            isActive = () => LightsEnabled,
            toggleAction = () => SetEnabled(!LightsEnabled)
        };
    }

    public override void PostDestroy(DestroyMode mode, Map previousMap)
    {
        RemoveMapLight();
        base.PostDestroy(mode, previousMap);
    }

    public override void Notify_Killed(Map previousMap, DamageInfo? dinfo = null)
    {
        RemoveMapLight();
        base.Notify_Killed(previousMap, dinfo);
    }

    public override void CompTick()
    {
        if (!lightsEnabled) return;
        var clock = Find.TickManager;
        if (!clock.Paused)
        {
            phaseTicks += PhasePerNormalTick / Mathf.Max(1f, clock.TickRateMultiplier);
            if (phaseTicks >= 2 * HalfCycle) phaseTicks -= 2 * HalfCycle;
        }
        UpdateMapLight();
    }

    public override void PostMapInit() => UpdateMapLight();

    public override void PostSwapMap() => UpdateMapLight();

    // The native grid refloods the lit cells on registration. Sample the fade at
    // 54 times per cycle on stationary vehicles and move the source immediately on a cell change.
    private void UpdateMapLight()
    {
        if (parent.Spawned && !Installed) lightsEnabled = false;
        if (!lightsEnabled || !parent.Spawned || parent.Destroyed || Vehicle.Dead)
        {
            RemoveMapLight();
            return;
        }
        Map map = parent.Map;
        IntVec3 position = parent.Position;
        int step = Mathf.FloorToInt((float)phaseTicks / GroundStep);
        if (lightHandle.HasValue && lightMap == map && lightPosition == position && lightStep == step) return;
        RemoveMapLight();
        Vector2 strength = LensStrength(step * GroundStep);
        ColorInt color = Props.redLight * strength.x + Props.blueLight * strength.y;
        if (color.r == 0 && color.g == 0 && color.b == 0) return;
        lightHandle = map.glowGrid.RegisterCustomGlower(position, Props.glowRadius, color);
        lightMap = map;
        lightPosition = position;
        lightStep = step;
    }

    private void RemoveMapLight()
    {
        if (lightHandle.HasValue) lightMap.glowGrid.DeregisterCustomGlower(lightHandle.Value);
        lightHandle = null;
        lightMap = null;
    }

    private Graphic_Rgb LampGraphic()
    {
        if (Props.overlayIdentifier.NullOrEmpty()) return Vehicle.VehicleGraphic;
        foreach (var overlay in Vehicle.DrawTracker.overlayRenderer.AllOverlaysListForReading)
            if (overlay.data.identifier == Props.overlayIdentifier) return overlay.Graphic as Graphic_Rgb;
        return null;
    }

    public void DynamicDrawPhaseAt(DrawPhase phase, in TransformData transformData, bool forceDraw = false)
    {
        if (!lightsEnabled || !Installed || Props.FlashMaterials == null) return;
        if (phase == DrawPhase.EnsureInitialized)
            return;
        if (phase == DrawPhase.ParallelPreDraw || !results.valid)
        {
            // The emissive lenses share the installed roof bar's projected
            // plane, including its upgrade layer and diagonal rotation.
            var graphic = LampGraphic();
            if (graphic == null) { results = default; return; }
            flashes = Props.FlashesFor(graphic.path);
            results = graphic.ParallelGetPreRenderResults(in transformData, forceDraw: forceDraw, thing: Vehicle);
            layout = VehicleLensGraphics.Layout(graphic, transformData.orientation, in results);
        }
        if (phase != DrawPhase.Draw) return;
        if (results.draw && !Vehicle.Dead)
        {
            Vector2 strength = LensStrength((float)phaseTicks);
            VehicleLensGraphics.Draw(in results, flashes[layout, 1], strength.x, ref lensTint);
            VehicleLensGraphics.Draw(in results, flashes[layout, 2], strength.y, ref lensTint);
        }
        results = default;
    }

    private static Vector2 LensStrength(float tick)
    {
        const float trough = .40f;
        const float peak = .96f;
        if (tick < 0f)
            return new Vector2(Mathf.SmoothStep(0f, trough, 1f + tick / Fade), 0f);

        bool red = tick < HalfCycle;
        float local = red ? tick : tick - HalfCycle;
        // Two rounded crests per colour. Keep the valley lit and crossfade
        // both lenses over the final third of each colour.
        float intensity = Mathf.Lerp(trough, peak, .5f * (1f - Mathf.Cos(4f * Mathf.PI * local / HalfCycle)));
        float mix = Mathf.SmoothStep(0f, 1f, (local - (HalfCycle - Fade)) / Fade);
        float outgoing = intensity * (1f - mix);
        float incoming = intensity * mix;
        return red ? new Vector2(outgoing, incoming) : new Vector2(incoming, outgoing);
    }
}
