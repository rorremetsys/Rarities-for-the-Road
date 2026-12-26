using HarmonyLib;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie;

internal static class VehicleTurretState
{
    // VF restores the target and rotation separately from the charge and lock.
    private static readonly AccessTools.FieldRef<VehicleTurret, int> WarmupRemaining =
        AccessTools.FieldRefAccess<VehicleTurret, int>("<PrefireTickCount>k__BackingField");
    private static readonly AccessTools.FieldRef<VehicleTurret, bool> TargetLock =
        AccessTools.FieldRefAccess<VehicleTurret, bool>("<TargetLocked>k__BackingField");
    private static readonly AccessTools.FieldRef<VehicleTurret, PreRenderResults> TurretPlane =
        AccessTools.FieldRefAccess<VehicleTurret, PreRenderResults>("results");

    internal static PreRenderResults DrawPlane(VehicleTurret turret) => TurretPlane(turret);

    internal static void ExposeAim(VehicleTurret turret, string warmupKey, string lockKey)
    {
        Scribe_Values.Look(ref WarmupRemaining(turret), warmupKey);
        Scribe_Values.Look(ref TargetLock(turret), lockKey);
    }
}
