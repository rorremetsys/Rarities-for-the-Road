using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RoadMovie.Integrations;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

public sealed class StallionMuzzleDef : Def
{
    public List<StallionMuzzleBody> bodies;
}

public sealed class StallionMuzzleBody
{
    public string bodyPath;
    public List<StallionMuzzleView> views;
}

public sealed class StallionMuzzleView
{
    public List<Vector2> points;
}

[DefOf]
internal static class StallionWeaponDefOf
{
    public static StallionMuzzleDef RM_StallionMuzzles;
}

public sealed class StallionMachineGun : VehicleTurret
{
    private static readonly int[] FiringOrder = [0, 2, 1, 3];
    private int nextMuzzle;
    private bool resolvingShot;
    private int leftRounds;
    private int rightRounds;

    public StallionMachineGun() { }
    public StallionMachineGun(VehiclePawn vehicle) : base(vehicle) { }
    public StallionMachineGun(VehiclePawn vehicle, StallionMachineGun reference) : base(vehicle, reference) { }

    private bool LeftMuzzleSelected => FiringOrder[nextMuzzle] < 2;

    internal (int Left, int Right) WingAmmo
    {
        get
        {
            ReconcileAmmo();
            return (leftRounds, rightRounds);
        }
    }

    public override IEnumerable<SubGizmo> SubGizmos
    {
        get
        {
            var unload = SubGizmo_RemoveAmmo(this);
            var (left, right) = WingAmmo;
            string count = "RM_StallionWingAmmo".Translate(left, right, def.magazineCapacity / 2);
            string tooltip = unload.tooltip.NullOrEmpty() ? count : unload.tooltip + "\n" + count;
            yield return new SubGizmo(unload.drawGizmo, unload.canClick, unload.onClick, tooltip);
            yield return SubGizmo_ReloadFromInventory(this);
            yield return SubGizmo_FireMode(this);
        }
    }

    public override void SetTarget(LocalTargetInfo target)
    {
        if (queuedToFire && target.IsValid && target != targetInfo)
            vehicle.CompVehicleTurrets.DequeueTurret(new CompVehicleTurrets.TurretData { turret = this });
        base.SetTarget(target);
    }

    public override void FireTurret()
    {
        if (!vehicle.Spawned || TurretDisabled || !targetInfo.IsValid ||
            (targetInfo.HasThing && targetInfo.Thing.Map != vehicle.Map) || CheckTargetInvalid() ||
            !AngleBetween(targetInfo.CenterVector3))
        {
            SetTarget(LocalTargetInfo.Invalid);
            return;
        }

        ReconcileAmmo();
        float bearing = TurretRotation;
        resolvingShot = true;
        try
        {
            int scheduled = nextMuzzle;
            for (int offset = 0; offset < FiringOrder.Length; offset++)
            {
                nextMuzzle = (scheduled + offset) % FiringOrder.Length;
                // At the edge of the sector, the two banks can have different
                // lines of fire to the same target. Use a muzzle that can reach it.
                if ((LeftMuzzleSelected ? leftRounds : rightRounds) == 0 ||
                    !TargetingHelper.TargetMeetsRequirements(this, targetInfo, out _)) continue;

                // CE uses this bearing. VF owns the projectile and ammunition.
                Vector3 direction = targetInfo.CenterVector3 - TurretLocation;
                TurretRotation = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                base.FireTurret();
                return;
            }
            nextMuzzle = scheduled;
            SetTarget(LocalTargetInfo.Invalid);
        }
        finally
        {
            resolvingShot = false;
            TurretRotation = bearing;
        }
    }

    public override void PostTurretFire()
    {
        // VF has already consumed one round from the aggregate magazine.
        if (LeftMuzzleSelected) leftRounds--;
        else rightRounds--;
        nextMuzzle = (nextMuzzle + 1) % FiringOrder.Length;
        base.PostTurretFire();
    }

    public override void TryClearChamber()
    {
        base.TryClearChamber();
        ReconcileAmmo();
    }

    private void ReconcileAmmo()
    {
        int tracked = leftRounds + rightRounds;
        if (shellCount == tracked) return;
        if (shellCount < tracked) leftRounds = rightRounds = 0;

        // Split newly loaded rounds as evenly as possible while leaving the
        // rounds already in each wing in place. Older saves only have shellCount.
        leftRounds = Mathf.Clamp((shellCount + 1) / 2, leftRounds, shellCount - rightRounds);
        rightRounds = shellCount - leftRounds;
    }

    public override void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving) ReconcileAmmo();
        base.ExposeData();
        Scribe_Values.Look(ref nextMuzzle, "stallionNextMuzzle");
        Scribe_Values.Look(ref leftRounds, "stallionLeftRounds");
        Scribe_Values.Look(ref rightRounds, "stallionRightRounds");
    }

    private Vector3 Offset(Rot8 facing)
    {
        string path = vehicle.Retexture?.graphicData.texPath ?? vehicle.VehicleDef.graphicData.texPath;
        var body = StallionWeaponDefOf.RM_StallionMuzzles.bodies.Find(candidate => candidate.bodyPath == path);
        bool classic = VehicleDiagonalGraphics.Classic(facing);
        Rot8 view = classic ? VehicleDiagonalGraphics.End(facing) : facing;
        var points = body.views[view.AsInt].points;
        Vector2 position = resolvingShot ? points[FiringOrder[nextMuzzle]] :
            (points[0] + points[1] + points[2] + points[3]) * .25f;
        if (classic) position = position.RotatedBy(facing.AsRotationAngle);
        return new Vector3(position.x, DrawLayerOffset, position.y);
    }

    [HarmonyPatch(typeof(VehicleTurret), nameof(TurretOffset))]
    private static class MuzzlePosition
    {
        private static bool Prefix(VehicleTurret __instance, Rot8 rot, ref Vector3 __result)
        {
            if (__instance is not StallionMachineGun gun) return true;
            __result = gun.Offset(rot);
            return false;
        }
    }
}

public sealed class StallionGunUpgrade : TurretUpgrade
{
    public override bool UnlockOnLoad => true;

    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        if (!unlockingPostLoad)
        {
            base.Unlock(vehicle, false);
            return;
        }

        // A saved fitting can predate the weapon. Keep an existing mount and
        // its magazine, or add the missing mechanism to the installed overlay.
        var mounts = vehicle.CompVehicleTurrets;
        foreach (var turret in turrets)
            if (!mounts.Turrets.Any(mount => mount.key == turret.key)) mounts.CopyAndAddTurret(turret, node.key);
    }

    public override void Refund(VehiclePawn vehicle)
    {
        foreach (var turret in turrets) VehicleWeaponOrders.Stop(vehicle.CompVehicleTurrets, turret.key);
        base.Refund(vehicle);
    }
}
