using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>The reading of flights over every committed fixture save.</summary>
    [Collection("Sequential")]
    public class FlightFactsCorpusTests : IDisposable
    {
        private const int Shards = 6;
        private readonly ITestOutputHelper output;
        private readonly List<string> log = new List<string>();

        public FlightFactsCorpusTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        public static IEnumerable<object[]> EachShard() => Enumerable.Range(0, Shards).Select(i => new object[] { i });

        private static IEnumerable<string> SavesOf(int shard) => FixtureCorpus.SaveDirs().Where((dir, i) => i % Shards == shard);

        /// <summary>A cut means nothing for a ship, and neither does the order the flights come in; a dock is no second ship.</summary>
        [Theory]
        [MemberData(nameof(EachShard))]
        public void CutsAndOrderChangeNothing(int shard)
        {
            int cuts = 0;
            var wrong = new List<string>();
            foreach (string dir in SavesOf(shard))
            {
                List<RecordingTree> trees = FlightFactsCorpus.Load(dir);
                List<Recording> flights = FlightFactsCorpus.FlightsOf(trees);
                if (flights.Count == 0)
                    continue;
                FlightLinks links = FlightFactsCorpus.LinksOf(dir, trees);
                FlightFactsMemory memory = FlightFactsCorpus.Read(flights);
                List<ShipFacts> ships = FlightFactsCorpus.ShipsOf(links, memory);
                Dictionary<string, StatValue> before = FlightFactsCorpus.AskAll(ships, flights);

                Assert.Equal(ships.Sum(s => s.Flights.Count), ships.SelectMany(s => s.Flights).Select(f => f.Facts.RecordingId).Distinct().Count());
                Assert.Equal(links.Docks.Count, ships.Sum(s => s.Docks.Count(d => d.IsMine)));
                Assert.True(ships.SelectMany(s => s.Handovers).GroupBy(h => h.What.WindowId).All(g => g.Count() == 1), dir);

                links.Flights.Reverse();
                links.Docks.Reverse();
                links.Givers.Reverse();
                links.Passages.Reverse();
                trees.Reverse();
                wrong.AddRange(Named(dir + " reversed", FlightFactsCorpus.Differences(before, FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(links, memory), flights), 0, 0)));
                wrong.AddRange(Named(dir + " linked anew", FlightFactsCorpus.Differences(before, FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(FlightFactsCorpus.LinksOf(dir, trees), memory), flights), 0, 0)));

                cuts += FlightFactsCorpus.CutAll(links, flights);
                // A speed is taken over half a second and more, so the pair across the cut is gone.
                wrong.AddRange(Named(dir + " cut", FlightFactsCorpus.Differences(before, FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(links, FlightFactsCorpus.Read(flights)), flights), 0.02, 0.5)));
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
            Assert.True(cuts > 30, "only " + cuts + " cuts");
        }

        private static IEnumerable<string> Named(string what, List<string> differences) => differences.Select(d => what + ": " + d);

        /// <summary>What the flights of these saves are known to have done.</summary>
        [Theory]
        [InlineData("air-circuit-recorded", "splashdown/Kerbin", 393.1, 0.1)]
        [InlineData("air-circuit-recorded", "distance-driven", 0, 1)]
        [InlineData("mun-landing-recorded-v4", "landings", 1, 0)]
        [InlineData("mun-landing-recorded-v4", "peak/Mun", 4273, 1)]
        [InlineData("rover-relay-recorded", "dockings", 2, 0)]
        [InlineData("rover-relay-recorded", "supply-flight", 402.5, 0.1)]
        [InlineData("rover-relay-recorded", "distance-driven", 3398, 1)]
        [InlineData("bdock-relative-recorded", "supply/LiquidFuel", 40, 0.01)]
        [InlineData("bdock-relative-recorded", "fastest-to-orbit", 296, 1)]
        [InlineData("cs-career-mun4-vessel-repair", "kerbals-outside", 2, 0)]
        [InlineData("cs-career-mun4-vessel-repair", "ships-recovered", 5, 0)]
        [InlineData("refly-split-crewed-merged", "ships-crashed", 0, 0)] // a stage with nobody aboard, let go on the way up
        [InlineData("dres-orbit-recorded", "debris-in-orbit", 2, 0)]
        public void WhatIsKnownOfASave(string save, string id, double value, double by)
        {
            string dir = FixtureCorpus.SaveDirs().Single(d => Path.GetFileName(d) == save);
            List<RecordingTree> trees = FlightFactsCorpus.Load(dir);
            Dictionary<string, StatValue> answers = FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(FlightFactsCorpus.LinksOf(dir, trees), FlightFactsCorpus.Read(FlightFactsCorpus.FlightsOf(trees))));
            Assert.InRange(answers[id].Value, value - by, value + by);
        }

        /// <summary>Every dated answer names a flight that was under way then: the board takes no other.</summary>
        [Fact]
        public void AnAnswerIsADateOfTheFlightItNames()
        {
            foreach (string dir in FixtureCorpus.SaveDirs().Where((d, i) => i % 5 == 0))
            {
                List<RecordingTree> trees = FlightFactsCorpus.Load(dir);
                Dictionary<string, Recording> flights = FlightFactsCorpus.FlightsOf(trees).ToDictionary(r => r.RecordingId);
                foreach (KeyValuePair<string, StatValue> answer in FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(FlightFactsCorpus.LinksOf(dir, trees), FlightFactsCorpus.Read(flights.Values)), flights.Values))
                {
                    if (answer.Value.RecordingId != null)
                        Assert.InRange(answer.Value.UT, flights[answer.Value.RecordingId].StartUT, flights[answer.Value.RecordingId].EndUT);
                }
            }
        }

        [Fact]
        public void TheReadingIsFast()
        {
            var flights = new List<Recording>();
            foreach (string dir in FixtureCorpus.SaveDirs().Where((d, i) => i % 3 == 0))
                flights.AddRange(FlightFactsCorpus.FlightsOf(FlightFactsCorpus.Load(dir)));
            flights = flights.GroupBy(r => r.RecordingId).Select(g => g.First()).ToList();
            FlightFactsCorpus.Read(flights);
            int samples = flights.Sum(r => r.TrackSections?.Sum(s => (s.frames?.Count ?? 0) + (s.checkpoints?.Count ?? 0)) ?? 0);
            Stopwatch clock = Stopwatch.StartNew();
            FlightFactsCorpus.Read(flights);
            double us = clock.Elapsed.TotalMilliseconds * 1000;
            output.WriteLine("flights=" + flights.Count + " samples=" + samples + " us/sample=" + (us / samples).ToString("F2") + " us/flight=" + (us / flights.Count).ToString("F0"));
            // What each snapshot asks of every flight, to know that nothing changed.
            clock.Restart();
            Assert.True(flights.Sum(r => FlightFactsMemory.KeyOf(r).Length) > 0);
            output.WriteLine("us/key=" + (clock.Elapsed.TotalMilliseconds * 1000 / flights.Count).ToString("F1"));
            // About 2 here: ten times as much would still be read in the time the sharing has.
            Assert.True(us / samples < 50, us / samples + " us a sample");
        }

        /// <summary>The pass answers what the table answers when it is asked at once, and takes small steps for it.</summary>
        [Fact]
        public void ThePassAsksEveryEntry_InSmallSteps()
        {
            double all = 0, longest = 0;
            int steps = 0;
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            foreach (string dir in FixtureCorpus.SaveDirs().Where((d, i) => i % 3 == 0))
            {
                List<RecordingTree> trees = FlightFactsCorpus.Load(dir);
                List<Recording> flights = FlightFactsCorpus.FlightsOf(trees);
                FlightFactsMemory memory = FlightFactsCorpus.Read(flights);
                Dictionary<string, StatValue> asked = FlightFactsCorpus.AskAll(FlightFactsCorpus.ShipsOf(FlightFactsCorpus.LinksOf(dir, trees), memory), flights);
                log.Clear();
                var pass = new OwnStatsPass("k", new FlightFactsPass(flights, memory, FlightFactsBodies.Of), memory, () => FlightLinkReader.Steps(trees, FlightFactsCorpus.SupersedesOf(dir), null),
                    new OwnFacts { Worlds = FlightFactsBodies.Names, StartWorld = "Kerbin" }, FlightFactsCorpus.Worlds, GameCalendar.StockKerbin,
                    ships => new FlightMeetings().Steps(ships, flights, FlightFactsBodies.Of));
                string slowest = "";
                double slowestMs = 0, saveMs = 0;
                bool goesOn;
                do
                {
                    Assert.Null(pass.Done);
                    Stopwatch clock = Stopwatch.StartNew();
                    goesOn = pass.Step();
                    double ms = clock.Elapsed.TotalMilliseconds;
                    saveMs += ms;
                    steps++;
                    slowest = ms > slowestMs ? steps.ToString() : slowest;
                    slowestMs = Math.Max(slowestMs, ms);
                }
                while (goesOn);
                Assert.Empty(pass.Done.NotAsked);
                Assert.Equal(asked.Keys.OrderBy(k => k), pass.Done.Rows.Select(r => r.Id).OrderBy(k => k));
                all += saveMs;
                longest = Math.Max(longest, slowestMs);
                if (slowestMs > 2)
                    output.WriteLine(Path.GetFileName(dir) + " flights=" + flights.Count + " ms=" + saveMs.ToString("F1") + " longest=" + slowestMs.ToString("F1"));
                if (flights.Count > 50)
                    output.WriteLine(Assert.Single(log, l => l.Contains("flights counted:")));
            }
            output.WriteLine("steps=" + steps + " ms=" + all.ToString("F1") + " longest=" + longest.ToString("F1"));
            // The first save has the time of compiling in it; a frame has 16 ms.
            Assert.True(all < 20000, all + " ms");
        }

        /// <summary>
        /// The times of one pass over a save that is not in the repository: set PARSEK_STATS_SAVE to its folder. It says how long and
        /// how many, and never what anything is called. What took long says too how often memory was tidied in that time, each time with
        /// everything this test holds loaded, and how long the processor worked on it: less than it took, and the test waited.
        /// </summary>
        [Fact]
        public void TheTimesOfASaveOfYourOwn()
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_STATS_SAVE");
            if (string.IsNullOrEmpty(dir))
                return;
            List<RecordingTree> trees = FlightFactsCorpus.Load(dir);
            List<Recording> flights = FlightFactsCorpus.FlightsOf(trees);
            List<RecordingSupersedeRelation> supersedes = FlightFactsCorpus.SupersedesOf(dir);
            // The first round has the time of compiling in it.
            for (int round = 1; round <= 2; round++)
            {
                output.WriteLine("round " + round + ": missions=" + trees.Count + " flights=" + flights.Count);
                var memory = new FlightFactsMemory();
                var reading = new FlightFactsPass(flights, memory, FlightFactsBodies.Of);
                Time("reading", reading.Step);
                output.WriteLine("  samples=" + flights.Sum(r => r.TrackSections?.Sum(s => (s.frames?.Count ?? 0) + (s.checkpoints?.Count ?? 0)) ?? 0));
                FlightLinks links = Time("links", FlightLinkReader.Steps(trees, supersedes, null));
                List<ShipFacts> ships = null;
                Time("join", () => (ships = FlightFactsCorpus.ShipsOf(links, memory)) == null);
                var facts = new OwnFacts { Ships = ships, Worlds = FlightFactsBodies.Names, StartWorld = "Kerbin" };
                facts.Trips = Time("trips", ShipTrips.Steps(ships, "Kerbin"));
                var meetings = new FlightMeetings();
                facts.Meetings = Time("pairs", meetings.Steps(ships, flights, FlightFactsBodies.Of));
                Time("pairs again", meetings.Steps(ships, flights, FlightFactsBodies.Of));
                double all = 0;
                foreach (StatEntry entry in StatTable.Entries.Where(e => e.ReadsShips))
                {
                    var clock = new Took();
                    OwnStats.Ask(facts, FlightFactsCorpus.Worlds, GameCalendar.StockKerbin, new[] { entry });
                    double ms = clock.Ms;
                    all += ms;
                    if (ms > 1)
                        output.WriteLine("  rule " + entry.Id + " ms=" + ms.ToString("F1") + clock.Why);
                }
                output.WriteLine("  ships=" + ships.Count + " trips=" + facts.Trips.Count + " meetings=" + facts.Meetings.Count + " rules ms=" + all.ToString("F1"));
            }
        }

        private void Time(string what, Func<bool> step)
        {
            double all = 0, longest = 0, longestAlone = 0;
            string why = "";
            int steps = 0, tidied = 0;
            bool goesOn;
            do
            {
                var clock = new Took();
                goesOn = step();
                double ms = clock.Ms;
                all += ms;
                why = ms > longest ? clock.Why : why;
                longest = Math.Max(longest, ms);
                if (clock.Tidied)
                    tidied++;
                else
                    longestAlone = Math.Max(longestAlone, ms);
                steps++;
            }
            while (goesOn);
            output.WriteLine("  " + what + ": steps=" + steps + " ms=" + all.ToString("F1") + " longestStepMs=" + longest.ToString("F1") + why
                + (tidied > 0 ? " stepsWithTidying=" + tidied + " longestOther=" + longestAlone.ToString("F1") : ""));
        }

        /// <summary>How long something took, and of what.</summary>
        private sealed class Took
        {
            private readonly TimeSpan worked = Process.GetCurrentProcess().TotalProcessorTime;
            private readonly int[] before = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
            private readonly Stopwatch clock = Stopwatch.StartNew();

            internal double Ms => clock.Elapsed.TotalMilliseconds;
            internal bool Tidied => GC.CollectionCount(0) != before[0];
            internal string Why => Ms < 10 ? "" : " (processor " + (Process.GetCurrentProcess().TotalProcessorTime - worked).TotalMilliseconds.ToString("F0") + " ms, tidied "
                + string.Join("/", before.Select((n, i) => GC.CollectionCount(i) - n)) + ")";
        }

        private T Time<T>(string what, IEnumerator<T> steps) where T : class
        {
            Time(what, () => steps.MoveNext() && steps.Current == null);
            return steps.Current;
        }

        /// <summary>What the reading throws away is tidied in the middle of a frame. What it keeps is counted here too.</summary>
        [Fact]
        public void ReadingLeavesLittleToTidy()
        {
            // Mono has the counter, the Windows host has not.
            MethodInfo method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
                return;
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
            long opened = 0, read = 0, keys = 0, samples = 0;
            List<Recording> flights = FixtureCorpus.SaveDirs().Where((d, i) => i % 3 == 0).SelectMany(d => FlightFactsCorpus.FlightsOf(FlightFactsCorpus.Load(d))).ToList();
            foreach (Recording rec in flights)
            {
                // The first look at a flight's dates walks it, and the recording keeps them.
                FlightFactsMemory.KeyOf(rec);
                long before = allocated();
                FlightFactsMemory.KeyOf(rec);
                keys += allocated() - before;
                before = allocated();
                FlightFacts facts;
                FlightFactsWalk walk = FlightFactsPass.Open(rec, FlightFactsBodies.Of, out facts);
                opened += allocated() - before;
                before = allocated();
                while (walk.Step(FlightFactsPass.StepSamples)) { }
                read += allocated() - before;
                samples += walk.Samples;
            }
            string said = "flights=" + flights.Count + " samples=" + samples + " bytes: a key=" + keys / flights.Count + " an opening=" + opened / flights.Count + " a sample=" + (double)read / samples;
            output.WriteLine(said);
            Assert.True(keys / flights.Count < 200 && opened / flights.Count < 10000 && read / samples < 60, said);
        }

        /// <summary>The missions of a third of the fixtures as one player's.</summary>
        [Fact]
        public void ALargeGameIsLinkedInSmallSteps()
        {
            List<RecordingTree> trees = FixtureCorpus.SaveDirs().Where((d, i) => i % 3 == 0).SelectMany(FlightFactsCorpus.Load).GroupBy(t => t.Id).Select(g => g.First()).ToList();
            var ms = new List<double>();
            for (int i = 0; i < 2; i++)
            {
                ms.Clear();
                IEnumerator<FlightLinks> steps = FlightLinkReader.Steps(trees, new RecordingSupersedeRelation[0], null);
                Stopwatch clock = Stopwatch.StartNew();
                while (steps.MoveNext())
                {
                    ms.Add(clock.Elapsed.TotalMilliseconds);
                    clock.Restart();
                }
            }
            output.WriteLine("missions=" + trees.Count + " flights=" + FlightFactsCorpus.FlightsOf(trees).Count + " steps=" + ms.Count + " ms=" + ms.Sum().ToString("F1")
                + " counting=" + ms.Take(trees.Count).Max().ToString("F1") + " ships=" + ms[trees.Count].ToString("F1") + " flights=" + ms[trees.Count + 1].ToString("F1") + " launches=" + ms[trees.Count + 2].ToString("F1")
                + " branches=" + ms.Skip(trees.Count + 3).Max().ToString("F1") + " sum " + ms.Skip(trees.Count + 3).Sum().ToString("F1"));
            Assert.Equal(2 * trees.Count + 3, ms.Count);
            Assert.True(ms.Sum() < 5000, ms.Sum() + " ms");
        }

        // ------------------------------------------------------------------ the pass

        private static FlightMaker Flight(string id) => new FlightMaker(id).Stand(3).Air(600, 0, 0.1, 5000);

        private FlightFactsPass Pass(FlightFactsMemory memory, params Recording[] flights)
        {
            log.Clear();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            return new FlightFactsPass(flights, memory, FlightFactsBodies.Of);
        }

        private static int Steps(FlightFactsPass pass)
        {
            int steps = 0;
            while (pass.Step())
                steps++;
            return steps;
        }

        [Fact]
        public void AFlightIsReadOnceUntilItChanges()
        {
            var memory = new FlightFactsMemory();
            Recording rec = Flight("a").Rec;
            // 1208 samples: opened, three steps, and the last one ends it.
            Assert.InRange(Steps(Pass(memory, rec)), 4, 5);
            FlightFacts facts = memory.Of("a");
            Assert.NotNull(facts);
            Assert.Contains(log, l => l.Contains("[RaceStats]") && l.Contains("flights read: read=1 failed=0 known=0"));
            Assert.Equal(0, Steps(Pass(memory, rec)));
            Assert.Empty(log);
            Assert.Same(facts, memory.Of("a"));
            foreach (Action change in new Action[]
            {
                () => rec.PrecHash = "other", () => rec.TerminalStateValue = TerminalState.Landed, () => rec.GhostSnapshotHash = "other", () => rec.TerrainHeightAtEnd = 5,
                () => rec.StartCrew = new Dictionary<string, int> { { "Pilot", 1 } },
                () => rec.RouteConnectionWindows = new List<RouteConnectionWindow> { new RouteConnectionWindow { WindowId = "w" } }, () => rec.RouteConnectionWindows[0].UndockUT = 5,
            })
            {
                facts = memory.Of("a");
                change();
                Assert.NotEqual(0, Steps(Pass(memory, rec)));
                Assert.NotSame(facts, memory.Of("a"));
            }
        }

        [Fact]
        public void AFlightThatCannotBeReadHoldsNothingUp()
        {
            var memory = new FlightFactsMemory();
            Recording unwritten = Flight("unwritten").Rec, empty = new Recording { RecordingId = "empty" }, broken = Flight("broken").Rec, lost = Flight("lost").Rec, good = Flight("good").Rec;
            unwritten.FilesDirty = true;
            lost.SidecarLoadFailed = true;
            TrackSection section = broken.TrackSections[1];
            section.environment = SegmentEnvironment.ExoBallistic;
            section.referenceFrame = ReferenceFrame.OrbitalCheckpoint;
            section.checkpoints = null;
            broken.TrackSections[1] = section;
            broken.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow { WindowId = "w", UndockUT = 1, DockTransportInventory = new List<InventoryPayloadItem> { null } },
            };
            Steps(Pass(memory, unwritten, empty, broken, lost, good));
            Assert.Null(memory.Of("unwritten"));
            Assert.Null(memory.Of("empty"));
            Assert.Null(memory.Of("broken"));
            Assert.Null(memory.Of("lost"));
            Assert.NotNull(memory.Of("good"));
            Assert.Contains(log, l => l.Contains("flight not read: rec=empty reason=no-samples"));
            Assert.Contains(log, l => l.Contains("flight not read: rec=broken reason=NullReferenceException"));
            Assert.Contains(log, l => l.Contains("flight not read: rec=lost reason=its-files-did-not-load"));
            Assert.Contains(log, l => l.Contains("flights read: read=1 failed=3 known=0 notWritten=1"));
            Assert.Equal(0, Steps(Pass(memory, empty, broken, lost, good)));
        }

        [Fact]
        public void AFlightThatChangesWhileItIsReadHasNoFacts()
        {
            var memory = new FlightFactsMemory();
            Recording rec = Flight("a").Rec;
            FlightFactsPass pass = Pass(memory, rec);
            Assert.True(pass.Step());
            Assert.True(pass.Step());
            rec.FilesDirty = true;
            Steps(pass);
            Assert.Null(memory.Of("a"));
            Assert.Contains(log, l => l.Contains("changed-while-it-was-read"));
            rec.FilesDirty = false;
            rec.PrecHash = "written anew";
            Steps(Pass(memory, rec));
            Assert.NotNull(memory.Of("a"));
        }
    }
}
