using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie;

public sealed class PredatorPlasmaLance : PredatorAimedTurret
{
    public PredatorPlasmaLance() { }
    public PredatorPlasmaLance(VehiclePawn vehicle) : base(vehicle) { }
    public PredatorPlasmaLance(VehiclePawn vehicle, PredatorPlasmaLance reference) : base(vehicle, reference) { }

    internal float ChargeProgress => TargetLocked && targetInfo.IsValid && ReadyToFire &&
        WarmupTicks > 0 ? Mathf.Clamp01(1f - PrefireTickCount / (float)WarmupTicks) : 0f;

    public override void RegisterEvents()
    {
        base.RegisterEvents();
        // VF counts a spent shell even when the turret has no magazine.
        this.RemoveEvent(VehicleTurretEventDefOf.ShotFired, ConsumeChamberedShot);
        shellCount = 0;
    }

    protected override bool TurretTargeterTick()
    {
        if (TurretDisabled && targetInfo.IsValid) SetTarget(LocalTargetInfo.Invalid);
        bool ticked = base.TurretTargeterTick();
        if (vehicle.Spawned && ChargeProgress is > 0f and var charge)
        {
            Vector3 muzzle = TurretLocation + (Vector3.forward * def.projectileOffset).RotatedBy(TurretRotation);
            vehicle.Map.GetComponent<PredatorPlasmaEffects>().UpdateMuzzle(this, muzzle, charge);
        }
        return ticked;
    }

    public override void SetTarget(LocalTargetInfo target)
    {
        base.SetTarget(target);
        vehicle?.Map?.GetComponent<PredatorPlasmaEffects>().ExtinguishMuzzle(this);
    }

    protected override void Draw()
    {
        base.Draw();
        if (vehicle is { Spawned: true } && VehicleTurretState.DrawPlane(this) is { draw: true } plane &&
            ChargeProgress is > 0f and var charge)
            PredatorPlasmaGraphics.DrawMuzzle(plane, def.projectileOffset, charge);
    }

    public override void FireTurret()
    {
        if (TurretDisabled)
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }
        if (ValidateShot()) base.FireTurret();
    }

    public override void PostTurretFire()
    {
        if (vehicle.Spawned)
        {
            var effects = vehicle.Map.GetComponent<PredatorPlasmaEffects>();
            effects.ExtinguishMuzzle(this);
            effects.ObserveLaunches();
        }
        vehicle.CompFueledTravel.ConsumeFuel(PredatorPlasmaCharge.ShotCost);
        base.PostTurretFire();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        VehicleTurretState.ExposeAim(this, "plasmaWarmupTicks", "plasmaTargetLocked");
    }
}

public sealed class PredatorPlasmaCharge : TurretRestrictions
{
    internal const float ShotCost = 1f;
    private const float DrivingReserve = 0.2f;

    public override bool Disabled
    {
        get
        {
            var battery = vehicle.CompFueledTravel;
            return battery == null || battery.Fuel < battery.FuelCapacity * DrivingReserve + ShotCost;
        }
    }

    public override string DisableReason => "RM_PredatorPlasmaNeedsCharge".Translate();
}

[HarmonyPatch(typeof(Command_CooldownAction), "DrawBottomBar")]
internal static class PredatorPlasmaChargeBar
{
    private static bool Prefix(Command_CooldownAction __instance, Rect rect)
    {
        if (__instance.turret is not PredatorPlasmaLance) return true;

        var battery = __instance.vehicle.CompFueledTravel;
        Widgets.FillableBar(rect, Mathf.Clamp01(battery.FuelPercent), TexData.FullBarTex, TexData.EmptyBarTex, true);
        using (new TextBlock(GameFont.Small, TextAnchor.MiddleCenter))
            Widgets.Label(rect, $"{battery.Fuel:0.#} / {battery.FuelCapacity:0.#}");
        TooltipHandler.TipRegionByKey(rect, "RM_PredatorPlasmaBattery");
        return false;
    }
}
