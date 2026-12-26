using System.Runtime.CompilerServices;

// Native verification lives in a separate, explicitly installed test assembly.
// Production has no reference to it and no test dispatch in its tick methods.
[assembly: InternalsVisibleTo("RoadMovie.RaritiesForTheRoad.Verification")]
[assembly: InternalsVisibleTo("RoadMovie.Verification")]
