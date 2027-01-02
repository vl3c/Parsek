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
            Row(Situations.PlanetToPlanet, Route, "kerbin-mun-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-direct-mun-ground-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-direct-mun-ground-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-ground-duna-landing").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-ground-duna-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-orbit-duna-orbit").Gap(EdgeWaits, Wait(4641600)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-orbit-duna-orbit").Refused("MissingRouteProof"),
            Row(Situations.StationToPlanet, Loop, "kerbin-mun-station-duna-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-station-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-minmus-station-duna-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-station-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-minmus-orbit-station-duna-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-orbit-station-duna-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-ground-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-minmus-base-duna-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-minmus-base-duna-station").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-mun-ground-duna-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-mun-ground-duna-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "duna-ground-ike-ground-kerbin-orbit").Gap(EdgeWaits, EdgeJump(1.01)),
            Row(Situations.PlanetToPlanet, Route, "duna-ground-ike-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-minmus-ground-duna-orbit").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-station-minmus-ground-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-two-stations-duna-orbit").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-two-stations-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-two-stations-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-two-stations-duna-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-two-stations-on-one-orbit-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-two-stations-on-one-orbit-duna-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-mun-station-duna-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-station-duna-orbit").Gap(S5Stay, Wait(1898)),
            Row(Situations.StationToPlanet, Loop, "kerbin-tilted-station-mun-station-second-station-duna-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-tilted-station-mun-station-second-station-duna-orbit").Gap(S5Stay, Wait(3385)),
            Row(Situations.LongWait, Loop, "kerbin-station-mun-station-eve-station").Meets(),
            Row(Situations.LongWait, Route, "kerbin-station-mun-station-eve-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-stretched-duna-station-second-duna-station").Gap(S5Stay, Wait(520460)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-stretched-duna-station-second-duna-station").Gap(S5Stay, Wait(520460)),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-dres-station-tilted-dres-station").Gap(S5Stay, Wait(395328)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-dres-station-tilted-dres-station").Gap(S5Stay, Wait(395328)),
            Row(Situations.StationToPlanet, Loop, "kerbin-stretched-mun-station-stretched-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-stretched-mun-station-stretched-duna-station").Gap(S5Stay, Wait(3319)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-minmus-station-duna-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-station-minmus-station-duna-orbit").Gap(S5Stay, Wait(3142)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-minmus-base-duna-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-minmus-base-duna-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-mun-station-mun-ground-duna-orbit").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-station-mun-ground-duna-orbit").Meets(),
            Row(Situations.StationToPlanet, Loop, "kerbin-mun-backward-station-mun-ground-duna-orbit").Gap(EdgeWaits, Ground(91116), Jump(91104)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-backward-station-mun-ground-duna-orbit").Meets(),
        };
    }
}
