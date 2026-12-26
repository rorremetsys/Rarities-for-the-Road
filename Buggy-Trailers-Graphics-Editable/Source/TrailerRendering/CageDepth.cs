using System;
using System.Collections.Generic;
using HarmonyLib;
using Motorization;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

// Model-space bounds in world cells around the export pivot: X across the bed,
// Y upwards, Z along the drawbar. The depth boundary runs through the axle plane.
public sealed class CageDepth : DefModExtension
{
    public Vector3 min;
    public Vector3 max;
    public float axleHeight;

    internal Rect Project(Vector3 origin, float heading)
    {
        float sin = Mathf.Sin(heading * Mathf.Deg2Rad);
        float cos = Mathf.Cos(heading * Mathf.Deg2Rad);
        float pitch = Mathf.Lerp(1.38f, 1.65f, Mathf.Abs(sin));
        float vertical = 1f / Mathf.Sqrt(1f + pitch * pitch);
        float ground = pitch * vertical;
        Vector3 center = (min + max) * .5f;
        Vector3 half = (max - min) * .5f;
        float x = center.x * cos + center.z * sin;
        float z = center.z * cos - center.x * sin;
        float radiusX = half.x * Mathf.Abs(cos) + half.z * Mathf.Abs(sin);
        float radiusZ = half.z * Mathf.Abs(cos) + half.x * Mathf.Abs(sin);
        return Rect.MinMaxRect(origin.x + x - radiusX, origin.z + z * ground + axleHeight * vertical,
            origin.x + x + radiusX, origin.z + (z + radiusZ) * ground + max.y * vertical);
    }
}

internal static class OutsideCageDepth
{
    private readonly record struct CageView(Rect Bounds, float Layer);
    private static readonly List<CageView> Views = new();
    private static Map drawingMap;

    // Motorization owns the delayed heading of a turning trailer. Use the same
    // transform as its DrawChildAt, before the game dispatches parallel pawn draws.
    private static readonly Func<CompTrailerMount, Rot8, Rot8> ChildRotation =
        AccessTools.MethodDelegate<Func<CompTrailerMount, Rot8, Rot8>>(AccessTools.DeclaredMethod(typeof(CompTrailerMount), "GetChildRotation"));

    [HarmonyPatch(typeof(DynamicDrawManager), nameof(DynamicDrawManager.DrawDynamicThings))]
    private static class MapDraw
    {
        private static void Prefix(Map ___map)
        {
            Views.Clear();
            drawingMap = ___map;
            foreach (Pawn pawn in ___map.mapPawns.AllPawnsSpawned)
            {
                if (pawn is BuggyTrailer cage && cage.CageBounds is { } bounds)
                {
                    Vector3 pos = cage.DrawPos + cage.Transform.position;
                    Views.Add(new CageView(bounds.Project(pos, cage.FullRotation.AsAngle + cage.Transform.rotation), pos.y));
                }
                else if (pawn is VehiclePawn_Tractor tractor && tractor.GetComp<CompTrailerMount>() is { } socket &&
                    socket.GetPayload is BuggyTrailer attached && attached.CageBounds is { } childBounds)
                {
                    Rot8 heading = ChildRotation(socket, tractor.FullRotation);
                    Vector3 pos = tractor.DrawPos + DiagonalHitch.DrawPivot(socket, tractor.FullRotation)
                        - DiagonalHitch.DrawPivot(attached.GetComp<CompTrailerMount>(), heading);
                    Views.Add(new CageView(childBounds.Project(pos, heading.AsAngle), pos.y));
                }
            }
        }

        private static void Postfix() => drawingMap = null;
    }

    [HarmonyPatch(typeof(PawnRenderer), nameof(PawnRenderer.DynamicDrawPhaseAt))]
    private static class PassingPawn
    {
        private static void Prefix(Pawn ___pawn, ref Vector3 drawLoc)
        {
            if (drawingMap == null || Views.Count == 0 || ___pawn.Map != drawingMap || ___pawn is VehiclePawn)
                return;
            Vector2 size = ___pawn.IsAnimal ? ___pawn.ageTracker.CurKindLifeStage?.bodyGraphicData?.drawSize ?? Vector2.one : Vector2.one;
            float radius = Mathf.Max(.6f, size.x * .5f);
            foreach (CageView cage in Views)
            {
                Rect r = cage.Bounds;
                if (drawLoc.z < r.yMin || drawLoc.z > r.yMax + Mathf.Max(1f, size.y * .5f) ||
                    drawLoc.x + radius < r.xMin || drawLoc.x - radius > r.xMax)
                    continue;
                // Keep hair, apparel and equipment below the bed. The ordinary
                // transparency of both cage sprites leaves the gaps in the grille open.
                drawLoc.y = Mathf.Min(drawLoc.y, cage.Layer - 8f * Altitudes.AltInc);
            }
        }
    }
}
