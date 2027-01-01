using static Parsek.Tests.LoopRules.Owner;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.MatrixRow;

namespace Parsek.Tests.LoopRules
{
    public partial class ForgedMatrixTests
    {
        // The flights of ForgedFlights.StationFirst.cs. A route that delivers to the first station alone ends there.
        private static readonly MatrixRow[] StationFirstRows =
        {
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-ground-same-station").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-station-mun-ground-same-station").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-ground-same-station-and-another").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-ground-same-station-and-another").Gap(S5Stay, Wait(2030)),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-station-low-orbit-same-station-kerbin-station").Gap(S5Stay, Wait(3632)),
            Row(Situations.PlanetToOwnMoon, Route, "mun-station-low-orbit-same-station-kerbin-station").Gap(S5Stay, Wait(3632)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-station-mun-station-low-orbit-same-station").Gap(S5Stay, Wait(3617)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-station-mun-station-low-orbit-same-station").Gap(S5Stay, Wait(1898)),
            Row(Situations.PlanetToOwnMoon, Loop, "docked-kerbin-station-mun-station-same-station-and-another").Gap(S5Stay, Wait(2975)),
            Row(Situations.PlanetToOwnMoon, Route, "docked-kerbin-station-mun-station-same-station-and-another").Gap(S5Stay, Wait(2975)),
            Row(Situations.PlanetToOwnMoon, Loop, "docked-tilted-kerbin-station-mun-station-same-station-and-another").Gap(S5Stay, Wait(3495)),
            Row(Situations.PlanetToOwnMoon, Route, "docked-tilted-kerbin-station-mun-station-same-station-and-another").Gap(S5Stay, Wait(3495)),
            Row(Situations.PlanetToOwnMoon, Loop, "kerbin-ground-two-tilted-stations-mun-station").Gap(S5Stay, Wait(2817)),
            Row(Situations.PlanetToOwnMoon, Route, "kerbin-ground-two-tilted-stations-mun-station").Gap(S5Stay, Wait(2817)),
            Row(Situations.PlanetToOwnMoon, Loop, "low-orbit-kerbin-station-mun-ground-same-station-and-another").Meets(),
            Row(Situations.StationToStation, Route, "low-orbit-kerbin-station-mun-ground-same-station-and-another").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-station-duna-ground-and-back").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-station-duna-ground-and-back").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-station-duna-ground-kerbin-second-station").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-station-duna-ground-kerbin-second-station").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-stations-back").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-stations-back").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-stations-ground").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-stations-ground").Meets(),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-near-stations").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-near-stations").Gap(S5Stay, Wait(600)),
            Row(Situations.StationToStation, Loop, "kerbin-two-stations-ground").Meets(),
            Row(Situations.StationToStation, Route, "kerbin-two-stations-ground").Meets(),
            Row(Situations.NextStation, Loop, "kerbin-two-stations-base").Gap(BaseStay, Wait(600)),
            Row(Situations.NextStation, Route, "kerbin-two-stations-base").Gap(S5Stay, Wait(600)),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-two-stations-base").Gap(S5Stay, Wait(13700)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-two-stations-base").Meets(),
            Row(Situations.NextStation, Loop, "kerbin-two-stations-ground-station").Gap(S5Stay, Wait(983)),
            Row(Situations.NextStation, Route, "kerbin-two-stations-ground-station").Gap(S5Stay, Wait(983)),
            Row(Situations.GroundToStation, Loop, "kerbin-ground-station-ground-station").Gap(S5Stay, Wait(3097)),
            Row(Situations.GroundToStation, Route, "kerbin-ground-station-ground-station").Gap(S5Stay, Wait(3016)),
        };
    }
}
