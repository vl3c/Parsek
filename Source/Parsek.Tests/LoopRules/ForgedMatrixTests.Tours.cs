using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    public partial class ForgedMatrixTests
    {
        // The flights of ForgedFlights.Tours.cs. None delivers cargo, so none is a route.
        private static readonly MatrixRow[] TourRows =
        {
            Row(Situations.MoonToMoon, Loop, "minmus-ground-mun-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "minmus-ground-mun-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "kerbin-mun-minmus-orbit").Meets(),
            Row(Situations.MoonToMoon, Route, "kerbin-mun-minmus-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "kerbin-orbit-minmus-mun-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "kerbin-orbit-minmus-mun-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "kerbin-mun-minmus-landings-and-home").Meets(),
            Row(Situations.MoonToMoon, Route, "kerbin-mun-minmus-landings-and-home").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "mun-minmus-mun-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "mun-minmus-mun-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "jool-laythe-tylo-bop-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "jool-laythe-tylo-bop-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "laythe-ground-vall-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "laythe-ground-vall-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "laythe-pol-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "laythe-pol-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "bop-pol-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "bop-pol-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "pol-ground-tylo-orbit").Meets(),
            Row(Situations.MoonToMoon, Route, "pol-ground-tylo-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "tylo-vall-laythe-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "tylo-vall-laythe-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tylo-laythe-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tylo-laythe-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-jool-laythe-vall-orbits").Gap(ArrivalTurn, EdgeJump(1.33)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-jool-laythe-vall-orbits").Refused("MissingRouteProof"),
            // A lap of Bop does not fit between two launches: they are aimed at no moon (LOOP-MOON-TOUR-DRIFTS).
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-bop-tylo-landing").Gap(S7, EdgeJump(204), Seen(20), Jump(8.91e5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-bop-tylo-landing").Refused("MissingRouteProof"),
        };
    }
}
