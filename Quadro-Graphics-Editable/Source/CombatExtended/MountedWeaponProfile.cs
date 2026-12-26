using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Quadro.CE;

public sealed class MountedWeaponProfile : CETurretDataDefModExtension
{
    public string sourceWeapon;
    public string sourceItem;
    internal ThingDef RequiredItem { get; private set; }
    public ThingDef defaultProjectile;
    public IntRange range;
    public int capacity = 1;
    public float reloadSeconds;
    public float warmupSeconds;
    public float cooldownSeconds;
    public int burst = 1;
    public int aimedBurst = 1;
    public int shotInterval = 1;
    public SoundDef sound;

    public override void ResolveReferences(Def parentDef)
    {
        base.ResolveReferences(parentDef);
        var turret = (VehicleTurretDef)parentDef;
        var weapon = DefDatabase<ThingDef>.GetNamedSilentFail(sourceWeapon);
        RequiredItem = sourceItem == null ? weapon : DefDatabase<ThingDef>.GetNamedSilentFail(sourceItem);
        var verb = weapon?.Verbs.OfType<VerbPropertiesCE>().FirstOrDefault(v => v.defaultProjectile != null);
        var magazine = weapon?.GetCompProperties<CompProperties_AmmoUser>();
        bool useSource = verb != null && magazine?.ammoSet != null;
        var modes = useSource ? weapon.GetCompProperties<CompProperties_FireModes>() : null;
        if (useSource)
        {
            ammoSet = magazine.ammoSet.defName;
            sway = weapon.statBases.GetStatValueFromList(CE_StatDefOf.SwayFactor, CE_StatDefOf.SwayFactor.defaultBaseValue);
            spread = weapon.statBases.GetStatValueFromList(CE_StatDefOf.ShotSpread, CE_StatDefOf.ShotSpread.defaultBaseValue);
            // CE's verb stores degrees. The VF bridge adds vertical recoil to a radian angle.
            recoil = verb.recoilAmount * Mathf.Deg2Rad;
        }
        turret.projectile = useSource ? verb.defaultProjectile : defaultProjectile;
        // Fixed multi-round mounts retain their own magazine even with a single-shot CE source.
        if (!turret.HasModExtension<MountedProjectile>())
            turret.magazineCapacity = useSource ? magazine.magazineSize : capacity;
        turret.minRange = useSource ? verb.minRange : range.min;
        float maxRange = useSource ? verb.range : range.max;
        turret.maxRange = maxRange >= 1f && maxRange == MathF.Truncate(maxRange) ? maxRange - 0.1f : maxRange;
        turret.warmUpTimer = useSource ? verb.warmupTime : warmupSeconds;
        turret.reloadTimer = useSource ? magazine.reloadTime : reloadSeconds;
        turret.shotSound = useSource ? verb.soundCast : sound;
        int shots = useSource ? Math.Max(1, verb.burstShotCount) : burst;
        int aimed = useSource ? modes?.aimedBurstShotCount ?? 1 : aimedBurst;
        int interval = useSource ? Math.Max(1, verb.ticksBetweenBurstShots) : shotInterval;
        int delay = (useSource ? weapon.statBases.GetStatValueFromList(StatDefOf.RangedWeapon_Cooldown,
            StatDefOf.RangedWeapon_Cooldown.defaultBaseValue) : cooldownSeconds).SecondsToTicks();
        turret.fireModes = new List<Vehicles.FireMode>();
        if (shots > 1) AddMode(shots, "AutoFire", "Auto");
        if (aimed > 1 && aimed < shots) AddMode(aimed, "BurstFire", "Burst");
        if (shots == 1 || modes?.noSingleShot != true) AddMode(1, "SingleFire", "Single");

        // With CE ammunition enabled its vehicle bridge builds the filter from every AmmoLink
        // (including generic ammo and third-party patches). With it disabled VF fires the default round.
        turret.ammunition = null;
        turret.genericAmmo = false;
        turret.chargePerAmmoCount = 1;

        void AddMode(int count, string label, string icon) => turret.fireModes.Add(new Vehicles.FireMode
        {
            shotsPerBurst = new IntRange(count, count),
            ticksBetweenShots = interval,
            ticksBetweenBursts = new IntRange(delay, delay),
            label = ("CE_" + label + "Label").Translate(),
            texPath = "UI/Gizmos/FireRate_" + icon
        });
    }
}

[StaticConstructorOnStartup]
internal static class QuadroCEHooks
{
    static QuadroCEHooks()
    {
        var patcher = new Harmony("korvet.roadmovie.quadro.ce");
        patcher.PatchAll(typeof(QuadroCEHooks).Assembly);
        if (VehicleTurret.ProjectileAngleCE != null)
            patcher.Patch(VehicleTurret.ProjectileAngleCE.Method, prefix: new HarmonyMethod(typeof(QuadroCEHooks), nameof(MovingSway)));
        patcher.Patch(AccessTools.PropertyGetter(typeof(VehicleTurret), nameof(VehicleTurret.ProjectileDef)),
            postfix: new HarmonyMethod(typeof(QuadroCEHooks), nameof(SelectedProjectile)));
    }

    private static void MovingSway(Thing __2, ref float __7)
    {
        if (__2 is VehiclePawn vehicle && vehicle.def.GetModExtension<MountedWeaponStation>() is { } station &&
            vehicle.CompVehicleTurrets?.GetTurret(station.mountKey) is QuadroWeapon { MovingKord: true })
            __7 *= 2f;
    }

    private static void SelectedProjectile(VehicleTurret __instance, ref ThingDef __result)
    {
        if (__instance.loadedAmmo is not AmmoDef ammo ||
            __instance.def.GetModExtension<MountedWeaponProfile>()?._ammoSet is not AmmoSetDef set) return;
        // VF computes launch speed and elevation before the CE bridge selects the round.
        var link = set.ammoTypes.Find(candidate => candidate.ammo == ammo);
        if (link != null) __result = link.projectile;
    }
}
