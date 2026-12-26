using System.Collections.Generic;
using Verse;

namespace RoadMovie.Lighting;

public sealed class TracerLights(Map map) : MapComponent(map)
{
    private readonly record struct Light(float Radius, int Red, int Green, int Blue)
    {
        internal ColorInt Color => new(Red, Green, Blue, 0);
    }

    private readonly record struct Pulse(Thing Source, IntVec3 Cell, int Start, float[] Power);
    private static readonly Light Standard = new(2.6f, 155, 93, 38);
    private static readonly Light Autocannon = new(3.2f, 273, 159, 57);
    private readonly List<Pulse> flashes = [];
    private Dictionary<IntVec3, (Light Light, int Handle)> current = [];
    private Dictionary<IntVec3, (Light Light, int Handle)> next = [];
    // Air-defense effects have moving DrawPos but do not belong to the projectile group.
    private readonly HashSet<Thing> tracked = [];

    internal void Track(Thing tracer) => tracked.Add(tracer);
    internal void Untrack(Thing tracer) => tracked.Remove(tracer);

    internal void Flash(Thing source, IntVec3 cell, float[] power) =>
        flashes.Add(new Pulse(source, cell, Find.TickManager.TicksGame, power));

    public override void MapComponentTick()
    {
        // The muzzle and the new projectile can occupy the same cell on launch.
        // Give the muzzle priority so their two light sources do not clip to white.
        for (int i = flashes.Count - 1; i >= 0; i--)
        {
            var pulse = flashes[i];
            int age = Find.TickManager.TicksGame - pulse.Start;
            if (age < 0 || age >= pulse.Power.Length || pulse.Source.Map != map)
            {
                flashes.RemoveAt(i);
                continue;
            }
            float power = pulse.Power[age];
            Illuminate(pulse.Cell, new Light(4.7f, (int)(410 * power), (int)(258 * power), (int)(104 * power)));
        }
        foreach (var projectile in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile))
        {
            string texture = projectile.def.graphicData?.texPath;
            if (texture == "Things/Projectile/Tracer30mm")
                Illuminate(projectile.DrawPos.ToIntVec3(), Standard);
            else if (texture?.StartsWith("Things/Projectile/Autocannon/", System.StringComparison.Ordinal) == true)
                Illuminate(projectile.DrawPos.ToIntVec3(), Autocannon);
        }
        foreach (var tracer in tracked) Illuminate(tracer.DrawPos.ToIntVec3(), Autocannon);

        ClearCurrent();
        (current, next) = (next, current);
    }

    private void Illuminate(IntVec3 cell, Light light)
    {
        cell.y = 0;
        if (!cell.InBounds(map) || next.ContainsKey(cell)) return;

        // Reuse steady light even when the next round takes over the same cell.
        if (current.TryGetValue(cell, out var old) && old.Light == light)
        {
            current.Remove(cell);
            next.Add(cell, old);
        }
        else
            next.Add(cell, (light, map.glowGrid.RegisterCustomGlower(cell, light.Radius, light.Color)));
    }

    public override void MapRemoved()
    {
        flashes.Clear();
        tracked.Clear();
        ClearCurrent();
    }

    private void ClearCurrent()
    {
        foreach (var light in current.Values)
            map.glowGrid.DeregisterCustomGlower(light.Handle);
        current.Clear();
    }
}
