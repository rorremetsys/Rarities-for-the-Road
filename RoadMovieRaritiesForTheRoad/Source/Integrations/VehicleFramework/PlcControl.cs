using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using SmashTools;
using Vehicles;
using Vehicles.World;
using Verse;

namespace RoadMovie.Integrations;

public sealed class CompProperties_PlcControl : CompProperties
{
    public CompProperties_PlcControl() => compClass = typeof(PlcControl);
}

public sealed class PlcControl : VehicleComp
{
    internal const string ComponentKey = "PLCServoDrive";
    internal const string PartDefName = "RM_PLCServoDrive";
    internal const string OfflineReason = "PLC servo drive destroyed. Replace it to restore vehicle controls.";

    private bool wasOffline;

    internal static bool Offline(VehiclePawn vehicle) =>
        vehicle?.statHandler?.GetComponent(ComponentKey) is { Health: <= 0f };

    public override void EventRegistration()
    {
        base.EventRegistration();
        Vehicle.AddEvent(VehicleEventDefOf.HealthChanged, Refresh);
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        wasOffline = false;
        Refresh();
    }

    public override AcceptanceReport CanDraft() => Offline(Vehicle) ? new AcceptanceReport(OfflineReason) : true;
    public override AcceptanceReport CanMove(FloatMenuContext context) => CanDraft();
    public override string CompInspectStringExtra() => Offline(Vehicle) ? OfflineReason : null;

    private void Refresh()
    {
        bool offline = Offline(Vehicle);
        if (offline == wasOffline) return;
        wasOffline = offline;
        Vehicle.statHandler.MarkAllDirty();
        if (!offline) return;
        if (!Vehicle.Spawned)
        {
            Vehicle.GetVehicleCaravan()?.vehiclePather.StopDead();
            return;
        }

        Vehicle.ignition.Drafted = false;
        Vehicle.vehiclePather.RecalculatePermissions();
        Vehicle.CompFueledTravel?.DisconnectPower();
        if (Vehicle.CompVehicleTurrets is not { } mounts) return;
        if (TurretTargeter.Turret?.vehicle == Vehicle) TurretTargeter.Instance.StopTargeting(false);
        foreach (var turret in mounts.Turrets)
        {
            if (turret.queuedToFire) mounts.DequeueTurret(new CompVehicleTurrets.TurretData { turret = turret });
            if (turret.targetInfo.IsValid) turret.SetTarget(LocalTargetInfo.Invalid);
            turret.TurretRotationTargeted = turret.TurretRotation - (turret.attachedTo?.TurretRotation ?? 0f);
        }
    }
}

[HarmonyPatch]
internal static class PlcControlPatches
{
    // VF reconnects parts by list position. The new part is last on each chassis.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(VehicleStatHandler), nameof(VehicleStatHandler.ExposeData))]
    private static void RestoreMissingPlc(VehicleStatHandler __instance, VehiclePawn ___vehicle)
    {
        if (Scribe.mode != LoadSaveMode.PostLoadInit || __instance.components is not { Count: > 0 } saved) return;
        var parts = ___vehicle.VehicleDef.components;
        if (parts.Count != saved.Count + 1 || parts[^1].key != PlcControl.ComponentKey) return;
        var plc = new VehicleComponent(___vehicle);
        plc.Initialize(parts[^1]);
        plc.PostCreate();
        saved.Add(plc);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VehicleStatHandler), nameof(VehicleStatHandler.StatEfficiency))]
    private static void Traction(VehiclePawn ___vehicle, VehicleStatDef statDef, ref float __result)
    {
        if (statDef == VehicleStatDefOf.MoveSpeed && PlcControl.Offline(___vehicle)) __result = 0f;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CompFueledTravel), nameof(CompFueledTravel.TryConnectPower))]
    private static bool ConnectPower(CompFueledTravel __instance) => !PlcControl.Offline(__instance.Vehicle);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.ComponentDisabled), MethodType.Getter)]
    private static void DisableMount(VehicleTurret __instance, ref bool __result) =>
        __result |= PlcControl.Offline(__instance.vehicle);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.IsDisabled))]
    private static bool ShowTurretFault(VehicleTurret __instance, ref string reason, ref bool __result)
    {
        if (!PlcControl.Offline(__instance.vehicle)) return true;
        reason = PlcControl.OfflineReason;
        __result = true;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.SetTarget))]
    private static bool AcceptTarget(VehicleTurret __instance, LocalTargetInfo target) =>
        !target.IsValid || !PlcControl.Offline(__instance.vehicle);

    [HarmonyPatch]
    private static class OperateMounts
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.CompTick));
            yield return AccessTools.Method(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.AIAutoCheck));
            yield return AccessTools.Method(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.QueueTurret));
        }

        private static bool Prefix(CompVehicleTurrets __instance) => !PlcControl.Offline(__instance.Vehicle);
    }

    [HarmonyPatch]
    private static class DriveTurret
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VehicleTurret), nameof(VehicleTurret.AlignToAngleRestricted));
            yield return AccessTools.Method(typeof(VehicleTurret), nameof(VehicleTurret.FireTurret));
        }

        private static bool Prefix(VehicleTurret __instance) => !PlcControl.Offline(__instance.vehicle);
    }
}
