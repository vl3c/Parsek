using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Past an Absolute section's last sample the ghost goes on to the next recorded piece instead of standing still
    /// over the ground until the section ends (<see cref="ParsekFlightGhostPositioner.FramesPastSectionEnd"/>).
    /// </summary>
    [Collection("Sequential")]
    public class SectionEndFramesTests : IDisposable
    {
        private const double Radius = 600000.0, Mu = 3.5316e12, Sma = 800000.0;
        private static readonly double DegPerSecond = Math.Sqrt(Mu / (Sma * Sma * Sma)) * 180.0 / Math.PI;

        public SectionEndFramesTests()
        {
            var bodies = new List<CelestialBody>();
            TestBodyRegistry.Install(("Kerbin", Radius, Mu));
            TestBodyRegistry.ResolveBodyByName("Kerbin", out CelestialBody kerbin);
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(kerbin, new IntPtr(1));
            bodies.Add(kerbin);
            ParsekFlight.PlaybackBodiesForTesting = bodies;
        }

        public void Dispose()
        {
            ParsekFlight.PlaybackBodiesForTesting = null;
            TestBodyRegistry.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static TrackSection Samples(double start, double end, string body, params double[] uts)
        {
            var frames = new List<TrajectoryPoint>();
            foreach (double ut in uts)
                frames.Add(new TrajectoryPoint { ut = ut, bodyName = body, altitude = 1000.0 * ut });
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = start, endUT = end, frames = frames,
            };
        }

        // A circular orbit over longitude 0 of a body that stands still, at UT 100.
        private static TrackSection Orbit(double start, double end, string body = "Kerbin") => new TrackSection
        {
            referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = start, endUT = end,
            checkpoints = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = body, startUT = start, endUT = end, semiMajorAxis = Sma, epoch = 100.0 },
            },
        };

        private static List<TrajectoryPoint> Frames(double ut, params TrackSection[] sections) => FramesOf(0, ut, sections);

        private static List<TrajectoryPoint> EndFrames(double ut, params TrackSection[] sections)
            => FramesOf(sections.Length - 1, ut, sections);

        private static List<TrajectoryPoint> FramesOf(int section, double ut, TrackSection[] sections)
        {
            Assert.True(ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                new List<TrackSection>(sections), section, out List<TrajectoryPoint> frames, out _, ut));
            return frames;
        }

        [Theory]
        [InlineData(100.0, 0.0)]
        [InlineData(101.2, 0.0)]
        // catches: the place read off the orbit of a piece turned with its planet, whose samples stay as recorded.
        [InlineData(100.0, 97.0)]
        [InlineData(101.2, -166.0)]
        public void BeforeAnOrbit_TheShipGoesOnAsTheOrbitDoes(double orbitStart, double turnedDegrees)
        {
            TrackSection orbit = Orbit(orbitStart, 300.0);
            var turned = new List<OrbitSegment>(orbit.checkpoints);
            OrbitSegment conic = turned[0];
            conic.longitudeOfAscendingNode += turnedDegrees;
            turned[0] = conic;
            TrackSection own = Samples(90.0, 100.0, "Kerbin", 90.0, 99.0);
            foreach (TrackSection next in new[] { orbit.WithLaunchOrbits(turned), WithOrbits(orbit, turned) })
            {
                List<TrajectoryPoint> frames = Frames(99.5, own, next);
                Assert.Equal(3, frames.Count);
                Assert.Equal(orbitStart, frames[2].ut, 9);
                Assert.Equal(99000.0, frames[2].altitude, 3);
                Assert.Equal((orbitStart - 99.0) * DegPerSecond, frames[2].longitude, 6);
                Assert.Equal("Kerbin", frames[2].bodyName);
            }
        }

        private static TrackSection WithOrbits(TrackSection section, List<OrbitSegment> orbits)
        {
            section.checkpoints = orbits;
            return section;
        }

        [Fact]
        // catches: a way over the ground read off the orbit after a tilt, where the samples are not tilted.
        public void ASectionTurnedTwice_KeepsTheOrbitsAsRecorded()
        {
            TrackSection recorded = Orbit(100.0, 300.0);
            TrackSection turned = recorded.WithLaunchOrbits(new List<OrbitSegment>()).WithLaunchOrbits(new List<OrbitSegment>());
            Assert.Same(recorded.checkpoints, turned.recordedCheckpoints);
            Assert.Null(recorded.recordedCheckpoints);
        }

        [Fact]
        public void TheOrbitIsLeftOut_WhereItDoesNotCarryTheShip()
        {
            TrackSection own = Samples(90.0, 100.0, "Kerbin", 90.0, 99.0);
            // Inside the section's own samples no orbit is solved, frame after frame.
            Assert.Same(own.frames, Frames(98.0, own, Orbit(100.0, 300.0)));
            // Too long without a sample for a straight way to the orbit.
            Assert.Same(own.frames, Frames(99.5, own, Orbit(99.0 + UnrecordedCoastBridge.MinHoleSeconds, 300.0)));
            Assert.NotSame(own.frames, Frames(99.5, own, Orbit(98.9 + UnrecordedCoastBridge.MinHoleSeconds, 300.0)));
            Assert.Same(own.frames, Frames(99.5, own, Orbit(100.0, 300.0, "Mun")));
            // The orbit of a landed ship is a path through the ground.
            own.environment = SegmentEnvironment.SurfaceStationary;
            Assert.Same(own.frames, Frames(99.5, own, Orbit(100.0, 300.0)));
        }

        [Fact]
        // catches: a sample of a much later return to the first body.
        public void ASampleOnAnotherBody_EndsTheSearch()
        {
            TrackSection own = Samples(90.0, 100.0, "Kerbin", 90.0, 99.0);
            Assert.Same(own.frames, Frames(99.5, own, Samples(100.0, 200.0, "Mun", 100.0), Samples(200.0, 300.0, "Kerbin", 200.0)));
        }

        [Fact]
        // catches: only the next piece's first sample, 0.04 s on, with three seconds of the section left.
        public void BeforeAPieceThatStartsEarly_ItsSamplesFillTheSection()
        {
            List<TrajectoryPoint> frames = Frames(double.NaN,
                Samples(90.0, 100.0, "Kerbin", 90.0, 97.0),
                Samples(100.0, 100.02, "Kerbin", 97.0, 97.1, 100.0, 100.02), Orbit(100.02, 300.0));
            Assert.Equal(new[] { 90.0, 97.0, 97.1, 100.0 }, frames.ConvertAll(p => p.ut));

            // And on through a piece that ends before the section does.
            frames = Frames(double.NaN,
                Samples(90.0, 100.0, "Kerbin", 90.0, 97.0),
                Samples(100.0, 100.02, "Kerbin", 97.1), Orbit(100.02, 300.0));
            Assert.Equal(new[] { 90.0, 97.0, 97.1, 100.02 }, frames.ConvertAll(p => p.ut));
        }

        private static TrackSection In(SegmentEnvironment environment, TrackSection section)
        {
            section.environment = environment;
            return section;
        }

        [Fact]
        // catches: a ship in orbit left standing over the ground for the last 1 to 3 s of its recording, up to 6 km behind.
        public void TheRecordingsOwnEnd_IsReachedAsTheShipFlew()
        {
            // One sample after a coast: on along the orbit it coasted in on.
            TrackSection own = Samples(98.0, 101.0, "Kerbin", 99.0);
            List<TrajectoryPoint> frames = EndFrames(100.5, Orbit(50.0, 98.0), own);
            Assert.Equal(new[] { 99.0, 101.0 }, frames.ConvertAll(p => p.ut));
            Assert.Equal(2.0 * DegPerSecond, frames[1].longitude, 6);
            Assert.Equal(99000.0, frames[1].altitude, 3);

            // After a burn that orbit is not the ship's any more: on along its own last stretch.
            TrackSection burn = In(SegmentEnvironment.ExoPropulsive, Samples(98.0, 101.0, "Kerbin", 98.0, 99.0));
            Assert.Equal(101000.0, EndFrames(100.5, Orbit(50.0, 98.0), burn)[2].altitude, 3);
            frames = EndFrames(100.5, Orbit(50.0, 90.0),
                In(SegmentEnvironment.ExoPropulsive, Samples(90.0, 99.0, "Kerbin", 98.0, 99.0)), own);
            Assert.Equal(101000.0, frames[frames.Count - 1].altitude, 3);
        }

        [Fact]
        public void TheRecordingsOwnEnd_HoldsTheLastSample_WhereNoWayIsKnown()
        {
            // Inside the samples nothing is solved.
            TrackSection own = Samples(90.0, 101.0, "Kerbin", 98.0, 99.0);
            Assert.Same(own.frames, EndFrames(98.5, own));
            // On the ground and in the air.
            foreach (SegmentEnvironment e in new[] { SegmentEnvironment.SurfaceStationary, SegmentEnvironment.SurfaceMobile,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.Approach })
                Assert.Same(own.frames, EndFrames(100.5, Orbit(50.0, 90.0), In(e, own)));
            // One sample and nothing before it, or too long without one.
            TrackSection lone = Samples(99.0, 101.0, "Kerbin", 99.0);
            Assert.Same(lone.frames, EndFrames(100.5, lone));
            TrackSection late = Samples(90.0, 99.0 + DebrisRelativePlaybackPolicy.CarryOnMaxSeconds + 0.1, "Kerbin", 98.0, 99.0);
            Assert.Same(late.frames, EndFrames(100.5, late));
        }

        [Fact]
        // catches: the ghost stepping back onto its last sample in the moment the recording ends.
        public void TheEnd_IsPastTheLastSample_OnlyForAShipInSpace()
        {
            TrackSection own = Samples(90.0, 101.0, "Kerbin", 98.0, 99.0);
            Recording rec = Of(own);
            Assert.True(GhostPlaybackEngine.EndsPastItsLastSample(rec));
            Assert.False(GhostPlaybackEngine.EndsPastItsLastSample(Of(In(SegmentEnvironment.SurfaceStationary, own))));
            Assert.False(GhostPlaybackEngine.EndsPastItsLastSample(Of(Samples(90.0, 99.0, "Kerbin", 98.0, 99.0))));
            Assert.False(GhostPlaybackEngine.EndsPastItsLastSample(Of(own, Orbit(101.0, 300.0))));
            rec.Points.Add(new TrajectoryPoint { ut = 101.0, bodyName = "Kerbin" });
            Assert.False(GhostPlaybackEngine.EndsPastItsLastSample(rec));
        }

        // catches: a made-up flight of lane SGH-5 that a load trims, cuts or gives a last sample at its end, or whose ghost
        // would leave the ship it flies beside by more than the lane allows.
        [Theory]
        [InlineData(SyntheticRecordingTests.OpenTailCoastId)]
        [InlineData(SyntheticRecordingTests.OpenTailStretchId)]
        public void TheShipOfLaneSgh5_StaysBesideTheKerbalX_ToTheEndOfItsRecording(string id)
        {
            TurnKerbin();
            double from = SyntheticRecordingTests.SinglePointHoldSaveUT, end = from + SyntheticRecordingTests.OpenTailEndOffsetSeconds;
            Recording rec = SyntheticRecordingTests.MaterializeSpawnSafetyRecording(
                SyntheticRecordingTests.OpenTailRecording(id, from), id);
            Assert.Equal(from, rec.StartUT, 6);
            Assert.Equal(end, rec.EndUT, 6);
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(new List<Recording> { rec }));
            Assert.True(GhostPlaybackEngine.EndsPastItsLastSample(rec));
            Assert.False(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _));
            Assert.Null(rec.VesselSnapshot);

            for (double ut = end - 13.0; ut <= end; ut += 0.02)
            {
                double away = (OpenTailPlace(rec, ut, stands: false) - KerbalXPlace(ut)).magnitude;
                Assert.True(away > 20.0 && away < 80.0, "at " + ut + " it is " + away + " m from the Kerbal X");
            }
            Assert.True((OpenTailPlace(rec, end, stands: true) - KerbalXPlace(end)).magnitude > 4000.0);
        }

        // catches: a pattern of lane SGH-5 that the lines of a good run do not match, or that a ghost standing still passes.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LaneSgh5_TellsAShipThatFliesOnFromOneThatStands(bool stands)
        {
            TurnKerbin();
            string spec = DepartureTurnLaneSyncTests.ReadSpec("SGH-5-ship-flies-to-its-recordings-end.toml");
            var lines = new List<string> { "MISSIONMARK label=sgh5-loaded-count-2 ", "MISSIONMARK label=sgh5-near-the-end " };
            double from = SyntheticRecordingTests.SinglePointHoldSaveUT, end = from + SyntheticRecordingTests.OpenTailEndOffsetSeconds;
            foreach (string id in new[] { SyntheticRecordingTests.OpenTailCoastId, SyntheticRecordingTests.OpenTailStretchId })
            {
                Recording rec = SyntheticRecordingTests.MaterializeSpawnSafetyRecording(SyntheticRecordingTests.OpenTailRecording(id, from), id);
                for (double ut = 468.0; ut < end; ut += 0.017)
                {
                    Vector3d real = KerbalXPlace(ut), offset = OpenTailPlace(rec, ut, stands) - real;
                    if (offset.magnitude >= GhostNearVesselTrace.MaxDistanceMeters) continue;
                    Assert.True(GhostNearVesselTrace.TrySplit(offset, real, KerbalXPlace(ut + 0.1) - real,
                        out double radial, out double along, out double cross));
                    lines.Add("[Parsek][VERBOSE][GhostNearVessel] " + GhostNearVesselTrace.FormatLine(id, 3620499050u, false, ut, 1000, radial, along, cross));
                }
                if (!stands)
                    lines.Add("[Parsek][VERBOSE][Engine] " + string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        EndpointFormat, id, 0, rec.Points[rec.Points.Count - 1].ut, rec.EndUT));
            }
            lines.Add("MISSIONMARK label=sgh5-past-the-end ");
            Assert.Contains(EndpointFormat, SourceTextCache.ReadAllText(System.IO.Path.Combine(SyntheticRecordingTests.ResolveProjectRoot(),
                "Source", "Parsek", "Ghost", "GhostPlaybackEngine.Completion.cs")));

            string log = string.Join("\n", lines);
            List<string> missed = DepartureTurnLaneSyncTests.Patterns(spec, "required").FindAll(p => !Regex.IsMatch(log, p));
            List<string> hit = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden").FindAll(p => Regex.IsMatch(log, p));
            // Standing: the two gap windows and the end of each ship, and the forbidden distance.
            Assert.True(missed.Count == (stands ? 6 : 0), string.Join("\n", missed));
            Assert.Equal(stands ? 1 : 0, hit.Count);
        }

        private static void TurnKerbin()
        {
            TestBodyRegistry.ResolveBodyByName("Kerbin", out CelestialBody kerbin);
            kerbin.rotates = true;
            kerbin.rotationPeriod = SyntheticRecordingTests.ProfileSectionsMapKerbin.RotationPeriod;
            kerbin.initialRotation = SyntheticRecordingTests.ProfileSectionsMapKerbin.InitialRotationDeg;
        }

        private const string EndpointFormat = "Endpoint past the last sample: recordingId={0} index={1} lastSampleUT={2:F2} endUT={3:F2}";

        // Where the ghost is drawn, on the straight line between two frames, or held at its last sample.
        private static Vector3d OpenTailPlace(Recording rec, double ut, bool stands)
        {
            Assert.True(ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                rec.TrackSections, rec.TrackSections.Count - 1, out List<TrajectoryPoint> frames, out _, ut));
            if (stands) ut = Math.Min(ut, rec.Points[rec.Points.Count - 1].ut);
            int k = frames.FindLastIndex(f => f.ut <= ut);
            TrajectoryPoint a = frames[k], b = frames[Math.Min(k + 1, frames.Count - 1)];
            Assert.True(double.IsNaN(a.recordedGroundClearance) && double.IsNaN(b.recordedGroundClearance), "drawn on the ground");
            return Place(a) + (Place(b) - Place(a)) * (b.ut > a.ut ? (ut - a.ut) / (b.ut - a.ut) : 0.0);
        }

        private static Vector3d KerbalXPlace(double ut)
        {
            OrbitSegment orbit = SyntheticRecordingTests.OpenTailOrbit(SyntheticRecordingTests.OpenTailCoastId, ut, ut);
            orbit.meanAnomalyAtEpoch = SyntheticRecordingTests.ChainTipDockKerbalXMna;
            return Place(SyntheticRecordingTests.ProfileSectionsMapConicPoint(orbit, ut));
        }

        private static Vector3d Place(TrajectoryPoint p)
        {
            double lat = p.latitude * Math.PI / 180.0, lon = p.longitude * Math.PI / 180.0, r = Radius + p.altitude;
            return new Vector3d(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Sin(lat), r * Math.Cos(lat) * Math.Sin(lon));
        }

        private static Recording Of(params TrackSection[] sections)
        {
            var rec = new Recording { ExplicitStartUT = sections[0].startUT, ExplicitEndUT = sections[sections.Length - 1].endUT };
            rec.TrackSections.AddRange(sections);
            rec.Points.AddRange(sections[0].frames);
            return rec;
        }

        [Fact]
        // catches: a re-aimed window with no place for the ship between a section and the orbit after it.
        public void AnAimedWindow_NamesTheSectionBeforeAShortHole()
        {
            Recording rec = ReaimedTrajectoryTests.LandingMember();
            var window = new ReaimedTrajectory(rec, new List<OrbitSegment>(rec.OrbitSegments), null,
                30.0, "Eve", "Eve", 1000.0);
            Assert.True(window.TryFindLandingTurnSection(1345.5, out int section));
            Assert.Equal(2, section);

            TrackSection later = rec.TrackSections[3];
            later.startUT = 1345.0 + UnrecordedCoastBridge.MinHoleSeconds;
            rec.TrackSections[3] = later;
            Assert.False(window.TryFindLandingTurnSection(1345.5, out _));
        }
    }
}
