using System.Collections.Generic;
using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class ExhaustOutlets
{
    public Vector2 left, right;
}

public sealed class CompProperties_VehicleStartingExhaust : CompProperties
{
    public FleckDef smoke;
    public List<ExhaustOutlets> outlets;

    public CompProperties_VehicleStartingExhaust() => compClass = typeof(VehicleStartingExhaust);

    public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
    {
        foreach (var error in base.ConfigErrors(parentDef)) yield return error;
        if (smoke == null || outlets?.Count != 8)
            yield return "Starting exhaust requires a smoke fleck and two outlet positions for each of eight views.";
    }
}

public sealed class VehicleStartingExhaust : VehicleComp
{
    private const int BurstTicks = 36;
    private const int RearmTicks = 12;
    private int movingTicks, stillTicks;
    private IntVec3 previousNextCell = IntVec3.Invalid;
    private float previousCost;

    public override void CompTick()
    {
        if (!Vehicle.Spawned) return;
        var path = Vehicle.vehiclePather;
        // MoveStart also fires while VF is looking for a path. The step cost falls
        // when the tractor actually starts rolling, including during the first cell.
        bool advancing = Vehicle.Drafted && path.Moving && !path.Waiting && path.nextCell != Vehicle.Position &&
            path.nextCell == previousNextCell && path.nextCellCostLeft < previousCost;
        previousNextCell = path.nextCell;
        previousCost = path.nextCellCostLeft;
        if (!advancing)
        {
            if (stillTicks < RearmTicks && ++stillTicks == RearmTicks) movingTicks = 0;
            return;
        }

        stillTicks = 0;
        if (movingTicks >= BurstTicks) return;
        int age = movingTicks++;
        if (age % 5 != 0 || Vehicle.Map != Find.CurrentMap || !Vehicle.DrawPos.ShouldSpawnMotesAt(Vehicle.Map)) return;

        var settings = (CompProperties_VehicleStartingExhaust)props;
        var facing = Vehicle.FullRotation;
        var pose = new TransformData(Vehicle.DrawPos, facing, Vehicle.Transform.rotation);
        var graphic = Vehicle.VehicleGraphic;
        var plane = graphic.ParallelGetPreRenderResults(in pose, true, Vehicle);
        var pair = settings.outlets[VehicleLensGraphics.Layout(graphic, facing, in plane)];
        Vector3 rising = Vector3.forward * 1.70f - Vector3.forward.RotatedBy(facing.AsAngle) * .35f;
        Vector3 spread = Vector3.right.RotatedBy(facing.AsAngle) * .12f;
        float progress = age / (BurstTicks - 1f);
        float gray = Mathf.Lerp(.16f, .46f, progress);

        void Puff(Vector2 outlet, Vector3 velocity, float spin)
        {
            Vector3 lip = plane.position + plane.quaternion * new Vector3(outlet.x, 0f, outlet.y);
            var puff = FleckMaker.GetDataStatic(lip, Vehicle.Map, settings.smoke, Mathf.Lerp(.60f, .32f, progress));
            puff.instanceColor = new Color(gray, gray, gray, Mathf.Lerp(.95f, .50f, progress));
            puff.velocity = velocity;
            puff.rotation = age * 23f + spin;
            puff.rotationRate = spin;
            Vehicle.Map.flecks.CreateFleck(puff);
        }

        Puff(pair.left, rising - spread, -28f);
        Puff(pair.right, rising + spread, 32f);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref movingTicks, "exhaustMovingTicks", -1);
        Scribe_Values.Look(ref stillTicks, "exhaustStillTicks");
        Scribe_Values.Look(ref previousNextCell, "exhaustNextCell", IntVec3.Invalid);
        Scribe_Values.Look(ref previousCost, "exhaustCellCost");
        if (Scribe.mode == LoadSaveMode.PostLoadInit && movingTicks < 0)
            movingTicks = Vehicle.vehiclePather.Moving ? BurstTicks : 0;
    }
}
