using HarmonyLib;
using Motorization;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class DiagonalHitch : DefModExtension
{
    public Vector3 drawPivotNorthEast, drawPivotSouthEast, drawPivotSouthWest, drawPivotNorthWest;

    internal static Vector3 DrawPivot(CompTrailerMount mount, Rot8 facing)
    {
        Vector3 endPivot = mount.GetPivot(facing);
        if (!facing.IsDiagonal || mount.parent.def.GetModExtension<DiagonalHitch>() is not { } hitch) return endPivot;
        var graphic = ((VehiclePawn)mount.parent).VehicleGraphic;
        Rot8 end = facing == Rot8.NorthEast || facing == Rot8.NorthWest ? Rot8.North : Rot8.South;
        var pose = new TransformData(Vector3.zero, facing);
        if (ReferenceEquals(graphic.ParallelGetPreRenderResults(in pose).material, graphic.MatAtFull(end))) return endPivot;
        return facing.AsInt switch { 4 => hitch.drawPivotNorthEast, 5 => hitch.drawPivotSouthEast,
            6 => hitch.drawPivotSouthWest, _ => hitch.drawPivotNorthWest };
    }

    [HarmonyPatch(typeof(CompTrailerMount), "GetChildOffset")]
    private static class DrawTrailer
    {
        private static void Postfix(CompTrailerMount __instance, Rot8 parentRot, Rot8 childRot, VehiclePawn child, ref Vector3 __result)
        {
            if (parentRot.IsDiagonal) __result += DrawPivot(__instance, parentRot) - __instance.GetPivot(parentRot);
            if (childRot.IsDiagonal && child.GetComp<CompTrailerMount>() is { } socket)
                __result -= DrawPivot(socket, childRot) - socket.GetPivot(childRot);
        }
    }
}
