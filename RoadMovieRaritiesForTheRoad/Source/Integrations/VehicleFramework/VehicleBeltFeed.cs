using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

public enum VehicleLoader { Gunner, External, Automatic }

public class VehicleReload : DefModExtension
{
    public string gunnerRole;
    public VehicleLoader loader;

    internal bool Ready(VehicleTurret turret)
    {
        // A refit can assign this weapon to a converted passenger seat.
        var seat = turret.vehicle?.GetHandler(gunnerRole);
        if (seat == null && turret.vehicle != null)
            foreach (var handler in turret.vehicle.handlers)
                if ((handler.role.HandlingTypes & HandlingType.Turret) != 0 &&
                    handler.role.TurretIds?.Contains(turret.key) == true)
                {
                    seat = handler;
                    break;
                }
        if (seat?.RoleFulfilled != true) return false;
        foreach (Pawn pawn in seat.thingOwner)
            if (seat.CanOperateRole(pawn) && pawn.stances?.stunner?.Stunned != true) return true;
        return false;
    }
}

// Quadro has its own native reload hook. Both kinds share seat and timer rules.
public sealed class VehicleBeltFeed : VehicleReload { }

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.IsManned), MethodType.Getter)]
internal static class BeltFeedGunner
{
    private static void Postfix(VehicleTurret __instance, ref bool __result)
    {
        if (__instance.def?.GetModExtension<VehicleReload>() is { gunnerRole: not null } feed)
            __result = feed.Ready(__instance);
    }
}

[HarmonyPatch(typeof(VehicleTurret), "ReloadInternal")]
internal static class BeltFeedReload
{
    private static bool Prefix(VehicleTurret __instance, ThingDef ammoDef, out VehicleMagazineReload __state)
    {
        __state = default;
        var feed = __instance.def.GetModExtension<VehicleBeltFeed>();
        if (feed == null) return true;
        // VF also calls this from cargo/boarding events and AI, without a gizmo.
        var vehicle = __instance.vehicle;
        if (feed.loader == VehicleLoader.External && (vehicle.Spawned || vehicle.Destroyed ||
            vehicle.Faction == Faction.OfPlayer || Find.WorldPawns?.Contains(vehicle) == true)) return false;
        __state = new VehicleMagazineReload(__instance, ammoDef);
        return true;
    }

    private static void Postfix(VehicleTurret __instance, ThingDef ammoDef, bool __result, VehicleMagazineReload __state) =>
        __state.Complete(__instance, ammoDef, __result);
}

[HarmonyPatch(typeof(CompVehicleTurrets), nameof(CompVehicleTurrets.PostExposeData))]
internal static class BeltFeedBurstSave
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        VehicleTurretQueueSave.ForVehicles(instructions, AccessTools.Method(typeof(BeltFeedBurstSave), nameof(QueueMode)));

    private static LookMode QueueMode(LookMode mode, CompVehicleTurrets comp) =>
        comp.Turrets?.Any(t => t?.def?.HasModExtension<VehicleBeltFeed>() == true) == true ? LookMode.Deep : mode;
}
