using System.Runtime.CompilerServices;
using HarmonyLib;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

public sealed class RoadMovieSeatRenderer : Vehicles.PawnOverlayRenderer
{
    // Map-space height from saddle contact to the upright pawn's draw origin.
    public float uprightOffsetZ;
    public float? uprightOffsetSouthZ;
    public bool rotateWithClassicBody;
}

public sealed class RoadMovieTurretMount : VehicleTurretRender
{
    // VF copies mount properties when it creates an installed turret.
    private static readonly ConditionalWeakTable<VehicleTurretRender, RoadMovieTurretMount> Copies = new();

    internal static bool Has(VehicleTurretRender mount) => mount is RoadMovieTurretMount || Copies.TryGetValue(mount, out _);

    [HarmonyPatch(typeof(VehicleTurretRender), MethodType.Constructor, typeof(VehicleTurretRender))]
    private static class CopyMount
    {
        private static void Postfix(VehicleTurretRender __instance, VehicleTurretRender reference)
        {
            if (reference is RoadMovieTurretMount original) Copies.Add(__instance, original);
            else if (reference != null && Copies.TryGetValue(reference, out var source)) Copies.Add(__instance, source);
        }
    }
}

[HarmonyPatch(typeof(Vehicles.PawnOverlayRenderer), nameof(Vehicles.PawnOverlayRenderer.DrawOffsetFor))]
internal static class DiagonalSeatOffset
{
    private static bool Prefix(Vehicles.PawnOverlayRenderer __instance, Rot8 rot, ref Vector3 __result)
    {
        if (__instance is not RoadMovieSeatRenderer seat || !VehicleDiagonalGraphics.Classic(rot)) return true;
        Rot8 end = VehicleDiagonalGraphics.End(rot);
        if (seat.rotateWithClassicBody)
        {
            __result = seat.DrawOffsetFor(end).RotatedBy(-rot.AsRotationAngle);
            return false;
        }
        float lift = end == Rot8.South ? seat.uprightOffsetSouthZ ?? seat.uprightOffsetZ : seat.uprightOffsetZ;
        Vector3 upright = Vector3.forward * lift;
        Vector3 saddle = seat.DrawOffsetFor(end) - upright;
        __result = saddle.RotatedBy(-rot.AsRotationAngle) + upright;
        return false;
    }
}

[HarmonyPatch(typeof(Vehicles.PawnOverlayRenderer), nameof(Vehicles.PawnOverlayRenderer.RotFor))]
internal static class DiagonalSeatFacing
{
    private static void Prefix(Vehicles.PawnOverlayRenderer __instance, ref Rot8 rot)
    {
        if (__instance is RoadMovieSeatRenderer { rotateWithClassicBody: true } && VehicleDiagonalGraphics.Classic(rot))
            rot = VehicleDiagonalGraphics.End(rot);
    }
}

[HarmonyPatch(typeof(Vehicles.PawnOverlayRenderer), nameof(Vehicles.PawnOverlayRenderer.LayerFor))]
internal static class DiagonalSeatLayer
{
    // The held-pawn renderer queries the layer again after it receives the seat position.
    private static void Prefix(Vehicles.PawnOverlayRenderer __instance, ref Rot8 rot)
    {
        if (__instance is RoadMovieSeatRenderer && VehicleDiagonalGraphics.Classic(rot))
            rot = VehicleDiagonalGraphics.End(rot);
    }
}

[HarmonyPatch(typeof(VehicleTurretRender), nameof(VehicleTurretRender.OffsetFor))]
internal static class DiagonalTurretOffset
{
    private static bool Prefix(VehicleTurretRender __instance, Rot8 rot, ref Vector2 __result)
    {
        if (!VehicleDiagonalGraphics.Classic(rot) || !RoadMovieTurretMount.Has(__instance)) return true;
        // VF stores turret pivots in Vector2, whose positive rotation is counterclockwise.
        __result = __instance.OffsetFor(VehicleDiagonalGraphics.End(rot)).RotatedBy(rot.AsRotationAngle);
        return false;
    }
}

[HarmonyPatch(typeof(VehicleTurret), nameof(VehicleTurret.TurretOffset))]
internal static class DiagonalTurretPosition
{
    private static bool Prefix(VehicleTurret __instance, Rot8 rot, ref Vector3 __result)
    {
        if (!rot.IsDiagonal || !RoadMovieTurretMount.Has(__instance.renderProperties)) return true;
        // The native effect-position cache belongs to the mode in which the turret spawned.
        Vector3 offset = __instance.Graphic?.DrawOffset(rot) ?? Vector3.zero;
        Vector2 pivot = __instance.renderProperties.OffsetFor(rot);
        __result = offset + new Vector3(pivot.x, __instance.DrawLayerOffset, pivot.y);
        return false;
    }
}
