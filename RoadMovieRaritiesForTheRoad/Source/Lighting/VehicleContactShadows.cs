using System;
using System.Collections.Generic;
using HarmonyLib;
using RoadMovie.Integrations;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie.Lighting;

public sealed class VehicleContactShadowDef : Def
{
    public List<string> bodyPaths;
    public string texPath;
    public string gearPath;
    public List<LandingGearView> landingGear;
}

public sealed class LandingGearView
{
    public string direction;
    public bool lowered;
    public Vector2 offset;
}

[StaticConstructorOnStartup]
[HarmonyPatch(typeof(VehicleRenderer), "Draw")]
internal static class VehicleContactShadows
{
    private sealed class Views(string path)
    {
        internal readonly Material[] Shadows = Array.ConvertAll(VehicleLensGraphics.Directions,
            direction => MaterialPool.MatFrom(path + "_" + direction, ShaderDatabase.Transparent));
        internal readonly (Material material, Vector3 offset)[] Legs = new (Material, Vector3)[8];
    }

    private static readonly Dictionary<string, (Views mounted, Views parked)> ByBody = new(StringComparer.Ordinal);

    static VehicleContactShadows()
    {
        foreach (var shadow in DefDatabase<VehicleContactShadowDef>.AllDefsListForReading)
        {
            var mounted = new Views(shadow.texPath);
            var parked = mounted;
            if (shadow.landingGear != null)
            {
                parked = new Views(shadow.texPath + "Parked");
                foreach (var leg in shadow.landingGear)
                {
                    string path = shadow.gearPath + (leg.lowered ? "Down_" : "Up_") + leg.direction;
                    var views = leg.lowered ? parked : mounted;
                    views.Legs[Array.IndexOf(VehicleLensGraphics.Directions, leg.direction)] =
                        (MaterialPool.MatFrom(path, ShaderDatabase.Transparent), new Vector3(leg.offset.x, 0, leg.offset.y));
                }
            }
            foreach (string bodyPath in shadow.bodyPaths)
                ByBody.Add(bodyPath, (mounted, parked));
        }
    }

    private static void Prefix(VehiclePawn ___vehicle, ref PreRenderResults ___results)
    {
        if (!___vehicle.Spawned &&
            (___vehicle.ParentHolder is not Pawn_InventoryTracker { pawn: VehiclePawn { Spawned: true } tractor } ||
             FifthWheel.FifthWheelTrailer(tractor) != ___vehicle)) return;
        Graphic_Rgb body = ___vehicle.VehicleGraphic;
        if (!ByBody.TryGetValue(body.path, out var pair)) return;

        // RimThunder despawns the trailer while hitched. Use its actual render pose,
        // including the rotated end view in classic mode, without a saved gear state.
        var views = ___vehicle.Spawned ? pair.parked : pair.mounted;
        int layout = VehicleLensGraphics.Layout(body, ___vehicle.FullRotation, in ___results);
        Vector3 position = ___results.position;
        var leg = views.Legs[layout];
        if (leg.material != null)
        {
            var origin = position + ___results.quaternion * leg.offset;
            origin.y += Altitudes.AltInc / GraphicDataLayered.SubLayerCount;
            // Each isolated landing gear tile is 96 pixels at 128 pixels/cell.
            Graphics.DrawMesh(MeshPool.GridPlane(new Vector2(.75f, .75f)), origin, ___results.quaternion, leg.material, 0);
        }
        if (___vehicle.GetComp<HoverDrive>() is { } drive)
        {
            position.z -= drive.Height;
            ___results.material = drive.Frame(___results.material, VehicleLensGraphics.Directions[layout]);
        }
        position.y = AltitudeLayer.Shadows.AltitudeFor();
        Graphics.DrawMesh(___results.mesh, position, ___results.quaternion, views.Shadows[layout], 0);
    }
}
