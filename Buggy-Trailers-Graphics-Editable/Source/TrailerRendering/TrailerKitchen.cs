using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

// Motorization holds the hitched trailer in the tractor. The stove is a real
// bill giver only while parked, with its own wood supply and reservations.
[StaticConstructorOnStartup]
public sealed class TrailerKitchen : ThingComp
{
    internal const string Key = "RM_BuggyTrailerKitchen";
    private static readonly ThingDef StoveDef = DefDatabase<ThingDef>.GetNamed("RM_BuggyFieldStove");
    private BuggyTrailer Trailer => (BuggyTrailer)parent;
    private FieldStove stove;
    private bool onMap;

    static TrailerKitchen()
    {
        // Include recipes contributed via recipeUsers as well as the stove's own list.
        foreach (var recipe in DefDatabase<ThingDef>.GetNamed("FueledStove").AllRecipes)
            if (!StoveDef.AllRecipes.Contains(recipe)) StoveDef.AllRecipes.Add(recipe);
    }

    internal FieldStove Deployed => stove is { Spawned: true } ? stove : null;

    public override void PostExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving) onMap = stove?.Spawned == true;
        Scribe_Values.Look(ref onMap, "fieldStoveOnMap");
        if (onMap) Scribe_References.Look(ref stove, "fieldStove");
        else Scribe_Deep.Look(ref stove, "packedFieldStove");
        if (Scribe.mode == LoadSaveMode.PostLoadInit && stove != null) stove.Trailer = Trailer;
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        if (!respawningAfterLoad) UpdateBody();
    }

    public override void PostMapInit() => UpdateBody();

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) => Pack();

    private void Pack()
    {
        if (stove?.Spawned == true) stove.DeSpawn();
    }

    public override void CompTick()
    {
        if (!parent.Spawned || !parent.IsHashIntervalTick(30)) return;
        if (stove?.Spawned != true)
        {
            if (Trailer.HasKitchen && !Trailer.Dead && parent.Faction == Faction.OfPlayer) UpdateBody();
            return;
        }
        if (stove.Faction != parent.Faction || stove.Rotation != parent.Rotation ||
            stove.Position != WorkSurface() || Trailer.Dead)
            UpdateBody();
    }

    // The deck is behind the stove, opposite the cans. On a diagonal
    // choose the rear corner nearest the open floor of the rotated sprite.
    private IntVec3 WorkSurface()
    {
        var rear = parent.Rotation.Opposite;
        var corner = Trailer.Angle < 0f ? rear.Rotated(RotationDirection.Counterclockwise) : rear;
        return parent.OccupiedRect().GetCorner(corner) + parent.Rotation.FacingCell;
    }

    internal void UpdateBody()
    {
        if (!parent.Spawned) return;
        if (!Trailer.HasKitchen)
        {
            if (Deployed?.Wood.HasFuel == true) stove.Wood.EjectFuel();
            Pack();
            stove = null;
            return;
        }

        if (Trailer.Retexture?.defName != Key) Trailer.SetRetexture(DefDatabase<RetextureDef>.GetNamed(Key));
        if (Trailer.Dead || parent.Faction != Faction.OfPlayer)
        {
            Pack();
            return;
        }

        var cell = WorkSurface();
        if (Deployed != null && stove.Position == cell && stove.Rotation == parent.Rotation &&
            stove.Map == parent.Map && stove.Faction == parent.Faction) return;
        Pack();
        if (stove == null || stove.Destroyed) stove = (FieldStove)ThingMaker.MakeThing(StoveDef);
        stove.Trailer = Trailer;
        stove.SetFactionDirect(parent.Faction);
        // A non-edifice placed on the trailer must never wipe plants or existing structures.
        stove.Rotation = parent.Rotation;
        stove.Position = cell;
        stove.SpawnSetup(parent.Map, false);
    }

    public override string CompInspectStringExtra() => Deployed?.Wood.CompInspectStringExtra();

    public override IEnumerable<Gizmo> CompGetGizmosExtra() =>
        Deployed?.Wood.CompGetGizmosExtra() ?? System.Array.Empty<Gizmo>();
}

public sealed class FieldStove : Building_WorkTable_HeatPush
{
    internal BuggyTrailer Trailer;
    internal CompRefuelable Wood => GetComp<CompRefuelable>();

    // Projected flue lip relative to each sprite centre, in VF texture order.
    private static readonly Vector2[] Outlets =
    {
        new(.61465f, .50862f), new(-.31509f, .14899f), new(-.61465f, 1.01890f), new(.31509f, 1.20028f),
        new(.26883f, -.03073f), new(-.72188f, -.08285f), new(.62021f, 1.04477f), new(-.16716f, 1.09689f)
    };

    // Floor beside the cans in the same projections as the flue. The
    // pawn's feet are below its draw centre even when the trailer rotates.
    private static readonly Vector2[] Deck =
    {
        new(-.201f, -1.904f), new(-1.971f, -.100f), new(.201f, 1.288f), new(1.971f, -.444f),
        new(-2.029f, .143f), new(-1.462f, -.183f), new(1.495f, -.552f), new(1.996f, -.226f)
    };

    private Vector3 Project(Vector2[] anchors)
    {
        var facing = Trailer.FullRotation;
        var pose = new TransformData(Trailer.DrawPos, facing, Trailer.Transform.rotation);
        var graphic = Trailer.VehicleGraphic;
        var plane = graphic.ParallelGetPreRenderResults(in pose, true, Trailer);
        var point = anchors[VehicleLensGraphics.Layout(graphic, facing, in plane)];
        return plane.position + plane.quaternion * new Vector3(point.x, 0f, point.y);
    }

    public override void UsedThisTick()
    {
        if (!Spawned || Trailer?.Spawned != true || !Wood.HasFuel) return;
        base.UsedThisTick();
        if (this.IsHashIntervalTick(12) && Map == Find.CurrentMap && Trailer.DrawPos.ShouldSpawnMotesAt(Map))
            FleckMaker.ThrowSmoke(Project(Outlets), Map, .29f);
    }

    // VF vehicles are pawns. Vanilla pushes the cook away from the other
    // pawn on this cell. Keep normal collision offsets while approaching.
    [HarmonyPatch(typeof(PawnCollisionTweenerUtility), nameof(PawnCollisionTweenerUtility.PawnCollisionPosOffsetFor))]
    private static class CookPosition
    {
        private static bool Prefix(Pawn pawn, ref Vector3 __result)
        {
            if (pawn.CurJobDef != JobDefOf.DoBill || pawn.CurJob.targetA.Thing is not FieldStove { Spawned: true } stove ||
                stove.Trailer?.Spawned != true || pawn.Position != stove.InteractionCell ||
                pawn.pather.MovingNow || pawn.GetPosture() != PawnPosture.Standing)
                return true;

            Vector3 feet = stove.Project(Deck);
            __result = (feet - pawn.Position.ToVector3Shifted()).WithY(0f) + Vector3.forward * .45f;
            return false;
        }
    }
}

// Use the vanilla listing, clipboard, recipe filters and bill details on the
// selected trailer. Other worktables keep their original selection logic.
[HarmonyPatch(typeof(ITab_Bills), "SelTable", MethodType.Getter)]
public sealed class KitchenBills : ITab_Bills
{
    private FieldStove Table => (SelThing as BuggyTrailer)?.GetComp<TrailerKitchen>()?.Deployed;
    public override bool IsVisible => Table != null;

    private static bool Prefix(ITab_Bills __instance, ref Building_WorkTable __result)
    {
        if (__instance is not KitchenBills tab) return true;
        __result = tab.Table;
        return false;
    }
}
