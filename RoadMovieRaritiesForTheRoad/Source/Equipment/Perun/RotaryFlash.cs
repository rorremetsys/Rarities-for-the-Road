using Vehicles;
using Verse;

namespace RimTankSprites;

// The VF animation owns the light, including early removal and overlapping flashes.
public sealed class RotaryFlash : MoteCannonPlume
{
    private int? light;

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        SetLight(1f);
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;

        // Follow the bright frames, then fade before the smoke clears.
        switch (ticksActive)
        {
            case 3: SetLight(.62f); break;
            case 4: SetLight(.28f); break;
            case 5: SetLight(0f); break;
        }
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        SetLight(0f);
        base.DeSpawn(mode);
    }

    private void SetLight(float strength)
    {
        if (light is int handle) Map.glowGrid.DeregisterCustomGlower(handle);
        light = strength > 0f
            ? Map.glowGrid.RegisterCustomGlower(Position, 4.5f, new ColorInt(340, 220, 100, 0) * strength)
            : null;
    }
}
