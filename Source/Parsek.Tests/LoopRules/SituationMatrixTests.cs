using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>One flight held to the rules as a loop or a route, and the rules it is known not to meet yet.</summary>
    internal sealed class MatrixRow
    {
        internal string Situation, Mode, Name;
        internal Func<LoopWorld, LoopFlight> Load;
        /// <summary>The plan step or todo id that will meet each rule the flight breaks today. Empty: it meets them all.</summary>
        internal readonly Dictionary<LoopRule, string> Gaps = new Dictionary<LoopRule, string>();

        internal const string And = " + ";

        internal string Key => Situation + " " + Mode + " " + Name;
        internal MatrixRow Meets() => this;
        /// <summary>A rule with two causes names both owners in two calls.</summary>
        internal MatrixRow Gap(string owner, params LoopRule[] rules)
        {
            foreach (LoopRule r in rules)
                Gaps[r] = Gaps.TryGetValue(r, out string first) ? first + And + owner : owner;
            return this;
        }
    }

    /// <summary>
    /// The rules file, one row per flight: every situation it names, as a loop and, where the flight can be one, as a
    /// supply route, played five launches long through <see cref="RuleAudit"/>. A row states exactly the rules the game
    /// still breaks, each with the plan step (<c>docs/dev/plans/plan-one-launch-planner.md</c>) or todo that owns it, so
    /// it fails when a rule breaks that was met and when a gap closes: then the gap is taken out of the row.
    /// </summary>
    [Collection("Sequential")]
    public class SituationMatrixTests : IDisposable
    {
        internal const string Loop = "loop", Route = "route";

        // Steps of plan-one-launch-planner.md.
        private const string S2 = "step 2", S5Waits = "step 5.1", S5Moon = "step 5.3", S5Stay = "step 5.6", S5Ground = "step 5.7",
            S5Real = "step 5.2", S6 = "step 6", S7 = "step 7";
        // Entries of docs/dev/todo-and-known-bugs.md.
        private const string ArrivalTurn = "REAIM-LANDING-ARRIVAL-TURN";
        // A flight that is in space before it meets Station A, and one that goes on from a Station B timed alone.
        private const string LoopStations = "LOOPS-FOLLOW-STATIONS";
        // Found here, in no list yet. A ship is drawn beside a live station as long as it was recorded beside it, and then on
        // its own recorded path, with a step of as far as the station is from its recorded place: only an approach is blended.
        private const string Leaving = Unfiled + "leaving a station ends in a step";
        // Back at the station it started from, the ship is drawn beside where that station's phase at the undock puts it, but
        // the undock itself had changed the station's orbit.
        private const string Return = Unfiled + "the return to Station A reads its phase at the undock";

        private const LoopRule EdgeJump = LoopRule.EdgeJump, EdgeWait = LoopRule.EdgeWait, Wait = LoopRule.Wait, Dock = LoopRule.Dock,
            Seen = LoopRule.Seen, Parts = LoopRule.Parts, Jump = LoopRule.Jump;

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
            Row(Situations.GroundToStation, Loop, "depot-route-recorded").Gap(S5Ground, Dock),
            Row(Situations.GroundToStation, Loop, "bdock-recorded").Gap(S5Ground, Dock),
            Row(Situations.GroundToStation, Loop, "station-direct-recorded").Gap(LoopStations, Dock, Jump),
            Row(Situations.GroundToStation, Loop, "station-phasing-recorded").Gap(LoopStations, Dock, Jump),
            Row(Situations.GroundToStation, Loop, "station-stay-recorded").Gap(LoopStations, Dock, Jump),
            Row(Situations.GroundToStation, Loop, "station-trio-recorded").Gap(LoopStations, Dock, Jump),
            Row(Situations.GroundToStation, Loop, "rover-route-recorded").Gap(S7, Wait),
            Row(Situations.GroundToStation, Loop, "rover-relay-recorded").Gap(S7, Wait),
            Row(Situations.GroundToStation, Loop, "rover-relay-c-recorded", "88c012a6").Gap(S7, Wait),
            Row(Situations.GroundToStation, Route, "depot-route-recorded").Gap(S5Ground, Dock, Parts),
            Row(Situations.GroundToStation, Route, "bdock-recorded").Gap(S5Ground, Dock, Parts),
            Row(Situations.GroundToStation, Route, "bdock-second-dock-recorded").Gap(S5Ground, Dock, Parts),
            Row(Situations.GroundToStation, Route, "depot-route-ground-stop-derived").Meets(),
            Row(Situations.GroundToStation, Route, "rover-route-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "rover-relay-recorded").Meets(),
            Row(Situations.GroundToStation, Route, "rover-relay-c-recorded").Meets(),
            FromStation(Situations.StationToStation, "station-direct-recorded", "e6c11e6c").Gap(Leaving, Jump),
            FromStation(Situations.StationToStation, "station-phasing-recorded", "4c24a4fd").Meets(),
            FromStation(Situations.NextStation, "station-trio-recorded", "677db2f6").Gap(LoopStations, Dock, Jump),
            Row(Situations.StationToStation, Route, "station-direct-recorded").Gap(Leaving, Jump),
            Row(Situations.StationToStation, Route, "station-phasing-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-origin-redock-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-redock-transfer-recorded").Meets(),
            Row(Situations.StationToStation, Route, "bdock-station-flown-recorded").Meets(),
            Row(Situations.NextStation, Route, "station-stay-recorded").Gap(S5Stay, Wait).Gap(Return, Jump).Gap(Leaving, Jump),
            Row(Situations.NextStation, Route, "station-trio-recorded").Gap(S5Stay, Wait).Gap(Leaving, Jump),
            Row(Situations.OrbitToLanding, Loop, "air-circuit-recorded").Meets(),
            Row(Situations.OrbitToLanding, Loop, "kerbin-splashdown-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-landing-recorded").Gap(S5Moon, EdgeJump, Jump),
            Row(Situations.PlanetToOwnMoon, Loop, "mun-orbit-recorded").Gap(S5Moon, EdgeJump),
            Row(Situations.PlanetToOwnMoon, Loop, "interbody-route-recorded", "02382fcd").Gap(S5Moon, EdgeJump).Gap(S2, Dock),
            Row(Situations.PlanetToOwnMoon, Route, "interbody-route-recorded", "02382fcd").Gap(S5Moon, EdgeJump, Dock, Parts),
            Row(Situations.PlanetToOwnMoon, Loop, "ike-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "laythe-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "tylo-orbit-recorded").Meets(),
            Row(Situations.PlanetToOwnMoon, Loop, "jool-return-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "minmus-orbit-recorded").Gap(S5Moon, EdgeJump),
            Row(Situations.PlanetToTiltedMoon, Loop, "gilly-orbit-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "bop-orbit-recorded").Meets(),
            Row(Situations.PlanetToTiltedMoon, Loop, "pol-orbit-recorded").Gap(S5Moon, EdgeJump),
            Row(Situations.MoonToMoon, Loop, "mun-minmus-recorded").Gap(S7, EdgeJump),
            Row(Situations.MoonToMoon, Loop, "minmus-mun-recorded").Gap(S7, EdgeJump),
            Row(Situations.MoonToMoon, Loop, "laythe-tylo-recorded").Meets(),
            Row(Situations.MoonToMoon, Loop, "tylo-bop-recorded").Gap(S7, EdgeJump),
            Row(Situations.MoonToMoon, Loop, "vall-tylo-recorded").Gap(S7, EdgeJump),
            Row(Situations.MoonToMoon, Loop, "vall-transfer-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "mun-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-kpark-duna-recorded").Meets(),
            Row(Situations.MoonToPlanet, Loop, "minmus-ground-duna-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-direct-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "moho-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "dres-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "eeloo-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "jool-orbit-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "kerbin-return-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-direct-landing-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-long-park-landing-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "duna-aerocapture-recorded").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "eve3-landing-stock").Meets(),
            Row(Situations.PlanetToPlanet, Loop, "moho2-landing-stock").Gap(S5Waits, EdgeWait, EdgeJump),
            Row(Situations.PlanetToPlanet, Loop, "duna-park-recorded").Gap(ArrivalTurn, EdgeJump).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToPlanet, Loop, "duna3-landing-stock").Gap(ArrivalTurn, EdgeJump).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToPlanet, Loop, "duna-one-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToPlanet, Loop, "interbody-route-recorded", "3daf0cff").Gap(S5Real, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToPlanet, Route, "interbody-route-recorded", "3daf0cff").Gap(S5Real, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "duna-ike-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-laythe-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-vall-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-tylo-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-bop-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-pol-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PlanetToFarMoon, Loop, "jool-laythe-bop-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S7, EdgeJump),
            Row(Situations.PlanetToFarMoon, Loop, "jool-tour-recorded").Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
            Row(Situations.PastAMoon, Loop, "eve-orbit-recorded").Gap(S6, EdgeJump),
            Row(Situations.PastAMoon, Loop, "eve-gilly-recorded").Gap(S6, EdgeJump).Gap(ArrivalTurn, EdgeJump, Seen).Gap(S5Waits, EdgeWait),
        };

        internal static IEnumerable<MatrixRow> AllRows => Rows;

        public static IEnumerable<object[]> Keys => AllRows.Select(r => new object[] { r.Key });

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public SituationMatrixTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [MemberData(nameof(Keys))]
        public void AFlight_BreaksOnlyTheRulesItsRowNames(string key)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            LoopFlight f = row.Load(world);
            Assert.True(f.Refusal == null, key + ": " + f.Refusal);
            AuditResult audit = RuleAudit.Run(f);
            Assert.Equal(5, audit.Launches.Count);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            foreach (RuleBreak b in broken)
                output.WriteLine(b.ToString());
            Assert.Equal(row.Situation, Situations.Of(f, audit));
            string Said(IEnumerable<LoopRule> rules) => string.Join(", ", rules.OrderBy(r => r));
            Assert.True(Said(row.Gaps.Keys) == Said(broken.Select(b => b.Rule)),
                key + ": the row names [" + Said(row.Gaps.Keys) + "], the game breaks [" + Said(broken.Select(b => b.Rule)) + "]\n"
                + string.Join("\n", broken) + "\n" + audit.Table());
        }

        // catches: a section added to, dropped from or renamed in the rules file with no row to hold the game to it.
        [Fact]
        public void EverySituationOfTheRulesFile_HasItsId()
        {
            string[] headings = RulesSections().ToArray();
            Assert.Equal(headings.OrderBy(h => h, StringComparer.Ordinal), Situations.All.OrderBy(h => h, StringComparer.Ordinal));
            Assert.All(AllRows, r => Assert.Contains(r.Situation, Situations.All));
        }

        private static string DocsDev => Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "docs", "dev");

        private static IEnumerable<string> RulesSections()
            => File.ReadAllLines(Path.Combine(DocsDev, "route-and-loop-rules.md"))
                .Select(l => Regex.Match(l, @"^##\s+\d+\.\s+`([a-z-]+)`")).Where(m => m.Success).Select(m => m.Groups[1].Value);

        // catches: a gap whose owner was closed or never written down.
        [Fact]
        public void EveryGap_NamesAnOpenTodoOrAStepOfThePlan()
        {
            string todo = File.ReadAllText(Path.Combine(DocsDev, "todo-and-known-bugs.md"));
            foreach (string owner in AllRows.SelectMany(r => r.Gaps.Values).SelectMany(g => g.Split(new[] { MatrixRow.And }, StringSplitOptions.None)).Distinct())
                Assert.True(Regex.IsMatch(owner, @"^step [2-8](\.[1-8])?$") || owner.StartsWith(Unfiled, StringComparison.Ordinal)
                    || Regex.IsMatch(todo, @"^## " + Regex.Escape(owner) + ":", RegexOptions.Multiline), owner);
        }

        /// <summary>A break nobody has written down yet: its row carries the finding.</summary>
        internal const string Unfiled = "unfiled: ";
    }
}
