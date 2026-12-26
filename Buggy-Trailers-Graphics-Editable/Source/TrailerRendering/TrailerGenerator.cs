using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class TrailerGeneratorHeat : CompHeatPusherPowered
{
    // A hitched trailer is held in a spawned tractor's inventory.
    public override bool ShouldPushHeatNow => parent.Spawned && base.ShouldPushHeatNow;

    // VF calls TickRare as well as the normal tick. The normal tick already
    // delivers the full vanilla heat output every 60 ticks.
    public override void CompTickRare() { }
}

// AOBA treats every CompPowerTrader subclass as a building connector.
// PowerConnectionMaker casts those to Building. This pawn manages its own network.
[HarmonyPatch(typeof(ThingDef), nameof(ThingDef.ConnectToPower), MethodType.Getter)]
internal static class TrailerPowerConnection
{
    private static bool Prepare() => ModsConfig.IsActive("AOBA.Framework");

    [HarmonyAfter("Fortified")]
    private static void Postfix(ThingDef __instance, ref bool __result)
    {
        if (__result && __instance.defName == "RM_BuggyTrailerEmpty") __result = false;
    }
}

// A zero target makes vanilla refuel jobs (including already dispatched haulers)
// finish without delivering fuel when the platform no longer accepts it.
public sealed class TrailerTank : CompRefuelable
{
    private double rounding;

    public override void Initialize(CompProperties props)
    {
        base.Initialize(props);
        TargetFuelLevel = 0f;
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref rounding, "generatorFuelRounding");
    }

    internal void Burn()
    {
        // Near 100 units a float alone would burn about 9.16 units per day.
        double before = Fuel;
        rounding += Props.fuelConsumptionRate / (double)GenDate.TicksPerDay;
        ConsumeFuel((float)rounding);
        rounding = HasFuel ? rounding - (before - Fuel) : 0d;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra() =>
        parent.Spawned && TargetFuelLevel > 0f && parent.Faction == Faction.OfPlayer
            ? base.CompGetGizmosExtra() : System.Array.Empty<Gizmo>();

    public override string CompInspectStringExtra() => TargetFuelLevel > 0f ? base.CompInspectStringExtra() : null;

    public override void PostDraw()
    {
        if (parent.Spawned && TargetFuelLevel > 0f) base.PostDraw();
    }
}

// A momentary starter. PowerOn stores the actual engine state. Leaving the
// vanilla switch off between jobs would also disable automatic refuelling.
public sealed class GeneratorStarter : CompFlickable
{
    internal bool Pending => WantsFlick() && parent.Spawned &&
        parent.Map.designationManager.DesignationOn(parent, DesignationDefOf.Flick) != null;

    internal void Cancel(Map map)
    {
        if (!WantsFlick()) return;
        ResetToOn();
        map?.designationManager.TryRemoveDesignationOn(parent, DesignationDefOf.Flick);
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        var generator = parent.GetComp<TrailerGenerator>();
        if (!generator.Deployed || parent.Faction != Faction.OfPlayer) yield break;
        foreach (Gizmo gizmo in base.CompGetGizmosExtra())
        {
            if (gizmo is Command_Toggle command)
            {
                var designate = command.toggleAction;
                command.isActive = () => generator.PowerOn ^ Pending;
                command.toggleAction = () =>
                {
                    if (!generator.CanRun) return;
                    // The cancel designator can remove a job outside this gizmo.
                    if (!Pending) ResetToOn();
                    designate();
                };
                if (!generator.CanRun) command.Disable("RM_TrailerGeneratorRefuel".Translate());
            }
            yield return gizmo;
        }
    }
}

public sealed class TrailerGenerator : CompPowerTrader
{
    internal const string Key = "RM_BuggyTrailerGenerator";
    private BuggyTrailer Trailer => (BuggyTrailer)parent;
    private TrailerTank tank;
    private TrailerTank Tank => tank ??= parent.GetComp<TrailerTank>();
    private GeneratorStarter starter;
    private GeneratorStarter Starter => starter ??= parent.GetComp<GeneratorStarter>();
    private CompPower transmitter;
    private IntVec3 connectedAt;

    internal bool Deployed => parent.Spawned && Trailer.HasGenerator &&
        Trailer.CompUpgradeTree.upgrade?.Removal != true;
    internal bool CanRun => Deployed && Tank.HasFuel && parent.Faction == Faction.OfPlayer && !Trailer.Dead;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        UpdateBody();
        // Spawn order is arbitrary on load. The neighbouring transmitters may
        // only acquire a PowerNet after the map finishes initialising.
        if (respawningAfterLoad && PowerOn)
        {
            connectedAt = IntVec3.Invalid;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (PowerOn && parent.Spawned) RefreshConnection();
            });
        }
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        // Motorization transfers the trailer to the towing vehicle's inventory.
        Starter.Cancel(map);
        SetRunning(false, hitched: true);
        base.PostDeSpawn(map, mode);
    }

    internal void UpdateBody()
    {
        Tank.TargetFuelLevel = Deployed ? Tank.Props.fuelCapacity : 0f;
        if (!CanRun) Starter.Cancel(parent.Map);
        SetRunning(PowerOn && CanRun);
        if (parent.Spawned && !Trailer.HasGenerator && Tank.HasFuel) Tank.EjectFuel();
    }

    internal void RefreshGraphic(bool hitched = false)
    {
        if (!Trailer.HasGenerator || parent.Destroyed) return;
        string body = hitched || !parent.Spawned ? Key + "Tow" : PowerOn ? Key + "Run" : Key;
        if (Trailer.Retexture?.defName != body)
            Trailer.SetRetexture(DefDatabase<RetextureDef>.GetNamed(body));
    }

    private void SetRunning(bool running, bool hitched = false)
    {
        PowerOn = running;
        PowerOutput = running ? -Props.PowerConsumption : 0f;
        RefreshConnection();
        RefreshGraphic(hitched);
    }

    // Native wire construction and reconnection assume a Building. A trailer
    // instead registers directly with the selected conduit’s current network.
    private void RefreshConnection()
    {
        transmitter = PowerOn ? PowerConnectionMaker.BestTransmitterForConnector(parent.Position, parent.Map) : null;
        PowerNet next = transmitter?.PowerNet;
        connectedAt = transmitter != null && next == null ? IntVec3.Invalid : parent.Position;
        if (next == transNet) return;
        transNet?.DeregisterConnector(this);
        transNet = next;
        transNet?.RegisterConnector(this);
    }

    public override void CompPrintForPowerGrid(SectionLayer layer) { }

    public override void CompTick()
    {
        if (!PowerOn && !Starter.WantsFlick()) return;
        if (!CanRun)
        {
            Starter.Cancel(parent.Map);
            SetRunning(false);
            return;
        }
        if (!PowerOn) return;
        if (connectedAt != parent.Position || transmitter?.PowerNet != transNet ||
            (transmitter != null && transmitter.parent.Map != parent.Map) || parent.IsHashIntervalTick(60))
            RefreshConnection();
        Tank.Burn();
    }

    public override void ReceiveCompSignal(string signal)
    {
        if (signal == CompFlickable.FlickedOffSignal && !Starter.SwitchIsOn)
        {
            // JobDriver_Flick has reached the trailer and completed its wait.
            Starter.ResetToOn();
            if (CanRun && parent.Map.designationManager.DesignationOn(parent, DesignationDefOf.Flick) != null)
                SetRunning(!PowerOn);
            return;
        }
        bool wasOn = PowerOn;
        base.ReceiveCompSignal(signal);
        if (signal == CompRefuelable.RanOutOfFuelSignal || (wasOn && !PowerOn))
            Starter.Cancel(parent.Map);
        if (wasOn && !PowerOn) SetRunning(false);
    }

    public override string CompInspectStringExtra()
    {
        if (!Trailer.HasGenerator) return null;
        string status = !PowerOn ? "RM_TrailerGeneratorOff".Translate()
            : transNet == null ? "RM_TrailerGeneratorDisconnected".Translate()
            : "RM_TrailerGeneratorOutput".Translate(PowerOutput.ToString("0"));
        if (!Starter.Pending) return status;
        return status + "\n" + (PowerOn ? "RM_TrailerGeneratorStopPending" : "RM_TrailerGeneratorStartPending").Translate();
    }
}
