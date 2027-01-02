using RimWorld;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

// VF still handles gradual leakage. Its damage pass skips broken components
// and calls Hit after subtracting HP, before vehicle destruction drops fuel.
public sealed class FuelTankRupture : Reactor_FuelLeak
{
    private const float StandardLoad = 80f;

    internal static (float chance, float radius, int damage) Blast(float fuel)
    {
        if (fuel <= 0f) return default;
        // Equal amounts of fuel carry equal risks across chassis. The affected
        // area scales with the load, with a three-cell radius at 80 units.
        float chance = fuel / (StandardLoad + fuel);
        return (chance, 3f * Mathf.Sqrt(fuel / StandardLoad), Mathf.CeilToInt(100f * chance));
    }

    public override void Hit(VehiclePawn vehicle, VehicleComponent component, ref DamageInfo dinfo,
        VehicleComponent.Penetration penetration)
    {
        if (component.Health > 0f || !vehicle.Spawned ||
            vehicle.CompFueledTravel is not { Props.ElectricPowered: false, EmptyTank: false } tank) return;

        var (chance, radius, damage) = Blast(tank.Fuel);
        var map = vehicle.Map;
        var cell = vehicle.Position;
        bool ignite = Rand.Chance(chance);
        if (ignite && component.props.hitbox.Hitbox.TryRandomElement(out var offset))
        {
            var local = offset.MirrorRotatedBy(vehicle.Rotation, vehicle.VehicleDef.Size);
            var hit = cell + new IntVec3(local.x, 0, local.z);
            if (hit.InBounds(map)) cell = hit;
        }

        // A ruptured tank loses its contents once, before any secondary damage.
        tank.ConsumeFuel(tank.Fuel);
        if (ignite)
            GenExplosion.DoExplosion(cell, map, radius, DamageDefOf.Flame, vehicle, damage, damageFalloff: true);
    }
}
