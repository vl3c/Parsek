using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// GHOST-OF-A-DEPLOYED-PART-COMES-LATE, the lander: undocked in orbit round Minmus, its recording
    /// holds nothing for the first 16.1 s and then a coast. It is drawn from the undock on, on that
    /// coast's orbit.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitLeadInTests : IDisposable
    {
        private const double UndockUT = 1000.0;
        private const double CoastUT = 1016.1;
        private readonly List<string> logLines = new List<string>();

        public OrbitLeadInTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Lander(double startUT = UndockUT,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic,
            ReferenceFrame frame = ReferenceFrame.OrbitalCheckpoint)
        {
            var orbit = new OrbitSegment
            {
                startUT = CoastUT, endUT = 1500.0, epoch = CoastUT, bodyName = "Minmus",
                semiMajorAxis = 80000.0, eccentricity = 0.001, meanAnomalyAtEpoch = 1.0,
            };
            var last = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 1500.0, bodyName = "Minmus", altitude = 20000.0 },
                new TrajectoryPoint { ut = 1520.0, bodyName = "Minmus", altitude = 20000.0 },
            };
            var rec = new Recording
            {
                RecordingId = "rec-lander", VesselName = "Lander", ExplicitStartUT = startUT,
                Points = new List<TrajectoryPoint>(last),
                OrbitSegments = new List<OrbitSegment> { orbit },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        startUT = CoastUT, endUT = 1500.0, environment = env, referenceFrame = frame,
                        checkpoints = new List<OrbitSegment> { orbit },
                        frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = CoastUT, bodyName = "Minmus" } },
                    },
                    new TrackSection
                    {
                        startUT = 1500.0, endUT = 1520.0, environment = env, referenceFrame = ReferenceFrame.Absolute,
                        frames = last,
                    },
                },
            };
            return rec;
        }

        // catches: the lander that is not there for 16 s after it undocked.
        [Fact]
        public void TheShipIsThereFromItsUndock_OnTheOrbitItsRecordingBeginsWith()
        {
            Recording rec = Lander();
            Assert.Equal(UndockUT, GhostPlaybackEngine.ResolveGhostActivationStartUT(rec));
            foreach (double ut in new[] { UndockUT, 1008.0, 1016.0999 })
            {
                Assert.True(OrbitAcrossShortHole.TryFind(rec, ut, out OrbitSegment orbit, out int index, out int section));
                Assert.Equal(0, index);
                Assert.Equal(0, section);
                Assert.Equal(UndockUT, orbit.startUT);
                Assert.Equal(rec.OrbitSegments[0].epoch, orbit.epoch);
                int cached = -1;
                GhostMapPlacementResolver.PlacementPlan icon = GhostMapPlacementResolver.Plan(rec, ut, ref cached);
                Assert.Equal(GhostMapPlacementResolver.PlacementSource.OrbitTail, icon.Source);
                Assert.Equal("Minmus", icon.BodyName);
            }
            // Before it exists, and from its own orbit on, this rule places nothing.
            Assert.False(OrbitAcrossShortHole.TryFind(rec, UndockUT - 0.02, out _, out _, out _));
            Assert.False(OrbitAcrossShortHole.TryFind(rec, CoastUT, out _, out _, out _));
        }

        public static IEnumerable<object[]> Others()
        {
            yield return new object[] { "starts with its orbit", Lander(CoastUT), CoastUT };
            yield return new object[] { "missing for over 30 s", Lander(CoastUT - 30.5), CoastUT };
            yield return new object[] { "begins with samples", Lander(frame: ReferenceFrame.Absolute), CoastUT };
            yield return new object[] { "stands on the ground", Lander(env: SegmentEnvironment.SurfaceStationary), CoastUT };
            yield return new object[] { "in the air", Lander(env: SegmentEnvironment.Atmospheric), CoastUT };
            Recording debris = Lander();
            debris.IsDebris = true;
            yield return new object[] { "debris", debris, CoastUT };
            Recording early = Lander();
            early.Points.Insert(0, new TrajectoryPoint { ut = 1010.0, bodyName = "Minmus" });
            yield return new object[] { "a point before its first section", early, 1010.0 };
        }

        // catches: a recording the rule is not for, drawn on an orbit it was not on.
        [Theory]
        [MemberData(nameof(Others))]
        public void EveryOtherRecording_StartsWhereItDid(string what, object recording, double startUT)
        {
            var rec = (Recording)recording;
            Assert.True(startUT == GhostPlaybackEngine.ResolveGhostActivationStartUT(rec), what);
            Assert.False(OrbitAcrossShortHole.TryFind(rec, CoastUT - 0.7, out _, out _, out _), what);
        }

        // catches: the map vessel seeded on the ship's last orbit, round another planet, in its first seconds.
        [Theory]
        [InlineData(TerminalState.Orbiting, "Minmus")]
        [InlineData(TerminalState.Orbiting, "Kerbin")]
        [InlineData(TerminalState.Docked, "Kerbin")]
        [InlineData(null, "Kerbin")]
        public void OnTheMap_ItHasNoOrbitOfItsLastOnes_BeforeItsFirst(TerminalState? ending, string lastBody)
        {
            Recording rec = Lander();
            rec.TerminalStateValue = ending;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1520.0, endUT = 3000.0, epoch = 1520.0, bodyName = lastBody,
                semiMajorAxis = 250000.0, eccentricity = 0.3,
            });
            rec.TerminalOrbitBody = lastBody;
            rec.TerminalOrbitSemiMajorAxis = 250000.0;
            rec.TerminalOrbitEccentricity = 0.3;
            rec.TerminalOrbitEpoch = 1520.0;
            rec.ExplicitEndUT = 3000.0;

            foreach (double ut in new[] { UndockUT, 1008.0, 1016.0999 })
            {
                Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, MapSource(rec, ut, out _, out string reason));
                Assert.Equal("before-first-orbit", reason);
                // The plain icon shows it meanwhile, in the Tracking Station too.
                Assert.True(GhostMapPlacementResolver.IsInsidePlacementSpan(rec, ut));
            }
            Assert.False(GhostMapPlacementResolver.IsInsidePlacementSpan(rec, UndockUT - 0.02));
            if (lastBody == "Minmus")
                return; // from the first orbit on the resolver reads the live body for an end round the same planet
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Segment, MapSource(rec, 1100.0, out OrbitSegment first, out _));
            Assert.Equal("Minmus", first.bodyName);
            Assert.Equal(80000.0, first.semiMajorAxis);
        }

        private static GhostMapPresence.TrackingStationGhostSource MapSource(
            Recording rec, double ut, out OrbitSegment segment, out string reason)
        {
            int cached = -1;
            return GhostMapPresence.ResolveMapPresenceGhostSource(
                rec, false, false, ut, true, "test", ref cached, out segment, out _, out reason, allowPlacedSource: true);
        }

        private sealed class HandedTo : IGhostPositioner
        {
            public readonly List<string> Calls = new List<string>();
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add("points");
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) => Calls.Add("relative");
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) => Calls.Add("point");
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) => Calls.Add("surface");
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) => Calls.Add("orbit");
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add("loop");
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex) => default(ZoneRenderingResult);
        }

        // catches: a draw path, replay or loop, that holds the ship at its first sample meanwhile.
        [Fact]
        public void ReplayAndLoop_DrawItOnTheOrbit()
        {
            var to = new HandedTo();
            var engine = new GhostPlaybackEngine(to);
            engine.PositionInRangeGhost(0, Lander(), new GhostPlaybackState(), 1008.0, true, out bool _);
            typeof(GhostPlaybackEngine).GetMethod("PositionLoopAtPlaybackUT", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(engine, new object[] { 0, Lander(), new GhostPlaybackState(), 1008.0, true, "test" });
            Assert.Equal(new[] { "orbit", "orbit" }, to.Calls);
            Assert.Contains(logLines, l => l.Contains("Short hole flown along the orbit beside it: rec=rec-lander hole=1000.00..1016.10 orbit=after"));
        }
    }
}
