using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;
using Verse.Sound;

namespace RimTankSprites;

// Only the natural strike makers of the two Core thunderstorms use this class.
// Forced locations, abilities, cloud flashes and Tesla arcs keep their own paths.
public sealed class TeslaLightning : WeatherEvent_LightningStrike
{
    private const float CaptureChance = .25f;
    private Mesh bolt;
    private Vector3 impact;
    private float rootOffset;
    private bool fired;

    public TeslaLightning(Map map) : base(map) { }

    public override void FireEvent()
    {
        if (fired) return;
        fired = true;
        List<PerunHousing> candidates = null;
        foreach (var pawn in map.mapPawns.AllPawnsSpawned)
        {
            if (pawn is not VehiclePawn { CompVehicleTurrets: { } turrets }) continue;
            foreach (var mount in turrets.Turrets)
                if (mount is PerunHousing tesla && tesla.CanAbsorb(map))
                    (candidates ??= []).Add(tesla);
        }
        // One roll per strike even when the colony has several tanks.
        if (candidates == null || !Rand.Chance(CaptureChance))
        {
            base.FireEvent();
            return;
        }

        var receiver = candidates.RandomElement();
        impact = receiver.SpherePosition;
        receiver.Absorb();
        bolt = LightningBoltMeshPool.RandomBoltMesh;
        // RimWorld's procedural mesh can start slightly off its origin.
        var vertices = bolt.vertices;
        rootOffset = (vertices[0].x + vertices[1].x) * .5f;
        SoundDefOf.Thunder_OffMap.PlayOneShotOnCamera(map);
        SoundDefOf.Thunder_OnMap.PlayOneShot(SoundInfo.InMap(new TargetInfo(impact.ToIntVec3(), map)));
        FleckMaker.ThrowLightningGlow(impact, map, 2.2f);
        FleckMaker.ThrowMicroSparks(impact, map);
    }

    public override void WeatherEventDraw()
    {
        if (bolt == null) base.WeatherEventDraw();
        else TeslaGraphics.Capture(impact, bolt, rootOffset, age, LightningBrightness);
    }
}
