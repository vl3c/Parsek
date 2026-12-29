using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    public partial class ForgedMatrixTests
    {
        // The flights of ForgedFlights.ByWayOfAMoon.cs.
        private static readonly MatrixRow[] ByWayOfAMoonRows =
        {
            Row(Situations.PlanetToPlanet, Loop, "kerbin-mun-ground-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-direct-mun-ground-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-ground-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-orbit-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-mun-station-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-minmus-station-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-base-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-base-duna-station").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-mun-ground-duna-ground-and-back").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-minmus-ground-duna-orbit").Gap(EdgeWaits, Dock(1.6e6), EdgeJump(41.6), Jump(1e9)),
        };
    }
}
