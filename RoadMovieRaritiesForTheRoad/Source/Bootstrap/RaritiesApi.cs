using RoadMovie.Integrations;
using RoadMovie.Lighting;
using Vehicles;
using Verse;

namespace RoadMovie;

// The optional traffic adapter binds these methods once. Signatures use only VF and Verse types.
public static class RaritiesApi
{
    public static bool SetLowBeams(VehiclePawn vehicle, bool? enabled)
    {
        if (vehicle?.GetComp<VehicleRoadLights>() is not { } lights) return false;
        lights.SetTrafficLowBeams(enabled);
        return true;
    }

    public static string ControlFault(VehiclePawn vehicle) => PlcControl.Offline(vehicle) ? PlcControl.OfflineReason : null;
    public static bool IsController(VehicleComponent part) => part?.props?.key == PlcControl.ComponentKey;
    public static bool ClearsObstacle(VehicleDef vehicle, ThingDef obstacle) => HoverDrive.ClearsObstacle(vehicle, obstacle);
    public static float OnboardCargo(VehiclePawn vehicle) => FifthWheel.OnboardCargo(vehicle);
    public static AcceptanceReport MountedLoad(VehiclePawn vehicle) => FifthWheel.MountedLoad(vehicle);
}
