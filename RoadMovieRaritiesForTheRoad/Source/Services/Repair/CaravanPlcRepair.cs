using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using RoadMovie.Integrations;
using Vehicles;
using Vehicles.World;
using Verse;

namespace RoadMovie;

[HarmonyPatch(typeof(VehicleCaravan), "RepairAllVehicles", typeof(int))]
internal static class CaravanPlcRepair
{
    private static bool NeedsPlc(VehicleComponent part) =>
        part.props.key == PlcControl.ComponentKey && part.Health < part.MaxHealth * 0.4f;

    private static Thing Spare(VehicleCaravan caravan)
    {
        var def = DefDatabase<ThingDef>.GetNamed(PlcControl.PartDefName);
        return CaravanInventoryUtility.TryGetThingOfDef(caravan, def, out var thing, out _) ? thing : null;
    }

    private static VehicleComponent SelectPart(List<VehicleComponent> parts, Predicate<VehicleComponent> eligible,
        VehicleCaravan caravan) => parts.Find(part => eligible(part) && (!NeedsPlc(part) || Spare(caravan) != null));

    private static void ApplyWork(VehicleComponent part, float amount, VehicleCaravan caravan)
    {
        if (!NeedsPlc(part))
        {
            part.HealComponent(amount);
            return;
        }

        if (amount <= 0f || Spare(caravan) is not { holdingOwner: { } inventory } source) return;
        var installed = inventory.Take(source, 1);
        if (installed == null) return;
        installed.Destroy();
        part.HealComponent(part.MaxHealth - part.Health);
    }

    // Filter only the native caravan job. Map repairs and separate paid world
    // contracts already account for their own parts.
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var heal = AccessTools.Method(typeof(VehicleComponent), nameof(VehicleComponent.HealComponent));
        var selectPart = AccessTools.Method(typeof(CaravanPlcRepair), nameof(SelectPart));
        var applyWork = AccessTools.Method(typeof(CaravanPlcRepair), nameof(ApplyWork));
        foreach (var instruction in instructions)
        {
            MethodInfo replacement = null;
            if (instruction.Calls(heal)) replacement = applyWork;
            else if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(GenCollection) &&
                method.Name == nameof(GenCollection.FirstOrDefault) && method.ReturnType == typeof(VehicleComponent))
                replacement = selectPart;
            if (replacement == null)
            {
                yield return instruction;
                continue;
            }

            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
            yield return new CodeInstruction(OpCodes.Call, replacement);
        }
    }

    [HarmonyPatch(typeof(VehicleCaravan), nameof(VehicleCaravan.GetInspectString))]
    private static class Inspect
    {
        private static void Postfix(VehicleCaravan __instance, ref string __result)
        {
            if (!__instance.VehiclesListForReading.Any(PlcControl.Offline)) return;
            var recovery = Spare(__instance) == null ? "Bring a spare PLC servo drive." : "Enable vehicle repairs to fit the spare in cargo.";
            __result += $"\n{PlcControl.OfflineReason} {recovery}";
        }
    }
}
