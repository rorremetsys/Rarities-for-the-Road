using Vehicles;
using Verse;

namespace RoadMovie.BuggyTrailers;

// The standard VF pattern samples red alone. Its RGB shader maps the green
// mask channel to the second paint colour selected in the vehicle painter.
public sealed class PoliceLiveryPattern : PatternDef
{
    public override ShaderTypeDef ShaderTypeDef => VehicleShaderTypeDefOf.CutoutComplexRGB;
}
