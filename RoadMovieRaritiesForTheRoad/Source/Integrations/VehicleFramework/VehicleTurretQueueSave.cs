using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RoadMovie.Integrations;

internal static class VehicleTurretQueueSave
{
    // Workshop stores IExposable queue entries as references. Develop already deep-scribes them.
    internal static IEnumerable<CodeInstruction> ForVehicles(IEnumerable<CodeInstruction> instructions, MethodInfo selectMode)
    {
        bool queueLabel = false;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (queueLabel && instruction.LoadsConstant((int)LookMode.Reference))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, selectMode);
            }
            queueLabel = instruction.opcode == OpCodes.Ldstr && Equals(instruction.operand, "turretQueue");
        }
    }
}
