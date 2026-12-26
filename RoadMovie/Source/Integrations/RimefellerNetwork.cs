using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

#if RARITIES
namespace RoadMovie.Rarities;
#else
namespace RoadMovie;
#endif

internal sealed class RimefellerNetwork
{
    public Type PipeType;
    public PropertyInfo PipeNet;
    public FieldInfo MapComp, FuelStorage, FuelAvailable, Storage, DrainTank;
    public MethodInfo PullFuel, Regen;
    internal object Network(ThingWithComps pump)
    {
        if (pump?.Spawned != true) return null;
        ThingComp pipe = pump.AllComps.FirstOrDefault(c => PipeType.IsInstanceOfType(c));
        if (pipe == null) return null;
        object mapComp = MapComp.GetValue(pipe);
        // The native getter only rebuilds when pipeNetRef is null. Force pending
        // topology changes first, including a pipe just removed this same tick.
        if (mapComp != null) Regen.Invoke(mapComp, null);
        return PipeNet.GetValue(pipe);
    }

    internal static RimefellerNetwork Create(out string problem, Func<string, Type> resolve = null, bool report = true)
    {
        var c = new NativeApiContract(resolve);
        Type pipe = c.Type("Rimefeller.CompPipe", typeof(ThingComp)), net = c.Type("Rimefeller.PipelineNet"),
            tank = c.Type("Rimefeller.CompStorageTank", typeof(ThingComp)), map = c.Type("Rimefeller.UniversalPipeMapComp", typeof(MapComponent)),
            nativeMap = c.Type("Rimefeller.MapComponent_Rimefeller", map);
        var api = new RimefellerNetwork
        {
            PipeType = pipe,
            PipeNet = c.Property(pipe, "pipeNet", net),
            MapComp = c.Field(pipe, "MapComp", nativeMap),
            FuelStorage = c.Field(net, "FuelStorage", tank == null ? null : typeof(List<>).MakeGenericType(tank)),
            FuelAvailable = c.Field(net, "FuelAvailable", typeof(double), writable: true),
            Storage = c.Field(tank, "Storage", typeof(double), writable: true),
            DrainTank = c.Field(tank, "DrainTank", typeof(bool)),
            PullFuel = c.Method(net, "PullFuel", typeof(bool), false, typeof(double)),
            Regen = c.Method(map, "RegenPipeGrids", typeof(void), false)
        };
        return c.Complete("Rimefeller", out problem, report) ? api : null;
    }
}
