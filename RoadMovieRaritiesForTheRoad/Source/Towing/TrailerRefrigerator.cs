using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

// VF owns the installed node. The switch and the cargo travel with the trailer,
// even when RimThunder moves it between the map and different tractors.
public sealed class TrailerRefrigerator : VehicleComp
{
    private const float FuelPerDay = 12f;
    private UpgradeNode node;
    private bool switchedOn;

    private bool Installed => Vehicle.CompUpgradeTree.NodeUnlocked(
        node ??= Vehicle.CompUpgradeTree.Props.def.GetNode("RM_WerebullRefrigerator"));

    private VehiclePawn Tractor =>
        Vehicle.ParentHolder is Pawn_InventoryTracker { pawn: VehiclePawn truck } &&
        truck.def == TowingDefOf.RM_ChemfuelTruck && !truck.Dead && !truck.Destroyed &&
        !Vehicle.Dead && truck.Faction == Vehicle.Faction && FifthWheel.FifthWheelTrailer(truck) == Vehicle
            ? truck : null;

    private CompFueledTravel Power => switchedOn && Installed && Tractor?.CompFueledTravel is { Fuel: > 0f } tank ? tank : null;

    public override void EventRegistration()
    {
        base.EventRegistration();
        Vehicle.AddEvent(VehicleEventDefOf.UpgradeRefundCompleted, ResetSwitch);
    }

    private void ResetSwitch()
    {
        if (!Installed) switchedOn = false;
    }

    public override void CompTick() => Power?.ConsumeFuel(FuelPerDay / GenDate.TicksPerDay);

    private string Status => !switchedOn ? "RM_RefrigeratorOff".Translate() :
        Tractor == null ? "RM_RefrigeratorDisconnected".Translate() :
        Power == null ? "RM_RefrigeratorDry".Translate() : "RM_RefrigeratorRunning".Translate();

    internal Command_Toggle Switch(VehiclePawn truck)
    {
        if (!Installed) return null;
        return new Command_Toggle
        {
            defaultLabel = "RM_Refrigerator".Translate(),
            defaultDesc = "RM_RefrigeratorDesc".Translate(FuelPerDay) + "\n\n" + Vehicle.LabelCap + " — " + Status,
            icon = ContentFinder<Texture2D>.Get("UI/Werebull/Refrigeration"),
            isActive = () => switchedOn,
            toggleAction = () =>
            {
                if (Installed && Vehicle.Faction == Faction.OfPlayer && Tractor == truck)
                    switchedOn = !switchedOn;
            }
        };
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (Vehicle.Spawned && Vehicle.Faction == Faction.OfPlayer && Switch(null) is { } toggle)
            yield return toggle;
    }

    public override string CompInspectStringExtra() => Installed ? Status : null;

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref switchedOn, "rmRefrigeration");
    }

    // Never mutate the goods. Unloading, loss of power and detachment immediately
    // restore the normal rot rate, including any rules applied by other mods.
    [HarmonyPatch(typeof(CompRottable), nameof(CompRottable.Active), MethodType.Getter)]
    private static class RefrigeratedCargo
    {
        private static void Postfix(CompRottable __instance, ref bool __result)
        {
            if (__result && __instance.parent.ParentHolder is Pawn_InventoryTracker { pawn: VehiclePawn trailer } &&
                trailer.GetComp<TrailerRefrigerator>()?.Power != null)
                __result = false;
        }
    }
}

