using HarmonyLib;
using RimWorld;
using SmashTools;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

internal static class VehicleCrewPose
{
    private static bool IsVisibleCrew(Pawn pawn)
    {
        VehiclePawn vehicle = pawn.ParentHolder switch
        {
            VehicleRoleHandler seat when seat.role.PawnRenderer != null => seat.vehicle,
            Pawn_InventoryTracker { pawn: VehiclePawn carrier } => carrier,
            _ => null
        };
        return vehicle != null && pawn.RaceProps.Humanlike &&
            VehicleDiagonalGraphics.IsProjectTexture(vehicle.VehicleDef.graphicData.texPath);
    }

    // The map render and its cached sprite use the same body angle and VF seat depth.
    [HarmonyPatch(typeof(PawnRenderer), nameof(PawnRenderer.BodyAngle))]
    private static class BodyAngle
    {
        private static void Postfix(Pawn ___pawn, PawnRenderFlags flags, ref float __result)
        {
            if (flags.FlagSet(PawnRenderFlags.Portrait) || !IsVisibleCrew(___pawn)) return;
            __result = 0f;
            if (___pawn.ParentHolder is VehicleRoleHandler seat && seat.role.PawnRenderer is RoadMovieSeatRenderer { rotateWithClassicBody: true })
            {
                Rot8 facing = seat.vehicle.FullRotation;
                if (VehicleDiagonalGraphics.Classic(facing)) __result = -facing.AsRotationAngle;
            }
        }
    }

    [HarmonyPatch(typeof(PawnRenderer), "GetDrawParms")]
    private static class DrawParameters
    {
        private static void Postfix(ref PawnDrawParms __result)
        {
            if (!__result.Portrait && IsVisibleCrew(__result.pawn)) __result.posture = PawnPosture.Standing;
        }
    }
}
