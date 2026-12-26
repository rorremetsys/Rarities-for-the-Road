using HarmonyLib;
using UnityEngine;
using Verse;

namespace RoadMovie;

public sealed class RaritiesMod : Mod
{
    internal const string PackageId = "Korvet.RoadMovie.RaritiesForTheRoad";
    internal static RaritiesSettings Settings { get; private set; }

    public RaritiesMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<RaritiesSettings>();
        if (!ModsConfig.IsActive("Korvet.RoadMovie")) Rarities.VehicleWorldGridShutdown.Register();
        new Harmony(PackageId).PatchAll(typeof(RaritiesMod).Assembly);
        LongEventHandler.ExecuteWhenFinished(() => Log.Message($"[Rarities] {content.Name} {content.ModMetaData.ModVersion} loaded."));
    }

    public override string SettingsCategory() => "Road Movie: Rarities for the Road";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var listing = new Listing_Standard();
        listing.Begin(inRect);
        listing.CheckboxLabeled("RM_FullVehicleDiagonals".Translate(), ref Settings.UseFullVehicleDiagonals, "RM_FullVehicleDiagonalsDesc".Translate());
        listing.End();
    }
}

public sealed class RaritiesSettings : ModSettings
{
    internal bool UseFullVehicleDiagonals = true;
    internal static bool FullDiagonals => RaritiesMod.Settings?.UseFullVehicleDiagonals != false;

    public override void ExposeData() =>
        Scribe_Values.Look(ref UseFullVehicleDiagonals, "useFullVehicleDiagonals", true);
}
