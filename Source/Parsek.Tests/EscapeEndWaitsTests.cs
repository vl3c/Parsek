using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship last seen leaving the Sun's reach, which a later flight takes over (todo
    /// ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS): until then it is on its open orbit for the flight, the map,
    /// the watch and the relays, as one that ended in orbit is (owner rule 2026-12-30). Mirrors: an escape from
    /// a planet, which goes on round the Sun, and a fall show nothing, as before.
    /// </summary>
    [Collection("Sequential")]
    public class EscapeEndWaitsTests : IDisposable
    {
        private const double End = 200, Later = 5000;
        private const double SunSma = -323782395662.5, SunEcc = 1.04798;

        public EscapeEndWaitsTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            EscapingEnding.ReadBodiesFrom(null);
        }

        public enum Ends { InOrbit, LeavesTheSun, LeavesTheSunOnItsSegment, ThrownOut, ThrownOutOnItsSegment,
            LeavesKerbin, FallsIntoTheSun, Falls }

        private static Recording First(Ends ends)
        {
            LandedShipBetweenFlightsTests.TwoFlights(false, TerminalState.Orbiting, out Recording first, out _);
            if (ends == Ends.InOrbit) return first;
            bool kerbin = ends == Ends.LeavesKerbin || ends == Ends.Falls;
            string body = kerbin ? "Kerbin" : "Sun";
            first.TerminalStateValue = TerminalState.SubOrbital;
            first.TerminalOrbitBody = body;
            first.TerminalOrbitSemiMajorAxis = kerbin ? -2000000 : SunSma;
            first.TerminalOrbitEccentricity = kerbin ? 1.5 : SunEcc;
            first.TerminalOrbitMeanAnomalyAtEpoch = 0.5;
            first.TerminalOrbitEpoch = End;
            if (ends == Ends.Falls)
            {
                first.TerminalOrbitSemiMajorAxis = 450000;
                first.TerminalOrbitEccentricity = 0.5;
            }
            if (ends == Ends.FallsIntoTheSun)
            {
                first.TerminalOrbitEccentricity = 1.0001;
                first.TerminalOrbitMeanAnomalyAtEpoch = -0.5;
            }
            for (int i = 0; i < first.Points.Count; i++)
            {
                TrajectoryPoint p = first.Points[i];
                p.bodyName = body;
                first.Points[i] = p;
            }
            first.OrbitSegments.Clear();
            // A planet's pull threw it out: before its last orbit it was on a closed one round the Sun.
            if (ends == Ends.ThrownOut || ends == Ends.ThrownOutOnItsSegment)
                first.OrbitSegments.Add(new OrbitSegment
                {
                    bodyName = "Sun", startUT = 110, endUT = 140, epoch = 110,
                    semiMajorAxis = 2e10, eccentricity = 0.2,
                });
            if (ends == Ends.LeavesTheSunOnItsSegment || ends == Ends.ThrownOutOnItsSegment)
            {
                first.Points.RemoveAt(1);
                OrbitSegment s = first.TerminalOrbitAsSegment();
                s.startUT = 150;
                s.endUT = End;
                first.OrbitSegments.Add(s);
            }
            return first;
        }

        private static bool Waits(Ends ends)
            => ends == Ends.InOrbit || ends == Ends.LeavesTheSun || ends == Ends.LeavesTheSunOnItsSegment
                || ends == Ends.ThrownOut || ends == Ends.ThrownOutOnItsSegment;

        private static void CheckOrbit(Recording rec, OrbitSegment seg)
        {
            Assert.Equal(rec.TerminalOrbitBody, seg.bodyName);
            Assert.Equal(rec.TerminalOrbitSemiMajorAxis, seg.semiMajorAxis);
            Assert.Equal(rec.TerminalOrbitEccentricity, seg.eccentricity);
            Assert.Equal(rec.TerminalOrbitMeanAnomalyAtEpoch, seg.meanAnomalyAtEpoch);
            Assert.Equal(rec.TerminalOrbitEpoch, seg.epoch);
        }

        [Theory]
        [InlineData(Ends.InOrbit)]
        [InlineData(Ends.LeavesTheSun)]
        [InlineData(Ends.LeavesTheSunOnItsSegment)]
        [InlineData(Ends.ThrownOut)]
        [InlineData(Ends.ThrownOutOnItsSegment)]
        [InlineData(Ends.LeavesKerbin)]
        [InlineData(Ends.FallsIntoTheSun)]
        [InlineData(Ends.Falls)]
        public void TheFlightCoastsAShipOnItsWayOutOfTheSunsReach(Ends ends)
        {
            Recording first = First(ends);
            bool found = ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(first, End + 10,
                out OrbitSegment seg, out _, out string source);
            Assert.True(Waits(ends) == found, source);
            if (found) CheckOrbit(first, seg);
            TerminalState? held = EscapingEnding.HoldEnding(first);
            Assert.Equal(Waits(ends) ? null : "terminal-not-orbiting",
                ParsekPlaybackPolicy.DecideHeldGhostEndOrbit(held, false, true));
            Assert.Equal(Waits(ends) ? FarWatchEndSpawnHold.Inertial : FarWatchEndSpawnHold.BodyFixed,
                FarWatchGapDecisions.ChoosePastEndHold(held));
        }

        [Theory]
        [InlineData(Ends.InOrbit)]
        [InlineData(Ends.LeavesTheSun)]
        [InlineData(Ends.LeavesTheSunOnItsSegment)]
        [InlineData(Ends.ThrownOut)]
        [InlineData(Ends.ThrownOutOnItsSegment)]
        [InlineData(Ends.LeavesKerbin)]
        [InlineData(Ends.Falls)]
        public void TheFlightMapKeepsItUntilTheLaterFlight(Ends ends)
        {
            Recording first = First(ends);
            bool Holds(double ut) => ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                first, false, false, ut, RecordingStore.CommittedRecordings, out _, out _);
            Assert.Equal(Waits(ends), Holds(End + 1));
            Assert.Equal(Waits(ends), Holds(Later - 1));
            Assert.False(Holds(Later));
        }

        // Without a later flight its end spawn waits (a time warp): the map keeps it on its orbit meanwhile.
        [Theory]
        [InlineData(Ends.InOrbit)]
        [InlineData(Ends.LeavesTheSun)]
        [InlineData(Ends.LeavesKerbin)]
        public void TheFlightMapKeepsItWhileItsOwnShipIsStillToCome(Ends ends)
        {
            Recording first = First(ends);
            first.TerminalSpawnSupersededByRecordingId = null;
            first.VesselSnapshot = new ConfigNode("VESSEL");
            Recording alone = Recording.DeepClone(first);
            RecordingStore.ResetForTesting();
            RecordingStore.AddRecordingWithTreeForTesting(alone);
            Assert.Equal(Waits(ends), ParsekPlaybackPolicy.ShouldRetainMapConicForTerminalRealSpawn(alone, false));
        }

        // The Tracking Station and the flight map's create ask for the source of the map vessel.
        [Theory]
        [InlineData(Ends.LeavesTheSun)]
        [InlineData(Ends.LeavesTheSunOnItsSegment)]
        [InlineData(Ends.ThrownOut)]
        [InlineData(Ends.ThrownOutOnItsSegment)]
        [InlineData(Ends.LeavesKerbin)]
        [InlineData(Ends.FallsIntoTheSun)]
        public void TheMapHasItsOrbitPastTheEnd_AndNotBefore(Ends ends)
        {
            Recording first = First(ends);
            GhostMapPresence.TrackingStationGhostSource Source(double ut, out OrbitSegment seg)
            {
                int cached = -1;
                return GhostMapPresence.ResolveMapPresenceGhostSource(first, false, false, ut, true, null,
                    ref cached, out seg, out _, out _);
            }
            GhostMapPresence.TrackingStationGhostSource past = Source(End + 100, out OrbitSegment orbit);
            Assert.Equal(Waits(ends) ? GhostMapPresence.TrackingStationGhostSource.TerminalOrbit : GhostMapPresence.TrackingStationGhostSource.None, past);
            if (Waits(ends)) CheckOrbit(first, orbit);
            Assert.NotEqual(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit, Source(End - 1, out _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, Source(Later + 1, out _));
            Assert.Equal(Waits(ends), ParsekFlightSpawnHost.ShouldCreateGhostMapVesselForChainTip(first));
        }

        [Theory]
        [InlineData(Ends.LeavesTheSun)]
        [InlineData(Ends.LeavesKerbin)]
        public void TheRelayIsHeldWithIt(Ends ends)
        {
            Recording first = First(ends);
            Assert.Equal(Waits(ends), GhostCommNetMath.IsContinuationHoldableEnd(
                Recording.IsEscapeTrajectoryTerminal(first), EscapingEnding.StaysOnItsPath(first)));
        }

        // catches: a planet pack's sun that itself circles another star: the ship goes on round that one.
        [Fact]
        public void OnlyTheRootBodyKeepsAShipForGood()
        {
            Recording first = First(Ends.LeavesTheSun);
            Assert.Equal(TerminalState.Orbiting, EscapingEnding.HoldEnding(first));
            EscapingEnding.ReadBodiesFrom(name =>
            {
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
                f.ParentName = "Star";
                f.SoiRadius = 1e13;
                return f;
            });
            Assert.Equal(TerminalState.SubOrbital, EscapingEnding.HoldEnding(first));
            EscapingEnding.ReadBodiesFrom(name => default(RecordingOptimizer.BodyFacts));
            Assert.Equal(TerminalState.SubOrbital, EscapingEnding.HoldEnding(first));
            Assert.Null(EscapingEnding.HoldEnding(null));
        }
    }
}
