using System.Collections.Generic;
using HarmonyLib;
using RoadMovie.Integrations;
using Vehicles;
using Verse;

namespace RoadMovie.Quadro;

[StaticConstructorOnStartup]
internal static class QuadroPatches
{
    static QuadroPatches() => new Harmony("korvet.roadmovie.quadro").PatchAll(typeof(QuadroPatches).Assembly);
}

public sealed class MountedWeaponStation : DefModExtension
{
    public string gunnerKey = QuadroWeapon.GunnerKey;
    public string mountKey = QuadroWeapon.MountKey;
}

public sealed class QuadroWeapon : VehicleTurret
{
    public const string MountKey = "RM_QuadroMount";
    public const string GunnerKey = "RM_QuadroGunner";

    public QuadroWeapon() { }
    public QuadroWeapon(VehiclePawn vehicle) : base(vehicle) { }
    public QuadroWeapon(VehiclePawn vehicle, QuadroWeapon reference) : base(vehicle, reference) { }

    public bool MovingKord => def.restrictionType == typeof(MobileFireRestriction) && vehicle.vehiclePather.Moving;

    // Check the live handler as well as VF's cached manning status, including during a queued burst.
    public override void FireTurret()
    {
        if (!TurretDisabled && targetInfo.IsValid && (!targetInfo.HasThing || targetInfo.Thing.Map == vehicle.Map))
            base.FireTurret();
        else
            SetTarget(LocalTargetInfo.Invalid);
    }
}

[HarmonyPatch(typeof(VehicleTurret), "ReloadInternal")]
internal static class QuadroMagazineTopUp
{
    private static void Prefix(VehicleTurret __instance, ThingDef ammoDef, out VehicleMagazineReload __state) =>
        __state = __instance is QuadroWeapon ? new VehicleMagazineReload(__instance, ammoDef) : default;

    private static void Postfix(VehicleTurret __instance, ThingDef ammoDef, bool __result, VehicleMagazineReload __state) =>
        __state.Complete(__instance, ammoDef, __result);
}

public class QuadroFireRestriction : TurretRestrictions_Stationary
{
    protected virtual bool MustStop => base.Disabled;
    public override bool Disabled => MustStop || !turret.IsManned;
    public override string DisableReason => MustStop ? base.DisableReason : "RM_QuadroNeedsGunner".Translate();
}

public sealed class MobileFireRestriction : QuadroFireRestriction
{
    protected override bool MustStop => false;
}

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.IsManned), MethodType.Getter)]
internal static class QuadroGunnerStatus
{
    private static void Postfix(VehicleTurret __instance, ref bool __result)
    {
        // VF can cache the old capacity when a seated pawn recovers. Firing and reloading
        // both read this property, including while the player has another vehicle selected.
        if (__instance is QuadroWeapon gun && gun.vehicle?.def.GetModExtension<MountedWeaponStation>() is { } station)
            __result = gun.vehicle.GetHandler(station.gunnerKey)?.RoleFulfilled == true;
    }
}

public sealed class MountedProjectile : DefModExtension { }

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.ProjectileDef), MethodType.Getter)]
internal static class QuadroGenericProjectile
{
    private static void Postfix(VehicleTurret __instance, ref ThingDef __result)
    {
        // The conventional launchers consume an HE shell but fire a direct-fire rocket.
        if (__instance.def is { genericAmmo: true } def &&
            (__instance is QuadroWeapon || def.HasModExtension<MountedProjectile>()))
            __result = def.projectile;
    }
}

[HarmonyPatch(typeof(TurretShotReport), nameof(TurretShotReport.HitReportFor))]
internal static class MovingKordAccuracy
{
    private static readonly AccessTools.StructFieldRef<TurretShotReport, float> TurretFactor =
        AccessTools.StructFieldRefAccess<TurretShotReport, float>("factorFromTurret");

    private static void Postfix(VehicleTurret turret, ref TurretShotReport __result)
    {
        if (turret is QuadroWeapon { MovingKord: true }) TurretFactor(ref __result) *= 0.5f;
    }
}

[HarmonyPatch(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.PostExposeData))]
internal static class QuadroBurstSave
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        VehicleTurretQueueSave.ForVehicles(instructions, AccessTools.Method(typeof(QuadroBurstSave), nameof(QueueMode)));

    private static LookMode QueueMode(LookMode mode, CompVehicleTurrets comp) =>
        comp.parent.def.HasModExtension<MountedWeaponStation>() ? LookMode.Deep : mode;
}
