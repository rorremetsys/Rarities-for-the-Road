using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Motorization;
using Vehicles;

namespace RoadMovie.BuggyTrailers;

// The native connection job stops and empties the towed vehicle before attaching it.
// Passengers and the cupola gunner ride in the buggy trailer during the trip.
[HarmonyPatch]
internal static class TrailerCoupling
{
    private static readonly MethodInfo Disembark = AccessTools.Method(typeof(VehiclePawn), nameof(VehiclePawn.DisembarkAll));

    private static MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(JobDriver_ConnectToTrailer))
        .Single(m => m.IsDefined(typeof(CompilerGeneratedAttribute), false) && m.ReturnType == typeof(void) &&
            PatchProcessor.GetOriginalInstructions(m).Any(i => i.Calls(Disembark)));

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        Transpilers.MethodReplacer(instructions, Disembark, AccessTools.Method(typeof(TrailerCoupling), nameof(PrepareTrailer)));

    private static void PrepareTrailer(VehiclePawn trailer)
    {
        if (trailer is not BuggyTrailer)
            trailer.DisembarkAll();
    }
}
