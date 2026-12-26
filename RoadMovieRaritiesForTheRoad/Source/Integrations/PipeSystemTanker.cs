using System;
using System.Reflection;
using RoadMovie.Rarities;
using Verse;

namespace RoadMovie;

// Only use the explicitly declared item conversions on VEF PipeSystem tanks.
// The liquid filter still applies even if a storage mod exposes solid items.
[StaticConstructorOnStartup]
internal sealed class PipeSystemTanker
{
    private readonly Type storage;
    private readonly PropertyInfo stored, free, stunned;
    private readonly FieldInfo extracting, transferring, refilling;
    private readonly Conversion intake, discharge;
    private readonly MethodInfo draw, add;

    static PipeSystemTanker()
    {
        var api = new NativeApiContract();
        var adapter = new PipeSystemTanker(api);
        if (api.Complete("PipeSystem tanker", out _)) TankerReservoir.Providers.Add(adapter.Resolve);
    }

    private PipeSystemTanker(NativeApiContract api)
    {
        storage = api.Type("PipeSystem.CompResourceStorage", typeof(ThingComp));
        var props = api.Type("PipeSystem.CompProperties_ResourceStorage", typeof(CompProperties));
        stored = api.Property(storage, "AmountStored", typeof(float));
        free = api.Property(storage, "AmountCanAccept", typeof(float));
        stunned = api.Property(storage, "StunnedByEMP", typeof(bool));
        extracting = api.Field(storage, "markedForExtract", typeof(bool));
        transferring = api.Field(storage, "markedForTransfer", typeof(bool));
        refilling = api.Field(storage, "markedForRefill", typeof(bool));
        intake = new Conversion(api, props, "extractOptions", "PipeSystem.ExtractOptions");
        discharge = new Conversion(api, props, "refillOptions", "PipeSystem.RefillOptions");
        draw = api.Method(storage, "DrawResource", typeof(void), false, typeof(float));
        add = api.Method(storage, "AddResource", typeof(void), false, typeof(float));
    }

    private sealed class Conversion
    {
        private readonly FieldInfo options, thing, ratio, exact, size;

        internal Conversion(NativeApiContract api, Type props, string field, string name)
        {
            Type conversion = api.Type(name);
            options = api.Field(props, field, conversion);
            thing = api.Field(conversion, "thing", typeof(ThingDef));
            ratio = api.Field(conversion, "ratio", typeof(float));
            if (field == "extractOptions")
            {
                exact = api.Field(conversion, "extractExactAmount", typeof(bool));
                size = api.Field(conversion, "extractAmount", typeof(int));
            }
        }

        internal (ThingDef type, float factor, int batch) Read(ThingComp comp)
        {
            object config = options.GetValue(comp.props);
            if (config == null) return default;
            // In exact mode the native job consumes extractAmount resource
            // units and produces that many items, irrespective of ratio.
            bool fixedBatch = exact?.GetValue(config) is true;
            return ((ThingDef)thing.GetValue(config), fixedBatch ? 1f : (float)ratio.GetValue(config),
                fixedBatch ? (int)size.GetValue(config) : 1);
        }
    }

    private TankerReservoir Resolve(ThingComp comp, bool drain)
    {
        if (!storage.IsInstanceOfType(comp)) return default;
        var (type, factor, batch) = (drain ? discharge : intake).Read(comp);
        if (type == null || !float.IsFinite(factor) || factor <= 0 || batch <= 0) return default;
        if ((bool)stunned.GetValue(comp) || (bool)extracting.GetValue(comp) ||
            (bool)refilling.GetValue(comp) || (bool)transferring.GetValue(comp))
            return new TankerReservoir(type, 0, null);
        float available = (float)(drain ? free : stored).GetValue(comp);
        if (!float.IsFinite(available) || available < factor) return new TankerReservoir(type, 0, null);
        // Units is the total supply or room. The pump limits each pulse to
        // one stack and uses the remaining supply to decide when to stop.
        int count = (int)Math.Min(int.MaxValue, Math.Floor((double)available / factor));
        if (count * factor > available) count--;
        return new TankerReservoir(type, count, delta =>
            (drain ? add : draw).Invoke(comp, new object[] { Math.Abs(delta) * factor }), batch);
    }
}
