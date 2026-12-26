using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie;

// VF serializes the entire handler list. Add the new, empty role to existing bikes on load.
[HarmonyPatch(typeof(VehiclePawn), nameof(VehiclePawn.ExposeData))]
internal static class AngelPassenger
{
    private static void Postfix(VehiclePawn __instance)
    {
        if (Scribe.mode != LoadSaveMode.PostLoadInit || __instance.def.defName != "RMBT_Angel") return;
        foreach (var handler in __instance.Handlers)
            if (handler.role.key == "pillion") return;
        var seat = __instance.VehicleDef.properties.roles.Find(r => r.key == "pillion");
        if (seat != null) __instance.AddRole(seat);
    }
}
