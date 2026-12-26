using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RoadMovie;

public sealed class TankerGauge : VehicleComp, IParallelRenderer
{
    private const float Length = 2.3f;
    private const float Width = .28f;
    private VehicleDrawTracker tracker;
    bool IParallelRenderer.IsDirty { get; set; }

    // RimThunder keeps using the trailer's renderer after despawn. A loaded
    // trailer inside a tractor gets a fresh tracker without a map spawn.
    public override void PostLoad() => Register();
    public override void PostGeneration() => Register();
    public override void PostSpawnSetup(bool respawningAfterLoad) => Register();

    private void Register()
    {
        if (tracker == Vehicle.DrawTracker) return;
        tracker = Vehicle.DrawTracker;
        tracker.AddRenderer(this);
    }

    private bool Selected
    {
        get
        {
            if (Vehicle.Spawned)
                return Vehicle.Map == Find.CurrentMap && Find.Selector.IsSelected(Vehicle);
            return Vehicle.ParentHolder is Pawn_InventoryTracker { pawn: VehiclePawn { Spawned: true } truck } &&
                truck.Map == Find.CurrentMap && Find.Selector.IsSelected(truck) &&
                FifthWheel.FifthWheelTrailer(truck) == Vehicle;
        }
    }

    private float Fraction
    {
        get
        {
            float capacity = Vehicle.GetStatValue(VehicleStatDefOf.CargoCapacity);
            return capacity > 0f ? Mathf.Clamp01(MassUtility.InventoryMass(Vehicle) / capacity) : 0f;
        }
    }

    internal string Readout()
    {
        if (!Selected) return null;
        var cargo = Vehicle.inventory.innerContainer;
        string contents = cargo.Count == 0 ? "RM_TankerGaugeEmpty".Translate() :
            "RM_TankerGauge".Translate(cargo[0].def.LabelCap, cargo.TotalStackCountOfDef(cargo[0].def), Fraction.ToStringPercent("0.#"));
        return Vehicle.GetComp<TankerPump>()?.Status is { } status ? contents + "\n" + status : contents;
    }

    public override string CompInspectStringExtra() => Readout();

    private static Color LiquidColor(Thing item) => item.def.defName switch
    {
        "DBH_WaterBottle" => new Color32(54, 197, 255, 255),
        "Chemfuel" => new Color32(255, 129, 36, 255),
        "OilBarrel" => new Color32(161, 96, 53, 255),
        "Milk" => new Color32(255, 253, 233, 255),
        "Beer" => new Color32(255, 207, 56, 255),
        _ => item.DrawColor
    };

    public void DynamicDrawPhaseAt(DrawPhase phase, in TransformData transformData, bool forceDraw = false)
    {
        if (phase != DrawPhase.Draw) return;
        if (Vehicle.MapHeld == Find.CurrentMap && Vehicle.GetComp<TankerPump>() is { HoseAttached: true } pump)
            TankerHose.Draw(in transformData, pump.Destination);
        if (!Selected) return;
        // GenDraw.DrawFillableBar only takes Rot4. Keep the same layered
        // geometry along the actual trailer axis, including articulated turns.
        float angle = transformData.orientation.AsAngle + transformData.rotation;
        var axis = Quaternion.AngleAxis(Mathf.Repeat(angle, 180f) - 90f, Vector3.up);
        var center = transformData.position + Vector3.up * .15f;
        Strip(center, axis, Length + .16f, Width + .16f, Color.black);
        center.y += .01f;
        Strip(center, axis, Length, Width, new Color32(54, 58, 63, 255));
        var cargo = Vehicle.inventory.innerContainer;
        if (cargo.Count == 0) return;
        float filled = Length * Fraction;
        if (filled <= 0f) return;
        center.y += .01f;
        center += axis * Vector3.left * ((Length - filled) / 2f);
        Strip(center, axis, filled, Width, LiquidColor(cargo[0]));
    }

    private static void Strip(Vector3 center, Quaternion axis, float length, float width, Color color)
    {
        var matrix = Matrix4x4.TRS(center, axis, new Vector3(length, 1f, width));
        Graphics.DrawMesh(MeshPool.plane10, matrix, SolidColorMaterials.SimpleSolidColorMaterial(color), 0);
    }
}
