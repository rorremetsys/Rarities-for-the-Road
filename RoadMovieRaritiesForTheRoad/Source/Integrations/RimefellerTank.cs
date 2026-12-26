using System;
using System.Reflection;
using RimWorld;
using RoadMovie.Rarities;
using Verse;

namespace RoadMovie;

// The stationary refueling pump draws from an entire network. A hose
// connects to just one tank: PullOil/PullFuel would drain random neighbours.
[StaticConstructorOnStartup]
internal sealed class RimefellerTank
{
    private readonly FieldInfo contents, capacity;
    private readonly ThingDef oil = DefDatabase<ThingDef>.GetNamedSilentFail("OilBarrel");
    private readonly object crude, fuel;

    private static readonly RimefellerNetwork Api;

    static RimefellerTank()
    {
        if (!ModsConfig.IsActive("Dubwise.Rimefeller")) return;
        Api = RimefellerNetwork.Create(out _);
        if (Api == null) return;
        var contract = new NativeApiContract();
        var provider = new RimefellerTank(contract);
        if (contract.Complete("Rimefeller tanker connection", out _) && provider.fuel != null && provider.crude != null)
            TankerReservoir.Providers.Add(provider.Resolve);
    }

    private RimefellerTank(NativeApiContract contract)
    {
        var props = contract.Type("Rimefeller.CompProperties_StorageTank", typeof(CompProperties));
        var kind = contract.Type("Rimefeller.TankClass", typeof(Enum));
        capacity = contract.Field(props, "StorageCap", typeof(double));
        contents = contract.Field(props, "Contents", kind);
        if (kind != null)
        {
            Enum.TryParse(kind, "Oil", out crude);
            Enum.TryParse(kind, "Fuel", out fuel);
        }
    }

    private TankerReservoir Resolve(ThingComp tank, bool drain)
    {
        if (!Api.Storage.DeclaringType.IsInstanceOfType(tank) || !contents.DeclaringType.IsInstanceOfType(tank.props))
            return default;
        object kind = contents.GetValue(tank.props);
        var liquid = fuel.Equals(kind) ? ThingDefOf.Chemfuel : crude.Equals(kind) ? oil : null;
        double stored = (double)Api.Storage.GetValue(tank);
        double space = (double)capacity.GetValue(tank.props) - stored;
        double amount = drain ? space : stored;
        if (liquid == null || !double.IsFinite(amount) || amount < 1d || (bool)Api.DrainTank.GetValue(tank))
            return new TankerReservoir(liquid, 0, null);
        return new TankerReservoir(liquid, (int)Math.Min(int.MaxValue, amount), delta =>
        {
            var network = Api.Network(tank.parent);
            Api.Storage.SetValue(tank, stored + delta);
            if (network == null || !fuel.Equals(kind)) return;
            double available = (double)Api.FuelAvailable.GetValue(network);
            Api.FuelAvailable.SetValue(network, Math.Max(0d, available + delta));
        });
    }
}

