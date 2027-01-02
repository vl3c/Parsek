using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The numbers of the Statistics and Records tabs (multiplayer R9-02): each entry is whole, and each counts what it says.</summary>
    [Collection("Sequential")]
    public class StatTableTests : IDisposable
    {
        private const string Flight = "a", Other = "b";

        private readonly List<string> log = new List<string>();
        private readonly List<PublicRecording> flights = new List<PublicRecording>();
        private readonly List<PublicMilestone> milestones = new List<PublicMilestone>();
        private readonly List<StandingFlag> flags = new List<StandingFlag>();
        private readonly List<StandingDebugCompletion> completions = new List<StandingDebugCompletion>();
        private Func<string, double> countsUntil = id => double.PositiveInfinity;

        public StatTableTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceContentTables.ResetGamesForTesting();
        }

        public void Dispose()
        {
            RaceContentTables.ResetGamesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the table

        [Fact]
        public void EveryEntry_IsWhole()
        {
            Assert.Equal(StatTable.Entries.Count, StatTable.Entries.Select(e => e.Id).Distinct().Count());
            Assert.Equal(StatTable.Entries.Count, StatTable.Entries.Select(e => e.Tab + "|" + e.Group + "|" + e.Title).Distinct().Count());
            foreach (StatEntry entry in StatTable.Entries)
            {
                Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", entry.Id);
                Assert.Same(entry, StatTable.Of(entry.RowId(entry.HasMany ? "Mun" : null)));
                Assert.True(entry.RuleNumber >= 1, entry.Id);
                Assert.InRange(entry.Title.Length, 3, 40);
                Assert.InRange(entry.Hover.Length, 20, SpaceRaceText.HoverMost);
                Assert.EndsWith(".", entry.Hover);
                Assert.DoesNotMatch(new Regex("[^ -~]"), entry.Title + entry.Hover);
                // A total is on the one tab; a record and a milestone have a date and a flight.
                Assert.Equal(entry.IsTotal, entry.Tab == StatTab.Statistics);
                Assert.Equal(entry.Tab == StatTab.Milestones, entry.Unit == StatUnit.Date);
                Assert.Equal(entry.Tab == StatTab.Milestones, entry.Best == StatBest.Least && !entry.IsARecord && !entry.IsShame);
                Assert.Equal(entry.Tab != StatTab.Milestones && entry.ForWorld == null, entry.Group != null);
                // With no facts it answers and does not fail.
                Assert.Equal(0, entry.Answer(new OwnFacts { Ships = new ShipFacts[0] }, entry.HasMany ? "Mun" : null)?.Value ?? 0);
                Assert.Empty(entry.Names?.Invoke(new OwnFacts { Ships = new ShipFacts[0] }) ?? new string[0]);
            }
        }

        /// <summary>
        /// The standings of every player hold these ids, and an older Parsek compares them. So this list only grows: a new entry is a
        /// new line, a changed rule gets a higher number, and a unit or a direction never changes (that is a new id). An entry that
        /// is taken out again keeps its line here as a comment, so that no later one gets its id.
        /// </summary>
        [Fact]
        public void TheIds_StayForGood()
        {
            Assert.Equal(new[]
            {
                "splashdown 1 Date Least",
                "supply-flight 1 Date Least",
                "one-piece-orbit 1 Date Least",
                "jetpack-orbit 1 Date Least",
                "launches 1 Count None",
                "landings 1 Count None",
                "dockings 1 Count None",
                "kerbals-outside 1 Count None",
                "ships-recovered 1 Count None",
                "ships-crashed 1 Count None",
                "time-in-flight 1 Duration None",
                "distance-driven 1 Distance None",
                "debris-in-orbit 1 Count None",
                "worlds-visited 1 Count None",
                "worlds-landed 1 Count None",
                "flags 1 Count None",
                "anomalies 1 Count None",
                "rival-flags 1 Count None",
                "fleet-space 1 Count None",
                "fleet-ground 1 Count None",
                "supply-flights 1 Count None",
                "routes 1 Count None",
                "around-by-air 1 Duration Least",
                "peak 1 Distance Most",
                "lowest 1 Distance Least",
                "dive 1 Distance Most",
                "deep-in-air 1 Distance Least",
                "fastest-landing 1 Duration Least",
                "around-by-land 1 Duration Least",
                "mun-and-back 1 Duration Least",
                "mun-and-minmus 1 Duration Least",
                "jool-5 1 Duration Least",
                "fastest-ship 1 Speed Most",
                "fastest-to-orbit 1 Duration Least",
                "fastest-docking 1 Duration Least",
                "fastest-on-wheels 1 Speed Most",
                "farthest-from-sun 1 Distance Most",
                "closest-to-sun 1 Distance Least",
                "longest-drive 1 Distance Most",
                "longest-glide 1 Distance Most",
                "rover-jump 1 Distance Most",
                "jetpack-hop 1 Distance Most",
                "longest-mission 1 Duration Most",
                "farthest-signal 1 Distance Most",
                "heaviest-in-orbit 1 Mass Most",
                "dearest-in-orbit 1 Funds Most",
                "most-parts-in-orbit 1 Count Most",
                "heaviest-to-orbit 1 Mass Most",
                "heaviest-landed 1 Mass Most",
                "lightest-trip 1 Mass Least",
                "cheapest-mun-trip 1 Funds Least",
                "most-thrust 1 Force Most",
                "most-antennas 1 Count Most",
                "solid-boosters 1 Count Most",
                "stages-home 1 Count Most",
                "formation 1 Count Most",
                "launches-at-once 1 Count Most",
                "worlds-one-trip 1 Count Most",
                "most-anomalies 1 Count Most",
                "anomalies-one-trip 1 Count Most",
                "richest-ore 1 Percent Most",
                "supply 1 Count Most",
                "most-stops 1 Count Most",
                "leanest-tanker 1 Percent Most",
                "hardest-landing 1 Speed Most",
                "closest-to-pad 1 Distance Least",
                "parachute-jump 1 Distance Most",
                "kerbals-landed 1 Count Most",
                "hottest 1 Temperature Most",
                "coldest 1 Temperature Least",
                "highest-pressure 1 Pressure Most",
                "strongest-gravity 1 Gravity Most",
                "hardest-g-force 1 GForce Most",
                "most-science-sent 1 Science Most",
                "biggest-crash 1 Count Most",
                "most-crashed 1 Count Most",
                "most-debris 1 Count Most",
            }, StatTable.Entries.Select(e => e.Id + " " + e.RuleNumber + " " + e.Unit + " " + e.Best));
        }

        [Theory]
        [InlineData("launches", "launches")]
        [InlineData("launches/Mun", null)] // an entry of no world
        [InlineData("peak", null)] // one of worlds
        [InlineData("peak/Mun", "peak")]
        [InlineData("supply/LiquidFuel", "supply")]
        [InlineData("later", null)]
        [InlineData("/Mun", null)]
        [InlineData("", null)]
        public void ARowsEntry(string rowId, string id)
        {
            Assert.Equal(id, StatTable.Of(rowId)?.Id);
            Assert.False(StatTable.IsNoNews(rowId));
        }

        // ------------------------------------------------------------------ what each counts

        [Fact]
        public void Nothing_IsNone_AndNoRecord()
        {
            Assert.Equal("landings=0 dockings=0 kerbals-outside=0 ships-recovered=0 ships-crashed=0 time-in-flight=0 distance-driven=0 debris-in-orbit=0 worlds-visited=0"
                + " worlds-landed=0 rival-flags=0 fleet-space=0 fleet-ground=0 supply-flights=0", Numbers(Ask().Rows.Where(r => StatTable.Of(r.Id).ReadsShips)));
            Assert.Equal("launches=0 flags=0 anomalies=0 routes=0", Numbers(Ask().Rows.Where(r => !StatTable.Of(r.Id).ReadsShips)));
        }

        [Fact]
        public void Launches()
        {
            Fly("a", 100, "LaunchPad");
            Fly("b", 200, "Runway");
            // A flight that goes on from another one begins at no site, and a date that cannot be shown is none.
            Fly("c", 300, null);
            Fly("d", -1, "LaunchPad");
            Assert.Equal("2", Number("launches"));
            // The one is flown with a part that does not count, and the other one is from after a save mark.
            countsUntil = id => id == "a" ? double.NegativeInfinity : 200;
            Assert.Equal("0", Number("launches"));
            countsUntil = id => id == "a" ? 100.5 : 200;
            Assert.Equal("1", Number("launches"));
        }

        [Fact]
        public void FlagsPlanted()
        {
            Fly("a", 100, "LaunchPad");
            Flag("a", 120);
            Flag("a", 130, takenAwayUT: 140);
            Assert.Equal("2", Number("flags"));
            countsUntil = id => 130;
            Assert.Equal("1", Number("flags"));
        }

        [Fact]
        public void Anomalies()
        {
            Fly("a", 100, "LaunchPad");
            Fly("b", 200, "LaunchPad");
            Reach("POIMunRandolith", 150, Flight);
            Reach("POIMunRandolith", 250, Other);
            Reach("POIKerbinUFO", 260, Other);
            // A launch site, the monolith at the space center and a landing are no anomalies.
            Reach("POIKerbinIslandAirfield", 110, Flight);
            Reach("POIKerbinMonolith00", 111, Flight);
            Reach("Mun/Landing", 149, Flight);
            Assert.Equal("2", Number("anomalies"));
            Assert.Equal("2 @260 b", Number("most-anomalies"));
            // The first find is lost to a tool, so the second one of the same anomaly is the find.
            countsUntil = id => id == Flight ? 150 : 255;
            Assert.Equal("1", Number("anomalies"));
            Assert.Equal("1 @250 b", Number("most-anomalies"));
        }

        [Fact]
        public void AnAnomaly_ThatNoFlightShows_OrTheDebugMenuMade_IsNone()
        {
            Fly("a", 100, "LaunchPad");
            Reach("POIMunUFO", 9000, null);
            Reach("POIMunRandolith", 150, Flight);
            completions.Add(new StandingDebugCompletion { MilestoneId = "POIMunRandolith", UT = 150 });
            Assert.Equal("0", Number("anomalies"));
            Assert.Null(Number("most-anomalies"));
            completions[0] = new StandingDebugCompletion { MilestoneId = "POIMunRandolith", UT = 152 };
            Assert.Equal("1", Number("anomalies"));
        }

        [Fact]
        public void EveryAnomalyOfTheLadder_IsOne()
        {
            Assert.Equal(42, new[] { "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Gilly", "Duna", "Ike", "Dres", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo" }
                .SelectMany(LadderAchievements.Of).Where(r => r.Id.EndsWith("/" + LadderAchievements.Anomaly, StringComparison.Ordinal)).SelectMany(r => r.StockIds)
                .Count(LadderAchievements.IsAnomaly));
        }

        // ------------------------------------------------------------------ asking the table

        private static StatEntry Made(string id, StatBest best, Func<OwnFacts, StatValue?> rule, bool readsShips = false)
        {
            return new StatEntry(id, StatTab.Records, StatGroups.Explored, "Made up", StatUnit.Distance, best, 3, "Made up for a test.", rule, readsShips: readsShips);
        }

        private static StatWorld[] Worlds(params string[] names)
        {
            return names.Select(n => new StatWorld { Name = n, HasGround = n != "Jool" }).ToArray();
        }

        private static string Text(OwnStats stats)
        {
            return string.Join(" ", stats.Rows.Select(r => FormattableString.Invariant($"{r.Id}#{r.RuleNumber}={r.Value}@{r.UT}:{r.RecordingId}"))) + "|" + string.Join(" ", stats.NotAsked);
        }

        [Fact]
        public void ARow_ForEachWorldThatTheEntryTakes_AndRounded()
        {
            var peak = new StatEntry("peak", StatTab.Records, w => w.HasGround, "Peak", StatUnit.Distance, StatBest.Most, 2, "Made up for a test.",
                (facts, world) => world == "Minmus" ? (StatValue?)null : StatValue.Of(6620.4 + world.Length, 77.25, "a"));
            OwnStats stats = OwnStats.Ask(new OwnFacts(), Worlds("Mun", "Minmus", "Jool", "Eve"), default(GameCalendar), new[] { peak });
            Assert.Equal("peak/Mun#2=6623@77.25:a peak/Eve#2=6623@77.25:a|", Text(stats));
        }

        /// <summary>What cannot be asked, or fails, is named, so that the numbers shared last stay; the others go on.</summary>
        [Fact]
        public void AnEntryThatCannotBeAsked_IsNamed()
        {
            var table = new[]
            {
                Made("needs-ships", StatBest.Most, facts => StatValue.Of(facts.Ships.Count, 1, "a"), true),
                Made("fails", StatBest.Most, facts => { throw new InvalidOperationException("planted"); }),
                Made("works", StatBest.Least, facts => StatValue.Of(5, 1, "a")),
            };
            Assert.Equal("works#3=5@1:a|needs-ships fails", Text(OwnStats.Ask(new OwnFacts(), Worlds(), default(GameCalendar), table)));
            Assert.Single(log, l => l.Contains("[WARN][RaceStats] entry not worked out: id=fails fault=InvalidOperationException: planted"));
            Assert.Equal("needs-ships#3=0@1:a works#3=5@1:a|fails",
                Text(OwnStats.Ask(new OwnFacts { Ships = new ShipFacts[0] }, Worlds(), default(GameCalendar), table)));
        }

        /// <summary>A row for each name that the player's facts have; one that no standing can hold is left out, and the others stay.</summary>
        [Fact]
        public void ARow_ForEachName()
        {
            var supply = new StatEntry("cargo", StatTab.Records, StatGroups.SupplyInOneFlight, facts => new[] { "Ore", "Kerosene (RP-1)", "../x|y\n", "None" }, "Cargo", StatUnit.Count, StatBest.Most, 1,
                "Made up for a test.", (facts, name) => name == "None" ? (StatValue?)null : StatValue.Of(name.Length, 5, "a"));
            Assert.Equal("cargo/Ore#1=3@5:a cargo/Kerosene (RP-1)#1=15@5:a|", Text(OwnStats.Ask(new OwnFacts(), Worlds("Mun"), default(GameCalendar), new[] { supply })));
        }

        /// <summary>A standing must read back, whatever a rule answers.</summary>
        [Theory]
        [InlineData(double.NaN, 1, "a")]
        [InlineData(double.PositiveInfinity, 1, "a")]
        [InlineData(1e16, 1, "a")]
        [InlineData(1, double.PositiveInfinity, "a")]
        [InlineData(1, 1, "../a")]
        public void ANumberThatNoStandingHolds_IsLeftOut(double value, double ut, string flight)
        {
            Assert.Equal("|", Text(OwnStats.Ask(new OwnFacts(), Worlds(), default(GameCalendar), new[] { Made("odd", StatBest.Most, facts => StatValue.Of(value, ut, flight)) })));
        }

        /// <summary>A record is counted up to the date from which on the board refuses a claim, in a test game with the tools.</summary>
        [Theory]
        [InlineData(false, 130)]
        [InlineData(true, 150)]
        public void WhatCounts_IsWhatTheBoardCounts(bool testGame, double until)
        {
            var tool = new StandingMark { MarkKind = FlightTools.TestTooling, UT = 130 };
            flights.Add(new PublicRecording("a", "ta", 100, 190, "Ship", false, "h", "p", "h", false, "g", 2, 4, new[] { tool }, null, "LaunchPad"));
            var state = new PublicState(flights, new List<PublicTree>(), new List<PublicTreeNotReady>(), milestones, null, flags,
                new[] { new StandingMark { MarkKind = "k", Detail = "d", UT = 150 } }, completions);
            OwnFacts facts = OwnFacts.Of(state, new StatWorld[0], testGame);
            Assert.True(facts.Counts("a", until - 1));
            Assert.False(facts.Counts("a", until + 1));
            Assert.False(facts.Counts("b", 110));
            Assert.False(facts.Counts(null, 110));
        }

        // ------------------------------------------------------------------ the worlds

        [Fact]
        public void TheWorlds_AreThoseOfTheGamesOwnList()
        {
            IReadOnlyList<StatWorld> worlds = StatWorld.AllOf((RaceContentTable)null);
            Assert.Equal(17, worlds.Count);
            Assert.Equal(new[] { "Sun", "Moho", "Eve", "Gilly", "Kerbin", "Mun", "Minmus", "Duna", "Ike" }, StatWorld.NamesOf(worlds).Take(9));
            Assert.Equal("Sun", Assert.Single(worlds, w => w.IsSun).Name);
            Assert.Equal("Kerbin", Assert.Single(worlds, w => w.IsHome).Name);
            Assert.Equal(new[] { "Eve", "Kerbin", "Duna", "Jool", "Laythe" }, worlds.Where(w => w.HasAir && !w.IsSun).Select(w => w.Name));
            Assert.Equal(new[] { "Sun", "Jool" }, worlds.Where(w => !w.HasGround).Select(w => w.Name));
            Assert.Equal(StatWorld.NamesOf(worlds), StatWorld.NamesOf(StatWorld.AllOf(new RaceManifest { ContentTableId = "no-such-table" })));
        }

        /// <summary>KSP's own are known. A planet of a mod is not, so its line comes with the first number.</summary>
        [Fact]
        public void TheSeas()
        {
            IReadOnlyList<StatWorld> worlds = StatWorld.AllOf((RaceContentTable)null);
            Assert.Equal(new[] { "Eve", "Kerbin", "Laythe" }, worlds.Where(w => w.HasSea).Select(w => w.Name));
            Assert.Equal(new[] { "Eve", "Kerbin", "Laythe" }, worlds.Where(w => w.MayHaveSea).Select(w => w.Name));

            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceContentTable table = LadderWorldsTests.Table(seen, LadderWorldsTests.Outer(seen));
            // Hale has no air, and Sarnus no ground.
            Assert.Equal(new[] { "Kerbin", "Tekto" }, StatWorld.AllOf(table).Where(w => w.MayHaveSea).Select(w => w.Name));
            Assert.Equal("Kerbin", Assert.Single(StatWorld.AllOf(table), w => w.HasSea).Name);

            var race = new BoardFixture { ContentTable = table.Id };
            Func<string, string[]> lines = id => race.Stats().Lines.Where(l => l.Entry.Id == id).Select(l => l.World).ToArray();
            race.Flew(BoardFixture.Bogdan, "b1", "t", 100, 1000);
            Assert.Equal(new[] { "Kerbin" }, lines("dive"));
            Assert.Equal(new[] { "Kerbin" }, lines("splashdown"));
            Assert.Contains("Tekto", lines("peak"));
            race.Has(BoardFixture.Bogdan, "dive/Tekto", 20, 500, "b1");
            Assert.Equal(new[] { "Kerbin", "Tekto" }, lines("dive").OrderBy(w => w));
            Assert.Equal(new[] { "Kerbin" }, lines("splashdown"));
        }

        // ------------------------------------------------------------------ facts by hand

        private void Fly(string id, double startUT, string site)
        {
            flights.Add(new PublicRecording(id, "t" + id, startUT, startUT + 90, "Ship", false, "h", "p", "h", false, "g", 2, 4, new StandingMark[0], null, site));
        }

        private void Flag(string flight, double ut, double? takenAwayUT = null)
        {
            flags.Add(new StandingFlag { RecordingId = flight, UT = ut, PickupUT = takenAwayUT, BodyName = "Mun", Rotation = new double[4] });
        }

        private void Reach(string milestone, double ut, string flight)
        {
            milestones.Add(new PublicMilestone { MilestoneId = milestone, UT = ut, RecordingId = flight });
        }

        private OwnStats Ask()
        {
            var state = new PublicState(flights.ToList(), new List<PublicTree>(), new List<PublicTreeNotReady>(), milestones.ToList(), null, flags.ToList(),
                null, completions);
            OwnFacts facts = OwnFacts.Of(state, new StatWorld[0], false);
            facts.Ships = new ShipFacts[0];
            facts.CountsUntil = countsUntil;
            return OwnStats.Ask(facts, new StatWorld[0], GameCalendar.StockKerbin);
        }

        private static string Numbers(IEnumerable<StandingStat> rows) => string.Join(" ", rows.Select(r => r.Id + "=" + r.Value));

        /// <summary>One entry's number, of a record with its date and its flight; null with none.</summary>
        private string Number(string id)
        {
            StandingStat[] rows = Ask().Rows.Where(r => r.Id == id).ToArray();
            return rows.Length == 0 ? null : FormattableString.Invariant($"{rows.Single().Value}") + (rows[0].RecordingId != null ? FormattableString.Invariant($" @{rows[0].UT} {rows[0].RecordingId}") : "");
        }
    }
}
