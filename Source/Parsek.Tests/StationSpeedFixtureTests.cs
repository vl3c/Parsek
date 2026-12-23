using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ROUTE-STATION-SPEED-CHECK-FALSE-MOVED: on the committed interbody-route-recorded
    /// save, where no station moved, the station speed check read the Mun Depot as moved (38.8 m/s
    /// off) because one recorded sample sat a physics frame off its UT and a single 0.22 s pair
    /// decided the velocity. Every recorded meeting with either depot must read the live orbit
    /// the save holds as a match, with a velocity, within a fraction of the speed limit.
    /// </summary>
    [Collection("Sequential")]
    public class StationSpeedFixtureTests : IDisposable
    {
        private const double MunMu = 6.5138398e10;
        private const double DunaMu = 3.0136321e11;

        // Stock 1.12.5 body constants (radius, gravParameter, rotationPeriod, initialRotation).
        private static BodyRotation? Bodies(string name)
        {
            switch (name)
            {
                case "Mun":
                    return new BodyRotation { BodyName = "Mun", Radius = 200000.0, GravParameter = MunMu,
                        RotationPeriod = 138984.376574476, InitialRotationDeg = 230.0, Rotates = true };
                case "Duna":
                    return new BodyRotation { BodyName = "Duna", Radius = 320000.0, GravParameter = DunaMu,
                        RotationPeriod = 65517.859375, InitialRotationDeg = 90.0, Rotates = true };
                default:
                    return StationMeetingPointTests.Bodies(name);
            }
        }

        public StationSpeedFixtureTests()
        {
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
        }

        private static string FixtureDir => Path.Combine(
            OptimizerRepeatPassSweepTests.RepoRoot(), "harness", "fixtures", "saves", "interbody-route-recorded");

        // The live orbits persistent.sfs holds for the two depots (VESSEL ORBIT nodes).
        private static StationLiveOrbit MunDepot => new StationLiveOrbit
        {
            Found = true,
            Elements = new OrbitSegment
            {
                bodyName = "Mun", semiMajorAxis = 349675.98913937353, eccentricity = 0.012875802628852129,
                inclination = 0.6169470962529201, argumentOfPeriapsis = 194.34892643469479,
                longitudeOfAscendingNode = 127.43013697261017, meanAnomalyAtEpoch = 5.562863098176611,
                epoch = 83758638.711843729,
            },
            BodyGravParameter = MunMu,
            BodyRadius = 200000.0,
        };

        private static StationLiveOrbit DunaDepot => new StationLiveOrbit
        {
            Found = true,
            Elements = new OrbitSegment
            {
                bodyName = "Duna", semiMajorAxis = 559456.52107411169, eccentricity = 0.0084913474480726517,
                inclination = 0.63975792324015879, argumentOfPeriapsis = 209.50263273690817,
                longitudeOfAscendingNode = 63.259040995199257, meanAnomalyAtEpoch = 1.0399919858521034,
                epoch = 83758491.17245546,
            },
            BodyGravParameter = DunaMu,
            BodyRadius = 320000.0,
            BodyHasAtmosphere = true,
            BodyAtmosphereDepth = 50000.0,
        };

        private static List<string> ReadMeetings(uint stationPid, StationLiveOrbit live, out int withVelocity)
        {
            var lines = new List<string>();
            withVelocity = 0;
            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec.TrackSections == null)
                        continue;
                    foreach (TrackSection sec in rec.TrackSections)
                    {
                        if (sec.referenceFrame != ReferenceFrame.Relative)
                            continue;
                        bool owner = rec.VesselPersistentId == stationPid;
                        if (!owner && sec.anchorVesselId != stationPid)
                            continue;
                        if (!StationMeetingPointMath.TryFromRelativeSection(sec, sec.startUT, owner, Bodies,
                                out StationMeetingPoint m))
                            continue;
                        lines.Add(Judge("relative " + rec.RecordingId + " @" + sec.startUT.ToString("R", CultureInfo.InvariantCulture),
                            m, live, ref withVelocity));
                    }
                }
                if (tree.BranchPoints == null)
                    continue;
                foreach (BranchPoint bp in tree.BranchPoints)
                {
                    if (bp.Type != BranchPointType.Dock || bp.TargetVesselPersistentId != stationPid
                        || bp.ParentRecordingIds == null || bp.ParentRecordingIds.Count != 1
                        || !tree.Recordings.TryGetValue(bp.ParentRecordingIds[0], out Recording parent))
                        continue;
                    Recording stack = null;
                    if (bp.ChildRecordingIds != null && bp.ChildRecordingIds.Count == 1)
                        tree.Recordings.TryGetValue(bp.ChildRecordingIds[0], out stack);
                    if (!StationMeetingPointMath.TryFromDockBranchPoint(parent, bp.UT, stack, null, Bodies,
                            out StationMeetingPoint m))
                        continue;
                    lines.Add(Judge("dock " + bp.Id, m, live, ref withVelocity));
                }
            }
            return lines;
        }

        private static string Judge(string label, in StationMeetingPoint m, in StationLiveOrbit live, ref int withVelocity)
        {
            StationOrbitMatchResult r = StationOrbitMatch.Classify(m, null, live);
            if (m.HasVelocity)
                withVelocity++;
            bool ok = r.Class == StationOrbitClass.Match
                && (!m.HasVelocity || r.SpeedDeltaMetersPerSecond <= 1.0);
            return (ok ? "ok " : "BAD ") + label + " class=" + r.Class + " source=" + m.Source
                + " velocity=" + m.VelocitySource
                + " miss=" + r.MissDistanceMeters.ToString("F1", CultureInfo.InvariantCulture)
                + " speedDelta=" + r.SpeedDeltaMetersPerSecond.ToString("F3", CultureInfo.InvariantCulture);
        }

        [Theory]
        [InlineData(4277041026u, "Mun")]
        [InlineData(1413036399u, "Duna")]
        public void EveryRecordedMeetingWithAnUnmovedDepot_ReadsMatchWithItsVelocity(uint stationPid, string body)
        {
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(FixtureDir) > 0, "fixture did not load");
            StationLiveOrbit live = body == "Mun" ? MunDepot : DunaDepot;
            List<string> lines = ReadMeetings(stationPid, live, out int withVelocity);
            string report = string.Join("\n", lines);
            Assert.True(lines.Count > 0, "no recorded meeting with the " + body + " depot");
            Assert.True(withVelocity > 0, "no meeting carried a velocity:\n" + report);
            Assert.False(lines.Any(l => l.StartsWith("BAD ", StringComparison.Ordinal)), report);
        }

        // Lane RDK-6: after its delivery the player flew Station B back onto the ship. Nobody moved B after
        // the flight, so its route must run.
        [Fact]
        public void AStationFlownDuringTheRecording_ReadsMatchWhereNobodyMovedItAfterwards()
        {
            const uint stationB = 2710513000u;
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load(
                "bdock-station-flown-recorded", "b2e446d00feb4ee299b7ceee65421a1a");
            BranchPoint dock = f.Tree.BranchPoints
                .Where(b => b.Type == BranchPointType.Dock && b.TargetVesselPersistentId == stationB)
                .OrderBy(b => b.UT).First();
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(
                f.Tree.Recordings[dock.ParentRecordingIds[0]], dock.UT, f.Tree.Recordings[dock.ChildRecordingIds[0]],
                null, StationMeetingPointTests.Bodies, out StationMeetingPoint m));
            StationLiveOrbit live = f.Source.Live[stationB];
            StationOrbitMatchResult r = StationOrbitMatch.Classify(m, null, live);
            string read = r.Class + " " + r.SpeedDeltaMetersPerSecond.ToString("F3", CultureInfo.InvariantCulture)
                + " m/s, " + r.MissDistanceMeters.ToString("F0", CultureInfo.InvariantCulture) + " m";
            Assert.True(r.Class == StationOrbitClass.Match, read);
            Assert.InRange(r.SpeedDeltaMetersPerSecond, 1.85, 1.95);

            // The first section alone read 2.52 m/s.
            StationMeetingPoint stubOnly = m;
            stubOnly.HasSettledVelocity = false;
            StationOrbitMatchResult before = StationOrbitMatch.Classify(stubOnly, null, live);
            Assert.True(before.MovedBySpeed);
            Assert.InRange(before.SpeedDeltaMetersPerSecond, 2.50, 2.55);

            // Pushed further by the player after the flight, it still holds the route.
            live.Elements.semiMajorAxis += 1500.0;
            Assert.Equal(StationOrbitClass.Moved, StationOrbitMatch.Classify(m, null, live).Class);
        }

        // The first 0.04 s after a couple reads the speed about 0.76 m/s off on every recorded dock that has
        // such a stub: the size of the misread the second reading takes out.
        [Fact]
        public void EveryRecordedDockWithAStub_MisreadsTheSpeedByUnderOneMeterPerSecond()
        {
            var rows = new List<string>();
            var bad = new List<string>();
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                OptimizerRepeatPassSweepTests.Reset();
                if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0)
                    continue;
                foreach (RecordingTree tree in RecordingStore.CommittedTrees)
                    foreach (BranchPoint bp in tree.BranchPoints ?? new List<BranchPoint>())
                    {
                        if (bp.Type != BranchPointType.Dock || bp.ParentRecordingIds?.Count != 1
                            || bp.ChildRecordingIds?.Count != 1
                            || !tree.Recordings.TryGetValue(bp.ParentRecordingIds[0], out Recording parent)
                            || !tree.Recordings.TryGetValue(bp.ChildRecordingIds[0], out Recording stack)
                            || !StationMeetingPointMath.TryFromDockBranchPoint(parent, bp.UT, stack, null,
                                b => Bodies(b) ?? StationMeetingPointTests.Bodies(b), out StationMeetingPoint m)
                            || !m.HasSettledVelocity)
                            continue;
                        double off = (m.SettledVelocity - m.InertialVelocity).magnitude;
                        rows.Add(Path.GetFileName(saveDir) + " " + bp.UT.ToString("F2", CultureInfo.InvariantCulture)
                            + " " + off.ToString("F2", CultureInfo.InvariantCulture));
                        if (!(off < 1.0))
                            bad.Add(rows[rows.Count - 1]);
                    }
            }
            OptimizerRepeatPassSweepTests.Reset();
            Assert.True(rows.Count >= 6, "the fixtures' stubs were not read: " + string.Join("; ", rows));
            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }
    }
}
