using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The rules file held to the bodies of Outer Planets Mod: the flights of <see cref="OuterPlanetsFlights"/>, each as a loop
    /// and as a supply route, the way <see cref="ForgedMatrixTests"/> holds the stock ones. A gap with an owner of
    /// <see cref="Owner"/> is one that stock flights have too; the owners below are the ones only these bodies show.
    /// </summary>
    [Collection("Sequential")]
    public class OuterPlanetsMatrixTests : MatrixTests
    {
        // ReaimClassifier.MoonLaunch declines "a moon of a moon" and MissionPeriodicity says UnsupportedCrossParent, so the
        // launches follow each other without waiting for anything.
        private const string FromMoonOfMoon = Unfiled + "a flight that leaves a moon of a moon is not timed";
        // The arrival hold waits until Wal is in place ("config-hold engage dest=Urlum participants=Wal"), and nothing until Tal is.
        private const string ToMoonOfMoon = Unfiled + "a flight to a moon of a moon waits for the outer moon only";
        // Slate's approach height is 81 km. The same flight into an orbit at 100 km does not jump: there the burn has no place.
        private const string LowBurn = Unfiled + "a burn under the approach height is drawn over the ground when the arrival is turned";
        // The ladder takes a launch that meets the station within a tolerance (rung 2, 42 s early of 67 allowed), and the ship is
        // gone when the station gets there. A stock station pair can do the same; its first five launches do not.
        private const string EndsBeforeItsDock = Unfiled + "a route to a station can end up to a minute before its dock";
        // MoonLaunchTiming refuses it as it refuses Ike: moon-orbit-not-round.
        private const string TektoOval = Unfiled + "a launch from Tekto is not turned, because Tekto's orbit is not round";

        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, OuterPlanetsFlights.Make(w, name), mode == Route),
        };

        private static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "tal-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "tal-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "hale-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "hale-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToStation, Loop, "slate-ground-station").Gap(S2, Dock(32500), Jump(32500)),
            Row(Situations.GroundToStation, Route, "slate-ground-station").Refused("UndockedStartOrigin"),
            Row(Situations.GroundToStation, Loop, "tekto-ground-station-tilted").Gap(GoneAtDock, Parts(660), Seen(10)),
            Row(Situations.GroundToStation, Route, "tekto-ground-station-tilted").Refused("UndockedStartOrigin"),
            Row(Situations.StationToStation, Loop, "tekto-two-stations").Gap(S2, Dock(1.36e6), Jump(1.36e6)),
            Row(Situations.StationToStation, Route, "tekto-two-stations").Gap(EndsBeforeItsDock, Dock(1100), Parts(42)),
            Row(Situations.StationToStation, Loop, "tal-two-stations").Gap(S2, Dock(1.34e5), Jump(1.34e5)),
            Row(Situations.StationToStation, Route, "tal-two-stations").Meets(),
            Row(Situations.NextStation, Loop, "thatmo-three-stations").Gap(S2, Dock(1.34e6), Jump(1.27e6)),
            Row(Situations.NextStation, Route, "thatmo-three-stations").Gap(S5Stay, Wait(5570)).Gap(Leaving, Jump(21500)),
            Row(Situations.OrbitToLanding, Loop, "tekto-orbit-landing").Meets(),
            Row(Situations.OrbitToLanding, Route, "tekto-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "plock-tilted-orbit-landing").Gap(S5Laps, Wait(2.56e5)),
            Row(Situations.OrbitToLanding, Route, "plock-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "karen-ground-to-ground").Meets(),
            Row(Situations.OrbitToLanding, Route, "karen-ground-to-ground").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "plock-karen-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "plock-karen-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "hale-ovok-eeloo").Gap(S7, EdgeJump(506), Jump(96300)),
            Row(Situations.MoonToMoon, Route, "hale-ovok-eeloo").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "slate-station-tekto-station").Gap(S7, Dock(7.84e5), EdgeJump(19.5), Jump(1.23e6)),
            Row(Situations.MoonToMoon, Route, "slate-station-tekto-station").Gap(S7, Dock(107), EdgeJump(6.62), Rare(83.2), Parts(30.4), Jump(1.01e6)),
            Row(Situations.MoonToMoon, Loop, "eeloo-ground-slate-landing").Gap(S7, EdgeJump(0.0189), Jump(2510)),
            Row(Situations.MoonToMoon, Route, "eeloo-ground-slate-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "polta-priax").Meets(),
            Row(Situations.MoonToMoon, Route, "polta-priax").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "tal-ground-polta-landing").Gap(FromMoonOfMoon, EdgeJump(42.1), Seen(3), Jump(4.86e5)),
            Row(Situations.MoonToMoon, Route, "tal-ground-polta-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-sarnus-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-sarnus-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-plock-landing").Gap(S5Waits, EdgeWait(1.01e5)).Gap(S7, Rare(67.3)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-plock-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-plock-direct-landing").Gap(S5Waits, EdgeWait(74800)).Gap(S7, Rare(66.3)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-plock-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-urlum-station").Gap(S5Real, EdgeJump(1.13), Seen(15)).Gap(S5Waits, EdgeWait(7970)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-urlum-station").Gap(S5Real, EdgeJump(1.13), Seen(20)).Gap(S5Waits, EdgeWait(7970)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-sarnus-station").Gap(S5Real, EdgeJump(1.26), Seen(15), Jump(1.35e7)),
            Row(Situations.StationToPlanet, Route, "kerbin-station-sarnus-station").Gap(S5Real, EdgeJump(1.26), Seen(20), Jump(1.57e6)),
            Row(Situations.MoonToPlanet, Loop, "tekto-ground-kerbin-orbit").Gap(TektoOval, EdgeJump(1), Seen(5)),
            Row(Situations.MoonToPlanet, Route, "tekto-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "tal-ground-kerbin-orbit").Gap(FromMoonOfMoon, EdgeJump(306), Jump(51900)),
            Row(Situations.MoonToPlanet, Route, "tal-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tekto-direct-landing").Gap(ArrivalTurn, EdgeJump(1.23), Seen(5)).Gap(S5Waits, EdgeWait(5.32e5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tekto-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-eeloo-orbit").Gap(ArrivalTurn, EdgeJump(1.13), Seen(5)).Gap(S5Waits, EdgeWait(40200)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-eeloo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-slate-station").Gap(S5Real, Jump(1.21e6)).Gap(ArrivalTurn, EdgeJump(8.85), Seen(15)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-slate-station").Gap(ArrivalTurn, EdgeJump(8.85), Seen(20)),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-sarnus-orbit-hale").Gap(ArrivalTurn, EdgeJump(1.22), Seen(15)).Gap(S5Waits, EdgeWait(23100)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-sarnus-orbit-hale").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tal-landing").Gap(ToMoonOfMoon, EdgeJump(43.3), Jump(45100)).Gap(ArrivalTurn, EdgeJump(43.3), Seen(10))
                .Gap(S5Waits, EdgeWait(7.74e5)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tal-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-thatmo-orbit").Gap(ArrivalTurn, EdgeJump(1.16), Seen(5)).Gap(S5Waits, EdgeWait(2.73e5)).Gap(S7, Rare(29.2)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-thatmo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-karen-orbit").Gap(ArrivalTurn, EdgeJump(1), Seen(5)).Gap(S5Waits, EdgeWait(28000)).Gap(S7, Rare(67.3)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-karen-orbit").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "sarnus-past-tekto-urlum").Gap(S6, EdgeJump(15.1)).Gap(S7, Rare(43.2)),
            Row(Situations.PastAMoon, Route, "sarnus-past-tekto-urlum").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "urlum-past-wal-kerbin").Gap(ArrivalTurn, EdgeJump(1.17), Seen(5)).Gap(S5Waits, EdgeWait(38100)),
            Row(Situations.PastAMoon, Route, "urlum-past-wal-kerbin").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-sarnus-burn-round-the-sun").Gap(SplitAtSunBurn, EdgeJump(320), Jump(1.36e6)),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-sarnus-burn-round-the-sun").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-jool-sarnus").Gap(S6, EdgeJump(323), Jump(1.36e6)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-jool-sarnus").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tekto-slate").Gap(S6, EdgeJump(22.5)).Gap(ArrivalTurn, Seen(5)).Gap(LowBurn, Jump(1.23e6)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tekto-slate").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-sarnus-moon-and-back").Gap(S6, EdgeJump(323), Jump(8.82e5)).Gap(ArrivalTurn, Seen(5)).Gap(S5Waits, EdgeWait(1.87e5)),
            Row(Situations.FitsNoRule, Route, "kerbin-sarnus-moon-and-back").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "slate-station-long-stay").Gap(S2, Dock(2.17e6), Jump(2.26e6)).Gap(S5Stay, Wait(2.16e5)),
            Row(Situations.LongWait, Route, "slate-station-long-stay").Gap(LowStation, Dock(2.28e6), Jump(1.24e6)).Gap(S5Stay, Wait(2.16e5)),
            Row(Situations.PlanetToTiltedMoon, Loop, "wal-tal-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "wal-tal-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "wal-station-tal-station").Gap(S5Moon, Dock(81700), Jump(8.98e5)),
            Row(Situations.PlanetToTiltedMoon, Route, "wal-station-tal-station").Gap(S5Moon, EdgeJump(0.783), Jump(8.99e5)),
            Row(Situations.PlanetToTiltedMoon, Loop, "tal-ground-wal-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "tal-ground-wal-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "neidon-thatmo-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "neidon-thatmo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "neidon-nissee-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "neidon-nissee-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "sarnus-tekto-landing").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "sarnus-tekto-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "sarnus-ovok-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "sarnus-ovok-orbit").Refused("MissingRouteProof"),
        };

        public static IEnumerable<object[]> Keys => Rows.Select(r => new object[] { r.Key });

        public OuterPlanetsMatrixTests(ITestOutputHelper output) : base(output, () => OuterPlanetsTable.World()) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Check(Rows.Single(r => r.Key == key));

        // catches: a flight that no row holds to the rules, or one held under a section it was not made for.
        [Fact]
        public void EveryFlight_HasARowAsALoopAndAsARoute() => CheckCovers(OuterPlanetsFlights.All, Rows);

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(Rows);

        // catches: a section that can occur at these bodies and has no flight there.
        [Fact]
        public void EverySituation_HasARow() => Assert.Empty(Situations.All.Except(Rows.Select(r => r.Situation)));
    }
}
