using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CoreLib;
using HarmonyLib;
using RimWorld;
using SmashTools;
using Unity.Mathematics;
using Vehicles;
using Verse;

namespace RoadMovie.Ashigaru;

// Other mods can give an obstacle or a passenger car its own gameplay height in metres.
public sealed class OverrunHeight : DefModExtension
{
    public float height;
}

public sealed class WheelClearance : DefModExtension
{
    public sealed class ObjectHeight
    {
        public string defName;
        public float height;
    }

    public float maxHeight;
    public float chunkHeight;
    public float impactDamage;
    public List<ObjectHeight> heights;
}

public sealed class WheelMovementProperties : CompProperties
{
    public WheelMovementProperties() => compClass = typeof(WheelMovement);
}

public sealed class WheelUpgrade : VehicleUpgrade
{
    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        base.Unlock(vehicle, unlockingPostLoad);
        WheelMovement.For(vehicle).SetWide(true);
    }

    public override void Refund(VehiclePawn vehicle)
    {
        base.Refund(vehicle);
        WheelMovement.For(vehicle).SetWide(false);
    }
}

public sealed class WheelMovement : ThingComp
{
    private static readonly ConditionalWeakTable<Thing, WheelMovement> Trucks = new();
    internal static readonly HashSet<ThingDef> LowCars = new();
    internal static VehicleDef Profile { get; private set; }
    private static float impactDamage;
    private static readonly Action<VehiclePathFollower> RecachePath =
        AccessTools.MethodDelegate<Action<VehiclePathFollower>>(AccessTools.Method(typeof(VehiclePathFollower), "RecacheComponents"));
    private List<int> contacts = new();
    private IntVec3 lastBlocked = IntVec3.Invalid, lastDestination = IntVec3.Invalid;
    internal bool Wide { get; private set; }
    internal VehiclePawn Truck => (VehiclePawn)parent;

    public override void Initialize(CompProperties properties)
    {
        base.Initialize(properties);
        Trucks.AddOrUpdate(parent, this);
    }

    internal static WheelMovement For(Thing thing) =>
        thing is VehiclePawn && Trucks.TryGetValue(thing, out WheelMovement movement) ? movement : null;

    internal static VehicleDef PathDef(VehiclePawn pawn) => For(pawn)?.Wide == true ? Profile : pawn.VehicleDef;

    internal static void PreparePathProfile()
    {
        Profile = DefDatabase<VehicleDef>.GetNamed("RM_AshigaruMonsterWheelPath");
        WheelClearance rules = Profile.GetModExtension<WheelClearance>();
        var listed = new Dictionary<string, float>();
        foreach (var entry in rules.heights) listed.Add(entry.defName, entry.height);
        var stone = DefDatabase<ThingCategoryDef>.GetNamed("StoneChunks");
        impactDamage = rules.impactDamage;
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            float height;
            if (def.GetModExtension<OverrunHeight>() is { } specified) height = specified.height;
            else if (!listed.TryGetValue(def.defName, out height))
            {
                if (def.defName != "ChunkSlagSteel" && !def.IsWithinCategory(stone)) continue;
                height = rules.chunkHeight;
            }
            if (height <= 0f) continue;
            if (def is VehicleDef)
            {
                if (height <= rules.maxHeight) LowCars.Add(def);
            }
            else Profile.properties.customThingCosts[def] = height <= rules.maxHeight ? 0 : VehiclePathGrid.ImpassableCost;
        }
    }

    internal void SetWide(bool wide)
    {
        if (Wide == wide) return;
        Map map = parent.Map;
        if (map != null)
        {
            RegionListersUpdater.DeregisterInRegions(parent, map);
            map.coverGrid.DeRegister(parent);
            map.thingGrid.Deregister(parent);
            map.GetDetachedMapComponent<VehiclePositionManager>().ReleaseClaimed(Truck);
        }
        Wide = wide;
        if (!wide) contacts.Clear();
        if (map == null) return;
        if (wide) Truck.SetPositionDirect(BoundedCenter(Truck, map, Truck.Position));
        map.thingGrid.Register(parent);
        map.coverGrid.Register(parent);
        RegionListersUpdater.RegisterInRegions(parent, map);
        map.GetCachedMapComponent<VehiclePathingSystem>().RequestGridsFor(PathDef(Truck), DeferredGridGeneration.Urgency.Urgent);
        RecachePath(Truck.vehiclePather);
        map.GetDetachedMapComponent<VehiclePositionManager>().ClaimPosition(Truck);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Collections.Look(ref contacts, "wheelContacts", LookMode.Value);
        contacts ??= new List<int>();
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        base.PostDeSpawn(map, mode);
        contacts.Clear();
    }

    internal static EntityRect Footprint(VehiclePawn pawn, IntVec3 center)
    {
        var size = PathDef(pawn).size;
        return new EntityRect(center.x, center.z, size.x, size.z, new Orientation(pawn.FullRotation.AsInt));
    }

    internal static IntVec3 BoundedCenter(VehiclePawn vehicle, Map map, IntVec3 center)
    {
        var rect = GenAdj.OccupiedRect(center, vehicle.Rotation, Profile.size);
        var minX = rect.minX;
        var minZ = rect.minZ;
        var maxX = rect.maxX;
        var maxZ = rect.maxZ;
        foreach (var p in Footprint(vehicle, center))
        {
            minX = Math.Min(minX, p.x);
            minZ = Math.Min(minZ, p.y);
            maxX = Math.Max(maxX, p.x);
            maxZ = Math.Max(maxZ, p.y);
        }
        center.x += Math.Max(0, -minX) - Math.Max(0, maxX - map.Size.x + 1);
        center.z += Math.Max(0, -minZ) - Math.Max(0, maxZ - map.Size.z + 1);
        return center;
    }

    internal static bool FitsAtRest(VehiclePawn vehicle, bool raised)
    {
        if (!vehicle.Spawned) return true;
        var map = vehicle.Map;
        var def = raised ? Profile : vehicle.VehicleDef;
        var grid = map.GetCachedMapComponent<VehiclePathingSystem>()[def].VehiclePathGrid;
        var manager = map.GetDetachedMapComponent<VehiclePositionManager>();
        var box = new EntityRect(vehicle.Position.x, vehicle.Position.z, def.size.x, def.size.z, new Orientation(vehicle.FullRotation.AsInt));
        foreach (int2 p in box)
        {
            IntVec3 c = new(p.x, 0, p.y);
            if (!c.InBounds(map) || grid.CalculatedCostAt(c) >= VehiclePathGrid.ImpassableCost) return false;
        }
        foreach (var other in manager.AllClaimants)
            if (other != vehicle && Intersection(box, manager.ClaimedRect(other)) != 0) return false;
        return true;
    }

    internal bool CanOverrun(VehiclePawn other)
    {
        if (!LowCars.Contains(other.def) || other.Faction == null || Truck.Faction?.HostileTo(other.Faction) != true ||
            !other.Spawned || other.vehiclePather.Moving || other.CurJobDef == JobDefOf.Goto || other.AllPawnsAboard.Count != 0 ||
            other.inventory.innerContainer.Count != 0 || other.CompUpgradeTree?.Upgrading == true) return false;
        return other is not Motorization.VehiclePawn_Tractor tractor || tractor.TrailerMount?.TryGetTrailer(out _) != true;
    }

    internal bool Touching(int id) => contacts.Contains(id);

    internal bool TryReplan(IntVec3 blocked, IntVec3 destination)
    {
        if (blocked == lastBlocked && destination == lastDestination) return false;
        lastBlocked = blocked;
        lastDestination = destination;
        return true;
    }

    private static int Intersection(EntityRect a, EntityRect b)
    {
        // Most other claimants will be nowhere near the moving pickup.
        int reach = Math.Max(a.size.x, a.size.y) + Math.Max(b.size.x, b.size.y);
        if (Math.Abs(a.position.x - b.position.x) > reach || Math.Abs(a.position.y - b.position.y) > reach) return 0;
        int count = 0;
        foreach (var p in b)
            foreach (var q in a)
                if (p.Equals(q)) { count++; break; }
        return count;
    }

    internal bool CanEnter(IntVec3 next)
    {
        var map = Truck.Map;
        var box = Footprint(Truck, next);
        var grid = map.GetCachedMapComponent<VehiclePathingSystem>()[Profile].VehiclePathGrid;
        foreach (var p in box)
        {
            IntVec3 c = new(p.x, 0, p.y);
            if (!c.InBounds(map) || !grid.WalkableFast(c)) return false;
        }
        var manager = map.GetDetachedMapComponent<VehiclePositionManager>();
        foreach (VehiclePawn other in manager.AllClaimants)
        {
            if (other == Truck) continue;
            var occupied = manager.ClaimedRect(other);
            int overlap = Intersection(box, occupied);
            if (overlap == 0 || CanOverrun(other)) continue;
            // A car can change allegiance or acquire a passenger underneath us.
            // Permit movement out of existing contact without inflicting another hit.
            if (Touching(other.thingIDNumber) && overlap <= Intersection(manager.ClaimedRect(Truck), occupied))
            {
                var current = Truck.OccupiedRect();
                bool enteringNewCell = false;
                foreach (var p in occupied)
                {
                    if (current.Contains(new IntVec3(p.x, 0, p.y))) continue;
                    foreach (var q in box)
                        if (p.Equals(q)) { enteringNewCell = true; break; }
                    if (enteringNewCell) break;
                }
                if (!enteringNewCell) continue;
            }
            return false;
        }
        return true;
    }

    internal void Moved()
    {
        lastBlocked = IntVec3.Invalid;
        var manager = Truck.Map.GetDetachedMapComponent<VehiclePositionManager>();
        var box = manager.ClaimedRect(Truck);
        var next = new List<int>();
        List<VehiclePawn> struck = null;
        foreach (var car in manager.AllClaimants)
        {
            if (car == Truck || !LowCars.Contains(car.def) || Intersection(box, manager.ClaimedRect(car)) == 0) continue;
            next.Add(car.thingIDNumber);
            if (!Touching(car.thingIDNumber) && CanOverrun(car)) (struck ??= new List<VehiclePawn>()).Add(car);
        }
        contacts = next;
        if (struck == null) return;
        foreach (var car in struck)
            car.TakeDamage(new DamageInfo(DamageDefOf.Blunt, impactDamage, 1f, -1f, Truck));
    }
}
