using RimWorld;
using RoadMovie.Lighting;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimTankSprites;

public sealed class InterceptorFlight : Thing
{
    internal static ThingDef Definition => DefDatabase<ThingDef>.GetNamed("RM_PerunInterceptor");
    private static readonly SoundDef ImpactSound = DefDatabase<SoundDef>.GetNamed("RM_PerunAirburst");
    private static readonly FleckDef ExhaustSmoke = DefDatabase<FleckDef>.GetNamed("RM_PerunTrail");
    private static readonly FleckDef Spark = DefDatabase<FleckDef>.GetNamed("RM_PerunSpark");
    private static readonly FleckDef Debris = DefDatabase<FleckDef>.GetNamed("RM_PerunDebris");
    private static readonly FleckDef Fireball = DefDatabase<FleckDef>.GetNamed("BlastFlame");
    private static readonly Material ExhaustFlame = MaterialPool.MatFrom(
        "Things/Projectile/Perun/InterceptorJet", ShaderDatabase.TransparentPostLight);

    private static readonly Material QuadTracer = MaterialPool.MatFrom(
        "Things/Projectile/Tracer30mm", ShaderDatabase.TransparentPostLight);

    private bool tracer;
    private ThingDef tracerArt;
    private bool hit;
    private int damage;
    private Thing target;
    private Faction launchFaction;
    private Vector3 origin;
    private Vector3 previous;
    private Vector3 current;
    private int age;
    private int duration;

    public override Vector3 DrawPos => current;

    private Vector3 Heading => (current == previous
        ? target is { Spawned: true } ? InterceptorTargets.Position(target) - current : Vector3.forward
        : current - previous).Yto0().normalized;

    // The 52 px body on a 256 px texture starts at the 11 px cap width (128 px/cell).
    private float Scale => Mathf.SmoothStep(.43f, 1f, age / 3f);

    private Vector3 Nozzle(Vector3 center, Vector3 heading) => center - heading * (def.graphicData.drawSize.y * .40f * Scale);

    internal bool Tracks(Thing thing) => target == thing;

    internal void Launch(Vector3 muzzle, Thing threat, Faction owner, bool isTracer, int chance, ThingDef art)
    {
        tracer = isTracer;
        tracerArt = art;
        hit = Rand.Chance(chance / 100f);
        damage = tracer ? 16 : Rand.RangeInclusive(25, 35);
        target = threat;
        launchFaction = owner;
        origin = previous = current = muzzle.WithY(def.Altitude);
        float distance = (InterceptorTargets.Position(target) - origin).Yto0().magnitude;
        duration = tracer ? Mathf.Clamp(Mathf.CeilToInt(distance / 8f), 2, 4) :
            Mathf.Clamp(Mathf.CeilToInt(distance / 2f), 4, 16);
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        if (tracerArt != null) map.GetComponent<TracerLights>().Track(this);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        if (tracerArt != null) Map.GetComponent<TracerLights>().Untrack(this);
        base.DeSpawn(mode);
    }

    protected override void Tick()
    {
        var map = Map;
        if (!InterceptorTargets.TryTrack(target, map, launchFaction, out var position))
        {
            Destroy();
            return;
        }

        previous = current;
        current = Vector3.Lerp(origin, position.WithY(def.Altitude), ++age / (float)duration);
        if (!tracer) Trail(map);
        if (age < duration) return;

        if (!hit)
        {
            Destroy();
            return;
        }
        InterceptorTargets.Intercept(target, map, current.ToIntVec3(), damage);
        using (Rand.Block(thingIDNumber))
        {
            if (tracer) FleckMaker.Static(current, map, FleckDefOf.ExplosionFlash, .55f);
            else Airburst(map);
        }
        Destroy();
    }

    private void Trail(Map map)
    {
        using var random = Rand.Block(thingIDNumber ^ age);
        var heading = Heading;
        var tail = Nozzle(current, heading) - heading * (.65f * Scale);
        var start = age == 1 ? origin : previous - heading * (1.15f * Scale);
        int count = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(start, tail) / .38f), 1, 8);
        for (int i = 0; i < count; i++)
        {
            var point = Vector3.Lerp(start, tail, (i + .5f) / count);
            var puff = FleckMaker.GetDataStatic(point, map, ExhaustSmoke, Rand.Range(.98f, 1.35f) * Scale);
            puff.rotation = Rand.Range(0f, 360f);
            puff.rotationRate = Rand.Range(-35f, 35f);
            puff.velocityAngle = Rand.Range(0f, 360f);
            puff.velocitySpeed = Rand.Range(.08f, .42f);
            map.flecks.CreateFleck(puff);
        }
    }

    private void Airburst(Map map)
    {
        // Cosmetic only. Target resolution has already applied the single hit.
        ImpactSound.PlayOneShot(new TargetInfo(current.ToIntVec3(), map));
        FleckMaker.Static(current, map, FleckDefOf.ExplosionFlash, 5.2f);
        var flame = FleckMaker.GetDataStatic(current, map, Fireball, 4.1f);
        flame.rotation = Rand.Range(0f, 360f);
        map.flecks.CreateFleck(flame);
        for (int i = 0; i < 24; i++)
        {
            float angle = i * 15f + Rand.Range(-6f, 6f);
            bool ember = i % 3 != 0;
            var direction = Vector3.forward.RotatedBy(angle);
            var point = current + direction * Rand.Range(.3f, .95f);
            var fragment = FleckMaker.GetDataStatic(point, map, ember ? Spark : Debris,
                ember ? Rand.Range(.9f, 1.8f) : Rand.Range(.3f, .65f));
            fragment.rotation = fragment.velocityAngle = angle;
            fragment.rotationRate = ember ? 0f : Rand.Range(-540f, 540f);
            fragment.velocitySpeed = Rand.Range(7f, 15f);
            map.flecks.CreateFleck(fragment);
            if (ember) continue;
            var cloud = FleckMaker.GetDataStatic(point, map, ExhaustSmoke, Rand.Range(1.2f, 2f));
            cloud.rotation = cloud.velocityAngle = angle;
            cloud.velocitySpeed = Rand.Range(.8f, 2.4f);
            map.flecks.CreateFleck(cloud);
        }
    }

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        var heading = Heading;
        var rotation = Quaternion.AngleAxis(heading.AngleFlat(), Vector3.up);
        if (tracer)
        {
            var dimensions = tracerArt?.graphicData?.drawSize ?? new Vector2(.7f, 2.6f);
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(drawLoc, rotation, new Vector3(dimensions.x, 1f, dimensions.y)),
                tracerArt?.DrawMatSingle ?? QuadTracer, 0);
            return;
        }
        if (age > 0)
        {
            var nozzle = Nozzle(drawLoc, heading).WithY(drawLoc.y - .002f);
            float length = Scale * (2.55f + .24f * Mathf.Sin(age * 2.1f + thingIDNumber));
            Graphics.DrawMesh(MeshPool.plane10,
                Matrix4x4.TRS(nozzle - heading * (length * .465f), rotation, new Vector3(.94f * Scale, 1f, length)),
                ExhaustFlame, 0);
        }
        var size = def.graphicData.drawSize * Scale;
        Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(drawLoc, rotation, new Vector3(size.x, 1f, size.y)),
            Graphic.MatSingle, 0);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref target, "target");
        Scribe_References.Look(ref launchFaction, "launchFaction");
        Scribe_Values.Look(ref tracer, "tracer");
        Scribe_Values.Look(ref hit, "hit");
        Scribe_Values.Look(ref damage, "damage");
        Scribe_Values.Look(ref origin, "origin");
        Scribe_Values.Look(ref previous, "previous");
        Scribe_Values.Look(ref current, "current");
        Scribe_Values.Look(ref age, "age");
        Scribe_Values.Look(ref duration, "duration");
        Scribe_Defs.Look(ref tracerArt, "tracerArt");
    }
}
