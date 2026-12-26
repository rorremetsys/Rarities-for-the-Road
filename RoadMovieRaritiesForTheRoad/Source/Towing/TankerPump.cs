using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

internal interface ITankerWater
{
    const float LitresPerBottle = 2.4f;
    ThingDef Bottle { get; }
    bool FreshWater(Map map, IntVec3 cell);
    Building Connection(Map map, IntVec3 cell);
    bool IsConnected(Building port);
    int Capacity(Building port, bool drain);
    bool Transfer(VehiclePawn tank, Map map, IntVec3 cell, Building port, bool drain, int count);
}

public sealed class TankerPump : VehicleComp
{
    internal static ITankerWater Water;
    internal static IntVec3 TrailerCenter(VehiclePawn host) => FifthWheel.TrailerPose(host).center;
    private const int Range = 8;
    private VehiclePawn operatorVehicle;
    private Building port;
    private IntVec3 cell = IntVec3.Invalid;
    private IntVec3 parkedAt;
    private bool piped, drain, reservoir;
    private ThingDef liquid;
    internal IntVec3 Destination => cell;
    private int nextPulse;
    private UpgradeNode node;

    // A hookup owns the endpoint. Pump orders only use it and may stop independently.
    private int requestId, limit, transferred;
    private bool attached;
    internal int RequestId => requestId;
    internal bool Pending => cell.IsValid && !attached;
    internal bool HoseAttached => attached;
    internal bool Running => attached && nextPulse != 0;
    internal Building Port => port;
    internal int Transferred => transferred;
    internal string Status
    {
        get
        {
            if (!cell.IsValid) return null;
            if (!Running)
            {
                string endpoint = port != null ? port.LabelCap.ToString() : "RM_HoseWaterSource".Translate().ToString();
                return (Pending ? "RM_HoseWaiting" : "RM_HoseReady").Translate(endpoint);
            }
            string direction = (drain ? "RM_PumpDrain" : "RM_PumpFill").Translate();
            string target = limit == 0 ? "RM_PumpUnlimited".Translate().ToString() : Dialog_HoseLimit.Amount(liquid, limit);
            return "RM_HoseProgress".Translate(direction, liquid.LabelCap, transferred, target);
        }
    }

    private bool Installed => Vehicle.CompUpgradeTree.NodeUnlocked(
        node ??= Vehicle.CompUpgradeTree.Props.def.GetNode("RM_TankerPump"));

    private IntVec3 Center(VehiclePawn host) => host == Vehicle ? host.Position : TrailerCenter(host);

    private bool Available(VehiclePawn host) =>
        host is { Spawned: true, Dead: false } && host.Faction == Faction.OfPlayer && Vehicle.Faction == host.Faction &&
        !Vehicle.Dead && !Vehicle.Destroyed && !host.vehiclePather.Moving && !host.IsBurning() &&
        (host == Vehicle || FifthWheel.FifthWheelTrailer(host) == Vehicle) &&
        Installed && !Vehicle.CompUpgradeTree.Upgrading;

    public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(Vehicle);

    internal IEnumerable<Gizmo> Commands(VehiclePawn host)
    {
        if (!host.Spawned || host.Faction != Faction.OfPlayer || Vehicle.Faction != host.Faction || !Installed) yield break;
        if (!cell.IsValid)
        {
            var connect = new Command_Action
            {
                defaultLabel = "RM_HoseConnect".Translate(),
                defaultDesc = "RM_HoseConnectDesc".Translate(Range),
                icon = ContentFinder<Texture2D>.Get("UI/Werebull/HoseConnect"),
                groupable = false,
                action = () => Target(host)
            };
            if (!Available(host)) connect.Disable("RM_PumpPark".Translate());
            yield return connect;
            yield break;
        }
        if (host != operatorVehicle) yield break;
        int id = requestId;
        if (Pending || Running)
        {
            bool cancel = Pending;
            yield return new Command_Action
            {
                defaultLabel = (cancel ? "RM_HoseCancel" : "RM_PumpStop").Translate(),
                defaultDesc = Status + "\n" + (cancel ? "RM_HoseCancelDesc" : "RM_PumpStopDesc").Translate(),
                groupable = false,
                icon = cancel ? TexCommand.ClearPrioritizedWork : ContentFinder<Texture2D>.Get("UI/Werebull/PumpStop"),
                action = () =>
                {
                    if (id != requestId) return;
                    if (cancel && Pending) Disconnect();
                    else if (!cancel && Running) StopPump();
                }
            };
            yield break;
        }
        yield return Direction(id, false);
        yield return Direction(id, true);
        yield return new Command_Action
        {
            defaultLabel = "RM_HoseDisconnect".Translate(),
            defaultDesc = "RM_HoseDisconnectDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Werebull/HoseDisconnect"),
            groupable = false,
            action = () => { if (id == requestId && attached && !Running) Disconnect(); }
        };
    }

    private Command_Action Direction(int id, bool unloading)
    {
        var command = new Command_Action
        {
            defaultLabel = (unloading ? "RM_PumpDrain" : "RM_PumpFill").Translate(),
            defaultDesc = (unloading ? "RM_PumpDrainDesc" : "RM_PumpFillDesc").Translate(),
            icon = ContentFinder<Texture2D>.Get(unloading ? "UI/Werebull/PumpDrain" : "UI/Werebull/PumpFill"),
            groupable = false,
            action = () => ChooseLimit(id, unloading)
        };
        if (Blocked(unloading, out _, out _, out _) is string reason) command.Disable(reason.Translate());
        return command;
    }

    private void Target(VehiclePawn host)
    {
        if (cell.IsValid || !Available(host)) return;
        var map = host.Map;
        Find.Targeter.BeginTargeting(new TargetingParameters
        {
            canTargetPawns = false,
            canTargetBuildings = false,
            canTargetLocations = true,
            validator = t => host.Spawned && host.Map == map && Resolve(host, t.Cell, out _, out _)
        }, t =>
        {
            if (host.Map == map && !RequestHookup(host, t.Cell))
                Messages.Message("RM_HoseLost".Translate(), host, MessageTypeDefOf.RejectInput, false);
        }, _ =>
        {
            if (host.Spawned && host.Map == map) GenDraw.DrawRadiusRing(Center(host), Range);
        }, null, caster: host);
    }

    private bool Resolve(VehiclePawn host, IntVec3 destination, out Building building, out bool dedicated)
    {
        building = null;
        dedicated = false;
        var map = host.Map;
        if (!destination.InBounds(map) || !destination.InHorDistOf(Center(host), Range)) return false;

        // A buried water pipe must not steal a click on the fuel tank above it.
        // Either side can be empty. Supply and room matter only when pumping.
        foreach (var thing in destination.GetThingList(map))
        {
            if (thing is not Building candidate) continue;
            if (TankerReservoir.At(candidate, false).Liquid == null && TankerReservoir.At(candidate, true).Liquid == null) continue;
            building = candidate;
            dedicated = true;
            return true;
        }
        if (Water?.Bottle == null) return false;
        building = Water.Connection(map, destination);
        return building != null || Water.FreshWater(map, destination);
    }

    private bool RequestHookup(VehiclePawn host, IntVec3 destination)
    {
        if (cell.IsValid || !Available(host) || !Resolve(host, destination, out var building, out var dedicated)) return false;
        port = building;
        reservoir = dedicated;
        piped = port != null;
        operatorVehicle = host;
        parkedAt = host.Position;
        cell = destination;
        requestId = Find.UniqueIDsManager.GetNextJobID();
        return true;
    }

    private string Blocked(bool unloading, out ThingDef type, out int maximum, out int step)
    {
        type = null;
        maximum = 0;
        step = 1;
        if (!attached || Running || !HoseValid) return "RM_HoseLost";
        if (unloading && !piped) return "RM_HoseIntakeOnly";
        var store = reservoir ? TankerReservoir.At(port, unloading) : default;
        type = reservoir ? store.Liquid : Water.Bottle;
        if (type == null) return "RM_HoseUnsupported";
        if (!TankerLiquids.Allows(Vehicle, type)) return "RM_TankerOneLiquid";
        maximum = Quantity(operatorVehicle, type, unloading, total: true);
        if (maximum <= 0) return unloading ? "RM_PumpEmpty" : "RM_PumpFull";
        if (reservoir)
        {
            step = store.Batch;
            maximum = store.Quantity(maximum);
            if (maximum > 0 && store.Quantity(Quantity(operatorVehicle, type, unloading)) == 0) return "RM_HoseBatchUnavailable";
        }
        else if (piped) maximum = Math.Min(maximum, Water.Capacity(port, unloading));
        return maximum > 0 ? null : unloading ? "RM_HoseNoRoom" : "RM_HoseNoSupply";
    }

    private void ChooseLimit(int id, bool unloading)
    {
        if (id != requestId || Blocked(unloading, out var type, out int maximum, out int step) != null) return;
        Find.WindowStack.Add(new Dialog_HoseLimit(type, unloading, maximum, step,
            count => StartPump(id, unloading, type, count)));
    }

    private bool StartPump(int id, bool unloading, ThingDef expected, int cutoff)
    {
        if (id != requestId || cutoff < 0 || Blocked(unloading, out var type, out int maximum, out int step) != null ||
            type != expected || cutoff > maximum || cutoff % step != 0) return false;
        liquid = type;
        drain = unloading;
        limit = cutoff;
        transferred = 0;
        nextPulse = Find.TickManager.TicksGame + 10;
        return true;
    }

    private int Quantity(VehiclePawn host, ThingDef type, bool unloading, bool total = false)
    {
        var cargo = Vehicle.inventory.innerContainer;
        if (unloading) return total ? cargo.TotalStackCountOfDef(type) :
            cargo.Count > 0 && cargo[0].def == type ? cargo[0].stackCount : 0;
        float free = host == Vehicle ? Vehicle.GetStatValue(VehicleStatDefOf.CargoCapacity) - MassUtility.InventoryMass(Vehicle)
            : MountedTankerLoading.FreeCargoMass(host, Vehicle);
        float mass = type.GetStatValueAbstract(StatDefOf.Mass);
        return mass <= 0f ? 0 : Mathf.Clamp(Mathf.FloorToInt(free / mass), 0, total ? int.MaxValue : type.stackLimit);
    }

    private bool HoseValid
    {
        get
        {
            if (!Available(operatorVehicle) || operatorVehicle.Position != parkedAt) return false;
            var map = operatorVehicle.Map;
            if (!cell.InBounds(map) || !cell.InHorDistOf(Center(operatorVehicle), Range)) return false;
            if (!piped) return Water?.Bottle != null && Water.FreshWater(map, cell);
            if (port is not { Spawned: true } || port.Map != map || !port.OccupiedRect().Contains(cell) ||
                port.Faction != Faction.OfPlayer) return false;
            if (!reservoir) return Water?.IsConnected(port) == true;
            // A temporarily empty or full reservoir is still a physical connection.
            return TankerReservoir.At(port, false).Liquid != null || TankerReservoir.At(port, true).Liquid != null;
        }
    }

    internal bool Awaiting(VehiclePawn host) => Pending && operatorVehicle == host && HoseValid;

    internal bool Connect(VehiclePawn host, int id)
    {
        if (id != requestId || !Awaiting(host)) return false;
        if (!Resolve(host, cell, out var building, out bool dedicated) || building != port || dedicated != reservoir)
        {
            Disconnect();
            Messages.Message("RM_HoseLost".Translate(), host, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        attached = true;
        return true;
    }

    private void Pulse()
    {
        int count = Quantity(operatorVehicle, liquid, drain);
        if (limit > 0) count = Math.Min(count, limit - transferred);
        var store = reservoir ? TankerReservoir.At(port, drain) : default;
        var cargo = Vehicle.inventory.innerContainer;
        int before = cargo.TotalStackCountOfDef(liquid);
        if (count <= 0 || !TankerLiquids.Allows(Vehicle, liquid) ||
            !(reservoir ? store.Liquid == liquid && store.Transfer(Vehicle, drain, count)
                        : Water.Transfer(Vehicle, operatorVehicle.Map, cell, port, drain, count)))
        {
            Messages.Message((drain ? "RM_PumpNoRoom" : "RM_PumpDry").Translate(), operatorVehicle, MessageTypeDefOf.RejectInput, false);
            StopPump();
            return;
        }
        // A DBH tower may accept fewer bottles than requested. Count only
        // the committed difference, independent of the original load.
        int actual = Math.Abs(cargo.TotalStackCountOfDef(liquid) - before);
        transferred += actual;
        if (actual == 0 || limit > 0 && transferred >= limit || Quantity(operatorVehicle, liquid, drain) <= 0 ||
            reservoir && actual >= store.Units) StopPump();
        else nextPulse = Find.TickManager.TicksGame + 10;
    }

    public override void CompTick()
    {
        if (!cell.IsValid) return;
        if (!HoseValid) Disconnect();
        else if (Running && Find.TickManager.TicksGame >= nextPulse) Pulse();
    }

    private void StopPump()
    {
        nextPulse = limit = transferred = 0;
        liquid = null;
        drain = false;
    }

    internal void Disconnect()
    {
        StopPump();
        attached = false;
        cell = IntVec3.Invalid;
        parkedAt = IntVec3.Invalid;
        operatorVehicle = null;
        port = null;
        requestId = 0;
        piped = reservoir = false;
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        Disconnect();
        base.PostDeSpawn(map, mode);
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        if (!respawningAfterLoad) Disconnect();
        base.PostSpawnSetup(respawningAfterLoad);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref cell, "rmPumpCell", IntVec3.Invalid);
        if (!cell.IsValid) return;
        Scribe_Values.Look(ref requestId, "rmHoseRequest");
        Scribe_Values.Look(ref limit, "rmHoseLimit");
        Scribe_Values.Look(ref transferred, "rmHoseTransferred");
        Scribe_References.Look(ref operatorVehicle, "rmPumpHost");
        Scribe_Values.Look(ref parkedAt, "rmPumpPosition");
        Scribe_References.Look(ref port, "rmPumpPort");
        Scribe_Values.Look(ref piped, "rmPumpNetwork");
        Scribe_Values.Look(ref reservoir, "rmPumpReservoir");
        Scribe_Defs.Look(ref liquid, "rmPumpLiquid");
        Scribe_Values.Look(ref drain, "rmPumpDrain");
        Scribe_Values.Look(ref nextPulse, "rmPumpNext");
        Scribe_Values.Look(ref attached, "rmHoseAttached", nextPulse != 0);
        if (Scribe.mode == LoadSaveMode.PostLoadInit && Running && liquid == null) StopPump();
    }
}
