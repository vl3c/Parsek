using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A ship whose recording ends while it is still beside the station it left, and that goes on in another recording, at once
    /// or after a time nobody recorded: it leaves the real station on one coast over both (<see cref="StationLeaveCoast.In"/>;
    /// todo MOON-TURN).
    /// </summary>
    [Collection("Sequential")]
    public class LeaveIntoTheNextRecordingTests : IDisposable
    {
        private const string Flight = "kerbin-ground-mun-station-base";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LeaveIntoTheNextRecordingTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // The flight with the recording of the ship cut where it ends to be beside the Mun station; the seconds after that are not
        // recorded at all with gap, as when the player went to the Space Center and came back.
        private ForgedFlight Cut(bool gap, string flight = Flight)
        {
            ForgedFlight f = ForgedFlights.Make(world, flight);
            Recording first = f.Committed.First(r => r.TrackSections.Count > 2 && r.TrackSections[0].referenceFrame == ReferenceFrame.Relative);
            Recording then = RecordingOptimizer.SplitAtSection(first, 1);
            then.VesselPersistentId = first.VesselPersistentId;
            then.RecordedVesselGuid = first.RecordedVesselGuid;
            then.VesselName = first.VesselName;
            then.TreeId = first.TreeId;
            then.SplitRuleVersion = first.SplitRuleVersion;
            first.ChainId = then.ChainId = "cut";
            then.ChildBranchPointId = first.ChildBranchPointId;
            first.ChildBranchPointId = null;
            f.Tree.Recordings[then.RecordingId] = then;
            SplitParentLinks.RepointToTail(f.Tree, first.RecordingId, then, then.StartUT, null, "test");
            f.Committed.Insert(f.Committed.IndexOf(first) + 1, then);
            RecordingOptimizer.ReindexChain(f.Committed, first.ChainId);
            if (gap)
            {
                TrackSection coast = then.TrackSections[0];
                Assert.Equal(ReferenceFrame.OrbitalCheckpoint, coast.referenceFrame);
                then.TrackSections.RemoveAt(0);
                then.OrbitSegments.RemoveAll(s => s.endUT <= coast.endUT + 0.01);
                then.Points.RemoveAll(p => p.ut < coast.endUT - 0.01);
                then.ExplicitStartUT = coast.endUT;
                first.TerminalStateValue = TerminalState.Orbiting;
                first.ChainId = then.ChainId = null;
                var joint = new BranchPoint { Id = "back", Type = BranchPointType.VesselSwitchContinuation, UT = coast.endUT };
                joint.ParentRecordingIds.Add(first.RecordingId);
                joint.ChildRecordingIds.Add(then.RecordingId);
                f.Tree.BranchPoints.Add(joint);
                first.ChildBranchPointId = then.ParentBranchPointId = joint.Id;
            }
            return f;
        }

        // catches: a ship that steps 740 to 3,125 m over to its own path where its recording ends 10 s after the undock, because
        // the coast from the station was looked for in that recording alone.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void CutBesideTheStation_TheShipLeavesOnOneCoast(bool gap, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, Cut(gap), route);
            Assert.True(f.Refusal == null, f.Refusal);
            RuleAudit.Film film = RuleAudit.Play(f, 4);
            Assert.InRange(film.Result.WorstJump, 0.0, 5.0);
            Assert.InRange(film.Result.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(film.Result.Worst(LoopEventKind.Landing), 0.0, 5.0);
            AssertLeavesSlowly(film, f, 40.0, 40.0);
            Assert.Equal(4, log.Where(l => l.Contains("coast from the station:") && l.Contains("over 2 recording(s)")).Select(Launch).Distinct().Count());
            MarkerMatrixTests.TheMarkerStandsWithTheShip(world, f);
            MarkerMatrixTests.NoOrbitTheShipHasLeft(world, f);
        }

        private static string Launch(string line) => System.Text.RegularExpressions.Regex.Match(line, "launch=([0-9.]+)").Value;

        // catches: the player's own flight to Duna, left 45 s after the undock and flown on 188 s later, whose loop slid 9 to 17 km
        // to its own path in the last 20 s of the first recording, at up to 1,300 m/s.
        [Theory]
        [InlineData("duna-station-ike-recorded", false, 60.0)]
        [InlineData("duna-station-landing-recorded", false, 60.0)]
        // Three minutes later it is beside its second station: it moves over in that time.
        [InlineData("duna-two-stations-recorded", false, 140.0)]
        public void LeftBesideTheStationAndFlownOnLater_TheShipDoesNotSlideAway(string fixture, bool route, double metersPerSecond)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            f = route ? f.AsRoute() : f.Loop();
            Assert.True(f.Refusal == null, f.Refusal);
            RuleAudit.Film film = RuleAudit.Play(f, 3);
            Assert.InRange(film.Result.WorstJump, 0.0, 5.0);
            Assert.InRange(film.Result.Worst(LoopEventKind.Dock), 0.0, 5.0);
            AssertLeavesSlowly(film, f, 90.0, metersPerSecond);
        }

        // How fast the ship goes away from the first station it leaves, for so long after the undock.
        private void AssertLeavesSlowly(RuleAudit.Film film, LoopFlight f, double seconds, double metersPerSecond)
        {
            int looked = 0;
            foreach (IGrouping<long, AuditRow> launch in film.Result.Of(LoopEventKind.Undock).GroupBy(u => (long)u.Launch))
            {
                AuditRow undock = launch.OrderBy(u => u.LiveUT).First();
                if (!f.World.TryFindStation(undock.Event.StationPid, undock.Event.StationGuid, out uint pid))
                    continue;
                Vector3d? before = null;
                for (double ut = undock.LiveUT + 1.0; ut < undock.LiveUT + seconds; ut += 1.0)
                {
                    Assert.True(film.Where(launch.Key, ut, out ProbeGhost ship), "not drawn");
                    Vector3d beside = ship.Pos - f.World.StationPos(pid, ut);
                    if (before.HasValue)
                    {
                        looked++;
                        double speed = (beside - before.Value).magnitude;
                        Assert.True(speed <= metersPerSecond, string.Format(IC,
                            "launch {0} goes away at {1:F0} m/s {2:F0} s after the undock", launch.Key, speed, ut - undock.LiveUT));
                    }
                    before = beside;
                }
            }
            Assert.True(looked > 90, "no undock looked at");
        }

        // catches: a ship on that coast, in its second recording, that steps over when its station is moved.
        [Theory]
        [InlineData(15.0)]
        [InlineData(200.0)]
        public void WhenTheStationIsPushed_AShipOnItsWayStaysWhereItIs(double secondsAfter)
        {
            LoopFlight f = ForgedFlights.Play(world, Cut(false), false);
            AuditRow undock = RuleAudit.Run(f, 2).Of(LoopEventKind.Undock).First(u => u.Launch == 1);
            double now = undock.LiveUT + secondsAfter;
            Assert.True(world.TryFindStation(undock.Event.StationPid, undock.Event.StationGuid, out uint pid));
            Vector3d was = Place(f, now);
            world.PushStationsAlong(20.0, pid);
            world.ClockUT = now;
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.InRange((Place(f, now) - was).magnitude, 0.0, 5.0);
        }

        private static Vector3d Place(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            Vector3d at = new ReplayProbe(f).Flight(ut).Single(g => g.Placed).Pos;
            f.SetUnit(built);
            return at;
        }

        // catches: a burn in the next recording placed with the turn of other samples of it, 249 m to 22 km beside the coasts before
        // and after it, when the station is off its recorded orbit.
        [Theory]
        [InlineData("kerbin-ground-two-near-stations", false, false)]
        [InlineData("kerbin-ground-minmus-station-base", false, false)]
        [InlineData("kerbin-ground-minmus-station-base", false, true)]
        [InlineData("kerbin-ground-laythe-tylo-stations", false, false)]
        [InlineData("kerbin-ground-laythe-tylo-stations", true, false)]
        public void ABurnInTheNextRecording_StaysOnThePath_WhenTheStationsArePushed(string flight, bool gap, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, Cut(gap, flight), route);
            foreach (uint pid in world.StationPids.ToList())
                if (!world.StationOnSurface(pid))
                    world.BurnStation(pid, f.NowUT, 2.0, 0.0, 2.0);
            f.BuildAgain(f.NowUT);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.InRange(RuleAudit.Run(f, 4).WorstJump, 0.0, 5.0);
        }

        // catches: a stretch that hands over to a recording that is not the same ship's, does not follow at once, or begins beside
        // the station itself; and a dock that hands over.
        [Fact]
        public void OnlyTheSameShipsNextRecording_IsGoneOnIn()
        {
            Recording Make(string id, uint pid, double from, double to, ReferenceFrame frame) => new Recording
            {
                RecordingId = id, VesselPersistentId = pid, ExplicitStartUT = from, ExplicitEndUT = to,
                TrackSections = new List<TrackSection> { new TrackSection { referenceFrame = frame, startUT = from, endUT = to } },
            };
            Recording first = Make("a", 1, 0, 10, ReferenceFrame.Relative);
            bool GoesOn(Recording next) => StationLeaveBlend.GoesOnAlone(first, new Dictionary<string, Recording> { ["a"] = first, ["b"] = next });
            Assert.True(GoesOn(Make("b", 1, 10, 20, ReferenceFrame.OrbitalCheckpoint)));
            Assert.False(GoesOn(Make("b", 2, 10, 20, ReferenceFrame.OrbitalCheckpoint)));
            Assert.False(GoesOn(Make("b", 1, 12, 20, ReferenceFrame.OrbitalCheckpoint)));
            Assert.False(GoesOn(Make("b", 1, 10, 20, ReferenceFrame.Relative)));
            first.TerminalStateValue = TerminalState.Docked;
            Assert.False(GoesOn(Make("b", 1, 10, 20, ReferenceFrame.OrbitalCheckpoint)));
        }
    }
}
