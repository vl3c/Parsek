using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    public partial class ForgedMatrixTests
    {
        // The flights of ForgedFlights.EachStop.cs.
        private static readonly MatrixRow[] EachStopRows =
        {
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-two-minmus-stations").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-two-minmus-stations").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-station-ground-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-station-ground-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "kerbin-minmus-ground-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "kerbin-minmus-ground-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations-mun-ground").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations-mun-ground").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-mun-station-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-mun-station-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations-low-orbit-kerbin").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations-low-orbit-kerbin").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations-low-orbit-kerbin-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations-low-orbit-kerbin-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "kerbin-mun-minmus-mun-stations-home").Meets(),
            Row(Situations.MoonToMoon, Route, "kerbin-mun-minmus-mun-stations-home").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-mun-station-tilted-station-home").Gap(S5Stay, Wait(3393)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-mun-station-tilted-station-home").Gap(S5Stay, Wait(3393)),
            Row(Situations.MoonToMoon, Loop, "kerbin-station-minmus-ground-mun-station-home").Meets(),
            Row(Situations.MoonToMoon, Route, "kerbin-station-minmus-ground-mun-station-home").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-two-mun-stations-tilted").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-two-mun-stations-tilted").Meets(),
        };
    }
}
