using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RoadMovie.Integrations;
using SmashTools;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie;

public sealed partial class PredatorCarrier : VehiclePawn
{
    private const int DoorTravel = 24;
    private const int HoldOpen = 30;
    private const int RoofTravel = 40;
    private int doorTicks;
    private int holdTicks;
    private int roofTicks;
    private bool roofLowerHalfStep;
    private bool chassisHealthCurrent = true;
    private List<Pawn> leaving = new();
    private UpgradeNode launcher;

    private bool HasLauncher => CompUpgradeTree.NodeUnlocked(launcher ??= CompUpgradeTree.Props.def.GetNode("PredatorRoofLauncher"));
    public int DoorFrame => doorTicks * PredatorVehicleDef.LastFrame / DoorTravel;
    public int RoofFrame => roofTicks * PredatorVehicleDef.LastFrame / RoofTravel;
    public override int UpdateRateTicks => doorTicks > 0 || holdTicks > 0 || leaving.Count > 0 ||
        roofOrder != RoofOrder.Idle || roofTicks > 0 ? 1 : base.UpdateRateTicks;

    internal void ResetLauncher()
    {
        StowLauncher();
        UnloadRoofRound();
        roofTicks = 0;
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        if (respawningAfterLoad)
        {
            var mounts = CompVehicleTurrets;
            foreach (var role in VehicleDef.properties.roles)
                if (role.HandlingTypes == HandlingType.Turret && GetHandler(role.key) == null)
                    AddRole(VehicleDef.CreateRole(role.key));
            // Replace the unarmed prototype mounts on existing vehicles. A live
            // mount keeps its native ID, chamber, orders and place in the queue.
            foreach (var reference in mounts.Props.turrets)
            {
                var mount = mounts.Turrets.FirstOrDefault(t => t.key == reference.key);
                if (mount?.GetType() == typeof(VehicleTurret) && reference.GetType() != typeof(VehicleTurret))
                {
                    mounts.RemoveTurret(mount);
                    mounts.CopyAndAddTurret(reference);
                }
            }
            foreach (var mount in mounts.Turrets) mount.RecacheMannedStatus();
        }
        this.AddEvent(VehicleEventDefOf.PawnExited, OnPawnExited);
        foreach (var gun in CompVehicleTurrets.Turrets.OfType<PredatorAimedTurret>())
            if (gun.Rail?.GroundBlocked == true) gun.StartTicking();
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        this.RemoveEvent(VehicleEventDefOf.PawnExited, OnPawnExited);
        leaving.Clear();
        doorTicks = holdTicks = 0;
        StowLauncher();
        base.DeSpawn(mode);
    }

    private void OnPawnExited()
    {
        if (Spawned) holdTicks = HoldOpen;
    }

    private void RequestExit(Pawn passenger)
    {
        if (!Spawned || Drafted || Faction != Faction.OfPlayer) return;
        if (passenger == null)
        {
            foreach (Pawn pawn in AllPawnsAboard)
                if (!leaving.Contains(pawn)) leaving.Add(pawn);
        }
        else if (AllPawnsAboard.Contains(passenger) && !leaving.Contains(passenger))
            leaving.Add(passenger);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos())
        {
            if (gizmo is Command_TargeterCooldownAction { turret: PredatorAimedTurret { Rail.GroundBlocked: true } }) continue;
            // Keep the native selection, grouping and blocked-exit check. Only
            // player requests wait for the slide. Emergency ejection stays native.
            if (gizmo is Command_ActionPawnDrawer single && single.pawn != null && Faction == Faction.OfPlayer &&
                single.defaultLabel == "VF_DisembarkSinglePawn".Translate(single.pawn.LabelShort).ToString())
                single.action = () => RequestExit(single.pawn);
            else if (gizmo is Command_Action all && all.action == DisembarkAll && Faction == Faction.OfPlayer)
                all.action = () => RequestExit(null);
            yield return gizmo;
        }
        if (!Spawned || Faction != Faction.OfPlayer) yield break;
        foreach (var gun in CompVehicleTurrets.Turrets.OfType<PredatorAimedTurret>())
            if (gun.Rail is { } rail)
                foreach (var command in rail.Commands()) yield return command;
        if (leaving.Count > 0)
            yield return new Command_Action
            {
                defaultLabel = "RM_PredatorCancelExit".Translate(),
                defaultDesc = "RM_PredatorCancelExitDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = leaving.Clear
            };
        if (HasLauncher)
            foreach (var command in LauncherCommands()) yield return command;
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;
        if (PlcControl.Offline(this))
        {
            if (roofOrder == RoofOrder.Raising) StowLauncher();
        }
        else TickLauncher();
        if (leaving.Count > 0)
        {
            if (Drafted || Faction != Faction.OfPlayer) leaving.Clear();
            else leaving.RemoveAll(p => p == null || !AllPawnsAboard.Contains(p));
        }
        if (leaving.Count == 0 && holdTicks == 0)
        {
            if (doorTicks > 0) doorTicks--;
            return;
        }
        if (doorTicks < DoorTravel) doorTicks++;
        if (doorTicks < DoorTravel) return;
        if (holdTicks > 0) holdTicks--;
        if (leaving.Count == 0) return;
        if (SurroundingCells.Any(c => c.InBounds(Map) && c.Walkable(Map)))
        {
            if (leaving.Count == AllPawnsAboard.Count) DisembarkAll();
            else foreach (Pawn pawn in leaving) DisembarkPawn(pawn);
        }
        else Messages.Message("VF_DisembarkNoExit".Translate(), this, MessageTypeDefOf.RejectInput, false);
        leaving.Clear();
    }

    private void RestoreChassisCondition()
    {
        if (Destroyed) return;
        // VF saves absolute HP. Apply the original condition to each new maximum
        // after VF reconnects the loaded components to their definitions.
        foreach (var component in statHandler.components)
        {
            int previousMaximum = PreviousChassisHealth(component.props.key);
            if (previousMaximum > 0)
                component.SetHealth(component.Health * component.MaxHealth / previousMaximum);
        }
        statHandler.MarkAllDirty();
        chassisHealthCurrent = true;
    }

    private static int PreviousChassisHealth(string part) => part switch
    {
        "Engine" => 50,
        "Gearbox" or "Hood" or "Roof" => 45,
        "FrontLeftWheel" or "FrontRightWheel" or "BackLeftWheel" or "BackRightWheel" or
            "LeftSidePanel" or "RightSidePanel" or "TractionBattery" => 30,
        "FrontLeftSuspension" or "FrontRightSuspension" or "BackLeftSuspension" or "BackRightSuspension" or
            "FrontBumper" or "RearBumper" => 20,
        _ => 0,
    };

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref chassisHealthCurrent, "predatorChassisHealthCurrent");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            PredatorTurretUpgrade.AdoptDorsalMount(this);
            if (!chassisHealthCurrent) LongEventHandler.ExecuteWhenFinished(RestoreChassisCondition);
        }
        Scribe_Values.Look(ref doorTicks, "predatorDoorTravel");
        Scribe_Values.Look(ref holdTicks, "predatorDoorHold");
        Scribe_Collections.Look(ref leaving, "predatorDisembarking", LookMode.Reference);
        leaving ??= new List<Pawn>();

        Scribe_Values.Look(ref roofOrder, "predatorRoofOrder");
        Scribe_TargetInfo.Look(ref roofTarget, "predatorRoofTarget");
        Scribe_Defs.Look(ref selectedRoofRound, "predatorRoofRound");
        Scribe_Deep.Look(ref chamberedRocket, "predatorChamberedRocket");
        Scribe_Values.Look(ref roofStowTick, "predatorRoofStowTick");
        Scribe_Values.Look(ref roofReadyTick, "predatorRoofReadyTick");
        Scribe_References.Look(ref exitingRocket, "predatorExitingRocket");

        Scribe_Values.Look(ref roofTicks, "predatorRoofTravel");
        Scribe_Values.Look(ref roofLowerHalfStep, "predatorRoofLowerHalfStep");
    }
}
