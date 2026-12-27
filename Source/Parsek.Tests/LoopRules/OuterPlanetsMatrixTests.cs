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
        // From the fourth launch on Plock is too far out for the flown time ("degenerate transfer conic").
        private const string OvalPlanet = "LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT";

        private static MatrixRow Row(string situation, string mode, string name) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = name, Load = w => ForgedFlights.Play(w, OuterPlanetsFlights.Make(w, name), mode == Route),
        };

        internal static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToOrbit, Loop, "tal-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "tal-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToOrbit, Loop, "hale-ground-orbit").Meets(),
            Row(Situations.GroundToOrbit, Route, "hale-ground-orbit").Refused("MissingRouteProof"),
            Row(Situations.GroundToStation, Loop, "slate-ground-station").Meets(),
            Row(Situations.GroundToStation, Route, "slate-ground-station").Refused("UndockedStartOrigin"),
            Row(Situations.GroundToStation, Loop, "tekto-ground-station-tilted").Meets(),
            Row(Situations.GroundToStation, Route, "tekto-ground-station-tilted").Refused("UndockedStartOrigin"),
            Row(Situations.StationToStation, Loop, "tekto-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "tekto-two-stations").Meets(),
            Row(Situations.StationToStation, Loop, "tal-two-stations").Meets(),
            Row(Situations.StationToStation, Route, "tal-two-stations").Meets(),
            Row(Situations.NextStation, Loop, "thatmo-three-stations").Gap(S5Stay, Wait(7140)),
            Row(Situations.NextStation, Route, "thatmo-three-stations").Gap(S5Stay, Wait(5570)),
            Row(Situations.OrbitToLanding, Loop, "tekto-orbit-landing").Gap(S5Landing, Wait(7330)),
            Row(Situations.OrbitToLanding, Route, "tekto-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "plock-tilted-orbit-landing").Gap(S5Laps, Wait(2.56e5)),
            Row(Situations.OrbitToLanding, Route, "plock-tilted-orbit-landing").Refused("MissingRouteProof"),
            Row(Situations.OrbitToLanding, Loop, "karen-ground-to-ground").Meets(),
            Row(Situations.OrbitToLanding, Route, "karen-ground-to-ground").Refused("MissingRouteProof"),
            Row(Situations.PlanetToOwnMoon, Loop, "plock-karen-landing").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "plock-karen-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "hale-ovok-eeloo").Meets(),
            Row(Situations.MoonToMoon, Route, "hale-ovok-eeloo").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "slate-station-tekto-station").Meets(),
            Row(Situations.MoonToMoon, Route, "slate-station-tekto-station").Meets(),
            Row(Situations.MoonToMoon, Loop, "eeloo-ground-slate-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "eeloo-ground-slate-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "polta-priax").Meets(),
            Row(Situations.MoonToMoon, Route, "polta-priax").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "slate-ground-tekto-landing").Meets(),
            Row(Situations.MoonToMoon, Route, "slate-ground-tekto-landing").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "hale-tekto-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "hale-tekto-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "sarnus-slate-eeloo-ovok-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "sarnus-slate-eeloo-ovok-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "polta-ground-wal-orbit").Meets(),
            Row(Situations.MoonToMoon, Route, "polta-ground-wal-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "thatmo-nissee-orbits").Meets(),
            Row(Situations.MoonToMoon, Route, "thatmo-nissee-orbits").Refused("MissingRouteProof"),
            Row(Situations.MoonToMoon, Loop, "tal-ground-polta-landing").Gap(S7, EdgeJump(0.437), Jump(1700)),
            Row(Situations.MoonToMoon, Route, "tal-ground-polta-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-sarnus-orbit").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-sarnus-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "plock-ground-kerbin-orbit").Gap(OvalPlanet, EdgeJump(1750)).Gap(S7, Rare(24.1)),
            Row(Situations.PlanetToPlanet, Route, "plock-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-plock-landing").Gap(S7, Rare(67.3)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-plock-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-plock-direct-landing").Gap(S7, Rare(66.3)),
            Row(Situations.PlanetToPlanet, Route, "kerbin-plock-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-urlum-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-urlum-station").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-ground-sarnus-station").Meets(),
            Row(Situations.PlanetToPlanet, Route, "kerbin-ground-sarnus-station").Meets(),
            Row(Situations.StationToPlanet, Loop, "jool-station-sarnus-station").Gap(S5Waits, EdgeWait(11600)),
            Row(Situations.StationToPlanet, Route, "jool-station-sarnus-station").Gap(S5Waits, EdgeWait(11600)),
            Row(Situations.StationToPlanet, Loop, "kerbin-station-sarnus-station").Meets(),
            Row(Situations.StationToPlanet, Route, "kerbin-station-sarnus-station").Meets(),
            Row(Situations.MoonToPlanet, Loop, "tekto-ground-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "tekto-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "tal-ground-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "tal-ground-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.MoonToPlanet, Loop, "tal-orbit-kerbin-orbit").Meets(),
            Row(Situations.MoonToPlanet, Route, "tal-orbit-kerbin-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tekto-direct-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tekto-direct-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-eeloo-orbit").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-eeloo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-ground-slate-station").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-ground-slate-station").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-slate-tekto-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-slate-tekto-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-sarnus-orbit-hale").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-sarnus-orbit-hale").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-tal-landing").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-tal-landing").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-thatmo-orbit").Gap(S7, Rare(29.2)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-thatmo-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToFarMoon, Loop, "kerbin-karen-orbit").Gap(S7, Rare(67.3)),
            Row(Situations.PlanetToFarMoon, Route, "kerbin-karen-orbit").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "sarnus-past-tekto-urlum").Gap(S6, EdgeJump(22.5)).Gap(S7, Rare(43.2)),
            Row(Situations.PastAMoon, Route, "sarnus-past-tekto-urlum").Refused("MissingRouteProof"),
            Row(Situations.PastAMoon, Loop, "urlum-past-wal-kerbin").Gap(S6, EdgeJump(0.196)).Gap(S7, Rare(23.8)),
            Row(Situations.PastAMoon, Route, "urlum-past-wal-kerbin").Refused("MissingRouteProof"),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-sarnus-burn-round-the-sun").Meets(),
            Row(Situations.BurnRoundTheSun, Route, "kerbin-sarnus-burn-round-the-sun").Refused("MissingRouteProof"),
            // An arc of 2.2 times the flown length is taken: rule G7, the flight time near the recorded one, is only proposed.
            Row(Situations.FitsNoRule, Loop, "kerbin-past-jool-sarnus").Gap(S6, Wait(1.65e8)).Gap(S7, Rare(25.2)),
            Row(Situations.FitsNoRule, Route, "kerbin-past-jool-sarnus").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-past-tekto-slate").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-past-tekto-slate").Refused("MissingRouteProof"),
            Row(Situations.FitsNoRule, Loop, "kerbin-sarnus-moon-and-back").Meets(),
            Row(Situations.FitsNoRule, Route, "kerbin-sarnus-moon-and-back").Refused("MissingRouteProof"),
            Row(Situations.LongWait, Loop, "slate-station-long-stay").Gap(S5Stay, Wait(2.3e5)),
            Row(Situations.LongWait, Route, "slate-station-long-stay").Gap(S5Stay, Wait(6250)),
            Row(Situations.PlanetToTiltedMoon, Loop, "wal-tal-orbit").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "wal-tal-orbit").Refused("MissingRouteProof"),
            Row(Situations.PlanetToTiltedMoon, Loop, "wal-station-tal-station").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "wal-station-tal-station").Meets(),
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

        internal static IEnumerable<MatrixRow> AllRows => Rows;

        private static readonly RowChecks Held = new RowChecks(() => Rows, () => OuterPlanetsTable.World(), null,
            RowCheck.Rules, RowCheck.Drawn, RowCheck.Marker, RowCheck.NoOrbitLeft);

        public static IEnumerable<object[]> Keys => Held.Keys(RowCheck.Rules);
        public static IEnumerable<object[]> DrawnKeys => Held.Keys(RowCheck.Drawn);
        public static IEnumerable<object[]> MarkerKeys => Held.Keys(RowCheck.Marker);

        public OuterPlanetsMatrixTests(ITestOutputHelper output) : base(output, () => OuterPlanetsTable.World()) { }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key) => Hold(Held, key, RowCheck.Rules);

        [Theory]
        [MemberData(nameof(DrawnKeys))]
        public void EveryShip_IsDrawnUntilTheLaunchIsOver(string key) => Hold(Held, key, RowCheck.Drawn);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void TheMarker_StandsWithTheShip(string key) => Hold(Held, key, RowCheck.Marker);

        [Theory]
        [MemberData(nameof(MarkerKeys))]
        public void AfterAJump_TheMapDrawsNoOrbitTheShipHasLeft(string key) => Hold(Held, key, RowCheck.NoOrbitLeft);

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
