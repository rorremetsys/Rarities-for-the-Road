using RimWorld;
using Verse;

namespace RoadMovie;

public sealed class CompProperties_WreckSalvage : CompProperties
{
    public ThingDef part;
    public float chance;
    public int maximumPercent;

    public CompProperties_WreckSalvage() => compClass = typeof(CompWreckSalvage);
}

public sealed class CompWreckSalvage : ThingComp
{
    public override void PostDestroy(DestroyMode mode, Map previousMap)
    {
        if (mode != DestroyMode.Deconstruct || previousMap == null) return;

        var salvage = (CompProperties_WreckSalvage)props;
        var loot = new ThingOwner<Thing>();
        foreach (var material in parent.def.CostList)
        {
            // Keep independent rolls stable across cancellation, reload and cost list reordering.
            var seed = Gen.HashCombineInt(parent.thingIDNumber, GenText.StableStringHash(material.thingDef.defName));
            // Round the model's cap to the nearest item, with halves rounded up.
            var maximum = (material.count * salvage.maximumPercent + 50) / 100;
            var count = material.count == 1
                ? Rand.RangeInclusiveSeeded(0, 1, seed)
                : Rand.RangeInclusiveSeeded((maximum + 1) / 2, maximum, seed);
            if (count == 0) continue;

            var stack = ThingMaker.MakeThing(material.thingDef);
            stack.stackCount = count;
            loot.TryAdd(stack);
        }

        if (Rand.ChanceSeeded(salvage.chance, parent.thingIDNumber))
            loot.TryAdd(ThingMaker.MakeThing(salvage.part));

        GenLeaving.DropThingOwnerContents(loot, previousMap, parent.OccupiedRect(), forbid: false);
    }
}
