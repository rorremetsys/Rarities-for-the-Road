using System;
using System.Collections.Generic;
using RimWorld;
using RoadMovie.Integrations;
using UnityEngine;
using Verse;

namespace RoadMovie.Lighting;

public sealed partial class VehicleRoadLights
{
    private enum LightMode { Automatic, On, Off }

    [StaticConstructorOnStartup]
    private static class Icons
    {
        internal static readonly Texture2D Low = ContentFinder<Texture2D>.Get("UI/RoadLights/LowBeam");
        internal static readonly Texture2D LowOn = ContentFinder<Texture2D>.Get("UI/RoadLights/LowBeamOn");
        internal static readonly Texture2D Hazard = ContentFinder<Texture2D>.Get("UI/RoadLights/Hazards");
        internal static readonly Texture2D HazardOn = ContentFinder<Texture2D>.Get("UI/RoadLights/HazardsOn");
        internal static readonly Texture2D Roof = ContentFinder<Texture2D>.Get("UI/RoadLights/RoofLights");
        internal static readonly Texture2D RoofOn = ContentFinder<Texture2D>.Get("UI/RoadLights/RoofLightsOn");
    }

    private static bool Enabled(LightMode mode, bool automatic) => mode == LightMode.Automatic ? automatic : mode == LightMode.On;
    private static LightMode Switch(bool active, bool automatic)
    {
        if (active != automatic) return LightMode.Automatic;
        return active ? LightMode.Off : LightMode.On;
    }

    private sealed class AutomaticLightCommand : Command_Toggle
    {
        internal Action restoreAutomatic;
        public override IEnumerable<FloatMenuOption> RightClickFloatMenuOptions
        {
            get { yield return new FloatMenuOption("RM_RoadLights_Automatic".Translate(), restoreAutomatic); }
        }
    }

    private AutomaticLightCommand SwitchCommand(string key, Texture2D icon, Func<bool> active, Func<bool> automatic, Action<LightMode> set)
    {
        void Apply(LightMode mode)
        {
            if (PlcControl.Offline(Vehicle)) return;
            set(mode);
            Refresh();
        }

        var command = new AutomaticLightCommand
        {
            defaultLabel = ("RM_RoadLights_" + key).Translate(),
            defaultDesc = ("RM_RoadLights_" + key + "Desc").Translate(),
            icon = icon,
            isActive = active,
            toggleAction = () => Apply(Switch(active(), automatic())),
            restoreAutomatic = () => Apply(LightMode.Automatic)
        };
        if (PlcControl.Offline(Vehicle)) command.Disable(PlcControl.OfflineReason);
        return command;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (bodyLights == null || !parent.Spawned || Vehicle.Dead || parent.Faction != Faction.OfPlayer) yield break;
        yield return SwitchCommand("Low", dipped ? Icons.LowOn : Icons.Low, () => dipped, () => running, mode => lowMode = mode);
        yield return SwitchCommand("Hazards", hazards ? Icons.HazardOn : Icons.Hazard, () => hazards, () => fault, mode => hazardMode = mode);
        if (!bodyLights.HasRoofLights) yield break;
        var command = new Command_Toggle
        {
            defaultLabel = "RM_RoadLights_Roof".Translate(),
            defaultDesc = "RM_RoadLights_RoofDesc".Translate(),
            icon = roof ? Icons.RoofOn : Icons.Roof,
            isActive = () => roof,
            toggleAction = () =>
            {
                if (PlcControl.Offline(Vehicle)) return;
                roofRequested = !roofRequested;
                Refresh();
            }
        };
        if (PlcControl.Offline(Vehicle)) command.Disable(PlcControl.OfflineReason);
        yield return command;
    }
}
