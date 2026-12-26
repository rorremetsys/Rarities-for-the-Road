using System.Collections.Generic;
using RimWorld;
using RoadMovie.Integrations;
using Vehicles;
using Vehicles.Rendering;
using Verse;

namespace RimTankSprites;

public sealed class PerunMounts : SmokeMounts
{
    internal const string MainKey = "Main";

    private TeslaCommand teslaCommand;
    private DefenseTurret interceptor;
    internal PerunHousing Housing { get; private set; }
    internal VehicleTurret Gun { get; private set; }
    internal override VehicleTurret SmokeCarrier => Housing;

    public override void PostGeneration()
    {
        base.PostGeneration();
        // Only a freshly generated hull gets the factory fit. VF saves the
        // unlocked nodes and individual magazines, including deliberate removals.
        var tree = Vehicle.CompUpgradeTree;
        tree.FinishUnlock(tree.Props.def.GetNode("PerunStandardMount"));
        tree.FinishUnlock(tree.Props.def.GetNode("PerunCannonMount"));
        tree.FinishUnlock(tree.Props.def.GetNode("PerunMachineGunMount"));
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        RefreshMounts();
    }

    internal void RefreshMounts()
    {
        teslaCommand = null;
        Housing = null;
        Gun = null;
        VehicleTurret upper = null;
        foreach (var part in Turrets)
        {
            if (part is PerunHousing housing) Housing = housing;
            if (part.key == MainKey) Gun = part;
            if (part.key == "Upper") upper = part;
        }
        interceptor = upper as DefenseTurret;

        if (Housing == null)
        {
            if (Gun != null) Vehicle.DrawTracker.RemoveRenderer(Gun);
            if (upper != null) Vehicle.DrawTracker.RemoveRenderer(upper);
        }
        else
        {
            // VF can clear the child list when the replacement housing follows
            // the upper mount in the saved installation order.
            if (upper != null && !Housing.childTurrets.Contains(upper))
                Housing.childTurrets.Add(upper);
            Housing.Follow(Gun);
        }
        if (Gun is RotaryFrameTurret axe) axe.RefreshRadar();
        if (Gun is TeslaTurret thunder && Housing?.Collector != true)
            thunder.SelectStormMode(false);
        Vehicle.ResetRenderStatus();
    }

    public override void CompTick()
    {
        if (PlcControl.Offline(Vehicle))
        {
            if (Gun is InterceptorTurret main) main.ClearTrack();
            interceptor?.ClearTrack();
            return;
        }
        base.CompTick();
        Housing?.Follow(Gun);
        interceptor?.InterceptTick();
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        foreach (var gizmo in base.CompGetGizmosExtra())
        {
            if (gizmo is Command_TargeterCooldownAction { turret: RotaryFrameTurret { GroundBlocked: true } }) continue;
            if (gizmo is not Command_TargeterCooldownAction { turret: TeslaTurret tesla } original)
            {
                yield return gizmo;
                continue;
            }
            if (teslaCommand?.turret != tesla) teslaCommand = new TeslaCommand(original);
            teslaCommand.Disabled = original.Disabled;
            teslaCommand.disabledReason = original.disabledReason;
            yield return teslaCommand;
        }

        if (Vehicle.Faction != Faction.OfPlayer || PlcControl.Offline(Vehicle)) yield break;
        if (Gun is RotaryFrameTurret { HasRadar: true } axe)
        {
            yield return axe.AirDefenseToggle();
            if (axe.GroundBlocked && axe.ReloadCommand() is { } refill) yield return refill;
        }
        if (interceptor == null) yield break;
        yield return interceptor.DefenseToggle();
        if (interceptor.ReloadCommand() is { } reload)
            yield return reload;
    }
}

public class PerunBearing : TurretRestrictions
{
    public override bool Disabled => turret.vehicle?.CompVehicleTurrets is not
        (PerunMounts { Housing: not null } or RoofWeaponMounts);
    public override string DisableReason => "RM_PerunNeedsMainMount".Translate();
}

public sealed class PerunTurretUpgrade : RemovableTurretUpgrade
{
    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        base.Unlock(vehicle, unlockingPostLoad);
        ((PerunMounts)vehicle.CompVehicleTurrets).RefreshMounts();
    }

    public override void Refund(VehiclePawn vehicle)
    {
        base.Refund(vehicle);
        ((PerunMounts)vehicle.CompVehicleTurrets).RefreshMounts();
    }

    protected override bool ResetChildren => turrets.Exists(turret => turret is PerunHousing);
}

public class RemovableTurretUpgrade : TurretUpgrade
{
    protected virtual bool ResetChildren => false;

    public override void Refund(VehiclePawn vehicle)
    {
        var mounts = vehicle.CompVehicleTurrets;
        bool removingParent = ResetChildren;
        foreach (var turret in mounts.Turrets)
        {
            bool removing = turret.upgradeKey == node.key;
            if (!removing && !removingParent) continue;
            if (TurretTargeter.Turret == turret) TurretTargeter.Instance.StopTargeting(false);
            turret.SetTarget(LocalTargetInfo.Invalid);
            if (turret.queuedToFire) mounts.DequeueTurret(new CompVehicleTurrets.TurretData { turret = turret });
            if (removing) turret.StopTicking();
        }
        base.Refund(vehicle);
        mounts.RevalidateTurrets();
    }
}
