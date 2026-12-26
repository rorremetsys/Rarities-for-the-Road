using HarmonyLib;
using Motorization;
using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

public sealed class BuggyTrailer : VehiclePawn_Trailer
{
    private CageRoster roster;
    internal CageRoster Roster => roster ??= new CageRoster();
    internal CageDepth CageBounds => Retexture?.GetModExtension<CageDepth>();
    internal const string CanvasSeats = "RM_TrailerCanvasSeats";
    internal const string ArmorSeats = "RM_TrailerArmorSeats";
    internal const int PassengerLimit = 8;
    internal VehicleRoleHandler PassengerSeats => GetHandler(CanvasSeats) ?? GetHandler(ArmorSeats);
    internal bool HasCage => GetHandler(CageContents.Front) != null;
    internal bool ReservesCage => HasCage || CompUpgradeTree is TrailerUpgradeTree { InstallingCage: true };
    internal bool HasGenerator => CompUpgradeTree is TrailerUpgradeTree { HasGenerator: true };
    internal bool HasKitchen => CompUpgradeTree is TrailerUpgradeTree { HasKitchen: true };
    internal bool ChangingKitchen => CompUpgradeTree is TrailerUpgradeTree { ChangingKitchen: true };
    internal bool BlocksFreight => HasGenerator || ChangingKitchen || CompUpgradeTree is TrailerUpgradeTree { ChangingGenerator: true };
    internal bool RestrictsFreight => ReservesCage || BlocksFreight || HasKitchen;

    public override void ExposeData()
    {
        base.ExposeData();
        // VF can reset the installed skin after Scribe when custom shaders are off.
        if (Scribe.mode is LoadSaveMode.Saving or LoadSaveMode.PostLoadInit && HasGenerator)
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (!Destroyed) GetComp<TrailerGenerator>().RefreshGraphic();
            });
    }

    public override string GetInspectString()
    {
        string text = base.GetInspectString();
        return CageSpace.IsCage(this) ? text + "\n" + "RM_BuggyCageSpace".Translate(CageSpace.Used(this), CageSpace.Limit) : text;
    }

    public const string GunnerRole = "RM_BuggyTrailerGunner";
    public const string Cupola = "RM_BuggyTrailerCupola";

    private void PrepareOccupantRenderer()
    {
        // A visible trailer can gain a passenger, cargo animal or gunner after its
        // VF handlers have already been initialized. New pawns need the main-thread phase.
        foreach (var handler in handlers)
            if (handler.role.key == CageContents.Front || (handler.role.key == GunnerRole && handler.thingOwner.Count > 0))
                ((IParallelRenderer)handler).IsDirty = true;
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        if (phase == DrawPhase.EnsureInitialized)
            PrepareOccupantRenderer();
        base.DynamicDrawPhaseAt(phase, drawLoc, flip);
    }

    public override void DrawAt(in Vector3 drawLoc, Rot8 rot, float rotation)
    {
        // A hitched child receives a direct DrawAt rather than the map's phased draw.
        PrepareOccupantRenderer();
        DrawTracker.DynamicDrawPhaseAt(DrawPhase.EnsureInitialized, drawLoc, rot, rotation);
        DrawTracker.DynamicDrawPhaseAt(DrawPhase.ParallelPreDraw, drawLoc, rot, rotation);
        base.DrawAt(in drawLoc, rot, rotation);
    }
}

[StaticConstructorOnStartup]
internal static class TrailerArtwork
{
    static TrailerArtwork()
    {
        new Harmony("korvet.roadmovie.buggytrailers.rendering").PatchAll(typeof(TrailerArtwork).Assembly);
    }

    [HarmonyPatch(typeof(VehicleRoleHandler), nameof(VehicleRoleHandler.DynamicDrawPhaseAt))]
    private static class GunnerPose
    {
        private static bool Prefix(VehicleRoleHandler __instance, DrawPhase phase, in TransformData transformData)
        {
            if (__instance.role.key != BuggyTrailer.GunnerRole || __instance.vehicle is not BuggyTrailer trailer)
                return true;
            VehicleTurret turret = trailer.CompVehicleTurrets?.GetTurret(BuggyTrailer.Cupola);
            if (turret == null)
                return true;
            Vector2 mount = turret.renderProperties.OffsetFor(transformData.orientation);
            Vector3 offset = new Vector3(mount.x, 0, mount.y).RotatedBy(transformData.rotation);
            Rot4 facing = Rot4.FromAngleFlat(turret.TurretRotation + transformData.rotation);
            var renderer = __instance.role.PawnRenderer;
            Vector3 seat = transformData.position + offset + renderer.DrawOffsetFor(facing);
            foreach (Pawn pawn in __instance.thingOwner)
            {
                PawnRenderer pawnRenderer = pawn.Drawer.renderer;
                if (phase == DrawPhase.EnsureInitialized)
                {
                    pawnRenderer.EnsureGraphicsInitialized();
                    continue;
                }
                Vector3 head = pawnRenderer.BaseHeadOffsetAt(facing);
                pawnRenderer.DynamicDrawPhaseAt(phase, seat - new Vector3(head.x, 0, head.z),
                    rotOverride: renderer.RotFor(facing), neverAimWeapon: true);
            }
            return false;
        }
    }

    // Motorization normally resets an attached gun's angle on every draw. VF owns
    // the independent yaw of this single open cupola, including after reattachment.
    [HarmonyPatch(typeof(CompVehicleAttachment), "SyncTurretRotation")]
    private static class MountedCupola
    {
        private static bool Prefix(VehiclePawn __0)
        {
            return __0 is not BuggyTrailer || __0.CompVehicleTurrets?.Turrets is not { Count: 1 } turrets ||
                turrets[0].key != BuggyTrailer.Cupola;
        }
    }
}
