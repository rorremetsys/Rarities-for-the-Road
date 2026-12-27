using RimWorld;
using UnityEngine;
using Verse;

namespace RoadMovie;

[DefOf]
internal static class PredatorRocketEffects
{
    public static FleckDef RM_PredatorRocketSmoke;
    public static FleckDef RM_PredatorRocketExhaust;
    public static FleckDef RM_PredatorLaunchSmoke;
    public static FleckDef RM_PredatorLaunchFlame;
    public static ThingDef RM_PredatorMuzzleLight;
    public static SoundDef RocketswarmLauncher_Fire;

    static PredatorRocketEffects() => DefOfHelper.EnsureInitializedInCtor(typeof(PredatorRocketEffects));
}

public class PredatorRocket : Projectile_Explosive
{
    // The rendered mesh occupies 1.33277 units on a 1.55-unit square canvas.
    private const float BodyFraction = 1.33277f / 1.55f;
    private const float BoostFraction = .03f;
    private const int ClipSteps = 64;
    private static readonly Mesh[] NoseMeshes = new Mesh[ClipSteps];
    internal Vector3 TubeAxis;

    // Ground travel can leave the view while the rocket is still visible
    // on its curved flight path. Keep the body, exhaust and light in sync.
    public override int UpdateRateTicks => 1;

    private float BodyLength => def.graphicData.drawSize.y * BodyFraction;
    private float Range => (destination - origin).MagnitudeHorizontal();
    private float Travel
    {
        get
        {
            float t = DistanceCoveredFraction;
            float distance = t < BoostFraction ? t * t / (2f * BoostFraction) : t - BoostFraction / 2f;
            return distance / (1f - BoostFraction / 2f);
        }
    }

    internal bool ClearOfTube => Travel * Range >= BodyLength;
    internal float DistancePastMuzzle => Mathf.Max(0, Travel * Range - BodyLength);
    internal Vector3 ExhaustGroundPosition => origin + (destination - origin).Yto0().normalized
        * (DistancePastMuzzle * Mathf.Cos(40f * Mathf.Deg2Rad));
    public override Vector3 ExactPosition => Vector3.Lerp(origin, destination, Travel).WithY(def.Altitude);

    // Keep the round on the projected bore until the tail clears the lip. The
    // following curve shares that tangent and reaches the native impact cell.
    private void Pose(out Vector3 nose, out Vector3 heading, out float stretch)
    {
        float range = Range;
        float travel = Travel * range;
        float straight = Mathf.Min(BodyLength, range * .4f);
        Vector3 bore = TubeAxis;
        if (travel <= straight || range <= .001f)
        {
            nose = origin + bore * travel;
            heading = bore.normalized;
            stretch = bore.magnitude;
        }
        else
        {
            float remaining = range - straight;
            float t = (travel - straight) / remaining;
            Vector3 start = origin + bore * straight;
            Vector3 first = start + bore * (remaining / 3f);
            Vector3 last = Vector3.Lerp(start, destination, 2f / 3f) + Vector3.forward * Mathf.Min(range * .30f, 13f);
            Vector3 a = Vector3.Lerp(start, first, t);
            Vector3 b = Vector3.Lerp(first, last, t);
            Vector3 c = Vector3.Lerp(last, destination, t);
            Vector3 left = Vector3.Lerp(a, b, t);
            Vector3 right = Vector3.Lerp(b, c, t);
            nose = Vector3.Lerp(left, right, t);
            heading = (right - left).normalized;
            stretch = Mathf.Lerp(bore.magnitude, 1f, (travel - straight) / BodyLength);
        }
        nose.y = def.Altitude;
    }

    public override Vector3 DrawPos
    {
        get { Pose(out var nose, out var heading, out var scale); return nose - heading * (BodyLength * scale / 2f); }
    }

    public override Quaternion ExactRotation
    {
        get { Pose(out _, out var heading, out _); return Quaternion.LookRotation(heading); }
    }

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        Pose(out _, out var heading, out float stretch);
        var size = def.graphicData.drawSize;
        var mesh = MeshPool.plane10;
        if (!ClearOfTube)
        {
            float exposed = (1f - BodyFraction) / 2f + Travel * Range / size.y;
            int strip = Mathf.Clamp(Mathf.RoundToInt(exposed * ClipSteps), 1, ClipSteps - 1);
            mesh = NoseMeshes[strip] ??= ClipFromTail(strip / (float)ClipSteps);
        }
        var transform = Matrix4x4.TRS(drawLoc, Quaternion.LookRotation(heading), new Vector3(size.x, 1, size.y * stretch));
        Graphics.DrawMesh(mesh, transform, DrawMat, 0);
        Comps_PostDraw();
    }

    private static Mesh ClipFromTail(float fraction)
    {
        float back = .5f - fraction;
        float uv = 1f - fraction;
        var mesh = new Mesh
        {
            vertices = new[] { new Vector3(-.5f, 0, back), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, back) },
            uv = new[] { new Vector2(0, uv), Vector2.up, Vector2.one, new Vector2(1, uv) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 }
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
        ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
    {
        base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
        var light = GenSpawn.Spawn(PredatorRocketEffects.RM_PredatorMuzzleLight, origin.ToIntVec3(), Map);
        light.TryGetComp<PredatorRocketLight>().Follow(this);
        FleckMaker.ThrowMicroSparks(origin, Map);
        ThrowLaunchPlume(16);
    }

    private void ThrowLaunchPlume(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 direction = (-TubeAxis.normalized).RotatedBy(Rand.Range(-72f, 72f));
            Vector3 start = origin + direction * Rand.Range(.05f, .7f);
            var smoke = FleckMaker.GetDataStatic(start, Map, PredatorRocketEffects.RM_PredatorLaunchSmoke, Rand.Range(2.2f, 3.7f));
            smoke.rotation = Rand.Range(0f, 360f);
            smoke.rotationRate = Rand.Range(-45f, 45f);
            smoke.velocityAngle = direction.AngleFlat();
            smoke.velocitySpeed = Rand.Range(2.3f, 4.8f);
            Map.flecks.CreateFleck(smoke);
            if (i % 2 != 0) continue;
            var flame = FleckMaker.GetDataStatic(start, Map, PredatorRocketEffects.RM_PredatorLaunchFlame, Rand.Range(1.35f, 2.5f));
            flame.rotation = smoke.rotation;
            flame.velocityAngle = smoke.velocityAngle;
            flame.velocitySpeed = Rand.Range(2f, 5.5f);
            Map.flecks.CreateFleck(flame);
        }
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;
        if (!ClearOfTube && this.IsHashIntervalTick(3)) ThrowLaunchPlume(3);
        Pose(out var nose, out var heading, out float stretch);
        Vector3 nozzle = ClearOfTube ? nose - heading * (BodyLength * stretch) : origin;
        var exhaust = FleckMaker.GetDataStatic(nozzle, Map, PredatorRocketEffects.RM_PredatorRocketExhaust, 1.5f);
        Map.flecks.CreateFleck(exhaust);
        if (Rand.Chance(.6f))
        {
            var smoke = FleckMaker.GetDataStatic(nozzle, Map, PredatorRocketEffects.RM_PredatorRocketSmoke, 2f);
            smoke.rotation = Rand.Range(0f, 360f);
            Map.flecks.CreateFleck(smoke);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref TubeAxis, "predatorTubeAxis", Vector3.forward);
    }
}
