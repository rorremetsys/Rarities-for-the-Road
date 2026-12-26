using System.Collections.Generic;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

// Use VF's regular per-vehicle overlays for paint, camera angles and UI. The
// mount and door are independent, so two nine-frame strips cover all 81 poses.
public sealed class PredatorVehicleDef : VehicleDef
{
    internal const string Art = "Things/Vehicles/Predator/";
    internal const int LastFrame = 8;
    public VehicleTurretRender roofMuzzle;
    public VehicleTurretRender roofAxis;

    public override void ResolveReferences()
    {
        drawProperties ??= new VehicleDrawProperties();
        var overlays = drawProperties.graphicOverlays;
        if (!overlays.Exists(layer => layer is PredatorPanelFrame))
        {
            AddStrip(overlays, "Door", false, 1);
            AddStrip(overlays, "Roof", true, 2);
        }
        base.ResolveReferences();
    }

    private void AddStrip(List<GraphicDataOverlay> overlays, string name, bool roof, int layer)
    {
        for (int i = 0; i <= LastFrame; i++)
        {
            string pose = name + i;
            overlays.Add(new PredatorPanelFrame
            {
                identifier = pose,
                roof = roof,
                frame = i,
                renderUI = i == 0,
                graphicData = new GraphicDataRGB
                {
                    texPath = Art + name + "/" + pose,
                    graphicClass = typeof(Graphic_Vehicle),
                    shaderType = graphicData.shaderType,
                    drawSize = graphicData.drawSize,
                    color = Color.white,
                    drawOffset = Vector3.up * (layer * Altitudes.AltInc / GraphicDataLayered.SubLayerCount)
                }
            });
        }
    }
}

internal sealed class PredatorPanelFrame : VehicleOverlayFrame
{
    internal bool roof;
    internal int frame;

    internal override bool Visible(VehiclePawn vehicle) => vehicle is PredatorCarrier carrier
        ? frame == (roof ? carrier.RoofFrame : carrier.DoorFrame) : frame == 0;
}

public sealed class PredatorLauncherUpgrade : Upgrade
{
    public override bool UnlockOnLoad => false;
    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad) => ((PredatorCarrier)vehicle).ResetLauncher();
    public override void Refund(VehiclePawn vehicle) => ((PredatorCarrier)vehicle).ResetLauncher();
}
