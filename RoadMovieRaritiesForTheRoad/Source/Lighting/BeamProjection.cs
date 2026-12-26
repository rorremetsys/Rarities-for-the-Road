using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;
using Verse;
using Verse.Glow;

namespace RoadMovie.Lighting;

// Each changed sample used to be a custom radius-1.5 light. The native flood
// starts at distance 1, so only the source cell contributes. Pack samples
// submitted together into one native area. Keep older samples in their original
// slots: saturating colour addition depends on the order of overlapping lights.
[HarmonyPatch(typeof(GlowGrid), nameof(GlowGrid.GlowGridUpdate_First))]
internal sealed class BeamProjection
{
    private static readonly ConditionalWeakTable<GlowGrid, BeamProjection> maps = new();
    private static readonly FieldInfo poolField = AccessTools.Field(typeof(GlowGrid), "glowPool");
    private static readonly FieldInfo areasField = poolField?.FieldType.GetField("pool");
    private static readonly FieldInfo lightsField = AccessTools.Field(typeof(GlowGrid), "lights");
    private static readonly Color32[] palette = Palette();
    private readonly Dictionary<int, PatchArea> active = new();
    private readonly Stack<PatchArea> free = new();
    private readonly object pool;

    private sealed class PatchArea
    {
        internal int Count, Width, X, Z;
        internal byte[] Levels = Array.Empty<byte>();
        internal bool Changed;
        internal int Index(IntVec3 cell) => (cell.z - Z) * Width + cell.x - X;
    }

    private BeamProjection(GlowGrid grid) => pool = poolField.GetValue(grid);

    internal static BeamProjection For(GlowGrid grid) =>
        areasField?.FieldType == typeof(NativeList<LocalGlowArea>) && lightsField?.FieldType == typeof(NativeList<GlowLight>)
            ? maps.GetValue(grid, static g => new BeamProjection(g)) : null;

    internal static ColorInt ColorFor(int level) => new(32 * level, 28 * level, 21 * level, 0);

    private static Color32[] Palette()
    {
        var colors = new Color32[16];
        float factor = Mathf.Lerp(1f - 1f / 1.5f, 1f, .4f);
        for (int level = 1; level < colors.Length; level++)
        {
            var sample = ColorFor(level) * factor;
            sample.a = 1;
            sample.ProjectToColor32Fast(out colors[level]);
        }
        return colors;
    }

    internal int Register(Map map, List<(IntVec3 cell, int level)> samples)
    {
        var min = samples[0].cell;
        var max = min;
        foreach (var (cell, _) in samples)
        {
            min.x = Math.Min(min.x, cell.x); min.z = Math.Min(min.z, cell.z);
            max.x = Math.Max(max.x, cell.x); max.z = Math.Max(max.z, cell.z);
        }
        int radius = (Math.Max(max.x - min.x, max.z - min.z) + 1) / 2;
        if (radius == 0 || radius > GlowGrid.MaxLightRadius) return 0;
        int width = radius * 2 + 1;
        if (!free.TryPop(out var area)) area = new PatchArea();
        area.Width = width;
        area.Count = samples.Count;
        area.X = Math.Min(min.x, map.Size.x - radius - 1);
        area.Z = Math.Min(min.z, map.Size.z - radius - 1);
        area.Changed = true;
        if (area.Levels.Length < width * width) area.Levels = new byte[width * width];
        else Array.Clear(area.Levels, 0, width * width);
        foreach (var (cell, level) in samples) area.Levels[area.Index(cell)] = (byte)level;
        var center = new IntVec3(area.X + radius, 0, area.Z + radius);
        int handle = map.glowGrid.RegisterCustomGlower(center, radius, default);
        active.Add(handle, area);
        return handle;
    }

    internal void Remove(GlowGrid grid, IntVec3 cell, int handle)
    {
        if (!active.TryGetValue(handle, out var area)) { grid.DeregisterCustomGlower(handle); return; }
        if (--area.Count == 0)
        {
            active.Remove(handle);
            free.Push(area);
            grid.DeregisterCustomGlower(handle);
            return;
        }
        area.Levels[area.Index(cell)] = 0;
        area.Changed = true;
        grid.DirtyCell(cell);
    }

    // Called on the main thread before the game schedules either glow job.
    // Resolve both native containers afresh. Never retain native storage or
    // indices across jobs, pool growth, light removal, or a map change.
    private static void Prefix(GlowGrid __instance)
    {
        if (!maps.TryGetValue(__instance, out var projection) || projection.active.Count == 0) return;
        var lights = (NativeList<GlowLight>)lightsField.GetValue(__instance);
        var areas = (NativeList<LocalGlowArea>)areasField.GetValue(projection.pool);
        if (!lights.IsCreated || !areas.IsCreated) return;
        for (int i = 0; i < lights.Length; i++)
        {
            var light = lights[i];
            if (!light.isCustom || !projection.active.TryGetValue(light.id, out var area) ||
                !light.dirty && !area.Changed) continue;
            var colors = areas[light.localGlowPoolIndex].colors;
            for (int j = 0; j < area.Width * area.Width; j++) colors[j] = palette[area.Levels[j]];
            light.dirty = false;
            lights[i] = light;
            area.Changed = false;
        }
    }
}
