using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A loop that docks with one station and was recorded beside another vessel too (<c>dkn-dock-rewound</c>: the tug docks with
    /// DKN Station, and the docked pair is recorded beside DKN Watcher, a probe nobody docks with) is timed by the station. A
    /// second vessel that something ties to the flight is never left out.
    /// </summary>
    [Collection("Sequential")]
    public class PassedShipsTests : IDisposable
    {
        private const string Fixture = "dkn-dock-rewound", Tug = "7f68561b";
        private const uint Station = 2710523000, Watcher = 2710522000;
        private const string WatcherGuid = "39a00aa6";
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public PassedShipsTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Load()
        {
            LoopFlight f = LoopFlight.Fixture(world, Fixture, Tug);
            ParsekLog.TestSinkForTesting = log.Add;
            return f;
        }

        private static Recording TugAlone(LoopFlight f) => f.Tree.Recordings.Values.Single(r => r.VesselPersistentId != Station);
        private static Recording Docked(LoopFlight f) => f.Tree.Recordings.Values.Single(r => r.VesselPersistentId == Station);
        private static string GuidOfWatcher(LoopFlight f) => Docked(f).ForeignAnchors.Single(a => a.Pid == Watcher).Guid;

        private string Method => log.Last(l => l.Contains("Launch plan:"));
        private bool LeftOut => log.Any(l => l.Contains("docks with one station") && l.Contains("timed by that station"));

        private static void DocksWithin(LoopFlight l, double meters, double fromUT = double.NegativeInfinity)
        {
            AuditResult audit = RuleAudit.Run(l, 5, fromUT);
            List<AuditRow> docks = audit.Of(LoopEventKind.Dock).ToList();
            Assert.Equal(5, docks.Count);
            Assert.All(docks, d => Assert.True(d.MissMeters < meters, audit.Table()));
        }

        // catches: the loop leaving every 45 s and passing its station at 100 to 500 km, because a probe beside it was a second station.
        [Fact]
        public void TheProbeBesideTheStation_IsNoStation()
        {
            LoopFlight l = Load();
            Assert.StartsWith(WatcherGuid, GuidOfWatcher(l));
            Assert.DoesNotContain(l.Tree.BranchPoints, b => b.TargetVesselPersistentId == Watcher);
            l = l.Loop();
            Assert.Contains("method=whole-periods", Method);
            Assert.True(LeftOut);
            DocksWithin(l, 1.0);
            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 3);
            Assert.InRange(at[1].UT - at[0].UT, 1900.0, 2000.0);
        }

        // The ship on its way to the station is recorded beside the probe first.
        [Fact]
        public void AProbePassedBeforeTheDock_IsNoStationEither()
        {
            LoopFlight l = Load();
            Recording tug = TugAlone(l);
            TrackSection near = Docked(l).TrackSections.First(s => s.referenceFrame == ReferenceFrame.Relative && s.anchorVesselId == Watcher);
            near.startUT = tug.StartUT;
            near.endUT = tug.StartUT + 1.0;
            tug.TrackSections.Insert(0, near);
            tug.ForeignAnchors.Add(new ForeignAnchorRecord { Pid = Watcher, Guid = GuidOfWatcher(l), Name = "DKN Watcher", FirstUT = tug.StartUT });
            l = l.Loop();
            Assert.Contains("method=whole-periods", Method);
            DocksWithin(l, 1.0);
        }

        // catches: a real second station dropped. Each of these ties the probe to the flight, or leaves unknown what was met.
        [Theory]
        [InlineData("dock")]
        [InlineData("board")]
        [InlineData("recorded")]
        [InlineData("unknown")]
        public void AVesselTiedToTheFlight_IsNeverLeftOut(string tie)
        {
            LoopFlight l = Load();
            Recording docked = Docked(l);
            string guid = GuidOfWatcher(l);
            void Joins(BranchPointType how)
            {
                var after = new Recording
                {
                    RecordingId = "after", TreeId = l.Tree.Id, VesselPersistentId = Station, RecordedVesselGuid = docked.RecordedVesselGuid,
                    VesselName = docked.VesselName, ParentBranchPointId = "second", ExplicitStartUT = docked.EndUT, ExplicitEndUT = docked.EndUT + 20.0,
                };
                docked.ChildBranchPointId = "second";
                l.Tree.Recordings[after.RecordingId] = after;
                l.Tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "second", Type = how, UT = docked.EndUT, TargetVesselPersistentId = Watcher, TargetVesselGuid = guid,
                    ParentRecordingIds = new List<string> { docked.RecordingId }, ChildRecordingIds = new List<string> { after.RecordingId },
                });
            }
            if (tie == "dock")
                Joins(BranchPointType.Dock);
            else if (tie == "board")
                Joins(BranchPointType.Board);
            else if (tie == "recorded")
                l.Tree.Recordings["watcher"] = new Recording
                {
                    RecordingId = "watcher", TreeId = l.Tree.Id, VesselPersistentId = Watcher, RecordedVesselGuid = guid, VesselName = "DKN Watcher",
                    ExplicitStartUT = docked.StartUT, ExplicitEndUT = docked.EndUT,
                };
            else
            {
                TrackSection lost = docked.TrackSections.First(s => s.referenceFrame == ReferenceFrame.Relative && s.anchorVesselId == Watcher);
                lost.anchorVesselId = 0;
                lost.anchorRecordingId = "not-in-the-save";
                docked.TrackSections.Add(lost);
            }
            l.Loop();
            Assert.False(LeftOut);
            Assert.Contains("station-not-usable", Method);
        }

        // catches: the ship that is up when the player updates thrown onto the new launches, and a loop left on the old ones.
        [Fact]
        public void TheRunUnderWayAtTheUpdate_EndsAsItLeft()
        {
            LoopFlight l = Load().Loop();
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 100.0 * lasts, onUT);
            // 1.0.6 sends the next ship before the last one is down.
            double apart = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT + 1.0) - onUT;
            Assert.InRange(apart, 0.5 * lasts, 1.01 * lasts);

            double updatedUT = onUT + 3.0 * apart + 0.4 * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            int seen = 0;
            for (double ut = updatedUT + 1.0; ut < updatedUT + 1.5 * lasts; ut += lasts / 11.0)
            {
                // The ships that were up at the update, each where it was, and no other.
                double[] up = FirstPassLandingTests.ShipsAt(before, ut).Values.Where(at => at - l.Unit.SpanStartUT > ut - updatedUT).ToArray();
                double[] now = FirstPassLandingTests.ShipsAt(after, ut).Values.ToArray();
                Assert.Equal(up.Length, now.Length);
                Assert.All(up.Zip(now, (a, b) => a - b), d => Assert.InRange(d, -0.05, 0.05));
                seen += up.Length;
            }
            Assert.True(seen > 3);
            DocksWithin(At(updatedUT, updatedUT + 2.0 * lasts), 1.0, updatedUT + 2.0 * lasts);
        }

        // A loop flies on to where the recording left a station that is no longer there, and so at the same times.
        [Fact]
        public void WithTheStationGone_ItGoesOnAtTheSameTimes()
        {
            List<double> with = LaunchTable.First(Load().Loop().Unit, 4).ConvertAll(x => x.UT);
            LoopFlight.ResetProduct();
            LoopFlight l = Load();
            world.RemoveStation(Station);
            List<double> without = LaunchTable.First(l.Loop().Unit, 4).ConvertAll(x => x.UT);
            Assert.Equal(with.Count, without.Count);
            Assert.All(with.Zip(without, (a, b) => a - b), apart => Assert.InRange(apart, -1.0, 1.0));
        }
    }
}
