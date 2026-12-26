using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

// Both seat handlers and the standard animal cargo retain their real owners.
[HarmonyPatch(typeof(VehicleRoleHandler), nameof(VehicleRoleHandler.DynamicDrawPhaseAt))]
internal static class CageContents
{
    internal const string Front = "RM_CageFront";
    internal const string Rear = "RM_CageRear";

    private static bool Prefix(VehicleRoleHandler __instance, DrawPhase phase, in TransformData transformData)
    {
        if (__instance.vehicle is AshigaruPickup pickup)
        {
            if (__instance.role.key == AshigaruPickup.Gunner)
                return pickup.DrawGunner(__instance, phase, in transformData);
            if (__instance.role.key is Front or AshigaruPickup.Bench)
                pickup.Roster.Draw(pickup, __instance, phase, in transformData);
            return __instance.role.key is not (Front or Rear or AshigaruPickup.Bench);
        }
        if (__instance.vehicle is not BuggyTrailer cage) return true;
        if (__instance.role.key == Rear) return false;
        if (__instance.role.key != Front) return true;
        cage.Roster.Draw(cage, __instance, phase, in transformData);
        return false;
    }
}

internal sealed class CageRoster
{
    private readonly List<Pawn> pawns = new(CageSpace.Limit);
    [ThreadStatic] internal static Pawn Drawing;
    [ThreadStatic] internal static float Scale;
    [ThreadStatic] internal static float Depth;

    private static int Order(Pawn a, Pawn b)
    {
        int order = CageSpace.Cost(b).CompareTo(CageSpace.Cost(a));
        return order != 0 ? order : a.thingIDNumber.CompareTo(b.thingIDNumber);
    }

    private static Rot4 IdleFacing(Pawn pawn, Rot4 forward, bool large, bool sharing, int tick)
    {
        // The saved pawn ID and game clock give each occupant its own sequence,
        // including the same pose on the first frame after loading or zooming in.
        uint rhythm = (uint)MurmurHash.GetInt(0, (uint)pawn.thingIDNumber);
        uint interval = 240 + rhythm % 301;
        uint moment = ((uint)tick + (rhythm >> 12) % interval) / interval;
        int turn = MurmurHash.GetInt(rhythm, moment);
        if (large && pawn.def == ThingDefOf.Muffalo && (sharing || !forward.IsHorizontal))
            return (turn & 3) == 0 ? Rot4.North : Rot4.South;
        if (large && pawn.def != ThingDefOf.Muffalo)
            return (turn & 1) == 0 ? forward : forward.Opposite;
        return new Rot4((forward.AsInt + (turn & 3)) % 4);
    }

    internal void Draw(VehiclePawn cage, VehicleRoleHandler forward, DrawPhase phase, in TransformData transform)
    {
        CageSpace.CollectOccupants(cage, pawns);
        if (pawns.Count == 0) return;
        if (phase == DrawPhase.EnsureInitialized)
        {
            foreach (Pawn pawn in pawns)
                pawn.Drawer.renderer.EnsureGraphicsInitialized();
            return;
        }
        pawns.Sort(Order);
        bool bench = forward.role.key == AshigaruPickup.Bench;
        var rear = bench ? forward : cage.handlers.Find(h => h.role.key == CageContents.Rear);
        if (rear == null) return;
        Rot8 rot = transform.orientation;
        Vector3 a = forward.role.PawnRenderer.DrawOffsetFor(rot);
        Vector3 b = rear.role.PawnRenderer.DrawOffsetFor(rot);
        if (cage is AshigaruPickup)
        {
            // The two row centres coincide with the open bed in each projection.
            for (int i = 0; i < pawns.Count; i++)
            {
                int row = i % 2;
                float side = bench && pawns.Count==2 ? (i==0 ? -.39f : .39f) :
                    pawns.Count < 3 || (pawns.Count == 3 && row == 1) ? 0f : i < 2 ? -.39f : .39f;
                Vector3 lateral = new Vector3(side,0,0).RotatedBy(rot.AsAngle);
                if (rot.IsHorizontal) lateral.z *= .855f;
                Vector3 place = (pawns.Count == 1 ? (a+b)*.5f : row==0 ? a : b) + lateral;
                Pawn pawn = pawns[i];
                float fit = bench || pawns.Count > 2 ? .69f : .83f;
                if (pawn.IsAnimal && pawn.ageTracker.CurKindLifeStage?.bodyGraphicData is { } animal)
                    fit = Mathf.Min(pawns.Count == 3 ? .83f : fit, (pawns.Count == 3 ? .97f : pawns.Count > 3 ? .84f : 1.07f) /
                        Mathf.Max(.1f, animal.drawSize.x, animal.drawSize.y));
                Vector3 pos = transform.position + place.RotatedBy(transform.rotation);
                pos.y += Mathf.Clamp01(.5f-place.z/6f)*10f*Altitudes.AltInc/GraphicDataLayered.SubLayerCount;
                Render(pawn, phase, pos, IdleFacing(pawn, forward.role.PawnRenderer.RotFor(rot), false, true, Find.TickManager.TicksGame), fit);
            }
            return;
        }
        Vector3 upBed = b - a;
        Vector3 start = a - upBed * .43f;
        Vector3 finish = b + upBed * .43f;
        int big = 0, reserved = 0;
        while (big < pawns.Count && CageSpace.Cost(pawns[big]) >= 5)
            reserved += CageSpace.Cost(pawns[big++]);
        int small = pawns.Count - big;
        int columns = small >= 4 ? 2 : 1;
        int rows = (small + columns - 1) / columns;
        float bigFraction = small == 0 ? 1f : Mathf.Min(.82f, reserved / (float)CageSpace.Limit);
        float used = 0;
        Rot4 facing = forward.role.PawnRenderer.RotFor(rot);
        int tick = Find.TickManager.TicksGame;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn p = pawns[i];
            float along, across = 0f;
            if (i < big)
            {
                int cost = CageSpace.Cost(p);
                along = bigFraction * (used + cost * .5f) / reserved;
                used += cost;
            }
            else
            {
                int j = i - big;
                int row = j / columns;
                float rowPosition = rows == 1 ? .5f : .04f + .92f * row / (rows - 1);
                along = bigFraction + (1f - bigFraction) * rowPosition;
                if (columns == 2 && !(j == small - 1 && small % 2 == 1))
                    across = (j % 2 == row % 2) ? -.41f : .41f;
            }
            Vector3 lateral = new Vector3(across, 0, 0).RotatedBy(rot.AsAngle);
            lateral.z *= .85f;
            Vector3 offset = Vector3.Lerp(start, finish, along) + lateral;
            offset.y = a.y + Mathf.Clamp(.5f - offset.z / 5f, 0f, 1f) * (10f * Altitudes.AltInc / GraphicDataLayered.SubLayerCount);
            Vector3 pos = transform.position + offset.RotatedBy(transform.rotation);
            bool crowded = columns == 2 && i >= big;
            float fit = crowded ? (rot.IsHorizontal ? .70f : .58f) : 1f;
            if (i >= big && p.IsAnimal && p.ageTracker.CurKindLifeStage?.bodyGraphicData is { } graphic)
            {
                float width = Mathf.Max(graphic.drawSize.x, graphic.drawSize.y);
                float limit = columns == 2 ? 1.00f : 1.52f;
                fit = Mathf.Min(fit, limit / Mathf.Max(.1f, width));
            }
            Render(p, phase, pos, IdleFacing(p, facing, i < big, pawns.Count > 1, tick), fit);
        }
    }

    internal static void Render(Pawn pawn, DrawPhase phase, Vector3 pos, Rot4 look, float fit)
    {
        if (phase == DrawPhase.EnsureInitialized)
        {
            pawn.Drawer.renderer.EnsureGraphicsInitialized();
            return;
        }
        Drawing = pawn;
        Scale = fit;
        Depth = pos.y;
        try { pawn.Drawer.renderer.DynamicDrawPhaseAt(phase, pos, rotOverride: look, neverAimWeapon: true); }
        finally { Drawing = null; }
    }
}
