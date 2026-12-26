using System.Collections.Generic;
using HarmonyLib;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

[HarmonyPatch(typeof(VehicleStatHandler), "HitPawn")]
internal static class PassengerDamage
{
    // During death VF first moves a seated pawn to inventory. RimWorld then
    // tries to store its corpse there. A cage has no freight hold, so use VF's
    // normal disembarkation before RimWorld places the corpse and possessions.
    [HarmonyPatch(typeof(Pawn), "RemoveFromHoldingContainer")]
    private static class CageCasualty
    {
        private static void Postfix(Pawn __instance, ref Map map, ref bool spawned)
        {
            if (CageSpace.Owner(__instance.ParentHolder) is not BuggyTrailer { Spawned: true, HasCage: true } cage) return;
            cage.DisembarkPawn(__instance);
            if (!__instance.Spawned) return;
            map = __instance.Map;
            spawned = true;
        }
    }

    // VF checks an external hit before damaging the part. It reaches the internal
    // check with the remaining DamageInfo once the exterior at that cell gives way.
    private static bool Prefix(VehiclePawn ___vehicle, DamageInfo dinfo, VehicleComponent.VehiclePartDepth hitDepth,
        ref Pawn hitPawn, ref bool __result)
    {
        if (___vehicle is not BuggyTrailer trailer) return true;
        var seats = trailer.GetHandler(CageContents.Front) ?? trailer.PassengerSeats;
        if (seats == null) return true;
        __result = false;
        hitPawn = null;
        if (!dinfo.Def.harmsHealth || (!seats.role.Exposed && hitDepth == VehicleComponent.VehiclePartDepth.External))
            return false;
        if (!Rand.Chance(seats.role.ChanceToHit)) return false;
        var occupants = SimplePool<List<Pawn>>.Get();
        CageSpace.CollectOccupants(trailer, occupants);
        hitPawn = occupants.RandomElementWithFallback();
        occupants.Clear();
        SimplePool<List<Pawn>>.Return(occupants);
        if (hitPawn != null)
        {
            hitPawn.TakeDamage(dinfo);
            __result = true;
        }
        return false;
    }
}
