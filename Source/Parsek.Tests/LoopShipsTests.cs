using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight between planets that is longer than its transfer windows leaves at every window, several
    /// ships at once (docs/dev/done/plans/plan-ships-at-every-window.md). Every further ship is the unit a loop
    /// switched on for its window would fly, on rows of its own.
    /// </summary>
    [Collection("Sequential")]
    public class LoopShipsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public LoopShipsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData(1, 1, 1)]
        [InlineData(2, 2, 1)]
        [InlineData(5, 5, 1)]
        [InlineData(20, 20, 1)]
        [InlineData(21, 11, 2)] // every second window: 11 ships leave at windows 0, 2, .. 20
        [InlineData(40, 20, 2)]
        [InlineData(41, 14, 3)]
        [InlineData(400, 20, 20)]
        public void ShipsFor_OnePerWindow_NeverMoreThanTwenty(int windows, int ships, int stride)
        {
            Assert.Equal(ships, MissionLoopUnitBuilder.ShipsFor(windows, out int every));
            Assert.Equal(stride, every);
        }

        // catches: a ship that is still on its way when its own window comes: nothing leaves at that one.
        [Theory]
        [InlineData(4, 1, 4, 0.5, new[] { 1, 2, 3 })]
        [InlineData(4, 1, 4, 2.3, new[] { 3, 1, 2 })] // windows 3, 5 and 6; the recorded flight takes 4
        [InlineData(4, 1, 4, 7.0, new[] { 3, 1, 2 })] // a window at that very time is not over
        [InlineData(3, 2, 6, 2.5, new[] { 2, 1 })]
        [InlineData(1, 1, 1, 5.0, new int[0])]
        public void ShipsByNextWindow_StartWithTheOneThatLeavesFirst(int ships, int stride, int windows, double fromWindow, int[] order)
            => Assert.Equal(order, MissionLoopUnitBuilder.ShipsByNextWindow(ships, stride, windows, fromWindow));

        // The clock keeps its last answer for the other members of the unit: a setting it reads but does not
        // compare would hand one ship another ship's time.
        [Fact]
        public void TheKeptClockAnswer_IsComparedByEverySettingTheClockReads()
        {
            string source = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostPlaybackLogic.UnitClock.cs"));
            int from = source.IndexOf("lastFrame = unit.PathClock != null", StringComparison.Ordinal);
            string read = source.Substring(from, source.IndexOf(";", from, StringComparison.Ordinal) - from);
            from = source.IndexOf("bool SameClock(", StringComparison.Ordinal);
            string compared = source.Substring(from, source.IndexOf(";", from, StringComparison.Ordinal) - from);
            List<string> settings = System.Text.RegularExpressions.Regex.Matches(read, @"unit\.(\w+)")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.True(settings.Count >= 19);
            Assert.All(settings, s => Assert.Matches(@"a\." + s + @"\b.*b\." + s + @"\b", compared.Replace("\n", " ")));
        }

        // Asked for a body more often than the recorded flight's own unit needs, it throws.
        private sealed class ThrowsLater : IBodyInfo
        {
            public IBodyInfo Inner;
            public int Asked, Most = int.MaxValue;

            public double RotationPeriod(string body)
            {
                if (++Asked > Most)
                    throw new InvalidOperationException("no such body");
                return Inner.RotationPeriod(body);
            }

            public double OrbitPeriod(string body) => Inner.OrbitPeriod(body);
            public string ReferenceBodyName(string body) => Inner.ReferenceBodyName(body);
            public double SoiRadius(string body) => Inner.SoiRadius(body);
            public double OrbitalVelocity(string body) => Inner.OrbitalVelocity(body);
            public double GravParameter(string body) => Inner.GravParameter(body);
            public double Radius(string body) => Inner.Radius(body);
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
                => Inner.TryGetVesselOrbit(pid, guid, out period, out body);
        }

        [Fact]
        public void AShipWhoseBuildThrows_LeavesTheRecordedFlightItsLoop()
        {
            using (new StockReaimBodies())
            {
                World world = Load("eeloo-orbit-recorded");
                RecordingTree tree = world.Trees.Single();
                var bodies = new ThrowsLater { Inner = world.Bodies };
                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(Loop(tree, 1.0, 1.0), world.Trees, world.Committed,
                    30.0, bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit _));
                bodies.Most = bodies.Asked;
                bodies.Asked = 0;
                GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                    new[] { Loop(tree, 1.0, 1.0) }, world.Trees, world.Committed, 30.0, bodies, TransitedBodyRotationMode.Loose);
                Assert.True(bodies.Asked > bodies.Most);
                Assert.Equal(1, set.Count);
                Assert.True(set.Ships == null || !set.Ships.TryGet(set.UnitsByOwner.Keys.Single(), out _));
            }
        }

        private sealed class World
        {
            public List<RecordingTree> Trees;
            public List<Recording> Committed;
            public readonly OrbitArrivalTurnFixtureTests.RotatingStockBodies Bodies =
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
        }

        private static World Load(string fixture)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            var world = new World
            {
                Trees = RecordingStore.CommittedTrees.ToList(),
                Committed = RecordingStore.CommittedRecordings.ToList(),
            };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(world.Committed);
            return world;
        }

        private static Mission Loop(RecordingTree tree, double anchorUT = double.NaN, double trueWindowsFromUT = double.NaN)
            => new Mission("m-" + tree.Id, tree.Id, "m")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = anchorUT, LoopTrueWindowsFromUT = trueWindowsFromUT,
            };

        private static GhostPlaybackLogic.LoopUnitSet Build(World world, params Mission[] missions)
            => MissionLoopUnitBuilder.Build(
                missions, world.Trees, world.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose);

        private static GhostPlaybackLogic.LoopUnit Alone(World world, Mission mission)
        {
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, world.Trees, world.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        private static readonly string[] ExpectedShips =
        {
            "dres-orbit-recorded f0c17a69 ships=2 rows=6",
            "duna3-landing-stock 3b58b100 ships=2 rows=10",
            "eeloo-orbit-recorded d4ce5c45 ships=5 rows=24",
            "eve-gilly-recorded 16af6b5e ships=2 rows=9",
            "eve-orbit-recorded 16af6b5e ships=2 rows=9",
            "jool-bop-recorded 6ec68e87 ships=3 rows=12",
            "jool-laythe-bop-recorded 6ec68e87 ships=3 rows=16",
            "jool-laythe-recorded 6ec68e87 ships=3 rows=12",
            "jool-orbit-recorded 6ec68e87 ships=3 rows=12",
            "jool-pol-recorded 6ec68e87 ships=3 rows=12",
            "jool-tour-recorded 6ec68e87 ships=3 rows=12",
            "jool-tylo-recorded 6ec68e87 ships=3 rows=16",
            "jool-vall-recorded 6ec68e87 ships=3 rows=12",
            "kerbin-return-recorded 6c0002fe ships=4 rows=3",
            "moho2-landing-stock c173a690 ships=3 rows=24",
        };

        // Every committed flight between planets: where its launches lie more than one window apart, one ship
        // leaves at each window, and each is the unit a loop switched on just before that window flies.
        [Fact]
        public void EveryCommittedReaimLoop_LeavesAtEveryWindow_EachShipAsBuiltForItsOwn()
        {
            var bad = new List<string>();
            var rows = new List<string>();
            using (new StockReaimBodies())
                foreach (string fx in FixtureCorpus.FixturesWithTrees())
                {
                    World world = Load(fx);
                    foreach (RecordingTree tree in world.Trees)
                    {
                        Mission mission = Loop(tree, 1.0, 1.0);
                        GhostPlaybackLogic.LoopUnitSet set = Build(world, mission);
                        foreach (GhostPlaybackLogic.LoopUnit unit in set.UnitsByOwner.Values.Where(u => u.IsReaim && u.OwnerIndex < world.Committed.Count))
                        {
                            string row = fx + " " + tree.Id.Substring(0, 8);
                            int windows = MissionLoopUnitBuilder.WindowsPerLaunch(unit);
                            if (set.Ships == null || !set.Ships.TryGet(unit.OwnerIndex, out GhostPlaybackLogic.FlightShips ships))
                            {
                                if (windows > 1)
                                    bad.Add(row + " windows=" + windows + " but one ship");
                                continue;
                            }
                            rows.Add(row + " ships=" + ships.Count + " rows=" + set.Ships.Rows.Count);
                            Check(row, world, tree, set, ships, windows, bad);
                        }
                    }
                }
            foreach (string row in rows)
                output.WriteLine(row);
            Assert.True(bad.Count == 0, bad.Count + " of them:\n" + string.Join("\n", bad.Take(40)));
            Assert.Equal(ExpectedShips, rows);
        }

        // A ship that finishes its run keeps the unit it left with, on rows that a recording merged since has moved.
        // catches: a part of it that still names the old rows, which are another recording's by then.
        [Theory]
        [InlineData("duna3-landing-stock")]
        [InlineData("moho2-landing-stock")]
        [InlineData("jool-laythe-recorded")]
        public void AUnitOnMovedRows_IsTheOneBuiltThere(string fixture)
        {
            // The clocks and the plan's pieces are shared with the unit it was: these are asked through it below.
            string[] shared = { "rowsMovedBy", "untouched", "<LineIndices>", "<AcceptedIndices>", "<TurnedIndices>", "unit" };
            using (new StockReaimBodies())
            {
                World world = Load(fixture);
                Mission[] loops = world.Trees.Select(t => Loop(t, 1.0, 1.0)).ToArray();
                GhostPlaybackLogic.LoopUnitSet before = Build(world, loops);
                int count = world.Committed.Count;
                world.Committed.Add(new Recording { RecordingId = "other", VesselName = "other" });
                GhostPlaybackLogic.LoopUnitSet then = Build(world, loops);
                var all = new List<Recording>(world.Committed);
                for (int i = 0; i < then.Ships.Rows.Count; i++)
                    all.Add(then.Ships.Rows[i]);
                string[] Text(GhostPlaybackLogic.LoopUnit unit) => new UnitText(all, count + 1, shared).Lines(unit);
                int compared = 0;
                foreach (GhostPlaybackLogic.LoopUnit old in before.UnitsByOwner.Values.Where(u => u.OwnerIndex >= count))
                {
                    GhostPlaybackLogic.LoopUnit moved = old.WithRowsMoved(1), built = then.UnitsByOwner[old.OwnerIndex + 1];
                    Assert.Equal("", string.Join("\n", Text(built).Zip(Text(moved), (b, m) => b == m ? null : b + " | " + m).Where(d => d != null).Take(8)));
                    Assert.Equal(Text(built).Length, Text(moved).Length);
                    Assert.NotEqual(Text(built), Text(old));
                    foreach (int row in built.MemberIndices)
                        for (long cycle = 0; cycle < 3; cycle++)
                            foreach (double ut in new[] { built.SpanStartUT + 1.0, built.ReaimPlan.Value.RecordedArrivalUT + 1.0 })
                                Assert.Equal(built.LaunchCutForCycle(cycle, row)?.ShiftAt(ut), moved.LaunchCutForCycle(cycle, row)?.ShiftAt(ut));
                    int[] turned = built.ReaimPlan.Value.LaterPieces?.TurnedIndices ?? new int[0];
                    Assert.Equal(turned.Select(built.RowOfPlan), (moved.ReaimPlan.Value.LaterPieces?.TurnedIndices ?? new int[0]).Select(moved.RowOfPlan));
                    output.WriteLine(fixture + " " + all[built.OwnerIndex].RecordingId + " turned=" + turned.Length);
                    compared++;
                }
                Assert.True(compared > 0);
            }
        }

        // No recorded flight is long enough against its windows to come near the limit of 20: the flight of lane FFL-30 is made up.
        [Fact]
        public void TheMadeUpFlightToEeloo_HasTheMostShipsUnderWay()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, "moho-eeloo-landing", false);
                Assert.Equal(19, f.Ships);
                // catches: a plan that solves every direction in which a leg may bend, 171 of each scan (0.8 s of 1.3).
                LoopFlight.ForgetBuilds();
                LoopFlight.ForgetSearches();
                int scans = Parsek.Reaim.BrokenPlaneTransfer.ScansSolved, directions = Parsek.Reaim.BrokenPlaneTransfer.DirectionsSolved;
                f.Build();
                scans = Parsek.Reaim.BrokenPlaneTransfer.ScansSolved - scans;
                Assert.InRange(scans, 1000, 2000);
                Assert.InRange(Parsek.Reaim.BrokenPlaneTransfer.DirectionsSolved - directions, scans / 2, 5 * scans);
                // Moho turns slowly, so each launch is asked for 31 hours: a build after the first asks none again.
                int solved = Parsek.Reaim.ReaimPlaybackResolver.Shared.MoonTurnSolves;
                GhostPlaybackLogic.LoopUnitSet again = MissionLoopUnitBuilder.Build(
                    new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, f.World.Bodies);
                Assert.Equal(18, again.Ships.Rows.Count / f.Unit.MemberIndices.Length);
                Assert.Equal(solved, Parsek.Reaim.ReaimPlaybackResolver.Shared.MoonTurnSolves);
                // catches: a build in mid-run, as at a load, that works out what each ship flies after this run (2.3 s in FFL-30).
                f.BuildAgain(f.Unit.Launches.LaunchUT(0) + 36540641.0);
                Assert.Equal(19, f.Ships);
                Assert.Equal(solved, Parsek.Reaim.ReaimPlaybackResolver.Shared.MoonTurnSolves);
            }
        }

        // A window's best day and its hour move a launch by weeks from the even step.
        // catches: a launch that is taken for one that cannot have left yet, and so starts late, in the middle of its flight.
        [Theory]
        [InlineData("moho-eeloo-landing", 4)]
        [InlineData("kerbin-eeloo-orbit", 16)]
        [InlineData("kerbin-jool-orbit", 16)]
        [InlineData("kerbin-dres-orbit", 16)]
        public void ALaunchHasLeftFromItsOwnTimeOn(string flight, int launches)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                GhostPlaybackLogic.LoopUnit unit = ForgedFlights.Play(world, flight, false).Unit;
                double earliest = 0.0;
                for (long k = 1; k < launches; k++)
                {
                    double ut = unit.Launches.LaunchUT(k);
                    earliest = Math.Min(earliest, ut - unit.PhaseAnchorUT - k * unit.CadenceSeconds);
                    Assert.True(unit.Launches.TryGetActive(ut + 1.0, out long after) && after == k, "launch " + k + " has not left: " + after);
                    Assert.True(unit.Launches.TryGetActive(ut - 1.0, out long before) && before == k - 1, "launch " + k + " left early: " + before);
                }
                output.WriteLine(flight + " earliest " + earliest.ToString("F0", IC));
                Assert.InRange(earliest, double.NegativeInfinity, -21600.0);
            }
        }

        private void Check(string row, World world, RecordingTree tree, GhostPlaybackLogic.LoopUnitSet set,
            GhostPlaybackLogic.FlightShips ships, int windows, List<string> bad)
        {
            if (ships.Count != windows)
                bad.Add(row + " ships=" + ships.Count + " windows=" + windows);
            double window = ships[0].ReaimSchedule.Value.SynodicPeriodSeconds;
            double day = Math.Abs(world.Bodies.RotationPeriod(ships[0].ReaimPlan.Value.LaunchBody));
            double room = ships[0].MoonLaunch != null ? ships[0].MoonLaunch.MoonPeriodSeconds * 1.5 : 2.0 * day;
            for (long launch = 0; launch < 4 * ships.Count; launch++)
            {
                Assert.True(ships.TryGetShip(launch, out int ship, out long cycle));
                Assert.Equal(launch, ships.LaunchOf(ship, cycle));
                double off = ships[ship].Launches.LaunchUT(cycle) - ships[0].Launches.LaunchUT(0) - launch * window;
                if (Math.Abs(off) > room)
                    bad.Add(row + " launch " + launch + " is " + off.ToString("F0", IC) + " s off its window");
            }
            var all = new List<Recording>(world.Committed);
            for (int i = 0; i < set.Ships.Rows.Count; i++)
                all.Add(set.Ships.Rows[i]);
            string[] flight = ships[0].MemberIndices.Select(m => all[m].RecordingId).OrderBy(s => s).ToArray();
            for (int ship = 1; ship < ships.Count; ship++)
            {
                GhostPlaybackLogic.LoopUnit unit = ships[ship];
                foreach (int m in unit.MemberIndices)
                {
                    if (m < world.Committed.Count || ShipRowId.ShipOf(all[m].RecordingId) != ship)
                        bad.Add(row + " ship " + ship + " plays row " + m + " " + all[m].RecordingId);
                    if (!set.TryGetUnitForMember(m, out GhostPlaybackLogic.LoopUnit of) || of.OwnerIndex != unit.OwnerIndex)
                        bad.Add(row + " ship " + ship + " row " + m + " has another unit");
                }
                if (!flight.SequenceEqual(unit.MemberIndices.Select(m => ShipRowId.Recorded(all[m].RecordingId)).OrderBy(s => s)))
                    bad.Add(row + " ship " + ship + " has other members");

                // Which vessels came with the flight is told to a unit when the set is built (WithVesselsAsRecorded).
                Assert.True(unit.OwnShips != null, row + " ship " + ship + " does not know the ships of the flight");
                GhostPlaybackLogic.LoopUnit alone = Alone(
                    world, Loop(tree, unit.PhaseAnchorUT - 0.3 * window, unit.PhaseAnchorUT - 0.3 * window))
                    .WithVesselsAsRecorded(ships[0].StationsAsRecorded, ships[0].OwnShips);
                // A launch works its turn out when it is first asked: both have been asked the same ones here.
                for (long cycle = 0; cycle < 6; cycle++)
                    if (Math.Abs(unit.Launches.LaunchUT(cycle) - alone.Launches.LaunchUT(cycle)) > 1e-3)
                        bad.Add(row + " ship " + ship + " launch " + cycle + " leaves at another time than alone");
                string[] of1 = new UnitText(all, world.Committed.Count).Lines(unit), of0 = new UnitText(all, world.Committed.Count).Lines(alone);
                output.WriteLine(row + " ship " + ship + " values=" + of1.Length.ToString(IC));
                Assert.True(of1.Length > 200, row + " values=" + of1.Length.ToString(IC));
                int differ = 0;
                for (int i = 0; i < Math.Max(of0.Length, of1.Length); i++)
                {
                    string a = i < of0.Length ? of0[i] : "-", b = i < of1.Length ? of1[i] : "-";
                    if (a != b && differ++ < 5)
                        bad.Add(row + " ship " + ship + ": alone " + a + " | ship " + b);
                }
            }
        }

        // A loop that ran before this timing began (a save made with 1.0.5) finishes what is on its way; its further
        // ships leave from then on, none is found in the middle of a flight it never started.
        [Theory]
        [InlineData("dres-orbit-recorded")]
        [InlineData("jool-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("duna-park-recorded")]
        public void LoopThatRanBefore_FurtherShipsLeaveFromTheHandOver(string fixture)
        {
            using (new StockReaimBodies())
            {
                World world = Load(fixture);
                foreach (RecordingTree tree in world.Trees)
                {
                    GhostPlaybackLogic.LoopUnitSet fresh = Build(world, Loop(tree, 1.0, 1.0));
                    if (fresh.Ships == null)
                        continue;
                    GhostPlaybackLogic.LoopUnit first = fresh.UnitsByOwner.Values.First(u => u.OwnerIndex < world.Committed.Count);
                    double window = first.ReaimSchedule.Value.SynodicPeriodSeconds;
                    for (int at = 0; at < 14; at++)
                    {
                        double fromUT = first.SpanEndUT + (at + 0.37) * 0.7 * window;
                        GhostPlaybackLogic.LoopUnitSet set = Build(world, Loop(tree, 1.0, fromUT));
                        Assert.True(set.Ships.TryGet(first.OwnerIndex, out GhostPlaybackLogic.FlightShips ships));
                        string row = fixture + " from=" + fromUT.ToString("F0", IC);
                        GhostPlaybackLogic.EarlierLoopRun earlier = ships[0].EarlierRun;
                        double lastUT = double.NaN;
                        if (earlier != null)
                        {
                            lastUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier.Unit, fromUT);
                            if (!(lastUT < earlier.UntilUT))
                                GhostPlaybackLogic.TryGetRunUnderWay(earlier.Unit, fromUT, out lastUT, out _);
                        }
                        long flown = 0;
                        for (long launch = -2 * ships.Count; flown < 3 * ships.Count; launch++)
                        {
                            Assert.True(launch < 200, row);
                            if (!ships.TryGetShip(launch, out int ship, out long cycle))
                                continue;
                            double ut = ships[ship].Launches.LaunchUT(cycle);
                            if (ship > 0)
                                Assert.True(ut >= fromUT, row + " ship " + ship + " leaves at " + ut.ToString("F0", IC));
                            if (ut < fromUT)
                                continue;
                            flown++;
                            // One window in between may stay empty while the flight finishes the run it had started.
                            if (!double.IsNaN(lastUT) && lastUT > fromUT - window)
                                Assert.True((ut - lastUT) / window > 0.4 && (ut - lastUT) / window < (ut > ships[0].PhaseAnchorUT + 1.0 ? 1.1 : 2.6),
                                    row + " launch " + launch + " leaves " + ((ut - lastUT) / window).ToString("F2", IC) + " windows after the last");
                            lastUT = ut;
                        }
                        Assert.InRange(ships.NextLaunchUT(fromUT), fromUT, fromUT + 2.1 * window);
                    }
                }
            }
        }

        // A window's own path may leave up to a fifth of a window before its even step.
        // catches: such a ship leaving weeks before the hand-over and so being found in the middle of its flight.
        [Theory]
        [InlineData("kerbin-jool-orbit", 60, 0.083)]
        [InlineData("kerbin-eeloo-orbit", 12, 0.42)]
        public void LoopThatRanBefore_NoShipLeavesEarlyOnItsWindowsOwnPath(string flight, int dates, double step)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, flight, false);
                RecordingTree tree = f.Trees.Single();
                GhostPlaybackLogic.LoopUnitSet On(double fromUT)
                {
                    Mission m = Loop(tree, 1.0, fromUT);
                    world.BuildUT = m.LoopTrueWindowsFromUT;
                    return MissionLoopUnitBuilder.Build(
                        new[] { m }, f.Trees, f.Committed.ToList(), 30.0, world.Bodies, TransitedBodyRotationMode.Loose);
                }
                GhostPlaybackLogic.LoopUnit first = On(1.0).UnitsByOwner.Values.First(u => u.OwnerIndex < f.Committed.Count);
                Assert.NotNull(first.PathClock);
                double window = first.ReaimSchedule.Value.SynodicPeriodSeconds;
                for (int at = 0; at < dates; at++)
                {
                    double fromUT = first.SpanEndUT + (at + 0.37) * step * window;
                    string row = flight + " from=" + fromUT.ToString("F0", IC);
                    Assert.True(On(fromUT).Ships.TryGet(first.OwnerIndex, out GhostPlaybackLogic.FlightShips ships), row);
                    for (int s = 1; s < ships.Count; s++)
                        Assert.True(ships[s].Launches.LaunchUT(0) >= fromUT, row + " ship " + s + " leaves at " +
                            ships[s].Launches.LaunchUT(0).ToString("F0", IC));
                    // Every launch still belongs to one ship, and the ships still take turns in time.
                    double lastUT = double.NegativeInfinity;
                    for (long launch = 0; launch < 4 * ships.Count; launch++)
                        if (ships.TryGetShip(launch, out int ship, out long cycle))
                        {
                            double ut = ships[ship].Launches.LaunchUT(cycle);
                            Assert.True(ut > lastUT + 0.4 * window, row + " launch " + launch);
                            lastUT = ut;
                        }
                }
            }
        }

        // catches: a loop that came from 1.0.5 to 1.0.6 between a window's even step and the launch on its own path. 1.0.6 sent no
        // ship there. The update to 1.0.7 half a window later gave it one, in the middle of a flight that never began. With both
        // updates at once the launch is still ahead and is flown.
        [Fact]
        public void LoopThatRanBefore_GetsNoShipThatLeftBeforeTheRulesOf107()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, "kerbin-jool-orbit", false);
                RecordingTree tree = f.Trees.Single();
                GhostPlaybackLogic.FlightShips On(double from106UT, double from107UT)
                {
                    Mission m = Loop(tree, 1.0, from106UT);
                    m.LoopRules107FromUT = from107UT;
                    world.BuildUT = from107UT;
                    GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                        new[] { m }, f.Trees, f.Committed.ToList(), 30.0, world.Bodies, TransitedBodyRotationMode.Loose);
                    Assert.True(set.Ships.TryGet(set.UnitsByOwner.Values.First(u => u.OwnerIndex < f.Committed.Count).OwnerIndex,
                        out GhostPlaybackLogic.FlightShips ships));
                    return ships;
                }
                // The launches of the further ships from `from` up to `to`, half a window on: only the window that is still open has one.
                List<double> LeftOver(GhostPlaybackLogic.FlightShips ships, double from, double to)
                {
                    var found = new List<double>();
                    for (int s = 1; s < ships.Count; s++)
                        for (long n = 0; n < 3; n++)
                        {
                            double ut = ships[s].Launches.LaunchUT(n);
                            if (ut >= from && ut < to)
                                found.Add(ut);
                        }
                    return found;
                }

                GhostPlaybackLogic.FlightShips all = On(1.0, 1.0);
                double window = all[0].ReaimSchedule.Value.SynodicPeriodSeconds;
                int asked = 0, flown = 0, leftOut = 0;
                // Not the windows of the first ship: those the one ship of 1.0.5 flew, so no further ship has its place there.
                for (int s = 1; s < all.Count; s++)
                    for (long n = 1; n < 120 && asked < 4 * s; n++)
                    {
                        double leavesUT = all[s].Launches.LaunchUT(n), late = leavesUT - (all[s].PhaseAnchorUT + n * all[s].CadenceSeconds);
                        if (!(late > 7200.0))
                            continue;
                        asked++;
                        double from106UT = leavesUT - 0.5 * late, from107UT = leavesUT + 0.5 * window;
                        flown += LeftOver(On(from106UT, from106UT), from106UT, from107UT).Count(ut => Math.Abs(ut - leavesUT) < 1.0);
                        GhostPlaybackLogic.FlightShips ships = On(from106UT, from107UT);
                        Assert.Null(ships[0].EarlierRun?.LoopOf106);
                        // 1.0.6 counts the windows from the first launch of the recorded flight. Where that one leaves later after its
                        // even step than this one, the window was still ahead for it and its ship is under way.
                        bool sent = Enumerable.Range(1, 3).Any(k => Math.Abs(ships[0].PhaseAnchorUT - k * window - leavesUT) < 0.25 * window
                            && ships[0].PhaseAnchorUT - k * window >= from106UT);
                        leftOut += sent ? 0 : 1;
                        Assert.Equal(sent ? 1 : 0, LeftOver(ships, from106UT, from107UT).Count);
                    }
                Assert.True(leftOut > 0, "1.0.6 left out none of the " + asked + " windows that leave after their even step");
                Assert.True(flown == asked, flown + " of " + asked + " such windows are flown with both updates at once");
            }
        }

        // The rows of the ships stand after the committed ones and follow them when a flight is committed.
        [Fact]
        public void PublishedRows_FollowTheCommittedList_AndShareNoId()
        {
            using (new StockReaimBodies())
            {
                World world = Load("jool-orbit-recorded");
                GhostPlaybackLogic.LoopUnitSet set = Build(world, world.Trees.Select(t => Loop(t, 1.0, 1.0)).ToArray());
                Assert.Same(RecordingStore.CommittedRecordings, PlaybackRows.All);
                PlaybackRows.Publish(set.Ships.Rows);
                int committed = RecordingStore.CommittedRecordings.Count, ships = set.Ships.Rows.Count;
                Assert.Equal(committed + ships, PlaybackRows.All.Count);
                Assert.Equal(PlaybackRows.All.Count, PlaybackRows.All.Select(r => r.RecordingId).Distinct().Count());
                for (int i = committed; i < PlaybackRows.All.Count; i++)
                {
                    Assert.True(PlaybackRows.IsShipRow(i));
                    Recording row = PlaybackRows.All[i];
                    int recorded = PlaybackRows.RecordedIndexOf(i);
                    Assert.Same(RecordingStore.CommittedRecordings[recorded], row.ShipRowOf);
                    Assert.Same(row.ShipRowOf.TrackSections, row.TrackSections);
                    Assert.Equal(ShipRowId.Recorded(row.RecordingId), row.ShipRowOf.RecordingId);
                }

                var before = PlaybackRows.All.Skip(committed).Select(r => r.RecordingId).ToList();
                int insertedAt = -1;
                Action<int> onInserted = i => insertedAt = i;
                RecordingStore.CommittedRecordingInserted += onInserted;
                try
                {
                    RecordingStore.AddProvisional(new Recording { RecordingId = "late", VesselName = "Late" });
                }
                finally
                {
                    RecordingStore.CommittedRecordingInserted -= onInserted;
                }
                Assert.Equal(committed, insertedAt);
                Assert.Equal("late", PlaybackRows.All[committed].RecordingId);
                Assert.Equal(before, PlaybackRows.All.Skip(committed + 1).Select(r => r.RecordingId));

                PlaybackRows.Publish(null);
                Assert.Same(RecordingStore.CommittedRecordings, PlaybackRows.All);
            }
        }

        // What each scene keeps by row index ends with a row that goes and moves with one that stays.
        [Fact]
        public void Publish_AnnouncesEveryRowThatComesAndGoes_OneByOne()
        {
            var kept = new List<string>();
            Action<int, Recording> onRemoving = (i, r) => Assert.Equal(kept[i], r.RecordingId);
            void OnRemoved(int i, Recording r, Recording by) => kept.RemoveAt(i);
            void OnInserted(int i) => kept.Insert(i, PlaybackRows.All[i].RecordingId);
            for (int i = 0; i < 4; i++)
                RecordingStore.AddProvisional(new Recording { RecordingId = "r" + i, VesselName = "r" + i });
            kept.AddRange(PlaybackRows.All.Select(r => r.RecordingId));
            ShipRows Rows(params string[] ids) => new ShipRows(ids.Select(id =>
                RecordingStore.CommittedRecordings.First(r => r.RecordingId == ShipRowId.Recorded(id))
                    .CreateShipRow(ShipRowId.ShipOf(id))).ToList());
            RecordingStore.CommittedRecordingRemoving += onRemoving;
            RecordingStore.CommittedRecordingRemoved += OnRemoved;
            RecordingStore.CommittedRecordingInserted += OnInserted;
            try
            {
                foreach (ShipRows next in new[]
                {
                    Rows("r1#ship1", "r2#ship1", "r1#ship2", "r2#ship2"),
                    Rows("r0#ship1", "r1#ship1", "r2#ship1", "r1#ship2", "r2#ship2", "r3#ship1"),
                    Rows("r2#ship1", "r2#ship2"),
                    Rows("r2#ship2", "r2#ship1"),
                    Rows("r2#ship2", "r2#ship1"),
                    ShipRows.None,
                })
                {
                    PlaybackRows.Publish(next);
                    Assert.Equal(PlaybackRows.All.Select(r => r.RecordingId), kept);
                    Assert.Equal(4 + next.Count, kept.Count);
                }
            }
            finally
            {
                RecordingStore.CommittedRecordingRemoving -= onRemoving;
                RecordingStore.CommittedRecordingRemoved -= OnRemoved;
                RecordingStore.CommittedRecordingInserted -= OnInserted;
            }
        }

        // Everything a unit holds, one value a line: rows by the recording they show.
        private sealed class UnitText
        {
            private readonly List<Recording> rows;
            private readonly int committed;
            private readonly List<string> lines = new List<string>();
            private readonly HashSet<object> seen = new HashSet<object>(new ByReference());

            private readonly string[] without;

            internal UnitText(List<Recording> rows, int committed, params string[] without)
            {
                this.rows = rows;
                this.committed = committed;
                this.without = without;
            }

            internal string[] Lines(GhostPlaybackLogic.LoopUnit unit)
            {
                Write("unit", unit, 0);
                return lines.ToArray();
            }

            private void Write(string name, object value, int depth)
            {
                if (value == null || value is Delegate || depth > 12)
                    return;
                Type type = value.GetType();
                if (value is double d) { lines.Add(name + "=" + d.ToString("G9", IC)); return; }
                if (value is float f) { lines.Add(name + "=" + f.ToString("G6", IC)); return; }
                if (value is int i)
                {
                    lines.Add(name + "=" + (i >= committed && i < rows.Count
                        ? rows.FindIndex(r => r.RecordingId == ShipRowId.Recorded(rows[i].RecordingId)) : i));
                    return;
                }
                if (value is string s) { lines.Add(name + "=" + Clean(s)); return; }
                if (value is Recording rec) { lines.Add(name + "=" + ShipRowId.Recorded(rec.RecordingId)); return; }
                if (value is RecordingTree tree) { lines.Add(name + "=" + tree.Id); return; }
                if (type.IsPrimitive || type.IsEnum) { lines.Add(name + "=" + value); return; }
                if (type.FullName.StartsWith("UnityEngine", StringComparison.Ordinal)
                    || type.FullName.Contains("StockBodies") || type.Namespace == "System.Reflection")
                    return;
                if (!type.IsValueType && !seen.Add(value))
                    return;
                if (value is IDictionary map)
                {
                    int at = 0;
                    foreach (DictionaryEntry e in map)
                    {
                        Write(name + ".key" + at, e.Key, depth + 1);
                        Write(name + ".val" + at++, e.Value, depth + 1);
                    }
                    return;
                }
                if (value is IEnumerable list)
                {
                    int at = 0;
                    foreach (object e in list)
                        Write(name + "[" + at++ + "]", e, depth + 1);
                    return;
                }
                for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
                    // By name: .NET may list the same type's fields in another order the next time it is asked.
                    foreach (FieldInfo field in t.GetFields(BindingFlags.Instance | BindingFlags.Public
                        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.Name, StringComparer.Ordinal))
                    {
                        // When the loop was switched on, which is not the same day for the two.
                        if (value is Parsek.Reaim.MoonLaunchTiming && field.Name.Contains("NotBeforeUT"))
                            continue;
                        string part = field.Name.Replace("k__BackingField", "");
                        if (!without.Contains(part))
                            Write(name + "." + part, field.GetValue(value), depth + 1);
                    }
            }

            private static string Clean(string s)
            {
                for (int at; (at = s.IndexOf("#ship", StringComparison.Ordinal)) >= 0;)
                {
                    int end = at + 5;
                    while (end < s.Length && char.IsDigit(s[end]))
                        end++;
                    s = s.Remove(at, end - at);
                }
                return s;
            }

            private sealed class ByReference : IEqualityComparer<object>
            {
                bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
                int IEqualityComparer<object>.GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
            }
        }
    }
}
