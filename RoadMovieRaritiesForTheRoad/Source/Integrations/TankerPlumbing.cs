using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RoadMovie.Rarities;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

// DBH 3.0.2187 uses its shared sanitation grid for both water and sewage.
// Only water storage participates in this adapter. Never retain a network across ticks.
[StaticConstructorOnStartup]
internal sealed class TankerPlumbing : ITankerWater
{
    // JobDriver_StockpileWaterBottles draws .04 litres for each of 60 ticks.
    private const float Litres = ITankerWater.LitresPerBottle;
    private readonly Type pipe, contamination;
    private readonly PropertyInfo net, closed, space, working, stored;
    private readonly FieldInfo towers, amount, quality, level;
    private readonly MethodInfo kind, pollution, pull, push;
    public ThingDef Bottle { get; }

    static TankerPlumbing()
    {
        if (!ModsConfig.IsActive("Dubwise.DubsBadHygiene")) return;
        var api = new NativeApiContract();
        var plumbing = new TankerPlumbing(api);
        if (api.Complete("Werebull water pump", out _)) TankerPump.Water = plumbing;
    }

    private TankerPlumbing(NativeApiContract api)
    {
        Bottle = DefDatabase<ThingDef>.GetNamedSilentFail("DBH_WaterBottle");
        pipe = api.Type("DubsBadHygiene.CompPipe", typeof(ThingComp));
        contamination = api.Type("DubsBadHygiene.CompContamination", typeof(ThingComp));
        var network = api.Type("DubsBadHygiene.PlumbingNet");
        var storage = api.Type("DubsBadHygiene.CompWaterStorage", typeof(ThingComp));
        var grade = api.Type("DubsBadHygiene.ContaminationLevel", typeof(Enum));
        net = api.Property(pipe, "pipeNet", network);
        closed = api.Property(pipe, "closed", typeof(bool));
        stored = api.Property(network, "WaterStorage", typeof(float));
        towers = api.Field(network, "WaterTowers", storage == null ? null : typeof(List<>).MakeGenericType(storage));
        space = api.Property(storage, "space", typeof(float));
        working = api.Property(storage, "WorkingNow", typeof(bool));
        amount = api.Field(storage, "WaterStorage", typeof(float), writable: true);
        quality = api.Field(storage, "WaterQuality", grade, writable: true);
        level = api.Field(contamination, "level", grade, writable: true);
        kind = api.Method(api.Type("DubsBadHygiene.CompSurfaceWaterInlet"), "Kind", typeof(int), true, typeof(TerrainDef));
        pollution = api.Method(api.Type("DubsBadHygiene.SanitationUtil"), "CheckContaminationCell", grade, true, typeof(IntVec3), typeof(Map));
        pull = api.Method(network, "PullWater", typeof(bool), false, typeof(float), grade?.MakeByRefType());
        push = api.Method(network, "PushWater", typeof(float), false, typeof(float));
    }

    public bool FreshWater(Map map, IntVec3 cell) =>
        (int)kind.Invoke(null, new object[] { cell.GetTerrain(map) }) is 1 or 2;

    public Building Connection(Map map, IntVec3 cell) =>
        cell.GetThingList(map).OfType<Building>().FirstOrDefault(IsConnected);

    public bool IsConnected(Building port) => Network(port) != null;

    private object Network(Building building)
    {
        if (building is not { Spawned: true } || building.Faction != Faction.OfPlayer) return null;
        foreach (var comp in building.AllComps)
            if (pipe.IsInstanceOfType(comp) && !(bool)closed.GetValue(comp) &&
                net.GetValue(comp) is { } grid && ((IList)towers.GetValue(grid)).Count > 0) return grid;
        return null;
    }

    public bool Transfer(VehiclePawn tank, Map map, IntVec3 cell, Building port, bool drain, int count)
    {
        var grid = Network(port);
        if (grid == null && (port != null || drain)) return false;
        var bag = tank.inventory.innerContainer;
        if (drain) return Discharge(bag, grid, count);
        if (grid != null) count = Math.Min(count, Mathf.FloorToInt((float)stored.GetValue(grid) / Litres));
        if (count <= 0) return false;

        // Reserve a separate real stack before withdrawing anything. A failed
        // draw discards that stack, never an existing batch or its quality.
        var water = (ThingWithComps)ThingMaker.MakeThing(Bottle);
        water.stackCount = count;
        var tag = water.AllComps.FirstOrDefault(contamination.IsInstanceOfType);
        if (tag == null || !bag.TryAdd(water, canMergeWithExistingStacks: false))
        {
            water.Destroy();
            return false;
        }
        if (grid == null) level.SetValue(tag, pollution.Invoke(null, new object[] { cell, map }));
        else
        {
            object[] args = { count * Litres, null };
            if (!(bool)pull.Invoke(grid, args))
            {
                water.Destroy();
                return false;
            }
            level.SetValue(tag, args[1]);
        }
        return true;
    }

    public int Capacity(Building port, bool drain)
    {
        var grid = Network(port);
        if (grid == null) return 0;
        return drain ? FreeBottles(grid, null) : Mathf.FloorToInt((float)stored.GetValue(grid) / Litres);
    }

    private int FreeBottles(object grid, List<(object tank, float before)> recipients)
    {
        float free = 0f;
        foreach (object tower in (IList)towers.GetValue(grid))
        {
            if (!(bool)working.GetValue(tower) || (float)space.GetValue(tower) <= .001f) continue;
            free += (float)space.GetValue(tower);
            recipients?.Add((tower, (float)amount.GetValue(tower)));
        }
        return Mathf.FloorToInt(free / Litres);
    }

    private bool Discharge(ThingOwner bag, object grid, int count)
    {
        var first = (ThingWithComps)bag[0];
        var tag = first.AllComps.FirstOrDefault(contamination.IsInstanceOfType);
        if (tag == null) return false;
        var grade = level.GetValue(tag);
        var recipients = new List<(object tank, float before)>();
        count = Math.Min(count, FreeBottles(grid, recipients));
        if (count <= 0) return false;

        // DBH returns the unaccepted remainder in litres. Keep indivisible
        // bottles aboard if its distribution cannot accept a full batch.
        float remainder = (float)push.Invoke(grid, new object[] { count * Litres });
        if (remainder != 0f)
        {
            foreach (var (tower, before) in recipients) amount.SetValue(tower, before);
            return false;
        }
        foreach (var (tower, before) in recipients)
            if ((float)amount.GetValue(tower) > before &&
                (before == 0f || Convert.ToInt32(grade) > Convert.ToInt32(quality.GetValue(tower))))
                quality.SetValue(tower, grade);
        bag.Take(first, count).Destroy();
        return true;
    }
}
