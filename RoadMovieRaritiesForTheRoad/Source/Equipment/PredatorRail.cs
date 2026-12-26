using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RoadMovie.Integrations;
using RoadMovie.Lighting;
using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie;

internal sealed class PredatorRail(PredatorAimedTurret gun)
{
    private enum Position { Roof, Air, Stowed }

    private const int Slide = 36;
    private const int Lift = 30;
    private const int Bend = 36;
    private const int Chance = 25;
    private const float Units = 1.875f * 7f / 10.75f;
    private const string Root = "Things/Vehicles/Predator/Turrets/Rails/";
    private Position order;
    private int slide;
    private int bend;
    private int lift;
    private int nextRound;
    private AirTrack track;
    private Material frame;
    private Texture2D texture;
    private Texture2D mask;
    private int previousView = -1;
    private int previousStep;

    internal bool GroundBlocked => order != Position.Roof || slide + bend + lift > 0;
    internal bool Raised => lift == Lift;
    private VehiclePawn Carrier => gun.vehicle;

    internal IEnumerable<Gizmo> Commands()
    {
        yield return new Command_Toggle
        {
            defaultLabel = "RM_PredatorStow".Translate(),
            defaultDesc = "RM_PredatorStowTip".Translate(),
            icon = gun.GizmoIcon,
            isActive = () => order == Position.Stowed,
            toggleAction = () => Select(Position.Stowed)
        };
        if (gun is PredatorAutocannon)
            yield return new Command_Toggle
            {
                defaultLabel = "RM_PredatorAA".Translate(),
                defaultDesc = "RM_PredatorAATip".Translate(gun.shellCount, gun.def.magazineCapacity, gun.MaxRange, Chance),
                icon = ContentFinder<Texture2D>.Get("Things/Vehicles/FieldEquipment/RimTank/Turrets/Radar"),
                isActive = () => order == Position.Air,
                toggleAction = () => Select(Position.Air)
            };
    }

    private void Select(Position requested)
    {
        if (!Carrier.Spawned || !Carrier.CompVehicleTurrets.Turrets.Contains(gun)) return;
        VehicleWeaponOrders.Stop(Carrier.CompVehicleTurrets, gun.key);
        track.Clear();
        order = order == requested ? Position.Roof : requested;
        gun.StartTicking();
    }

    // Travel is reversible. The carriage only leaves the roof edge with the
    // barrels level, and only rounds the bend with the gun pointing starboard.
    internal bool Tick()
    {
        if (!Carrier.Spawned || gun.ComponentDisabled || PlcControl.Offline(Carrier))
        {
            track.Clear();
            return Carrier.Spawned;
        }
        if (Carrier.Faction != Faction.OfPlayer) order = Position.Roof;
        if (order != Position.Air && lift > 0) lift--;
        else if (order != Position.Stowed && bend > 0) bend--;
        else if (order == Position.Roof) slide = Mathf.Max(0, slide - 1);
        else if (order == Position.Stowed && !Across()) return true;
        else if (slide < Slide) slide++;
        else if (order == Position.Stowed) bend = Mathf.Min(Bend, bend + 1);
        else if (lift < Lift) lift++;
        else Intercept((PredatorAutocannon)gun);
        return GroundBlocked;
    }

    private bool Across()
    {
        float target = Carrier.FullRotation.AsAngle + 90f;
        float angle = Mathf.MoveTowardsAngle(gun.TurretRotation, target, gun.def.rotationSpeed);
        gun.TurretRotation = gun.TurretRotationTargeted = angle;
        return Mathf.Abs(Mathf.DeltaAngle(angle, target)) < .01f;
    }

    private void Intercept(PredatorAutocannon cannon)
    {
        int now = Find.TickManager.TicksGame;
        var pivot = gun.TurretLocation + Offset(Carrier.FullRotation, 0);
        var offset = new Vector3(cannon.RightNext ? 20 : -20, 0, PredatorAutocannon.RaisedTip) * (gun.Graphic.drawSize.x / 480f);
        if (!track.TryIntercept(gun, !gun.TurretDisabled && !gun.OnCooldown, now >= nextRound, pivot,
            gun.MaxRange + 12f, gun.MaxRange, gun.def.rotationSpeed, offset, true, Chance, gun.def.projectile, out var muzzle)) return;
        nextRound = now + gun.CurrentFireMode.ticksBetweenShots + 1;
        using (Rand.Block(Carrier.thingIDNumber ^ now))
            gun.InitTurretMotes(muzzle);
    }

    // Match the author's -X nose and the orthographic rays in vehicle_views.py.
    // The bend frames are centered 0.60 model units towards the muzzle.
    private Vector3 Offset(Rot8 facing, int step)
    {
        Rot8 view = VehicleDiagonalGraphics.Classic(facing) ? VehicleDiagonalGraphics.End(facing) : facing;
        float yaw = view.AsAngle * Mathf.Deg2Rad;
        float height = view.IsDiagonal ? 1.515f : view == Rot8.North || view == Rot8.South ? 1.38f : 1.65f;
        float arc = Mathf.Min(10, step) * Mathf.PI / 20f;
        float rear = .95845f * Mathf.SmoothStep(0f, 1f, slide / (float)Slide) + 1.245f * Mathf.Sin(arc);
        float drop = 1.245f * (1f - Mathf.Cos(arc)) + Mathf.Max(0, step - 10) * .115f;
        float side = step > 0 ? .6f : 0;
        float right = side * Mathf.Cos(yaw) - rear * Mathf.Sin(yaw);
        float up = -(height * (rear * Mathf.Cos(yaw) + side * Mathf.Sin(yaw)) + drop) / Mathf.Sqrt(1 + height * height);
        return new Vector3(right, 0, up).RotatedBy(facing.AsAngle - view.AsAngle) * Units;
    }

    internal Vector3 SlideOffset => Offset(Carrier.FullRotation, 0);

    internal bool Draw()
    {
        if (slide == 0 || !Carrier.Spawned) return false;
        var plane = VehicleTurretState.DrawPlane(gun);
        if (!plane.draw) return true;
        Rot8 facing = Carrier.FullRotation;
        Rot8 view = VehicleDiagonalGraphics.Classic(facing) ? VehicleDiagonalGraphics.End(facing) : facing;
        int step = (bend + 2) / 3;
        var center = plane.position + Offset(facing, step);
        if (step == 0 && lift == 0)
        {
            Graphics.DrawMesh(plane.mesh, center, plane.quaternion, plane.material, 0);
            return true;
        }

        int index = step > 0 ? step : -((lift + 2) / 3);
        if (previousStep != index || previousView != view.AsInt)
        {
            string variant = gun is PredatorAutocannon ? "Dorsal" : "PlasmaLance";
            string path = index < 0 ? $"{Root}Lift{-index:00}" :
                $"{Root}{variant}_{VehicleLensGraphics.Directions[view.AsInt]}_{index:00}";
            texture = ContentFinder<Texture2D>.Get(path);
            mask = ContentFinder<Texture2D>.Get(path + "_m");
            previousStep = index;
            previousView = view.AsInt;
        }
        if (!frame) frame = new Material(plane.material);
        frame.CopyPropertiesFromMaterial(plane.material);
        frame.mainTexture = texture;
        frame.SetTexture("_MaskTex", mask);
        if (step > 0)
        {
            var turn = Quaternion.AngleAxis(facing.AsAngle - view.AsAngle, Vector3.up);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(center, turn, Vector3.one * (3.9f * Units)), frame, 0);
        }
        else Graphics.DrawMesh(plane.mesh, center, plane.quaternion, frame, 0);
        return true;
    }

    internal void Dispose()
    {
        if (frame) Object.Destroy(frame);
    }

    internal void ExposeData()
    {
        Scribe_Values.Look(ref order, "railOrder");
        Scribe_Values.Look(ref slide, "railSlide");
        Scribe_Values.Look(ref bend, "railBend");
        Scribe_Values.Look(ref lift, "railLift");
        Scribe_Values.Look(ref nextRound, "railNextRound");
        track.ExposeTrack();
    }
}
