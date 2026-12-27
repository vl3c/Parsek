using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A mission trimmed to start at an undock: the ship and the station it leaves start at the same moment, and the
    /// ship is the one the loop is about.</summary>
    [Collection("Sequential")]
    public class FirstShipTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> said = new List<string>();

        public FirstShipTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static GhostPlaybackLogic.LoopUnit FromTheUndock(LoopFlight f, double undockUT)
        {
            GhostPlaybackLogic.LoopUnit unit = f.Loop(m => m.SpanStartFloorUT = undockUT).Unit;
            Assert.Null(f.Refusal);
            Assert.Equal(undockUT, unit.SpanStartUT, 3);
            Assert.Equal(2, unit.MemberIndices.Count(i => Math.Abs(unit.MemberStartUT(i, 0.0) - unit.SpanStartUT) < 1e-6));
            return unit;
        }

        // catches: the station, committed first, taken for the ship: a watch goes on with the station when a run of the loop ends.
        [Theory]
        [InlineData("station-direct-recorded", "LSD5 Tug", "Station A")]
        [InlineData("depot-route-recorded", "Transporter", "Depot")]
        public void AMissionThatStartsAtAnUndock_IsTheShips(string fixture, string ship, string station)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            Assert.True(f.Refusal == null, f.Refusal);
            BranchPoint undock = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock
                && b.ChildRecordingIds.Any(id => f.Tree.Recordings[id].VesselName == station)).OrderBy(b => b.UT).First();
            ParsekLog.TestSinkForTesting = said.Add;
            ParsekLog.VerboseOverrideForTesting = true;

            GhostPlaybackLogic.LoopUnit unit = FromTheUndock(f, undock.UT);

            Assert.Equal(ship, f.Committed[unit.OwnerIndex].VesselName);
            Assert.Equal(unit.OwnerIndex, unit.MemberIndices[0]);
            // The station is still flown, and stands before the ship in the list.
            Assert.Equal(station, f.Committed[unit.MemberIndices[1]].VesselName);
            Assert.True(unit.MemberIndices[1] < unit.OwnerIndex);
            Assert.Contains(said, l => l.Contains("[Mission]") && l.Contains("timed by the ship '" + ship + "'") && l.Contains("not by the station '" + station + "'"));
        }

        // Lane LSD-27: the start trimmed by the two intervals before the undock, as its own steps untick them.
        // The lane's patterns read what the build writes here. With no snapshot in memory nothing tells the two
        // halves apart, the station is taken, and the three patterns that name the ship miss.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LaneLsd27_TrimmedToTheUndock_IsTimedByTheTug(bool snapshotsRead)
        {
            string spec = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(FixtureCorpus.HarnessSavesRoot())),
                "scenarios", "LSD-27-watch-loop-from-undock.toml"));
            List<string> keys = Regex.Matches(spec, "key = \"leg:([^\"]+)\", include = \"false\"").Cast<Match>()
                .Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(2, keys.Count);
            List<string> required = Regex.Match(spec, "(?s)\nrequired = \\[(.*?)\n\\]").Groups[1].Value.Split('\n')
                .Select(l => l.Trim()).Where(l => l.StartsWith("\"", StringComparison.Ordinal))
                .Select(l => l.Substring(1, l.Length - 3).Replace("\\\\", "\\")).ToList();
            Assert.Equal(8, required.Count);

            LoopFlight f = LoopFlight.Fixture(world, "station-direct-recorded");
            Assert.True(f.Refusal == null, f.Refusal);
            if (!snapshotsRead)
            {
                foreach (Recording r in f.Committed)
                    r.GhostVisualSnapshot = r.VesselSnapshot = null;
            }
            ParsekLog.TestSinkForTesting = said.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.LoopUnit unit = f.Loop(m =>
            {
                m.LoopTimeUnit = LoopTimeUnit.Sec;
                m.LoopIntervalSeconds = 20000.0;
                foreach (string key in keys)
                    Assert.True(MissionsWindowUI.ApplyIntervalInclusion(m, key, include: false));
            }).Unit;
            Assert.Null(f.Refusal);
            Assert.Equal(snapshotsRead ? "LSD5 Tug" : "Station A", f.Committed[unit.OwnerIndex].VesselName);
            Assert.Equal(59762.79, unit.Launches.NextLaunchUT(7400.0), 1);

            // The watched ship: drawn when the watch asks for it, over at the run's end, and never far from the player's station.
            int tug = f.Committed.FindIndex(r => r.RecordingId == "ce896972ebf4447ca5a03d73f00bf72a");
            Assert.InRange(unit.MemberStartUT(tug, 0.0) - unit.SpanStartUT, 1600.0, 1650.0);
            Assert.InRange(unit.MemberEndUT(tug, 0.0) - unit.SpanStartUT, 6300.0, 6310.0);
            Assert.InRange(FromStationB(f, tug, 7340.0), 0.0, 100000.0);

            // What the seam and the watch write around the build, from the code's own format strings.
            string root = unit.OwnerIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            said.Add("startloopplayback complete: mission='LSD5 Tug' tree=" + f.Tree.Id + " relaunchUt=59762.79 reachedUt=59747.79");
            said.Add("MISSIONMARK label=lsd27-watch ut=1");
            said.Add(GhostPlaybackLogic.FormatWatchedLineEndLine(unit.OwnerIndex, tug, f.Committed[tug].RecordingId, 0,
                f.Committed[tug].TerminalStateValue, 7350.07, 7350.07, true, false));
            said.Add("Overlap: hold ended, mission through-line root #" + root + " not spawned yet");
            said.Add("MISSIONMARK label=lsd27-end ut=2");
            string log = string.Join("\n", said);
            Assert.Equal(snapshotsRead ? new int[0] : new[] { 2, 3, 7 },
                Enumerable.Range(0, required.Count).Where(i => !Regex.IsMatch(log, required[i])));
        }

        private static double FromStationB(LoopFlight f, int tug, double ut)
        {
            Recording station = f.Committed.Single(r => r.RecordingId == "df422d00354c45db9a7fd0b6c6576a5e");
            Vector3d At(Recording r)
            {
                OrbitSegment s = r.OrbitSegments.Last(o => o.startUT <= ut);
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, StationMeetingPointTests.KerbinMu,
                    out BallisticExtrapolator.TwoBodyOrbit orbit));
                return orbit.GetPositionAtUT(ut);
            }
            return (At(f.Committed[tug]) - At(station)).magnitude;
        }
    }
}
