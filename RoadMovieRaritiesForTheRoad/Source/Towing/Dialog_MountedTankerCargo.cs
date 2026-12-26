using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

internal sealed class Dialog_MountedTankerCargo : Window
{
    internal MountedTankerLoading Loading { get; }
    private readonly VehiclePawn tanker;
    private readonly List<TransferableOneWay> items = new();
    private TransferableOneWayWidget widget;
    private bool showAll;

    internal Dialog_MountedTankerCargo(MountedTankerLoading loading, VehiclePawn tanker)
    {
        Loading = loading;
        this.tanker = tanker;
        showAll = VehicleMod.settings.showAllCargoItems;
        absorbInputAroundWindow = true;
        doCloseX = true;
    }

    public override Vector2 InitialSize => new(900f, 650f);
    private float Space => MountedTankerLoading.FreeCargoMass(Loading.Truck, tanker);
    private float SelectedMass => CollectionsMassCalculator.MassUsageTransferables(items, IgnorePawnsInventoryMode.IgnoreIfAssignedToUnloadOrPlayerPawn, true);

    public override void PostOpen()
    {
        base.PostOpen();
        if (Loading.CanLoad(tanker)) ListCargo();
    }

    private void ListCargo()
    {
        items.Clear();
        foreach (var item in CaravanFormingUtility.AllReachableColonyItems(Loading.Truck.Map, showAll))
        {
            if (item.def.category != ThingCategory.Item || !TankerLiquids.Allows(tanker, item.def)) continue;
            var line = TransferableUtility.TransferableMatching(item, items, TransferAsOneMode.PodsOrCaravanPacking);
            if (line == null) { line = new TransferableOneWay(); items.Add(line); }
            line.things.Add(item);
        }
        widget = new TransferableOneWayWidget(items, null, null, null, true,
            availableMassGetter: () => Space - SelectedMass);
    }

    public override void DoWindowContents(Rect rect)
    {
        if (!Loading.CanLoad(tanker) || Loading.OrderedTanker != null) { Close(); return; }
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 40, 38), "RM_LoadMountedTanker".Translate() + " — " + tanker.LabelShortCap);
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0, 42, rect.width / 2, 32), "RM_TankerCargoMass".Translate(SelectedMass.ToStringMass(), Space.ToStringMass()));
        bool previous = showAll;
        Widgets.CheckboxLabeled(new Rect(rect.width - 285, 42, 275, 26), "VF_ShowAllItemsOnMap".Translate(), ref showAll);
        if (showAll != previous) ListCargo();
        widget.OnGUI(new Rect(0, 80, rect.width, rect.height - 136), out bool changed);
        if (changed) TankerLiquids.RestrictChoice(tanker, items);
        if (Widgets.ButtonText(new Rect(rect.center.x - 165, rect.yMax - 42, 155, 38), "AcceptButton".Translate())) Accept();
        if (Widgets.ButtonText(new Rect(rect.center.x + 10, rect.yMax - 42, 155, 38), "CancelButton".Translate())) Close();
    }

    private void Accept()
    {
        if (!Loading.CanLoad(tanker) || Loading.OrderedTanker != null) { Close(); return; }
        if (SelectedMass > Space + 0.0001f)
        {
            Messages.Message("RM_TankerCargoOverweight".Translate(Space.ToStringMass()), Loading.Truck, MessageTypeDefOf.RejectInput, historical: false);
            return;
        }
        var selected = items.Where(o => o.CountToTransfer > 0).ToList();
        if (selected.Count > 0 && !Loading.TryOrder(tanker, selected))
        {
            TankerLiquids.Reject();
            ListCargo();
            return;
        }
        Close();
    }
}
