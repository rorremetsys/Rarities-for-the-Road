using SmashTools;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Lighting;

internal sealed class VehicleSignalGlow
{
    private struct Lamp
    {
        internal IntVec3 cell;
        internal int level, handle;
    }

    private readonly Lamp[] lights = new Lamp[4];
    private Map map;

    internal void Update(VehiclePawn car, Vector3 center, VehicleLampPositions positions, bool braking, float marker)
    {
        if (map != car.Map) Clear();
        map = car.Map;
        Vector3 forward = Vector3.forward.RotatedBy(car.FullRotation.AsAngle);
        Vector3 right = new(forward.z, 0, -forward.x);
        IntVec3 Cell(Vector2 point) => (center + forward * point.y + right * point.x).ToIntVec3();
        int amber = Mathf.RoundToInt(12f * marker);
        int red = Mathf.RoundToInt(8f * marker) + (braking ? 10 : 0);
        Set(0, Cell(positions.frontLeft), amber, true);
        Set(1, Cell(positions.frontRight), amber, true);
        Set(2, Cell(positions.rearLeft), red, false);
        Set(3, Cell(positions.rearRight), positions.rearLeft == positions.rearRight ? 0 : red, false);
    }

    private void Set(int index, IntVec3 cell, int level, bool amber)
    {
        ref Lamp lamp = ref lights[index];
        if (!cell.InBounds(map)) level = 0;
        if (level == lamp.level && (level == 0 || cell == lamp.cell)) return;
        if (lamp.level > 0) map.glowGrid.DeregisterCustomGlower(lamp.handle);
        lamp.cell = cell;
        lamp.level = level;
        if (level > 0)
        {
            var color = amber ? new ColorInt(4 * level, 2 * level, 0, 0) : new ColorInt(4 * level, level / 2, 0, 0);
            lamp.handle = map.glowGrid.RegisterCustomGlower(cell, 2.15f, color);
        }
    }

    internal void Clear()
    {
        if (map == null) return;
        foreach (var lamp in lights)
            if (lamp.level > 0) map.glowGrid.DeregisterCustomGlower(lamp.handle);
        System.Array.Clear(lights);
        map = null;
    }
}
