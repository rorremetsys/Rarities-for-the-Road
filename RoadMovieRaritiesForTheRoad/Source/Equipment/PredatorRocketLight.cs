using RimWorld;
using UnityEngine;
using Verse;

namespace RoadMovie;

public sealed class PredatorRocketLight : CompGlower
{
    private PredatorRocket rocket;
    private IntVec3 launchCell;
    private float brightness = 1f;

    public override ColorInt GlowColor => Props.glowColor * brightness;
    public override float GlowRadius => Props.glowRadius * Mathf.Lerp(.55f, 1f, Mathf.Sqrt(brightness));

    internal void Follow(PredatorRocket source)
    {
        rocket = source;
        launchCell = source.Launcher.Position;
    }

    public override void CompTick()
    {
        base.CompTick();
        if (rocket?.Spawned != true || rocket.Map != parent.Map)
        {
            parent.Destroy();
            return;
        }
        var timer = parent.GetComp<CompDestroyAfterDelay>();
        int age = Find.TickManager.TicksGame - timer.spawnTick;
        if (age <= 0 || age % 3 != 0 || timer.TicksLeft <= 0) return;

        // At ignition the exhaust still lights the lip. As it leaves the tube,
        // its projection moves across the ground and the rising flame lights less of it.
        float phase = age / (float)timer.Props.delayTicks;
        float height = rocket.DistancePastMuzzle * Mathf.Sin(40f * Mathf.Deg2Rad);
        brightness = Mathf.SmoothStep(1f, 0f, phase) / (1f + .1f * height);
        // The light grid uses whole cells. Crossing into the launcher's center
        // cell would brighten its hull again even though the source is fading.
        IntVec3 ground = rocket.ExhaustGroundPosition.ToIntVec3();
        if (ground.DistanceToSquared(launchCell) >= parent.Position.DistanceToSquared(launchCell)) parent.Position = ground;
        ForceRegister(parent.Map);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_References.Look(ref rocket, "predatorLightRocket");
        Scribe_Values.Look(ref launchCell, "predatorIlluminatedHull");
        Scribe_Values.Look(ref brightness, "predatorLightBrightness", 1f);
    }
}
