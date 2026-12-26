using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;
using Verse.Sound;

namespace RimTankSprites;

public sealed class TeslaBattery : CompFueledTravel
{
    private static readonly AccessTools.FieldRef<CompFueledTravel, bool> Reconnect =
        AccessTools.FieldRefAccess<CompFueledTravel, bool>("postLoadReconnect");

    // Keep a plugged-in pack responsive when power returns or a shot opens
    // space in a full pack. VF normally ticks electric vehicles for self-drain.
    public override bool TickByRequest => false;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (!respawningAfterLoad || !Reconnect(this)) return;
        // VF's first attempt can precede the saved conduits in map spawn order.
        var map = Vehicle.Map;
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            if (Vehicle.Spawned && Vehicle.Map == map && !Vehicle.vehiclePather.Moving && !FullTank && !Charging)
                TryConnectPower();
        });
    }
}

public sealed class PerunVehicleDef : VehicleDef
{
    // Keep the inherited chassis hitboxes and damage model local to this def.
    public override void ResolveReferences()
    {
        foreach (var part in components)
        {
            switch (part.key)
            {
                case "Chemtank":
                    part.key = "TractionBattery";
                    part.label = "RM_TeslaTractionBattery".Translate();
                    part.reactors?.RemoveAll(r => r is Reactor_FuelLeak);
                    break;
                case "Alternator":
                    part.key = "Inverter";
                    part.label = "RM_TeslaInverter".Translate();
                    break;
            }
        }
        base.ResolveReferences();
    }
}

public sealed class TeslaPower : PerunBearing
{
    public override bool Disabled => base.Disabled || !((TeslaTurret)turret).HasEnergy;
    public override string DisableReason => base.Disabled ? base.DisableReason : ((TeslaTurret)turret).StormMode ?
        "RM_TeslaNoStorm".Translate() : "RM_TeslaNoBattery".Translate();
}

// Keep VF's targeting, halt and automatic-fire controls. The two resource rows
// remain usable when the selected resource is empty and VF disables targeting.
internal sealed class TeslaCommand : Command_TargeterCooldownAction
{
    private readonly TeslaTurret tesla;

    internal TeslaCommand(Command_TargeterCooldownAction original)
    {
        turret = tesla = (TeslaTurret)original.turret;
        vehicle = original.vehicle;
        targetingParams = original.targetingParams;
        icon = original.icon;
        iconDrawScale = original.iconDrawScale;
        defaultLabel = original.defaultLabel;
        defaultDesc = tesla.def.description;
    }

    protected override float RecalculateWidth() => base.RecalculateWidth() + 172f;

    protected override VehicleTurret.SubGizmo DrawTopBar(Rect rect, ref bool mouseOver)
    {
        var battery = vehicle.CompFueledTravel;
        EnergyRow(rect, ref mouseOver, false, battery.Fuel, battery.FuelCapacity);
        rect.xMin = rect.xMax - rect.height;
        rect.y += rect.height * .5f;
        return base.DrawTopBar(rect, ref mouseOver);
    }

    protected override void DrawBottomBar(Rect rect, ref bool mouseOver)
    {
        if (tesla.CanUseStorm) EnergyRow(rect, ref mouseOver, true, tesla.StormCharges, tesla.Pulse.stormCapacity);
        else Widgets.Label(rect, "RM_PerunNeedsCollector".Translate());
    }

    private void EnergyRow(Rect rect, ref bool mouseOver, bool storm, float stored, float capacity)
    {
        rect.xMax -= rect.height + 4f;
        rect = rect.ContractedBy(1f);
        bool selected = storm == tesla.StormMode;
        Widgets.DrawBoxSolid(rect, new Color(.055f, .075f, .10f));
        var fill = rect.ContractedBy(2f);
        fill.width *= capacity > 0 ? Mathf.Clamp01(stored / capacity) : 0f;
        Widgets.DrawBoxSolid(fill, storm ? new Color(.14f, .34f, .54f) : new Color(.12f, .37f, .31f));
        if (selected) Widgets.DrawBoxSolidWithOutline(rect, Color.clear, new Color(.79f, .94f, 1f), 2);
        var text = rect.ContractedBy(6f, 0f);
        using (new TextBlock(GameFont.Small, TextAnchor.MiddleLeft))
            Widgets.Label(text, tesla.def.fireModes[storm ? 1 : 0].label.CapitalizeFirst());
        using (new TextBlock(GameFont.Small, TextAnchor.MiddleRight))
            Widgets.Label(text, $"{Mathf.FloorToInt(stored)}/{capacity:0}");
        TooltipHandler.TipRegionByKey(rect, storm ? "RM_TeslaStormTip" : "RM_TeslaBatteryTip");
        if (!Mouse.IsOver(rect)) return;
        mouseOver = true;
        Widgets.DrawHighlight(rect);
        if (Widgets.ButtonInvisible(rect) && !selected)
        {
            tesla.SelectStormMode(storm);
            SoundDefOf.Click.PlayOneShotOnCamera(vehicle.Map);
        }
    }
}
