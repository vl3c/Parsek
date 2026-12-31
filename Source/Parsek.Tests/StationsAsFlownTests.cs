using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using D = Parsek.Tests.StationMeetingDiagnosticTests;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped mission reads its stations as the flight knows them (<see cref="StationsAsFlown"/>): whatever
    /// happens to the real one, the loop flies on, on the launches it had, and is drawn with recorded ghosts
    /// alone. A supply route reads the real one and holds (<see cref="StationLoopCancelTests"/>).
    /// </summary>
    [Collection("Sequential")]
    public class StationsAsFlownTests : IDisposable
    {
        private const string Pad = "pad", Pair = "pair", Trio = "trio";
        private const uint A = 2710512000u, B = 2710513000u, C = 2710514000u;
        private readonly List<string> lines = new List<string>();
        private readonly List<string> said = new List<string>();

        public StationsAsFlownTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => said.Add(text);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            Forget();
            VesselNameStore.ResetForTesting();
        }

        private static void Forget()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
        }

        // ------------------------------------------------------------------ the flights

        private static F.Loaded Load(string flight)
        {
            switch (flight)
            {
                case Pad: return F.Load("depot-route-recorded", "c9ef80ee91b34de2b3717a4fb8bd1226");
                case Pair: return RouteStationLadderDirectLaneTests.LoadLane();
                default:
                    ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(System.IO.Path.Combine(
                        FixtureCorpus.HarnessSavesRoot(), RouteThreeStationStayLaneTests.Fixture)).GetNodes("RECORDING_TREE"));
                    return F.Load(RouteThreeStationStayLaneTests.Fixture, tree.GetValue("id"));
            }
        }

        private static Mission Loop(F.Loaded f, string flight)
        {
            var m = new Mission("m", f.Tree.Id, "Loop")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 20000.0,
                LoopAnchorUT = flight == Pad ? 18000.0 : flight == Pair ? 7440.0 : 16870.0,
                LoopTrueWindowsFromUT = double.NaN,
            };
            if (flight == Pair)
                MissionVesselRowBuilder.ApplyVesselInclusion(
                    MissionVesselRowBuilder.Build(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree)))
                        .Single(r => r.OwnerHeadId == "e6c11e6cd03545399e7608354c127c08"), false, m.ExcludedIntervalKeys);
            if (flight == Trio)
                foreach (MissionCompositionNode node in Nodes(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree))))
                    if (node.IsSelectable && (node.StartUT < 471.0 || node.EndUT > 8810.0 || node.HeadLegId.EndsWith("/seg1")))
                        m.ExcludedIntervalKeys.Add(node.HeadLegId);
            return m;
        }

        private static IEnumerable<MissionCompositionNode> Nodes(IEnumerable<MissionCompositionNode> roots)
            => roots.SelectMany(n => new[] { n }.Concat(Nodes(n.Children)));

        private static GhostPlaybackLogic.LoopUnitSet Build(F.Loaded f, Mission m)
            => MissionLoopUnitBuilder.Build(new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private static GhostPlaybackLogic.LoopUnit Unit(F.Loaded f, Mission m) => Assert.Single(Build(f, m).UnitsByOwner.Values);

        private static string Signature(F.Loaded f, Mission m)
            => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        // The launches of the first runs, and the laps each of them flies more than was flown.
        private static List<string> Launches(GhostPlaybackLogic.LoopUnit unit, double fromUT = 20000.0, int count = 12)
        {
            var all = new List<string>();
            double at = fromUT;
            for (int i = 0; i < count; i++)
            {
                at = GhostPlaybackLogic.NextLoopLaunchUT(unit, at + 1.0);
                string waits = "";
                if (unit.RelaunchSchedule != null && unit.RelaunchSchedule.TryGetLadderLaunchAfter(at - 0.5, out LadderLaunch l))
                    waits = " laps=" + l.Laps + " waits=" + string.Join(",", (l.Later ?? new LadderWait[0]).Select(w => w.Steps));
                all.Add(at.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + waits);
            }
            return all;
        }

        private static void Change(F.Loaded f, uint pid, string what)
        {
            StationLiveOrbit o = f.Source.Live[pid];
            switch (what)
            {
                case "gone": f.Source.Live.Remove(pid); return;
                case "raised": o.Elements.semiMajorAxis += 60000.0; break; // farther than the ship can follow it
                case "elsewhere": o.Elements.bodyName = "Mun"; break;
                case "landed": o.OnSurface = true; break;
                case "unread": o.Elements.semiMajorAxis = double.NaN; break;
            }
            f.Source.Live[pid] = o;
        }

        private static void Clock(F.Loaded f, double now)
        {
            foreach (uint pid in f.Source.Live.Keys.ToList())
            {
                StationLiveOrbit o = f.Source.Live[pid];
                o.ReadUT = now;
                f.Source.Live[pid] = o;
            }
        }

        private static IEnumerable<LoopStationApproachPlan> Docks(GhostPlaybackLogic.LoopUnit unit)
        {
            for (LoopStationApproachPlan p = unit.StationApproach; p != null; p = p.Next)
                yield return p;
        }

        // ------------------------------------------------------------------ the rule

        // catches: a loop that stops, waits or changes its launches because the player moved the real station.
        [Theory]
        [InlineData(Pad, 0u, "gone")]
        [InlineData(Pad, 0u, "raised")]
        [InlineData(Pad, 0u, "landed")]
        [InlineData(Pair, A, "gone")]
        [InlineData(Pair, A, "raised")]
        [InlineData(Pair, B, "gone")]
        [InlineData(Pair, B, "raised")]
        [InlineData(Pair, B, "elsewhere")]
        [InlineData(Pair, B, "landed")]
        [InlineData(Pair, B, "unread")]
        [InlineData(Trio, B, "raised")]
        [InlineData(Trio, C, "gone")]
        [InlineData(Trio, C, "raised")]
        public void AMovedStation_ChangesNoLaunch_AndIsDrawnAsRecorded(string flight, uint pid, string what)
        {
            F.Loaded f = Load(flight);
            Mission m = Loop(f, flight);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            Assert.All(Docks(unit), d => Assert.False(d.AsRecorded));
            if (pid == 0u)
                pid = Docks(unit).First().StationPid;
            List<string> launches = Launches(unit);
            string inPlace = Signature(f, m);

            Change(f, pid, what);
            Assert.NotEqual(inPlace, Signature(f, m));
            GhostPlaybackLogic.LoopUnitSet set = Build(f, m);
            GhostPlaybackLogic.LoopUnit moved = Assert.Single(set.UnitsByOwner.Values);
            Assert.Equal(launches, Launches(moved));
            Assert.Null(moved.EarlierRun);
            Assert.Contains(pid, moved.StationsAsRecorded);
            foreach (LoopStationApproachPlan dock in Docks(moved))
            {
                Assert.Equal(dock.StationPid == pid, dock.AsRecorded);
                if (dock.StationPid == pid)
                    Assert.All(moved.MemberIndices, i => Assert.False(dock.IsHiddenAfterDock(i)));
            }
            Assert.Contains(lines, l => l.Contains("Station of a loop: ") && l.Contains("station=" + pid + " ")
                && l.Contains("inPlace=false") && l.Contains("the loop flies to the recorded one (from=recording"));
            Assert.Empty(said);

            // Wherever it goes from there, nothing is built again.
            string away = Signature(f, m);
            if (what == "raised")
                Change(f, pid, "raised");
            Assert.Equal(away, Signature(f, m));

            // Back on its orbit it is flown to again.
            f.Source.Live[pid] = Load(flight).Source.Live[pid];
            GhostPlaybackLogic.LoopUnit back = Unit(f, m);
            Assert.Equal(launches, Launches(back));
            Assert.All(Docks(back), d => Assert.False(d.AsRecorded));
            Assert.Empty(said);
        }

        // catches: the same launches only as long as the session remembers the ones it had before the move.
        [Theory]
        [InlineData(Pad)]
        [InlineData(Pair)]
        [InlineData(Trio)]
        public void AfterALoad_WithEveryStationGone_TheLaunchesAreTheSame(string flight)
        {
            F.Loaded f = Load(flight);
            Mission m = Loop(f, flight);
            List<string> launches = Launches(Unit(f, m));
            Forget();
            f.Source.Live.Clear();
            Assert.Equal(launches, Launches(Unit(f, m)));
        }

        // A station the recordings hold no orbit of is on the orbit through its meeting, by the recorded place and
        // velocity: near enough to launch in its time, not to the second.
        [Fact]
        public void WithNoRecordedOrbit_TheMeetingGivesOne()
        {
            F.Loaded f = Load(Pad);
            Mission m = Loop(f, Pad);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            foreach (Recording r in f.Committed)
            {
                r.OrbitSegments.Clear();
                r.TerminalOrbitBody = null;
            }
            Change(f, unit.StationApproach.StationPid, "raised");
            GhostPlaybackLogic.LoopUnit moved = Unit(f, m);
            Assert.Contains(lines, l => l.Contains("the loop flies to the recorded one (from=meeting "));
            Assert.True(moved.StationApproach.AsRecorded);
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(moved, 20000.0) - GhostPlaybackLogic.NextLoopLaunchUT(unit, 20000.0), -120.0, 120.0);
        }

        // A further ship of a loop is built from its own rows, under the ids of that ship, and only what it draws
        // has a row. It has to know its stations as the recorded flight does.
        // catches: a ship's build taking every stored recording of the flight for one a later attempt replaced.
        [Theory]
        [InlineData(Pad)]
        [InlineData(Pair)]
        [InlineData(Trio)]
        public void AFurtherShip_KnowsItsStationsAsTheRecordedFlightDoes(string flight)
        {
            F.Loaded f = Load(flight);
            Mission m = Loop(f, flight);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            Change(f, unit.StationApproach.StationPid, "raised");
            lines.Clear();
            GhostPlaybackLogic.LoopUnit recorded = Unit(f, m);
            List<string> known = Known();
            Assert.Contains(known, l => l.Contains("(from=recording "));

            var rows = recorded.MemberIndices.ToDictionary(i => f.Committed[i].RecordingId, i => f.Committed[i].CreateShipRow(1));
            RecordingTree tree = f.Tree.ForShip(1, r => rows.TryGetValue(r.RecordingId, out Recording row) ? row : r.CreateShipRow(1));
            var all = new List<Recording>(f.Committed);
            all.AddRange(rows.Values);
            ParsekLog.ResetRateLimitsForTesting();
            lines.Clear();
            GhostPlaybackLogic.LoopUnit ship = Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { m.ForShip(1) }, new[] { tree }, all, 30.0, f.Source).UnitsByOwner.Values);
            Assert.Equal(known, Known());
            Assert.Equal(Launches(recorded), Launches(ship));

            List<string> Known() => lines.Where(l => l.Contains("the loop flies to the recorded one ("))
                .Select(l => l.Substring(l.IndexOf("(from=", StringComparison.Ordinal))).OrderBy(l => l, StringComparer.Ordinal).ToList();
        }

        // catches: a station moved in the middle of a run moving the ship, or starting another run.
        [Theory]
        [InlineData(Pad, 0u, 0.3)]
        [InlineData(Pair, A, 0.6)]
        [InlineData(Pair, B, 0.02)]
        [InlineData(Trio, C, 0.6)]
        [InlineData(Trio, B, 0.5)]
        public void MovedInTheMiddleOfARun_TheShipStaysWhereItIs(string flight, uint pid, double share)
        {
            F.Loaded f = Load(flight);
            Mission m = Loop(f, flight);
            GhostPlaybackLogic.LoopUnitSet was = Build(f, m);
            GhostPlaybackLogic.LoopUnit unit = was.UnitsByOwner.Values.Single();
            if (pid == 0u)
                pid = unit.StationApproach.StationPid;
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(unit, 40000.0), run = unit.SpanEndUT - unit.SpanStartUT;
            Clock(f, launch + share * run);
            Change(f, pid, "raised");
            GhostPlaybackLogic.LoopUnit moved = Unit(f, m);
            for (double ut = launch; ut < launch + 3.0 * run; ut += run / 40.0)
            {
                bool drew = GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double at, out long cycle);
                bool draws = GhostPlaybackLogic.TryComputeUnitLoopUT(moved.At(ut), ut, out double now, out long same);
                // A ship docked with the station that is moved finishes its run on its own (LeavesItsDock): the launches after it
                // come at the same times, counted anew.
                bool over = moved.EarlierRun != null && ut >= moved.EarlierRun.UntilUT;
                if (over && at >= unit.SpanEndUT)
                    continue;
                Assert.Equal((drew, drew && !over ? cycle : 0), (draws, draws && !over ? same : 0));
                if (drew)
                    Assert.InRange(now, at - 0.005, at + 0.005);
            }
        }

        // A station on its orbit but out of step with the recording times the loop as it stands; moved after
        // that, it is read as recorded and the launches do change: the run in the air is finished first.
        [Fact]
        public void AStationOutOfStep_ThatIsMovedDuringARun_TheRunIsFinishedAsStarted()
        {
            F.Loaded f = Load(Pair);
            StationLiveOrbit b = f.Source.Live[B];
            b.Elements.meanAnomalyAtEpoch += 0.7;
            f.Source.Live[B] = b;
            Mission m = Loop(f, Pair);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            Assert.False(unit.StationApproach.AsRecorded);
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(unit, 40000.0), run = unit.SpanEndUT - unit.SpanStartUT;
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunchAfter(launch - 0.5, out LadderLaunch flown));
            double over = launch + run + (flown.UndockWaits?.Sum() ?? 0.0);
            Clock(f, launch + 0.5 * run);
            Change(f, B, "raised");
            GhostPlaybackLogic.LoopUnit moved = Unit(f, m);
            Assert.NotNull(moved.EarlierRun);
            Assert.InRange(moved.EarlierRun.UntilUT, over - 0.01 * run, over + 0.01 * run);
            Assert.True(moved.EarlierRun.Unit.StationApproach.AsRecorded);
            GhostPlaybackLogic.LoopUnit now = moved.At(launch + 0.5 * run);
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, launch + 0.5 * run, out double before, out _));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(now, launch + 0.5 * run, out double after, out _));
            Assert.Equal(before, after, 3);
            Assert.Empty(said);
        }
    }

    // The same rule on the one-dock flight the route tests hold on.
    public partial class StationLoopCancelTests
    {
        // catches: the reading of a route and of a loop swapped; a loop that reads the real station through
        // another door.
        [Theory]
        [MemberData(nameof(NonMatchingStations))]
        public void ALoopFliesOn_WhereItsRouteHolds(string kind)
        {
            Fixture f = DockFixture(MatchStation());
            OrbitSegment left = D.StationElements();
            Recording station = f.Committed[1];
            station.TerminalOrbitBody = left.bodyName;
            station.TerminalOrbitSemiMajorAxis = left.semiMajorAxis;
            station.TerminalOrbitEccentricity = left.eccentricity;
            station.TerminalOrbitInclination = left.inclination;
            station.TerminalOrbitLAN = left.longitudeOfAscendingNode;
            station.TerminalOrbitArgumentOfPeriapsis = left.argumentOfPeriapsis;
            station.TerminalOrbitMeanAnomalyAtEpoch = left.meanAnomalyAtEpoch;
            station.TerminalOrbitEpoch = left.epoch;
            GhostPlaybackLogic.LoopUnit inPlace = Assert.Single(Build(f, LoopMission()).UnitsByOwner.Values);
            MissionLoopUnitBuilder.SuppressLogging = false;
            f.Source.Station = StationFor(kind);
            GhostPlaybackLogic.LoopUnitSet set = Build(f, LoopMission());
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(set.UnitsByOwner.Values);
            Assert.Contains(D.StationPid, unit.StationsAsRecorded);
            Assert.DoesNotContain(D.StationPid, inPlace.StationsAsRecorded);
            for (double ut = 0.0; ut < 1.0e5; ut += 9000.0)
                Assert.Equal(GhostPlaybackLogic.NextLoopLaunchUT(inPlace, ut), GhostPlaybackLogic.NextLoopLaunchUT(unit, ut), 0);
            Assert.Contains(logLines, l => l.Contains("inPlace=false class=" + kind));
            Assert.Empty(screenMessages);

            Route route = StationRoute();
            Assert.All(BuildBacking(f, route).UnitsByOwner.Values, u => Assert.Null(u.StationsAsRecorded));
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
        }

        // An old loop recorded before the player raised the station, and a loop recorded after: each has its own answer.
        [Fact]
        public void AnOldLoop_DoesNotTakeTheRealStationFromANewerFlight()
        {
            OrbitSegment raised = D.StationElements();
            raised.semiMajorAxis += 20000.0;
            RecordingTree old = D.DockTree(D.StationElements(), out List<Recording> committed);
            RecordingTree newer = D.DockTree(raised, out List<Recording> later);
            newer.Id = "t2";
            newer.RootRecordingId += "2";
            newer.Recordings.Clear();
            foreach (Recording r in later)
            {
                r.RecordingId += "2";
                r.TreeId = "t2";
                if (r.ChainId != null)
                    r.ChainId += "2";
                newer.Recordings[r.RecordingId] = r;
            }
            newer.BranchPoints[0].ParentRecordingIds = newer.BranchPoints[0].ParentRecordingIds.ConvertAll(id => id + "2");
            newer.BranchPoints[0].ChildRecordingIds = newer.BranchPoints[0].ChildRecordingIds.ConvertAll(id => id + "2");
            committed.AddRange(later);
            Mission Loop(string id, string tree) => new Mission(id, tree, id) { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { Loop("m1", old.Id), Loop("m2", newer.Id) }, new[] { old, newer }, committed, 30.0,
                new D.StationBodies { Station = D.LiveStation(raised) });
            Assert.Equal(2, set.Count);
            Assert.Contains(D.StationPid, set.StationsAsRecordedFor(old.RootRecordingId, committed, 0.0));
            Assert.DoesNotContain(D.StationPid, set.StationsAsRecordedFor(newer.RootRecordingId, committed, 0.0));
            Assert.Null(set.StationsAsRecordedFor("nobody", committed, 0.0));
        }

        // A method that asks the bodies of a build for one more thing finds nothing when this source lacks it, and
        // then declines without a word.
        [Fact]
        public void AnswersEverythingTheGamesBodiesAnswer()
        {
            foreach (System.Type asked in typeof(FlightGlobalsBodyInfo).GetInterfaces())
                Assert.True(asked.IsAssignableFrom(typeof(StationsAsFlown)), asked.Name);
        }
    }
}
