using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RoadMovie;

public sealed class PredatorPlasmaEffects(Map map) : MapComponent(map)
{
    private const int TrailDuration = 26;
    private const int ImpactDuration = 12;
    private readonly Dictionary<PredatorPlasmaLance, MuzzleLight> muzzles = [];
    private readonly Dictionary<Thing, Flight> flights = [];
    private readonly List<PredatorPlasmaLance> staleMuzzles = [];
    private readonly List<Thing> landed = [];
    private readonly List<TrailSegment> trail = [];
    private readonly List<ImpactFlash> impacts = [];

    private sealed class MuzzleLight
    {
        internal IntVec3 Cell;
        internal int Level, Handle, LastTick;
    }

    private sealed class Flight(Vector3 position)
    {
        internal Vector3 Position = position;
        internal IntVec3 LightCell = IntVec3.Invalid;
        internal int LightHandle;
    }

    private readonly record struct TrailSegment(Vector3 Start, Vector3 End, int Tick);
    private readonly record struct ImpactFlash(Vector3 Position, int Tick, int LightHandle);

    internal void UpdateMuzzle(PredatorPlasmaLance turret, Vector3 position, float charge)
    {
        IntVec3 cell = position.ToIntVec3();
        if (!cell.InBounds(map))
        {
            ExtinguishMuzzle(turret);
            return;
        }

        if (!muzzles.TryGetValue(turret, out var light))
        {
            light = new MuzzleLight();
            muzzles.Add(turret, light);
        }
        light.LastTick = Find.TickManager.TicksGame;

        int level = Mathf.CeilToInt(charge * 12f);
        if (light.Cell == cell && light.Level == level) return;
        if (light.Level > 0) map.glowGrid.DeregisterCustomGlower(light.Handle);

        light.Cell = cell;
        light.Level = level;
        float strength = level / 12f;
        Color tint = PredatorPlasmaGraphics.ChargeColor(strength);
        float brightness = 320f * strength;
        var color = new ColorInt(Mathf.RoundToInt(tint.r * brightness), Mathf.RoundToInt(tint.g * brightness),
            Mathf.RoundToInt(tint.b * brightness), 0);
        light.Handle = map.glowGrid.RegisterCustomGlower(cell, Mathf.Lerp(2f, 6.5f, strength), color);
    }

    internal void ExtinguishMuzzle(PredatorPlasmaLance turret)
    {
        if (muzzles.Remove(turret, out var light)) map.glowGrid.DeregisterCustomGlower(light.Handle);
    }

    internal void ObserveLaunches()
    {
        if (PredatorPlasmaDefs.RM_PredatorPlasmaBolt == null) return;
        foreach (Thing bolt in map.listerThings.ThingsOfDef(PredatorPlasmaDefs.RM_PredatorPlasmaBolt))
        {
            if (flights.ContainsKey(bolt)) continue;
            var flight = new Flight(bolt.DrawPos);
            flights.Add(bolt, flight);
            MoveLight(flight, flight.Position.ToIntVec3());
        }
    }

    public override void MapComponentTick()
    {
        int tick = Find.TickManager.TicksGame;
        foreach (var (turret, light) in muzzles)
            if (light.LastTick < tick - 1) staleMuzzles.Add(turret);
        foreach (var turret in staleMuzzles) ExtinguishMuzzle(turret);
        staleMuzzles.Clear();

        ObserveLaunches();
        foreach (var (bolt, flight) in flights)
        {
            if (!bolt.Spawned || bolt.Map != map)
            {
                MoveLight(flight, IntVec3.Invalid);
                if (bolt.Destroyed) FlashAtImpact(bolt.DrawPos, flight, tick);
                landed.Add(bolt);
                continue;
            }

            Vector3 position = bolt.DrawPos;
            AdvanceTrail(flight, position, tick);
            MoveLight(flight, position.ToIntVec3());
        }
        foreach (var bolt in landed) flights.Remove(bolt);
        landed.Clear();

        int expired = 0;
        while (expired < trail.Count && tick - trail[expired].Tick >= TrailDuration) expired++;
        if (expired > 0) trail.RemoveRange(0, expired);

        for (int i = impacts.Count - 1; i >= 0; i--)
        {
            if (tick - impacts[i].Tick < ImpactDuration) continue;
            map.glowGrid.DeregisterCustomGlower(impacts[i].LightHandle);
            impacts.RemoveAt(i);
        }
    }

    private void FlashAtImpact(Vector3 position, Flight flight, int tick)
    {
        IntVec3 cell = position.ToIntVec3();
        if (!cell.InBounds(map)) return;

        AdvanceTrail(flight, position, tick);
        int handle = map.glowGrid.RegisterCustomGlower(cell, 5.5f, new ColorInt(165, 285, 345, 0));
        impacts.Add(new ImpactFlash(position, tick, handle));
    }

    private void AdvanceTrail(Flight flight, Vector3 position, int tick)
    {
        if ((position - flight.Position).Yto0().sqrMagnitude <= .0001f) return;
        trail.Add(new TrailSegment(flight.Position, position, tick));
        flight.Position = position;
    }

    private void MoveLight(Flight flight, IntVec3 cell)
    {
        if (cell == flight.LightCell) return;
        if (flight.LightCell.IsValid) map.glowGrid.DeregisterCustomGlower(flight.LightHandle);
        flight.LightCell = cell.InBounds(map) ? cell : IntVec3.Invalid;
        if (flight.LightCell.IsValid)
            flight.LightHandle = map.glowGrid.RegisterCustomGlower(cell, 7f, new ColorInt(150, 315, 370, 0));
    }

    public override void MapComponentUpdate()
    {
        if (Find.CurrentMap != map) return;
        int tick = Find.TickManager.TicksGame;
        foreach (var segment in trail)
            PredatorPlasmaGraphics.DrawTrail(segment.Start, segment.End, 1f - (tick - segment.Tick) / (float)TrailDuration);
        foreach (Thing bolt in flights.Keys)
            if (bolt.Spawned) PredatorPlasmaGraphics.DrawBoltAura(bolt.DrawPos);
        foreach (var impact in impacts)
            PredatorPlasmaGraphics.DrawImpact(impact.Position, (tick - impact.Tick) / (float)ImpactDuration);
    }
}

[DefOf]
internal static class PredatorPlasmaDefs
{
    public static ThingDef RM_PredatorPlasmaBolt;
    public static DamageDef RM_PredatorPlasmaHeat;

    static PredatorPlasmaDefs() => DefOfHelper.EnsureInitializedInCtor(typeof(PredatorPlasmaDefs));
}
