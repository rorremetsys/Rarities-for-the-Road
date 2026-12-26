using HarmonyLib;
using System.Linq;
using Motorization;
using RimWorld;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class AshigaruPickup : VehiclePawn_Tractor
{
    internal const string Mount = "RM_AshigaruMount";
    internal const string Gunner = "RM_AshigaruGunner";
    internal const string Bench = "RM_AshigaruBench";
    internal readonly CageRoster Roster = new();

    internal bool Armed => CompVehicleTurrets?.GetTurret(Mount) != null;
    internal int LoadLimit => ChangesBed(CompUpgradeTree?.NodeUnlocking) ? 0 : Armed ? 6 : 12;
    private int OccupantCount => handlers.Where(h=>CageSpace.InBed(this,h)).Sum(h=>h.thingOwner.Count) +
        inventory.innerContainer.Count(thing=>thing is Pawn p && CageSpace.Cost(p)>0);
    internal TaggedString LoadReason => LoadLimit == 0 ? "RM_AshigaruBedWork".Translate() :
        (Armed ? "RM_AshigaruGunOccupiesBed" : "RM_AshigaruBedFull").Translate(OccupantCount);

    public override string GetInspectString() => base.GetInspectString() + "\n" + (LoadLimit == 0 ?
        "RM_AshigaruBedWork".Translate() : (Armed ? "RM_AshigaruGunOccupiesBed" : "RM_AshigaruBedUsed").Translate(OccupantCount));

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        if (phase == DrawPhase.EnsureInitialized)
            foreach (var handler in handlers)
                if (handler.role.key is CageContents.Front or Gunner or Bench)
                    ((IParallelRenderer)handler).IsDirty = true;
        base.DynamicDrawPhaseAt(phase, drawLoc, flip);
    }

    // Keep the standing operator's face at the eyepiece as the turret turns.
    internal bool DrawGunner(VehicleRoleHandler handler, DrawPhase phase, in TransformData transform)
    {
        VehicleTurret gun = CompVehicleTurrets?.GetTurret(Mount);
        if (gun == null) return true;
        Vector2 pivot = gun.renderProperties.OffsetFor(transform.orientation);
        float yaw = gun.TurretRotation + transform.rotation;
        Vector3 mount = new Vector3(pivot.x, 0, pivot.y).RotatedBy(transform.rotation);
        Vector3 behind = new Vector3(0f, 0f, -0.58f).RotatedBy(yaw);
        Vector3 place = transform.position + mount + behind;
        // The projection of the upper swivel sits above the operator's centre.
        place.z -= .30f;
        place.y += handler.role.PawnRenderer.LayerFor(transform.orientation);
        foreach (Pawn pawn in handler.thingOwner)
            CageRoster.Render(pawn, phase, place, Rot4.FromAngleFlat(yaw), .79f);
        return false;
    }

    // Refuse the order before VF's work preparation disembarks the cabin.
    // Capacity also closes to new boarding/hauling while the mechanic works.
    [HarmonyPatch(typeof(CompUpgradeTree), nameof(CompUpgradeTree.StartUnlock))]
    private static class InstallOrder
    {
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node) =>
            CanInstall(__instance.Vehicle, node);
    }

    [HarmonyPatch(typeof(CompUpgradeTree), nameof(CompUpgradeTree.FinishUnlock))]
    private static class InstallComplete
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CompUpgradeTree __instance, UpgradeNode node)
        {
            if (__instance.upgrade?.Removal == true || CanInstall(__instance.Vehicle, node)) return true;
            if (__instance.Upgrading) __instance.ClearUpgrade();
            return false;
        }
    }

    private static bool CanInstall(VehiclePawn vehicle, UpgradeNode node)
    {
        if (vehicle is not AshigaruPickup pickup || !ChangesBed(node) ||
            CageSpace.Ordered(pickup, pickup.cargoToLoad) == 0) return true;
        Messages.Message("RM_AshigaruClearBed".Translate(), pickup, MessageTypeDefOf.RejectInput, historical:false);
        return false;
    }

    private static bool ChangesBed(UpgradeNode node) =>
        node?.upgrades?.OfType<TurretUpgrade>().Any(upgrade => upgrade.turrets.Any(turret => turret.key == Mount)) == true;
}
