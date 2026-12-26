using System.Collections.Generic;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Lighting;

internal sealed class VehicleLowBeams
{
    private const float Reach = 10f, NearReach = 4.1f, Spread = .12f;
    private const float Aperture = .115f, NearWidening = .23f;
    private const float FloodReach = 10.5f, FloodShoulder = 3f, FloodHalfWidth = 6.5f, FloodFlare = 1.5f;
    private Dictionary<IntVec3, (int level, int handle)> current = new(), next = new();
    private static readonly Vector3[] axes = Axes();
    private readonly List<(IntVec3 cell, int level)> changes = new();
    private BeamProjection projection;
    private CellRect openArea;
    private bool unobstructed;
    private Map map;

    private static Vector3[] Axes()
    {
        var result = new Vector3[8];
        for (int i = 0; i < result.Length; i++) result[i] = Vector3.forward.RotatedBy(new Rot8(i).AsAngle);
        return result;
    }
    private Vector3 center, forward, right;
    private VehicleLampPositions bumper;
    private Vector2 nearLengths;
    private Rot8 facing;
    private bool dipped, flood;
    private IntVec3[] roofSources;
    private int nextSightCheck;

    internal void Clear()
    {
        if (map == null) return;
        foreach (var pair in current) Remove(pair.Key, pair.Value.handle);
        projection = null;
        current.Clear();
        map = null;
    }

    internal void Update(VehiclePawn car, Vector3 origin, VehicleLampPositions lamps, bool lowEnabled, bool roofEnabled)
    {
        int tick = Find.TickManager.TicksGame;
        if (map == car.Map && (origin - center).sqrMagnitude < .0625f && facing == car.FullRotation &&
            bumper == lamps && dipped == lowEnabled && flood == roofEnabled && tick < nextSightCheck) return;
        if (map != car.Map) Clear();
        map = car.Map;
        projection ??= BeamProjection.For(map.glowGrid);
        center = origin;
        bumper = lamps;
        dipped = lowEnabled;
        flood = roofEnabled;
        facing = car.FullRotation;
        nextSightCheck = tick + 12;

        forward = axes[facing.AsInt];
        right = new(forward.z, 0, -forward.x);
        Vector3 left = Lamp(center, lamps.left), starboard = Lamp(center, lamps.right);
        if (dipped) nearLengths = lamps.singleBeam ? new(ClearNearLength(left, 0), 0f) : new(ClearNearLength(left, -1), ClearNearLength(starboard, 1));
        if (flood)
        {
            if (roofSources?.Length != lamps.roof.Count) roofSources = new IntVec3[lamps.roof.Count];
            for (int i = 0; i < roofSources.Length; i++) roofSources[i] = Lamp(center, lamps.roof[i]).ToIntVec3();
        }
        float front = Mathf.Max(lamps.left.y, lamps.right.y);
        Vector3 far = center + forward * (front + (flood ? FloodReach : Reach));
        int margin = flood ? Mathf.CeilToInt(FloodHalfWidth + FloodFlare) : 4;
        var bounds = CellRect.FromLimits(Mathf.FloorToInt(Mathf.Min(center.x, far.x)) - margin, Mathf.FloorToInt(Mathf.Min(center.z, far.z)) - margin,
            Mathf.CeilToInt(Mathf.Max(center.x, far.x)) + margin, Mathf.CeilToInt(Mathf.Max(center.z, far.z)) + margin).ClipInsideMap(map);
        IntVec3 leftCell = left.ToIntVec3(), rightCell = starboard.ToIntVec3();
        float halfCell = .5f * (Mathf.Abs(forward.x) + Mathf.Abs(forward.z));
        // The straight line between any two cells inside a clear rectangle
        // stays inside it. Recheck occupancy on every normal beam refresh.
        openArea = bounds;
        unobstructed = true;
        foreach (IntVec3 cell in bounds)
            if (!cell.CanBeSeenOverFast(map)) { unobstructed = false; break; }
        foreach (IntVec3 cell in bounds)
        {
            Vector3 offset = cell.ToVector3Shifted() - center;
            float depth = Vector3.Dot(offset, forward);
            float side = Vector3.Dot(offset, right);
            if (!unobstructed && !cell.CanBeSeenOverFast(map)) continue;
            float intensity = flood ? Floodlight(cell, depth - front, side) : 0f;
            if (dipped)
            {
                float port = Lobe(leftCell, cell, depth - lamps.left.y, lamps.left.x - side, halfCell, lamps.singleBeam ? 0f : Spread);
                float other = lamps.singleBeam ? 0f : Lobe(rightCell, cell, depth - lamps.right.y, side - lamps.right.x, halfCell, Spread);
                intensity = Mathf.Max(intensity, Mathf.Max(port, other));
            }
            int level = Mathf.RoundToInt(15f * intensity);
            if (level > 0) SetCell(cell, level);
        }
        // Only replace samples that moved or changed intensity. Other cars own
        // separate handles, even where their beams overlap these cells.
        int batch = changes.Count > 1 ? projection?.Register(map, changes) ?? 0 : 0;
        foreach (var (cell, level) in changes)
        {
            int handle = batch != 0 ? batch : map.glowGrid.RegisterCustomGlower(cell, 1.5f, BeamProjection.ColorFor(level));
            next.Add(cell, (level, handle));
        }
        changes.Clear();
        foreach (var pair in current) Remove(pair.Key, pair.Value.handle);
        current.Clear();
        (current, next) = (next, current);
    }

    private bool Visible(IntVec3 lamp, IntVec3 cell) =>
        (unobstructed && openArea.Contains(lamp)) || GenSight.LineOfSight(lamp, cell, map);

    private void Remove(IntVec3 cell, int handle)
    {
        if (projection != null) projection.Remove(map.glowGrid, cell, handle);
        else map.glowGrid.DeregisterCustomGlower(handle);
    }

    private Vector3 Lamp(Vector3 origin, Vector2 point) => origin + forward * point.y + right * point.x;

    private float Floodlight(IntVec3 cell, float depth, float side)
    {
        if (depth <= 0f || depth >= FloodReach) return 0f;
        float width = Mathf.Lerp(1.4f, FloodHalfWidth, Mathf.SmoothStep(0f, 1f, depth / FloodShoulder))
            + FloodFlare * Mathf.InverseLerp(FloodShoulder, FloodReach, depth);
        float edge = width - Mathf.Abs(side);
        if (edge <= 0f) return 0f;
        float cross = Mathf.SmoothStep(0f, 1f, edge / 1.8f);
        float near = Mathf.SmoothStep(0f, 1f, depth / 3f);
        float far = Mathf.SmoothStep(0f, 1f, (FloodReach - depth) / 4f);
        int visible = 0;
        foreach (IntVec3 lamp in roofSources)
            if (lamp.InBounds(map) && Visible(lamp, cell)) visible++;
        return .87f * cross * near * far * visible / roofSources.Length;
    }

    private float Lobe(IntVec3 lamp, IntVec3 cell, float depth, float side, float halfCell, float spread)
    {
        if (depth <= -halfCell || depth >= Reach) return 0f;
        // A cell that straddles the front edge receives only its forward share.
        float coverage = Mathf.Clamp01(.5f + depth / (2f * halfCell));
        depth = Mathf.Max(0f, depth);
        float width = .65f + .19f * depth, lateral = Mathf.Abs(side - spread * depth);
        if (lateral >= width || !lamp.InBounds(map) || !Visible(lamp, cell)) return 0f;
        // The brightest pool forms down the road. Keep native cell interpolation
        // from producing an omnidirectional glow around the front wheels.
        float road = Mathf.Lerp(.12f, 1f, Mathf.SmoothStep(0f, 1f, depth / 3.7f));
        return coverage * road * (1f - Mathf.SmoothStep(0f, 1f, lateral / width)) * (1f - Mathf.SmoothStep(0f, 1f, depth / Reach));
    }

    // The native light grid interpolates across whole cells. A short ground
    // highlight shows exactly where each beam emerges from the bumper outline.
    private float ClearNearLength(Vector3 start, int side)
    {
        Vector3 axis = (forward + right * (side * Spread)).normalized;
        Vector3 across = new(axis.z, 0, -axis.x);
        for (int i = 0; i <= Mathf.CeilToInt(NearReach * 10f); i++)
        {
            float depth = i * .1f;
            Vector3 mid = start + axis * depth, edge = across * (Aperture + NearWidening * depth);
            if (!Open(mid) || !Open(mid - edge) || !Open(mid + edge)) return Mathf.Max(0f, depth - .1f);
        }
        return NearReach;
    }

    private bool Open(Vector3 point)
    {
        IntVec3 cell = point.ToIntVec3();
        return cell.InBounds(map) && cell.CanBeSeenOverFast(map);
    }

    internal void DrawNear(Vector3 origin, Material material, VehicleLampPositions lamps, ref MaterialPropertyBlock tint)
    {
        if (map == null) return;
        float strength = .31f * (1f - map.skyManager.CurSkyGlow);
        if (strength <= 0f) return;
        tint ??= new MaterialPropertyBlock();
        tint.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, strength));
        DrawLamp(Lamp(origin, lamps.left), lamps.singleBeam ? 0 : -1, nearLengths.x, material, tint);
        if (!lamps.singleBeam) DrawLamp(Lamp(origin, lamps.right), 1, nearLengths.y, material, tint);
    }

    private void DrawLamp(Vector3 start, int side, float length, Material material, MaterialPropertyBlock tint)
    {
        if (length <= 0f) return;
        Vector3 axis = (forward + right * (side * Spread)).normalized;
        Vector3 middle = start + axis * (length * .5f);
        middle.y = AltitudeLayer.FloorEmplacement.AltitudeFor();
        Vector3 scale = new(2f * (Aperture + NearWidening * length), 1f, length);
        Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(middle, Quaternion.LookRotation(axis), scale), material, 0, null, 0, tint);
    }

    private void SetCell(IntVec3 cell, int level)
    {
        if (current.Remove(cell, out var old))
        {
            if (old.level == level)
            {
                next.Add(cell, old);
                return;
            }
            Remove(cell, old.handle);
        }
        changes.Add((cell, level));
    }
}
