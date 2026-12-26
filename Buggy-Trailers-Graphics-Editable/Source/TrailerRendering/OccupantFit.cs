using HarmonyLib;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

internal static class OccupantFit
{
    private static bool IsGunner(Pawn pawn) => pawn.ParentHolder is VehicleRoleHandler { vehicle: BuggyTrailer, role.key: BuggyTrailer.GunnerRole };

    [HarmonyPatch(typeof(PawnRenderer), "GetBodyPos")]
    private static class HeldPawnPosition
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Pawn ___pawn, ref bool showBody, ref Vector3 __result)
        {
            if (CageRoster.Drawing == ___pawn)
                __result.y = CageRoster.Depth;
            else if (IsGunner(___pawn))
                showBody = false;
        }
    }

    [HarmonyPatch(typeof(PawnRenderer), "ParallelGetPreRenderResults")]
    private static class DistantOccupant
    {
        private static void Prefix(Pawn ___pawn, ref bool disableCache)
        {
            if ((CageRoster.Drawing == ___pawn && CageRoster.Scale < 1f) || IsGunner(___pawn))
                disableCache = true;
        }
    }

    [HarmonyPatch(typeof(PawnRenderer), "GetDrawParms")]
    private static class FitToPlace
    {
        private static void Postfix(ref PawnDrawParms __result)
        {
            if (IsGunner(__result.pawn) && !__result.Portrait && !__result.Cache)
            {
                __result.flags |= PawnRenderFlags.NoBody;
                __result.flags &= ~PawnRenderFlags.Clothes;
            }
            if (CageRoster.Drawing != __result.pawn || CageRoster.Scale >= 1f)
                return;
            __result.matrix *= Matrix4x4.Scale(new Vector3(CageRoster.Scale, 1f, CageRoster.Scale));
        }
    }
}
