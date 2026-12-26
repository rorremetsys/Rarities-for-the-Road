using System.Collections.Generic;
using UnityEngine;
using Vehicles.Rendering;
using Verse;

namespace RimTankSprites;

// Discharge damage is resolved once in FireTurret. This short-lived map effect
// can expire or be discarded on load without replaying any gameplay.
public sealed class TeslaEffects(Map map) : MapComponent(map)
{
    private readonly List<Arc> arcs = [];
    private Dictionary<Thing, int> disabledWeapons = new();
    private List<Thing> savedWeapons;
    private List<int> savedUntil;
    private bool hasSavedWeapons;

    internal void DisableWeapons(Thing target, int duration)
    {
        int until = Find.TickManager.TicksGame + duration;
        if (!disabledWeapons.TryGetValue(target, out int previous) || previous < until)
            disabledWeapons[target] = until;
    }

    internal bool WeaponsDisabled(Thing target) => disabledWeapons.TryGetValue(target, out int until)
        && Find.TickManager.TicksGame < until;

    public override void ExposeData()
    {
        base.ExposeData();
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            hasSavedWeapons = Scribe.loader.curXmlParent["perunDisabledWeapons"] != null;
        if (Scribe.mode != LoadSaveMode.Saving && !hasSavedWeapons) return;
        Scribe_Collections.Look(ref disabledWeapons, "perunDisabledWeapons", LookMode.Reference, LookMode.Value,
            ref savedWeapons, ref savedUntil);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) disabledWeapons ??= new();
    }

    private const int Duration = 16;

    private sealed class Arc(Vector3 start, Vector3 end, int tick, bool main, bool charged)
    {
        internal readonly Vector3 Start = start, End = end;
        internal readonly int Tick = tick;
        internal readonly bool Main = main, Charged = charged;
        private readonly List<int> lights = [];
        private int level;

        internal float Intensity(int age) => !Main && age < 2 ? 0f :
            1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, Duration, age));

        internal void LightGround(Map map, int age)
        {
            // Keep each flash's handles independent where several arcs cross.
            int next = Mathf.RoundToInt(Intensity(age) * 6f);
            if (level == next) return;
            foreach (int handle in lights) map.glowGrid.DeregisterCustomGlower(handle);
            lights.Clear();
            level = next;
            if (level == 0) return;

            // Overlap the light pools so the ground stays bright between samples.
            // The primary impact already lights the shared start of each branch.
            float length = (End - Start).Yto0().magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / (Main ? 2.25f : 1.8f)));
            ColorInt tint = Main ? new ColorInt(294, 366, 402, 0) : new ColorInt(216, 270, 306, 0);
            var color = tint * (level / 6f);
            IntVec3 previous = IntVec3.Invalid;
            for (int i = Main ? 0 : 1; i <= steps; i++)
            {
                var cell = Vector3.Lerp(Start, End, i / (float)steps).ToIntVec3();
                if (cell == previous || !cell.InBounds(map)) continue;
                float radius = Main ? (i == steps ? 5.5f : 4.6f) : 3.5f;
                lights.Add(map.glowGrid.RegisterCustomGlower(cell, radius, color));
                previous = cell;
            }
        }
    }

    internal void Flash(Vector3 start, Vector3 end, bool main, bool charged = false)
    {
        var arc = new Arc(start, end, Find.TickManager.TicksGame, main, charged);
        arcs.Add(arc);
        arc.LightGround(map, 0);
    }

    public override void MapComponentTick()
    {
        if (disabledWeapons.Count > 0 && Find.TickManager.TicksGame % 60 == 0)
        {
            var expired = new List<Thing>();
            foreach (var entry in disabledWeapons)
                if (entry.Key.Map != map || entry.Value <= Find.TickManager.TicksGame) expired.Add(entry.Key);
            foreach (var target in expired) disabledWeapons.Remove(target);
        }
        for (int i = arcs.Count - 1; i >= 0; i--)
        {
            int age = Find.TickManager.TicksGame - arcs[i].Tick;
            arcs[i].LightGround(map, age);
            if (age >= (arcs[i].Charged ? ThunderWave.Duration : Duration)) arcs.RemoveAt(i);
        }
    }

    public override void MapComponentUpdate()
    {
        if (arcs.Count == 0 || Find.CurrentMap != map) return;
        int tick = Find.TickManager.TicksGame;
        foreach (var arc in arcs)
        {
            int age = tick - arc.Tick;
            float intensity = arc.Intensity(age);
            if (arc.Charged) TeslaGraphics.Storm(arc.Start, arc.End, age);
            if (intensity > 0f) TeslaGraphics.Discharge(arc.Start, arc.End, arc.Main, age, intensity);
        }
    }
}

[StaticConstructorOnStartup]
internal static class TeslaGraphics
{
    private const string Effects = "Things/Projectile/Predator/PlasmaLance";
    private static readonly Material Beam = MaterialPool.MatFrom(Effects + "Trail", ShaderDatabase.TransparentPostLight);
    private static readonly Material Glow = MaterialPool.MatFrom(Effects + "Aura", ShaderDatabase.TransparentPostLight);
    private static readonly Material Spark = MaterialPool.MatFrom(Effects + "Impact", ShaderDatabase.TransparentPostLight);
    private static readonly Material Lightning = MatLoader.LoadMat("Weather/LightningBolt");
    // Center of the chrome sphere at (383, 536.64) in the 736 px turret sprite.
    internal static readonly Vector3 SphereOffset = new Vector3(15f, 0, -168.64f) / 128f;
    private static readonly MaterialPropertyBlock Tint = new();
    // Keep the convergence point visible on the pawn, below its status overlays.
    private static readonly float Height = AltitudeLayer.PawnUnused.AltitudeFor();

    // Measured on the 736px turret. Transform from the actual VF draw plane,
    // including hull motion and diagonal modes, instead of the vehicle cell.
    private static Vector3 Pixel(PreRenderResults plane, float offsetX, float y) =>
        plane.position + plane.quaternion * (new Vector3(offsetX, 0, 368f - y) / 128f);

    internal static void Sphere(PreRenderResults plane, float fraction, bool charging, float dissipation)
    {
        var center = plane.position + plane.quaternion * SphereOffset;
        float strength = charging ? .92f : .15f + .42f * fraction;
        if (fraction > 0f) Halo(center, 1.1f + .6f * fraction, new Color(.26f, .79f, 1f, strength));
        if (dissipation > 0f)
        {
            Halo(center, 2.1f - .65f * dissipation, new Color(.25f, .92f, 1f, .85f * dissipation));
            Draw(Spark, center, plane.quaternion, 1.2f, 1.2f, new Color(.84f, 1f, 1f, dissipation * dissipation));
        }
        float arcs = Mathf.Max(charging ? .8f : 0f, dissipation);
        if (arcs > 0f) SurfaceArcs(center, Find.TickManager.TicksGame, arcs);
    }

    internal static void Capture(Vector3 center, Mesh mesh, float offset, int age, float brightness)
    {
        var root = center;
        root.x -= offset;
        root.y = AltitudeLayer.Weather.AltitudeFor();
        Graphics.DrawMesh(mesh, root, Quaternion.identity, FadedMaterialPool.FadedVersionOf(Lightning, brightness), 0);
        Halo(center, 3.5f, new Color(.49f, .86f, 1f, brightness));
        Draw(Spark, center, Quaternion.identity, 2f, 2f, new Color(.9f, .99f, 1f, brightness));
        SurfaceArcs(center, age, brightness);
    }

    private static void SurfaceArcs(Vector3 center, int tick, float fade)
    {
        for (int i = 0; i < 3; i++)
        {
            float angle = i * 120f + tick % 60 * 6f;
            var a = center + (Vector3.forward * .39f).RotatedBy(angle);
            var b = center + (Vector3.forward * .39f).RotatedBy(angle + 100f);
            Bolt(a, b, tick / 2 + i * 503, false, 0, fade);
        }
    }

    internal static void Focus(PreRenderResults plane, Vector3 target, float progress, bool storm)
    {
        float focus = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / .4f));
        float ramp = Mathf.Clamp01(progress * 8f);
        float wave = Mathf.InverseLerp(.4f, 1f, progress);
        var side = plane.quaternion * Vector3.right;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var source = Pixel(plane, sign * 36f, 47f);
            var end = target + side * (sign * .84f * (1f - focus));
            Line(source, end, .15f, new Color(.08f, .52f, 1f, .5f * ramp));
            Line(source, end, .045f, new Color(.53f, .98f, 1f, .97f * ramp));
            Halo(source, .54f, new Color(.18f, .94f, 1f, ramp));
            Halo(end, .43f, new Color(.39f, .95f, 1f, .8f * ramp));
        }

        if (wave <= 0f) return;
        // Use the same moving front for the eleven bands and the lens on the sprite.
        const int bands = 11;
        const float firstBandY = 203.5f, pitch = 14.8f, lensY = 45f;
        float front = wave * (bands + 1);
        for (int i = 0; i < bands; i++)
        {
            float distance = front - i;
            float strength = Mathf.Clamp01(1f + distance) * Mathf.Clamp01(1f - distance * .28f);
            if (strength <= 0f) continue;
            var center = Pixel(plane, 0, firstBandY - pitch * i);
            Halo(center, storm ? 1.12f : .88f, new Color(.05f, .88f, 1f, strength * (storm ? 1f : .84f)));
            Line(center - side * .166f, center + side * .166f, storm ? .12f : .092f, new Color(.88f, 1f, 1f, strength));
        }

        const float lensAt = (firstBandY - lensY) / pitch;
        if (front <= lensAt) return;
        float light = Mathf.SmoothStep(0f, 1f, (front - lensAt) * 2f);
        var lens = Pixel(plane, 0, lensY);
        Halo(lens, .45f + .76f * light, new Color(.13f, .73f, 1f, light));
        Line(lens - side * .054f, lens + side * .054f, .09f, new Color(.48f, .94f, 1f, light));
    }

    internal static void Storm(Vector3 muzzle, Vector3 impact, int age)
    {
        float radius = ThunderWave.Radius(age);
        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20, ThunderWave.Duration, age));
        float diameter = 2f * radius;
        var tint = new Color(1f, 1f, 1f, fade);
        Draw(ThunderWave.Dome, impact + Vector3.forward * (radius * .16f), Quaternion.identity,
            diameter, diameter * 1.16f, tint);
        Draw(ThunderWave.Ring, impact, Quaternion.Euler(0f, age * .65f, 0f), diameter, diameter, tint);

        float power = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12, 29, age));
        if (power <= 0f) return;
        Halo(impact, 4.6f, new Color(.53f, .84f, 1f, power));
        var delta = (impact - muzzle).Yto0();
        if (delta.sqrMagnitude < .00001f) return;
        var rotation = Quaternion.LookRotation(delta);
        Draw(ThunderWave.Column, (muzzle + impact) * .5f, rotation,
            3.2f, delta.magnitude, new Color(1f, 1f, 1f, power));

        // The arcs travel in the beam's local frame. Their phase freezes on pause.
        for (int i = 0; i < 4; i++)
        {
            float progress = (age + i * 6) % 24 / 24f;
            float strength = Mathf.Sin(progress * Mathf.PI) * power;
            var center = muzzle + delta * progress;
            float width = Mathf.Min(radius, 1.6f + .5f * Mathf.Sin(i + age * .3f));
            Vector3 previous = default;
            for (int j = 0; j <= 7; j++)
            {
                float angle = i * 2f + age * .29f + j * .59f;
                var point = center + rotation * new Vector3(Mathf.Cos(angle) * width, 0f, Mathf.Sin(angle) * .46f + (j - 3.5f) * .08f);
                if (j > 0) Bolt(previous, point, age / 2 * 503 + i * 31 + j, false, 0, strength);
                previous = point;
            }
        }
    }

    internal static void Discharge(Vector3 start, Vector3 end, bool main, int age, float fade)
    {
        if (main)
        {
            Line(start, end, .86f, new Color(.45f, .81f, 1f, .52f * fade));
            Line(start, end, .18f, new Color(.91f, .99f, 1f, .97f * fade));
            Halo(start, 1.9f, new Color(.72f, .94f, 1f, fade));
        }
        int seed = (int)(end.x * 31 + end.z * 67) + age / 2 * 503;
        int count = main ? 4 : 1;
        for (int strand = 0; strand < count; strand++)
            Bolt(start, end, seed + strand * 131, main, strand, fade);
        Halo(end, main ? 2.8f : 1.4f, new Color(.65f, .9f, 1f, .92f * fade));
        float size = (main ? 2.35f : 1.25f) * (.8f + age * .045f);
        Draw(Spark, end, Quaternion.Euler(0f, seed % 50, 0f), size, size, new Color(.96f, 1f, 1f, fade));
    }

    private static void Bolt(Vector3 start, Vector3 end, int seed, bool main, int strand, float fade)
    {
        var delta = (end - start).Yto0();
        float length = delta.magnitude;
        if (length < .02f) return;
        var side = new Vector3(delta.z, 0f, -delta.x) / length;
        int steps = Mathf.Clamp(Mathf.CeilToInt(length * 2.4f), 4, 84);
        var previous = start;
        float spread = Mathf.Min(main ? .4f : .24f, length * .12f);
        float width = main && strand == 0 ? .14f : .078f;
        for (int i = 1; i <= steps; i++)
        {
            // Local integer noise is stable on pause and never consumes Verse.Rand.
            seed = unchecked(seed * 1664525 + 1013904223);
            float t = i / (float)steps;
            float jitter = ((seed >> 16) / 32768f) * .56f;
            float bend = main ? Mathf.Sin(12f * t + strand * 1.57f) * .58f : 0f;
            var next = i == steps ? end : start + delta * t +
                side * (spread * (jitter + bend) * Mathf.Clamp01(6f * Mathf.Min(t, 1f - t)));
            Line(previous, next, width * 3.4f, new Color(.53f, .84f, 1f, .66f * fade));
            Line(previous, next, width, new Color(.98f, 1f, 1f, fade));
            previous = next;
        }
    }

    private static void Line(Vector3 start, Vector3 end, float width, Color tint)
    {
        var delta = (end - start).Yto0();
        if (delta.sqrMagnitude < .00001f) return;
        Draw(Beam, (start + end) * .5f, Quaternion.LookRotation(delta), width, delta.magnitude + .024f, tint);
    }

    private static void Halo(Vector3 at, float size, Color tint) => Draw(Glow, at, Quaternion.identity, size, size, tint);

    private static void Draw(Material mat, Vector3 at, Quaternion rotation, float width, float length, Color tint)
    {
        at.y = Height;
        Tint.SetColor(ShaderPropertyIDs.Color, tint);
        var matrix = Matrix4x4.TRS(at, rotation, new Vector3(width, 1f, length));
        Graphics.DrawMesh(MeshPool.plane10, matrix, mat, 0, null, 0, Tint);
    }
}
