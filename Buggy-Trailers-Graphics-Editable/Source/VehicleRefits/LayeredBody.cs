using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SmashTools;
using UnityEngine;
using Vehicles;

namespace RoadMovie.VehicleRefits;

public sealed class LayeredBodyDef : RetextureDef
{
    public List<GraphicDataOverlay> layers = [];
}

// The rear engine is in front of the crew when seen from behind and behind it
// when seen from the nose. VF normally takes a diagonal's depth from its side.
public sealed class Graphic_BuggySupercharger : Graphic_Vehicle
{
    public override Vector3 DrawOffsetFull(Rot8 rot)
    {
        Vector3 offset = base.DrawOffsetFull(rot);
        if (rot.IsDiagonal)
        {
            Rot8 end = rot == Rot8.NorthEast || rot == Rot8.NorthWest ? Rot8.North : Rot8.South;
            offset.y = base.DrawOffsetFull(end).y;
        }
        return offset;
    }
}

// Keep the chassis and each optional part in its own VF overlay group. A refit
// can then replace the graphics without refunding equipment or re-creating seats.
public sealed class LayeredBodyTree : RefitUpgradeTree
{
    private const string Chassis = "RM_BuggyChassisLayers";

    private static GraphicDataOverlay ArtworkFor(GraphicDataOverlay source, VehiclePawn vehicle) =>
        vehicle.Retexture is LayeredBodyDef body && source.identifier != null
            ? body.layers.Find(o => o.identifier == source.identifier) ?? source
            : source;

    private bool AlreadyDrawn(List<GraphicDataOverlay> sources)
    {
        var rendered = Vehicle.DrawTracker.overlayRenderer.AllOverlaysListForReading;
        return sources.All(source => rendered.Any(o => o.data == ArtworkFor(source, Vehicle)));
    }

    private void DrawChassis()
    {
        var layers = Vehicle.VehicleDef.drawProperties.graphicOverlays;
        if (AlreadyDrawn(layers)) return;
        var renderer = Vehicle.DrawTracker.overlayRenderer;
        renderer.RemoveOverlays(Chassis);
        foreach (var layer in layers)
            renderer.AddOverlay(Chassis, GraphicOverlay.Create(layer, Vehicle));
    }

    [HarmonyPatch(typeof(GraphicOverlayRenderer), nameof(GraphicOverlayRenderer.Init))]
    private static class InitializeChassis
    {
        private static bool Prefix(VehiclePawn ___vehicle)
        {
            if (___vehicle.CompUpgradeTree is not LayeredBodyTree tree) return true;
            tree.DrawChassis();
            return false;
        }
    }

    [HarmonyPatch(typeof(GraphicOverlay), nameof(GraphicOverlay.Create), typeof(GraphicDataOverlay), typeof(VehiclePawn))]
    private static class Artwork
    {
        private static void Prefix(ref GraphicDataOverlay graphicDataOverlay, VehiclePawn vehicle) =>
            graphicDataOverlay = ArtworkFor(graphicDataOverlay, vehicle);
    }

    [HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.SetRetexture))]
    private static class ChangeBody
    {
        private static void Postfix(VehiclePawn __instance)
        {
            if (__instance.CompUpgradeTree is not LayeredBodyTree tree) return;
            tree.DrawChassis();
            foreach (var node in tree.Props.def.nodes)
            {
                if (node.graphicOverlays is not { Count: > 0 } || !tree.NodeUnlocked(node) ||
                    tree.AlreadyDrawn(node.graphicOverlays)) continue;
                node.RemoveOverlays(__instance);
                node.AddOverlays(__instance);
            }
        }
    }

    // Workshop VF registers a persistent Destroyed callback for every overlay.
    // Release it when its group is retired. Develop releases its single-use callback itself.
    [HarmonyPatch(typeof(GraphicOverlayRenderer), nameof(GraphicOverlayRenderer.RemoveOverlays))]
    private static class RetireLayers
    {
        private static void Prefix(VehiclePawn ___vehicle, Dictionary<string, List<GraphicOverlay>> ___extraOverlayLookup, string key)
        {
            if (___vehicle.CompUpgradeTree is not LayeredBodyTree || !___extraOverlayLookup.TryGetValue(key, out var retiring)) return;
            foreach (var overlay in retiring)
                ___vehicle.RemoveEvent(VehicleEventDefOf.Destroyed, overlay.Destroy);
        }
    }
}
