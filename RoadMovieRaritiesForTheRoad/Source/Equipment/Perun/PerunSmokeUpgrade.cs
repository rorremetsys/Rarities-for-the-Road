using RimWorld;
using RoadMovie.Integrations;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;
using Verse.Sound;

namespace RimTankSprites;

public sealed class PerunSmokeUpgrade : Upgrade
{
    internal const int Capacity = 3;
    private const int RefillCost = 10;

    private const string Folder = "Things/Vehicles/FieldEquipment/RimTank/Turrets/Smoke/";
    private static readonly Material[,] Frames = new Material[2, Capacity + 1];

    // The upgrade belongs to the permanent mount component. Replacing its housing
    // must neither discard nor replenish partially spent launchers.
    public override bool UnlockOnLoad => false;
    public override void Unlock(VehiclePawn vehicle, bool unlockingPostLoad)
    {
        if (!unlockingPostLoad) ((PerunMounts)vehicle.CompVehicleTurrets).SmokeCharges = Capacity;
    }

    public override void Refund(VehiclePawn vehicle) => ((PerunMounts)vehicle.CompVehicleTurrets).SmokeCharges = -1;

    internal static void Draw(PreRenderResults plane, bool tesla, int charges)
    {
        ref Material frame = ref Frames[tesla ? 1 : 0, charges];
        frame ??= MaterialPool.MatFrom(Folder + (tesla ? "Tesla" : "Radar") + charges, ShaderDatabase.Transparent);
        Graphics.DrawMesh(plane.mesh, plane.position + Vector3.up * .001f, plane.quaternion, frame, 0);
    }

    internal sealed class SmokeCommand : Command_Action
    {
        private readonly SmokeMounts mounts;
        private readonly int expected;
        private VehiclePawn Vehicle => mounts.Vehicle;
        private float Radius => Vehicle.GetStatValue(StatDefOf.PackRadius);
        public override string TopRightLabel => $"{expected} / {Capacity}";

        internal SmokeCommand(SmokeMounts mounts)
        {
            this.mounts = mounts;
            expected = mounts.SmokeCharges;
            defaultLabel = "Pop smoke";
            defaultDesc = "RM_SmokeOutsideReload".Translate();
            icon = ContentFinder<Texture2D>.Get(Folder + "Icon");
            hotKey = KeyBindingDefOf.Misc4;
            action = Activate;
            if (Unavailable() is { } reason) Disable(reason);
            else if (expected == 0) SetColorOverride(Color.gray);
        }

        public override void GizmoUpdateOnMouseover()
        {
            if (Vehicle.Spawned) GenDraw.DrawRadiusRing(Vehicle.Position, Radius);
        }

        private string Unavailable()
        {
            if (PlcControl.Offline(Vehicle)) return PlcControl.OfflineReason;
            if (!Vehicle.Spawned || Vehicle.Dead || Vehicle.Faction != Faction.OfPlayer || !Vehicle.Drafted ||
                mounts.SmokeCharges < 0 || mounts.SmokeCharges != expected) return "Smoke launchers unavailable.";
            if (mounts.SmokeCarrier == null) return "RM_PerunNeedsMainMount".Translate();
            if (mounts.SmokeDisabled || Vehicle.Map.GetComponent<TeslaEffects>().WeaponsDisabled(Vehicle))
                return "Turret disabled.";
            return null;
        }

        private void Activate()
        {
            if (Unavailable() != null) return;
            if (expected == 0)
            {
                Messages.Message("RM_SmokeEmpty".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            mounts.SmokeCharges--;
            var center = Vehicle.Position;
            var map = Vehicle.Map;
            float radius = Radius;
            GenExplosion.DoExplosion(center, map, radius, DamageDefOf.Smoke, null);
            // The explosion pass skips the inner footprint on VF vehicles.
            // Fill the same native gas layer directly, including under the hull.
            // Repeated salvos refresh the screen without spilling past its radius.
            foreach (var cell in GenRadial.RadialCellsAround(center, radius, true))
                if (cell.InBounds(map) && GenSight.LineOfSight(center, cell, map, skipFirstCell: true))
                    map.gasGrid.AddGas(cell, GasType.BlindSmoke, GasGrid.MaxGasPerCell, canOverflow: false);
            InterceptorTargets.BreakLock(Vehicle);
        }
    }

    internal static int Cost(int charges) => Mathf.CeilToInt(RefillCost * charges / (float)Capacity);
    internal static int Loadable(int current, int available) =>
        Mathf.Min(Capacity - current, available * Capacity / RefillCost);
}
