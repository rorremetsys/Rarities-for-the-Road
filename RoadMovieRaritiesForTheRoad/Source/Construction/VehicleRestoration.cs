using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RoadMovie;

public sealed class PlaceWorker_RestorationOnly : PlaceWorker
{
    // Keep normal construction eligibility for ideologies while hiding the recipe in the architect menu.
    public override bool IsBuildDesignatorVisible(BuildableDef def) => false;

    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map,
        Thing thingToIgnore = null, Thing thing = null)
    {
        var wreck = thingToIgnore?.TryGetComp<CompRestoreVehicleWreck>();
        if (wreck?.Restoration == checkingDef && thingToIgnore.Map == map) return true;
        return "RM_RestoreVehicleWreckRequired".Translate();
    }
}

public sealed class CompProperties_RestoreVehicleWreck : CompProperties
{
    public ThingDef restoration;
    public Rot4 rotation;

    public CompProperties_RestoreVehicleWreck() => compClass = typeof(CompRestoreVehicleWreck);
}

public sealed class CompRestoreVehicleWreck : ThingComp
{
    private CompProperties_RestoreVehicleWreck Settings => (CompProperties_RestoreVehicleWreck)props;
    internal ThingDef Restoration => Settings.restoration;
    internal static DesignationDef Order => DefDatabase<DesignationDef>.GetNamed("RM_RestoreVehicleWreck");

    private Designation Pending => parent.Map?.designationManager.DesignationOn(parent, Order);
    internal bool Ordered => Pending != null;

    private IntVec3 FramePosition()
    {
        var wreckArea = parent.OccupiedRect();
        var frameArea = GenAdj.OccupiedRect(parent.Position, Settings.rotation, Settings.restoration.size);
        if (wreckArea.Width != frameArea.Width || wreckArea.Height != frameArea.Height) return parent.Position;

        // Even widths can use different anchor cells after rotation.
        return parent.Position + new IntVec3(wreckArea.minX - frameArea.minX, 0, wreckArea.minZ - frameArea.minZ);
    }

    internal AcceptanceReport CanPrepare()
    {
        var map = parent.Map;
        if (map == null) return false;
        if (map.designationManager.DesignationOn(parent, DesignationDefOf.Deconstruct) != null)
            return "RM_RestoreVehicleWreckDeconstruction".Translate();

        if (Settings.restoration.researchPrerequisites is { } projects)
        {
            foreach (var project in projects)
                if (!project.IsFinished)
                    return "Research".Translate() + " — " + project.LabelCap;
        }

        return GenConstruct.CanPlaceBlueprintAt(Settings.restoration, FramePosition(), Settings.rotation, map,
            thingToIgnore: parent);
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!parent.Spawned) yield break;
        if (Pending is { } pending)
        {
            yield return new Command_Action
            {
                defaultLabel = "RM_RestoreVehicleWreckCancel".Translate(),
                defaultDesc = "RM_RestoreVehicleWreckCancelDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Designators/Cancel"),
                action = pending.Delete
            };
            yield break;
        }

        var command = new Command_Action
        {
            defaultLabel = "RM_RestoreVehicleWreck".Translate(),
            defaultDesc = "RM_RestoreVehicleWreckDesc".Translate(),
            icon = Settings.restoration.uiIcon,
            action = () =>
            {
                if (!Ordered && CanPrepare())
                    parent.Map.designationManager.AddDesignation(new Designation(parent, Order));
            }
        };
        var report = CanPrepare();
        if (!report.Accepted) command.Disable(report.Reason);
        yield return command;
    }

    public override string CompInspectStringExtra()
    {
        if (!Ordered) return null;
        var report = CanPrepare();
        return report.Accepted ? null : report.Reason;
    }

    internal void Prepare(Pawn worker)
    {
        if (!Ordered || !CanPrepare()) return;

        var map = parent.Map;
        var position = FramePosition();
        var frame = (VehicleRestorationFrame)ThingMaker.MakeThing(Settings.restoration.frameDef);
        frame.SetFactionDirect(worker.Faction);
        frame.HoldWreck(parent);
        Pending.Delete();
        parent.DeSpawn();
        GenSpawn.Spawn(frame, position, map, Settings.rotation, WipeMode.VanishOrMoveAside);
        if (!frame.Spawned) frame.ReturnWreck(map);
    }
}

public sealed class WorkGiver_RestoreVehicleWreck : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
    {
        foreach (var designation in pawn.Map.designationManager.SpawnedDesignationsOfDef(CompRestoreVehicleWreck.Order))
            yield return designation.target.Thing;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false) =>
        t.TryGetComp<CompRestoreVehicleWreck>() is { Ordered: true } repair &&
        !t.IsForbidden(pawn) && repair.CanPrepare() &&
        pawn.CanReserveAndReach(t, PathEndMode, MaxPathDanger(pawn), ignoreOtherReservations: forced);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false) =>
        JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RM_RestoreVehicleWreck"), t);
}

public sealed class JobDriver_RestoreVehicleWreck : JobDriver
{
    private const int PreparationTicks = 300;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => TargetThingA.TryGetComp<CompRestoreVehicleWreck>()?.Ordered != true);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(PreparationTicks)
            .WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() => TargetThingA.TryGetComp<CompRestoreVehicleWreck>().Prepare(pawn));
    }
}
