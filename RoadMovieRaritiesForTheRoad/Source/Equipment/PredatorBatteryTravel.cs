using Vehicles;

namespace RoadMovie;

public sealed class PredatorBatteryTravel : RimTankSprites.TeslaBattery
{
    internal bool Upgraded { get; set; }

    public override float FuelCapacity => base.FuelCapacity * (Upgraded ? 2f : 1f);
}

public sealed class PredatorBatteryUpgrade : Upgrade
{
    public override bool UnlockOnLoad => true;

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        if (vehicle.CompFueledTravel is PredatorBatteryTravel battery) battery.Upgraded = true;
    }

    public override void Refund(VehiclePawn vehicle)
    {
        if (vehicle.CompFueledTravel is not PredatorBatteryTravel battery) return;

        battery.Upgraded = false;
        if (battery.Fuel > battery.FuelCapacity) battery.ConsumeFuel(battery.Fuel - battery.FuelCapacity);
    }
}
