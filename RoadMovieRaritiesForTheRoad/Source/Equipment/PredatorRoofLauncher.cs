using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RoadMovie.Integrations;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.Sound;

namespace RoadMovie;

public sealed partial class PredatorCarrier
{
    private enum RoofOrder { Idle, Raising, Clearing }

    private const int MinimumLaunchRange = 60;
    private const int ImpactScatterRadius = 5;
    private const int AfterLaunchHold = 60;
    private const int LaunchCooldown = 24 * GenTicks.TicksPerRealSecond;
    private int roofStowTick;
    private int roofReadyTick;
    private RoofOrder roofOrder;
    private LocalTargetInfo roofTarget = LocalTargetInfo.Invalid;
    private PredatorRocket exitingRocket;
    private ThingDef selectedRoofRound;
    private Thing chamberedRocket;

    private ThingDef RoofRound => selectedRoofRound ?? PredatorAmmunition.RM_PredatorRocketRound;

    private void LoadRoofRound()
    {
        if (chamberedRocket != null || roofOrder != RoofOrder.Idle || !Spawned ||
            Find.TickManager.TicksGame < roofReadyTick || !HasLauncher || PlcControl.Offline(this)) return;
        var cargo = inventory.innerContainer;
        var stack = cargo.InnerListForReading.FirstOrDefault(t => t.def == RoofRound);
        if (stack == null) return;
        chamberedRocket = cargo.Take(stack, 1);
        EventRegistry[VehicleEventDefOf.CargoRemoved].ExecuteEvents();
    }

    private void UnloadRoofRound()
    {
        if (chamberedRocket == null) return;
        var round = chamberedRocket;
        chamberedRocket = null;
        inventory.innerContainer.TryAdd(round);
        EventRegistry[VehicleEventDefOf.CargoAdded].ExecuteEvents();
    }

    private void ChooseRoofRound(ThingDef round)
    {
        if (!HasLauncher || roofOrder == RoofOrder.Raising || round == RoofRound || PlcControl.Offline(this)) return;
        selectedRoofRound = round;
        UnloadRoofRound();
        LoadRoofRound();
    }

    private string LauncherUnavailable()
    {
        if (PlcControl.Offline(this)) return PlcControl.OfflineReason;
        int remaining = roofReadyTick - Find.TickManager.TicksGame;
        if (remaining > 0)
            return "AbilityOnCooldown".Translate("StatsReport_CooldownFormat".Translate(Mathf.CeilToInt(remaining.TicksToSeconds()))).CapitalizeFirst();
        if (roofOrder == RoofOrder.Clearing) return AfterLaunchReason.Translate();
        if (GetHandler("dorsalGunner")?.RoleFulfilled != true) return "RM_PredatorNeedGunner".Translate();
        return chamberedRocket == null ? "RM_PredatorNeedRound".Translate(RoofRound.label).ToString() : null;
    }

    private bool ValidRoofTarget(LocalTargetInfo target) => Spawned && target.IsValid &&
        (!target.HasThing || target.Thing.Spawned && target.Thing.Map == Map) &&
        target.Cell.InBounds(Map) && InLaunchRange(target.Cell);

    private bool InLaunchRange(IntVec3 cell) => Position.DistanceToSquared(cell) >= MinimumLaunchRange * MinimumLaunchRange;

    private static bool LocksOn(ThingDef round, LocalTargetInfo target) =>
        target.HasThing && round.projectileWhenLoaded.thingClass == typeof(PredatorAntiTankRocket);

    private string AfterLaunchReason => exitingRocket?.Spawned == true && !exitingRocket.ClearOfTube
        ? "RM_PredatorClearing" : "RM_PredatorAfterLaunch";

    private IEnumerable<Gizmo> LauncherCommands()
    {
        if (roofOrder == RoofOrder.Raising)
        {
            yield return new Command_Action
            {
                defaultLabel = "RM_PredatorCancelLaunch".Translate(),
                defaultDesc = "RM_PredatorCancelLaunchDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork,
                action = () => { if (roofOrder == RoofOrder.Raising) StowLauncher(); }
            };
            yield break;
        }
        var choose = new Command_Action
        {
            defaultLabel = $"{RoofRound.LabelCap} ({(chamberedRocket == null ? 0 : 1)}/1)",
            defaultDesc = "RM_PredatorChooseRound".Translate(),
            icon = RoofRound.uiIcon,
            action = () => Find.WindowStack.Add(new FloatMenu(PredatorAmmunition.Rounds.Select(round =>
                new FloatMenuOption($"{round.LabelCap} ({inventory.innerContainer.TotalStackCountOfDef(round)})",
                    () => ChooseRoofRound(round), round.uiIcon, Color.white)).ToList()))
        };
        if (PlcControl.Offline(this)) choose.Disable(PlcControl.OfflineReason);
        yield return choose;
        ThingDef orderedRound = RoofRound;
        var fire = new Command_Target
        {
            defaultLabel = "RM_PredatorLaunch".Translate(),
            defaultDesc = "RM_PredatorLaunchDesc".Translate(),
            icon = orderedRound.uiIcon,
            onUpdate = target =>
            {
                GenDraw.DrawCircleOutline(Position.ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays), MinimumLaunchRange, SimpleColor.Red);
                if (ValidRoofTarget(target) && !LocksOn(orderedRound, target))
                    GenDraw.DrawRadiusRing(target.Cell, ImpactScatterRadius, Color.white, cell => cell.InBounds(Map));
            },
            targetingParams = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetBuildings = true,
                canTargetPawns = true,
                validator = t => t.Map == Map && ValidRoofTarget(t.HasThing ? new LocalTargetInfo(t.Thing) : new LocalTargetInfo(t.Cell))
            },
            action = target =>
            {
                if (roofOrder != RoofOrder.Idle || !HasLauncher || Faction != Faction.OfPlayer ||
                    RoofRound != orderedRound || !ValidRoofTarget(target) || LauncherUnavailable() != null) return;
                roofTarget = target;
                roofOrder = RoofOrder.Raising;
            }
        };
        string reason = LauncherUnavailable();
        if (reason != null) fire.Disable(reason);
        yield return fire;
    }

    private void StowLauncher()
    {
        roofTarget = LocalTargetInfo.Invalid;
        roofOrder = RoofOrder.Idle;
        exitingRocket = null;
        roofStowTick = 0;
    }

    private void TickLauncher()
    {
        if (roofOrder != RoofOrder.Idle)
        {
            roofLowerHalfStep = false;
            roofTicks = Mathf.Min(roofTicks + 1, RoofTravel);
        }
        else if (roofTicks > 0)
        {
            roofLowerHalfStep = !roofLowerHalfStep;
            if (!roofLowerHalfStep) roofTicks--;
        }

        if (roofOrder == RoofOrder.Idle)
        {
            if (chamberedRocket == null && (Find.TickManager.TicksGame == roofReadyTick || this.IsHashIntervalTick(30)))
                LoadRoofRound();
            return;
        }
        if (roofOrder == RoofOrder.Clearing)
        {
            if (Find.TickManager.TicksGame >= roofStowTick && (exitingRocket?.Spawned != true || exitingRocket.ClearOfTube)) StowLauncher();
            return;
        }
        var round = chamberedRocket;
        if (!HasLauncher || Faction != Faction.OfPlayer || !ValidRoofTarget(roofTarget) ||
            GetHandler("dorsalGunner")?.RoleFulfilled != true || round == null)
        {
            if (roofTarget.IsValid && (!roofTarget.HasThing || roofTarget.Thing.Map == Map) && !InLaunchRange(roofTarget.Cell) && Faction == Faction.OfPlayer)
                Messages.Message("RM_PredatorTooClose".Translate(), this, MessageTypeDefOf.RejectInput, false);
            StowLauncher();
            return;
        }
        if (roofTicks < RoofTravel) return;
        var model = (PredatorVehicleDef)VehicleDef;
        Vector2 offset = model.roofMuzzle.OffsetFor(FullRotation);
        Vector2 axis = model.roofAxis.OffsetFor(FullRotation);
        Vector3 mouth = DrawPos.Yto0() + new Vector3(offset.x, 0, offset.y);
        if (!mouth.InBounds(Map))
        {
            StowLauncher();
            return;
        }
        var rocket = (PredatorRocket)GenSpawn.Spawn(round.def.projectileWhenLoaded, mouth.ToIntVec3(), Map);
        rocket.TubeAxis = new Vector3(axis.x, 0, axis.y);
        LocalTargetInfo impact = LocksOn(round.def, roofTarget) ? roofTarget :
            GenRadial.RadialCellsAround(roofTarget.Cell, ImpactScatterRadius, true).Where(cell => cell.InBounds(Map)).RandomElement();
        rocket.Launch(this, mouth, impact, rocket is PredatorAntiTankRocket ? impact : roofTarget, ProjectileHitFlags.IntendedTarget);
        chamberedRocket = null;
        round.Destroy();
        exitingRocket = rocket;
        roofTarget = LocalTargetInfo.Invalid;
        roofOrder = RoofOrder.Clearing;
        roofStowTick = Find.TickManager.TicksGame + AfterLaunchHold;
        roofReadyTick = Find.TickManager.TicksGame + LaunchCooldown;
        PredatorRocketEffects.RocketswarmLauncher_Fire.PlayOneShot(new TargetInfo(mouth.ToIntVec3(), Map));
    }
}
