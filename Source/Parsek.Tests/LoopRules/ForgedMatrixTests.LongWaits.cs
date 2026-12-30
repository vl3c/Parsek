using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    public partial class ForgedMatrixTests
    {
        // The flights of ForgedFlights.LongWaits.cs. The laps before the landing at Kerbin are flown as recorded.
        private static readonly MatrixRow[] LongWaitRows =
        {
            Row(Situations.LongWait, Loop, "kerbin-long-low-orbit-landing").Meets(),
            Row(Situations.LongWait, Route, "kerbin-long-low-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-long-low-orbit-station").Meets(),
            Row(Situations.LongWait, Route, "kerbin-long-low-orbit-station").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-long-docked-landing").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-long-docked-landing").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-long-ground-mun").Gap(S5Laps, Wait(4030)),
            Row(Situations.LongWait, Route, "kerbin-long-ground-mun").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-orbit-landing").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-ground-and-back").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-ground-and-back").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-ground-hop").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-ground-hop").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-ground-mun-station").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-ground-mun-station").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-base-kerbin-station").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-base-kerbin-station").Meets(),
            // The player left the ship in its wait and flew it on 200 days later.
            Row(Situations.LongWait, Loop, "kerbin-long-low-orbit-station-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Route, "kerbin-long-low-orbit-station-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-long-docked-landing-left-and-flown-on").Meets(),
            Row(Situations.GroundToStation, Route, "kerbin-long-docked-landing-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-orbit-landing-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-orbit-landing-left-and-flown-on").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-ground-and-back-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-ground-and-back-left-and-flown-on").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "kerbin-mun-long-base-kerbin-station-left-and-flown-on").Meets(),
            Row(Situations.LongWait, Route, "kerbin-mun-long-base-kerbin-station-left-and-flown-on").Meets(),
            Row(Situations.FitsNoRule, Loop, "kerbin-duna-and-back-left-and-flown-on").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-duna-and-back-left-and-flown-on").Refused("MissingRouteProof"),
        };
    }
}
