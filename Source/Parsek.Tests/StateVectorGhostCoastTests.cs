using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo MAP-ICON-MISSING-ON-A-COAST-AFTER-SAMPLES: a map ghost made from recorded samples (beside a station, in a climb)
    /// goes over to the orbit segment when its recorded coast begins. A state-vector update is refused inside a coast, so a
    /// ghost left on it had no icon until the next samples.
    /// </summary>
    [Collection("Sequential")]
    public class StateVectorGhostCoastTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StateVectorGhostCoastTests()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = logLines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Samples beside a station from 100, a coast stored as an orbit from 200 to 800 (its segment ends at 700), samples again.
        private static Recording SamplesThenCoast(ReferenceFrame before = ReferenceFrame.Relative) => new Recording
        {
            RecordingId = "coast-after-samples",
            VesselName = "Tug",
            Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100, bodyName = "Mun", altitude = 5 },
                new TrajectoryPoint { ut = 900, bodyName = "Mun", altitude = 5 },
            },
            TrackSections = new List<TrackSection>
            {
                new TrackSection { startUT = 100, endUT = 200, referenceFrame = before },
                new TrackSection { startUT = 200, endUT = 800, referenceFrame = ReferenceFrame.OrbitalCheckpoint },
                new TrackSection { startUT = 800, endUT = 900, referenceFrame = ReferenceFrame.Absolute },
            },
            OrbitSegments = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 150, endUT = 700, bodyName = "Mun", semiMajorAxis = 250000, eccentricity = 0.1, epoch = 150 },
            },
        };

        [Theory]
        [InlineData(150.0, false)] // beside the station: the samples go on
        [InlineData(199.9, false)]
        [InlineData(200.1, true)]
        [InlineData(500.0, true)]
        [InlineData(699.0, true)]
        [InlineData(750.0, false)] // a coast no segment covers
        [InlineData(850.0, false)]
        [InlineData(950.0, false)]
        public void OnlyInsideARecordedCoast_TheSegmentTakesOver(double ut, bool takesOver)
        {
            foreach (ReferenceFrame before in new[] { ReferenceFrame.Relative, ReferenceFrame.Absolute })
            {
                Recording rec = SamplesThenCoast(before);
                Assert.Equal(takesOver, GhostMapPresence.TryFindCoastSegmentForStateVectorGhost(rec, rec.OrbitSegments, ut, out OrbitSegment segment));
                Assert.Equal(takesOver ? 250000.0 : 0.0, segment.semiMajorAxis);
            }
        }

        [Fact]
        public void WithNothingRecorded_NothingTakesOver()
        {
            Assert.False(GhostMapPresence.TryFindCoastSegmentForStateVectorGhost(null, null, 500.0, out _));
            Assert.False(GhostMapPresence.TryFindCoastSegmentForStateVectorGhost(new Recording(), new List<OrbitSegment>(), 500.0, out _));
            Assert.False(GhostMapPresence.TryFindCoastSegmentForStateVectorGhost(SamplesThenCoast(), null, 500.0, out _));
        }

        /// <summary>The whole pass of the flight map, as after a jump in time into the coast: the ghost is on the segment list
        /// from that tick, so the next tick draws it like any other ghost on an orbit.</summary>
        [UnityEntryFact]
        public void AJumpIntoTheCoast_PutsTheGhostOnItsOrbit()
        {
            Recording rec = SamplesThenCoast();
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            GhostMapPresence.flightStateVectorOrbitTrajectories[0] = rec;

            StateVectorPass(500.0);

            Assert.Empty(GhostMapPresence.flightStateVectorOrbitTrajectories);
            Assert.Equal(("Mun", 250000.0, 0.1), GhostMapPresence.flightLastMapOrbitByIndex[0]);
            Assert.Contains(logLines, l => l.Contains("[Policy]") && l.Contains("goes over to its coast: effUT=500.0 body=Mun"));
        }

        // From beside a station of Ike home to Kerbin: coasts round four bodies, a burn under samples between the last two.
        private static Recording HomeFromIke()
        {
            TrackSection Section(double from, double to, ReferenceFrame frame) => new TrackSection { startUT = from, endUT = to, referenceFrame = frame };
            OrbitSegment Coast(double from, double to, string body, double sma)
                => new OrbitSegment { startUT = from, endUT = to, bodyName = body, semiMajorAxis = sma, eccentricity = 0.2, epoch = from };
            return new Recording
            {
                RecordingId = "home-from-ike",
                VesselName = "Tug",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100, bodyName = "Ike", altitude = 5 },
                    new TrajectoryPoint { ut = 5000, bodyName = "Kerbin", altitude = 5 },
                },
                TrackSections = new List<TrackSection>
                {
                    Section(100, 200, ReferenceFrame.Relative), Section(200, 1000, ReferenceFrame.OrbitalCheckpoint),
                    Section(1000, 2000, ReferenceFrame.OrbitalCheckpoint), Section(2000, 3000, ReferenceFrame.OrbitalCheckpoint),
                    Section(3000, 3100, ReferenceFrame.Absolute), Section(3100, 5000, ReferenceFrame.OrbitalCheckpoint),
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    Coast(200, 1000, "Ike", 2e5), Coast(1000, 2000, "Duna", 5e6), Coast(2000, 3000, "Sun", 1.6e10), Coast(3100, 5000, "Kerbin", 9e6),
                },
            };
        }

        /// <summary>One jump from beside the station over whole pieces into another body's space (FFL-121, FFL-96: no icon for the rest of
        /// the launch). Nothing of the pieces between is needed: every tick asks where the recording is now.</summary>
        [UnityEntryFact]
        public void AJumpOverSeveralPieces_PutsTheGhostOnTheOrbitItIsOnThen()
        {
            Recording rec = HomeFromIke();
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            foreach ((double ut, string body) in new[] { (500.0, "Ike"), (1500.0, "Duna"), (2500.0, "Sun"), (4000.0, "Kerbin") })
            {
                GhostMapPresence.ClearFlightMapPresenceState();
                GhostMapPresence.flightStateVectorOrbitTrajectories[0] = rec;
                GhostMapPresence.flightStateVectorCachedIndices[0] = 0;

                StateVectorPass(ut);

                Assert.Empty(GhostMapPresence.flightStateVectorOrbitTrajectories);
                Assert.Equal(body, GhostMapPresence.flightLastMapOrbitByIndex[0].body);
                Assert.Contains(logLines, l => l.Contains("goes over to its coast: ") && l.Contains("body=" + body));
            }
        }

        private static void StateVectorPass(double ut)
        {
            MethodInfo pass = typeof(GhostMapPresence).GetMethod("RunFlightMapStateVectorUpdatePass", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(pass);
            pass.Invoke(null, new object[] { ut, GhostPlaybackLogic.LoopUnitSet.Empty, (IReadOnlyList<Recording>)RecordingStore.CommittedRecordings });
        }
    }
}
