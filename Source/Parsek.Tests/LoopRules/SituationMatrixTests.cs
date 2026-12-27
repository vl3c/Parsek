using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;
using static Parsek.Tests.LoopRules.MatrixRow;
using static Parsek.Tests.LoopRules.Off;
using static Parsek.Tests.LoopRules.Owner;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The rules file, one row per flight: every situation it names, as a loop and, where the flight can be one, as a
    /// supply route, played five launches long through <see cref="RuleAudit"/>. A row states exactly the rules the game
    /// still breaks, each with how far off it is and the plan step (<c>docs/dev/plans/plan-one-launch-planner.md</c>) or todo
    /// that owns it, so it fails when a rule breaks that was met, when a gap grows and when it closes: then the gap is taken
    /// out of the row. The made-up flights are in <see cref="ForgedMatrixTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class SituationMatrixTests : MatrixTests
    {
        private static MatrixRow Row(string situation, string mode, string fixture, string tree = null) => new MatrixRow
        {
            Situation = situation, Mode = mode, Name = fixture + (tree == null ? "" : "/" + tree),
            Load = w =>
            {
                LoopFlight f = LoopFlight.Fixture(w, fixture, tree);
                return mode == Route ? f.AsRoute() : f.Loop();
            },
        };

        /// <summary>A loop that starts at Station A's undock: the player took that station's own row out of it.</summary>
        private static MatrixRow FromStation(string situation, string fixture, string stationHead) => new MatrixRow
        {
            Situation = situation, Mode = Loop, Name = fixture + " from Station A",
            Load = w =>
            {
                LoopFlight f = LoopFlight.Fixture(w, fixture);
                MissionVesselRow station = MissionVesselRowBuilder.Build(
                    MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree)))
                    .Single(r => r.OwnerHeadId.StartsWith(stationHead, StringComparison.Ordinal));
                return f.Loop(m => MissionVesselRowBuilder.ApplyVesselInclusion(station, false, m.ExcludedIntervalKeys));
            },
        };

        private static readonly MatrixRow[] Rows =
        {
            Row(Situations.GroundToStation, Loop, "depot-route-recorded").Meets(),
            Row(Situations.GroundToStation, Loop, "bdock-recorded").Meets(),
            Row(Situations.GroundToStation, Loop, "station-direct-recorded").Gap(LeavesB, Dock(600), Jump(600)),
            Row(Situations.GroundToStation, Loop, "station-phasing-recorded").Gap(LeavesB, Dock(456), Jump(457)),
            Row(Situations.GroundToStation, Loop, "station-stay-recorded").Gap(S5Stay, Wait(9800)),
            Row(Situations.GroundToStation, Loop, "station-trio-recorded").Gap(LeavesB, Dock(229), Jump(229)).Gap(S5Stay, Wait(5890)),
            Row(Situations.GroundToStation, Loop, "rover-relay-recorded").Gap(S5Laps, Wait(62.5)),
            Row(Situations.GroundToStation, Loop, "rover-relay-c-recorded", "88c012a6").Gap(S5Laps, Wait(61.2)),
            Row(Situations.GroundToStation, Loop, "miner-launch-recorded").Gap(S5Laps, Wait(21)),
            Row(Situations.GroundToStation, Route, "depot-route-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "bdock-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "bdock-second-dock-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "depot-route-ground-stop-derived").Meets(),
            Row(Situations.GroundToStation, Route, "rover-route-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "rover-relay-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "rover-relay-c-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "miner-launch-recorded").Meets(),
            Row(Situations.StationToStation, Route, "station-direct-recorded").Meets(),
            FromStation(Situations.StationToStation, "station-direct-recorded", "e6c11e6c").Gap(LeavesB, Dock(600), Jump(600)),
            FromStation(Situations.StationToStation, "station-phasing-recorded", "4c24a4fd").Gap(LeavesB, Dock(456), Jump(457)),
            FromStation(Situations.NextStation, "station-trio-recorded", "677db2f6").Gap(LeavesB, Dock(229), Jump(229)).Gap(S5Stay, Wait(5890)),
            Row(Situations.StationToStation, Route, "station-phasing-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-origin-redock-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-redock-transfer-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-station-flown-recorded").Meets(),
            Row(Situations.OrbitToLanding, Loop, "air-circuit-recorded").Meets(),
            Row(Situations.OrbitToLanding, Loop, "kerbin-splashdown-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-landing-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "interbody-route-recorded", "02382fcd").Meets(),
            Row(Situations.PlanetToOwnMoon, Route, "interbody-route-recorded", "02382fcd").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "ike-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "laythe-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "tylo-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "jool-return-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "mun-minmus-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "minmus-mun-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "laythe-tylo-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "tylo-bop-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "vall-tylo-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "vall-transfer-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-direct-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "dres-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-slow-trip-recorded").Meets(), // 1.6 turns round the Sun
            Row(Situations.PlanetToPlanet, Loop, "jool-fast-trip-recorded").Meets(), // an open path round the Sun
            Row(Situations.PlanetToPlanet, Loop, "eeloo-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "jool-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-direct-landing-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-long-park-landing-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-aerocapture-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "eve3-landing-stock").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "interbody-route-recorded", "3daf0cff").Meets(),
            Row(Situations.PlanetToPlanet, Route, "interbody-route-recorded", "3daf0cff").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-two-stations-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Route, "duna-two-stations-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-station-landing-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Route, "duna-station-landing-recorded").Meets(), // ends at the station
            Row(Situations.PlanetToPlanet, Route, "duna-station-ike-recorded").Meets(), // the route ends at the station
            Row(Situations.MoonToPlanet, Loop, "mun-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-kpark-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-ground-duna-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "duna-ike-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "duna-station-ike-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "ike-station-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Route, "ike-station-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-laythe-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-vall-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-tylo-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-bop-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-pol-recorded").Meets(),
            Row(Situations.PlanetToFarMoon, Loop, "jool-laythe-bop-recorded").Gap(ArrivalTurn, EdgeJump(1.41)),
            Row(Situations.PlanetToFarMoon, Loop, "jool-tour-recorded").Gap(ArrivalTurn, EdgeJump(1.25)),
            Row(Situations.PastAMoon, Loop, "eve-orbit-recorded").Meets(),
            Row(Situations.PastAMoon, Loop, "eve-gilly-recorded").Gap(S6, EdgeJump(8.62)).Gap(ArrivalTurn, EdgeJump(8.62), EdgeWait(3.72e5)),
            Row(Situations.BurnRoundTheSun, Loop, "moho-orbit-recorded").Meets(),
            Row(Situations.BurnRoundTheSun, Loop, "kerbin-return-recorded").Meets(),
            Row(Situations.BurnRoundTheSun, Loop, "moho2-landing-stock").Meets(),
            Row(Situations.BurnRoundTheSun, Loop, "duna-park-recorded").Meets(),
            Row(Situations.FitsNoRule, Loop, "duna3-landing-stock").Gap(ArrivalTurn, EdgeJump(4.58)).Gap(S6, EdgeJump(4.58)).Gap(S5Waits, EdgeWait(60000)),
            Row(Situations.FitsNoRule, Loop, "duna-one-recorded").Gap(ArrivalTurn, EdgeJump(1.12)).Gap(S5Waits, EdgeWait(56700)),
            Row(Situations.FitsNoRule, Loop, "sun-orbit-dres-recorded").Meets(), // starts round the Sun, so it leaves once per Dres year
            Row(Situations.LongWait, Loop, "rover-route-recorded").Gap(S5Laps, Wait(80.8)),
            Row(Situations.LongWait, Route, "station-stay-recorded").Gap(S5Stay, Wait(1970)),
            Row(Situations.LongWait, Route, "station-trio-recorded").Gap(S5Stay, Wait(1970)),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-orbit-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-dock-ship-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-station-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Route, "minmus-station-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "gilly-orbit-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "bop-orbit-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "pol-orbit-recorded").Gap(S5Moon, EdgeJump(0.0263)),
        };

        internal static IEnumerable<MatrixRow> AllRows => Rows;

        private static readonly RowChecks Held = new RowChecks(() => AllRows, () => LoopWorld.Stock(), null,
            RowCheck.Rules, RowCheck.Drawn, RowCheck.Marker, RowCheck.NoOrbitLeft);

        public static IEnumerable<object[]> Keys => Held.Keys(RowCheck.Rules);
        public static IEnumerable<object[]> DrawnKeys => Held.Keys(RowCheck.Drawn);
        public static IEnumerable<object[]> MarkerKeys => Held.Keys(RowCheck.Marker);

        public SituationMatrixTests(ITestOutputHelper output) : base(output) { }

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

        // catches: a section added to, dropped from or renamed in the rules file with no row to hold the game to it.
        [Fact]
        public void EverySituationOfTheRulesFile_HasItsIdAndARow()
        {
            string[] headings = RulesSections().ToArray();
            Assert.Equal(headings.OrderBy(h => h, StringComparer.Ordinal), Situations.All.OrderBy(h => h, StringComparer.Ordinal));
            Assert.Equal(headings.OrderBy(h => h, StringComparer.Ordinal),
                AllRows.Concat(ForgedMatrixTests.AllRows).Where(r => r.Refusal == null).Select(r => r.Situation).Distinct().OrderBy(x => x, StringComparer.Ordinal));
        }

        private static IEnumerable<string> RulesSections()
            => File.ReadAllLines(Path.Combine(DocsDev, "route-and-loop-rules.md"))
                .Select(l => Regex.Match(l, @"^##\s+\d+\.\s+`([a-z-]+)`")).Where(m => m.Success).Select(m => m.Groups[1].Value);

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan() => CheckOwners(AllRows);
    }
}
