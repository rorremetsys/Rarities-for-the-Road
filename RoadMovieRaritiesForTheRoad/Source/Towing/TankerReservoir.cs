using System;
using System.Collections.Generic;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie;

// A single physical store, resolved afresh before every batch. Capacity is
// expressed in whole cargo items. Adapters own their native units and counters.
internal readonly struct TankerReservoir(ThingDef liquid, int units, Action<int> commit, int batch = 1)
{
    internal static readonly List<Func<ThingComp, bool, TankerReservoir>> Providers = new();
    internal readonly ThingDef Liquid = liquid;
    internal int Batch => batch;
    internal readonly int Units = units - units % batch;
    internal int Quantity(int limit) => Math.Min(Units, limit - limit % batch);

    internal static TankerReservoir At(Building building, bool drain)
    {
        if (building is not { Spawned: true } || building.Faction != Faction.OfPlayer) return default;
        foreach (var comp in building.AllComps)
            foreach (var provider in Providers)
            {
                var source = provider(comp, drain);
                if (source.Liquid != null) return source;
            }
        return default;
    }

    internal bool Transfer(VehiclePawn tanker, bool drain, int limit)
    {
        int count = Quantity(limit);
        if (count <= 0) return false;
        var bag = tanker.inventory.innerContainer;
        if (drain)
        {
            if (bag.Count == 0 || bag[0].def != Liquid || bag[0].stackCount < count) return false;
            commit(count);
            bag.Take(bag[0], count).Destroy();
        }
        else
        {
            var batch = ThingMaker.MakeThing(Liquid);
            batch.stackCount = count;
            if (!bag.TryAdd(batch))
            {
                batch.Destroy();
                return false;
            }
            commit(-count);
        }
        return true;
    }
}
