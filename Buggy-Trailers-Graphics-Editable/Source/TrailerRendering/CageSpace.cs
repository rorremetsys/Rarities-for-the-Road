using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

internal static class CageSpace
{
    internal const int Limit = 10;
    internal static int Capacity(VehiclePawn vehicle) => vehicle switch
    {
        AshigaruPickup pickup => pickup.LoadLimit,
        BuggyTrailer { PassengerSeats: not null } => BuggyTrailer.PassengerLimit,
        _ => Limit
    };
    internal static bool Managed(VehiclePawn vehicle) => vehicle is AshigaruPickup || IsCage(vehicle) ||
        vehicle is BuggyTrailer { PassengerSeats: not null };
    internal static bool InBed(VehiclePawn vehicle, IThingHolder holder) =>
        vehicle is not AshigaruPickup || holder is not VehicleRoleHandler h || h.role.key is CageContents.Front or CageContents.Rear or AshigaruPickup.Bench;

    internal static bool IsCage(VehiclePawn vehicle) =>
        vehicle is BuggyTrailer { HasCage: true };

    internal static void CollectOccupants(VehiclePawn vehicle, List<Pawn> occupants)
    {
        occupants.Clear();
        foreach (var handler in vehicle.handlers)
            if (InBed(vehicle, handler))
                foreach (Pawn p in handler.thingOwner)
                    if (Cost(p) > 0) occupants.Add(p);
        foreach (Thing thing in vehicle.inventory.innerContainer)
            if (thing is Pawn p && Places(vehicle, p) > 0) occupants.Add(p);
    }

    internal static int Cost(Pawn pawn)
    {
        if (pawn == null || pawn.Dead || pawn is VehiclePawn)
            return 0;
        if (!pawn.IsAnimal)
            return pawn.RaceProps.Humanlike ? 1 : 0;
        float size = pawn.BodySize;
        if (size <= 1f) return 1;
        if (size < 1.5f) return 2;
        if (size < 2f) return 3;
        return size < 3.5f ? 5 : Limit;
    }

    // Twelve units give one shared budget: four people or three full-grown pigs.
    // Small animals take a passenger place and larger animals use proportionately more.
    private static int Places(VehiclePawn vehicle, Pawn pawn)
    {
        if (vehicle is BuggyTrailer { PassengerSeats: not null } && pawn?.IsAnimal == true) return 0;
        int cost = Cost(pawn);
        if (cost == 0 || vehicle is not AshigaruPickup pickup) return cost;
        if (pickup.Armed && pawn.IsAnimal && pawn.BodySize > 1f) return 13;
        return pawn.IsAnimal ? System.Math.Max(3, UnityEngine.Mathf.CeilToInt(4f / 1.7f * pawn.BodySize - .0001f)) : 3;
    }

    internal static VehiclePawn Owner(IThingHolder holder) => holder switch
    {
        VehicleRoleHandler h => h.vehicle,
        Pawn_InventoryTracker inventory => inventory.pawn as VehiclePawn,
        _ => null
    };

    internal static int Used(VehiclePawn cage, bool humanSeatsOnly = false)
    {
        int used = 0;
        foreach (var h in cage.handlers)
            if (InBed(cage, h))
                foreach (Pawn p in h.thingOwner) if (!humanSeatsOnly || p.RaceProps.Humanlike) used += Places(cage, p);
        foreach (Thing thing in cage.inventory.innerContainer)
            if (thing is Pawn p && (!humanSeatsOnly || p.RaceProps.Humanlike)) used += Places(cage, p);
        return used;
    }

    internal static bool Fits(VehiclePawn cage, Pawn pawn, Pawn leaving = null, IThingHolder into = null)
    {
        if (TrailerFreight.Prohibited(cage, pawn)) return false;
        if (cage is AshigaruPickup && into is VehicleRoleHandler && pawn?.IsAnimal == true) return false;
        if (cage is BuggyTrailer { PassengerSeats: not null } && into is VehicleRoleHandler && pawn?.IsAnimal == true) return false;
        if (!Managed(cage) || !InBed(cage, into) || Cost(pawn) == 0 ||
            (Owner(pawn.ParentHolder) == cage && InBed(cage, pawn.ParentHolder)))
            return true;
        int freed = leaving != null && Owner(leaving.ParentHolder) == cage && InBed(cage, leaving.ParentHolder) ? Places(cage, leaving) : 0;
        return Used(cage) + Places(cage, pawn) - freed <= Capacity(cage);
    }

    private static readonly AccessTools.FieldRef<VehiclePawn, List<AssignedSeat>> Assignments =
        AccessTools.FieldRefAccess<VehiclePawn, List<AssignedSeat>>("boardingAssignments");

    internal static bool HasBoardingOrder(VehiclePawn vehicle, VehicleRoleHandler handler) =>
        Assignments(vehicle).Exists(seat => seat.handler == handler && seat.pawn?.Spawned == true &&
            seat.pawn.CurJob?.targetA.Thing == vehicle);

    internal static int Ordered(VehiclePawn cage, List<TransferableOneWay> cargo, Pawn extra = null, IThingHolder into = null, bool humanSeatsOnly = false)
    {
        int total = Used(cage, humanSeatsOnly);
        var counted = new HashSet<Pawn>();
        void Count(Pawn p)
        {
            if (p != null && !p.Destroyed && (!humanSeatsOnly || p.RaceProps.Humanlike) &&
                (Owner(p.ParentHolder) != cage || !InBed(cage, p.ParentHolder)) && counted.Add(p))
                total += Places(cage, p);
        }
        foreach (AssignedSeat seat in Assignments(cage))
        {
            Pawn p = seat.pawn;
            if (p?.Spawned == true && p.CurJob?.targetA.Thing == cage && InBed(cage, seat.handler)) Count(p);
        }
        if (cargo != null)
            foreach (var order in cargo)
                for (int i = 0; i < order.CountToTransfer && i < order.things.Count; i++)
                    Count(order.things[i] as Pawn);
        if (InBed(cage, into)) Count(extra);
        return total;
    }

    internal static bool FitsOrder(VehiclePawn vehicle, List<TransferableOneWay> cargo, Pawn extra = null, IThingHolder into = null) =>
        !Managed(vehicle) || !InBed(vehicle, into) || Ordered(vehicle, cargo, extra, into) <= Capacity(vehicle);

    internal static void Reject(VehiclePawn cage) =>
        Messages.Message(cage is AshigaruPickup pickup ? pickup.LoadReason :
            (IsCage(cage) ? "RM_BuggyCageFull" : "RM_TrailerSeatsFull").Translate(Used(cage), Capacity(cage)),
            cage, MessageTypeDefOf.RejectInput, historical: false);

    internal static void CancelRejected(VehiclePawn cage, Thing thing)
    {
        thing.CancelTransferToVehicle(cage);
        if (thing is Pawn pawn) Assignments(cage).RemoveAll(seat => seat.pawn == pawn);
        if (cage.Spawned && cage.cargoToLoad.NullOrEmpty())
            cage.Map.GetComponent<VehicleReservationManager>().RemoveLister(cage, ReservationType.LoadVehicle);
        if (TrailerFreight.Prohibited(cage, thing)) TrailerFreight.Reject(cage);
        else Reject(cage);
    }
}
