using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Parsek.Patches;
using Xunit;
using Source = Parsek.GhostMapPresence.TrackingStationGhostSource;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 8 (todo MAP-ICON-WHOLE-LIFE-GHOST-VESSELS): whole-life ghost map vessels.
    /// The Placed source and its one life rule, the gate table of audit A F5 (one row per gate,
    /// with the Placed source allowed), the carrier line rule, and the lifecycle mode switches
    /// that replace removals R1, R2 and R4 to R7 (a ghost crossing a segment gap or the
    /// state-vector threshold keeps its map vessel: zero remove calls).
    /// </summary>
    [Collection("Sequential")]
    public class WholeLifeGhostVesselTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody kerbin;

        public WholeLifeGhostVesselTests()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            PlaybackScopeTracker.ResetForTesting();
            kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            GhostMapPresence.FindBodyByNameForTesting = name =>
                string.Equals(name, "Kerbin", StringComparison.Ordinal) ? kerbin : null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            MapRenderTrace.FrameCounterOverrideForTesting = null;
            PlaybackScopeTracker.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- fixtures

        private static OrbitSegment Seg(double start, double end, double sma)
        {
            return new OrbitSegment
            {
                startUT = start, endUT = end, bodyName = "Kerbin", semiMajorAxis = sma,
                eccentricity = 0.01, inclination = 0.3, epoch = start
            };
        }

        private static TrajectoryPoint Pt(double ut, double alt, float speed)
        {
            return new TrajectoryPoint
            {
                ut = ut, bodyName = "Kerbin", altitude = alt, latitude = 0.1, longitude = 0.2,
                velocity = new Vector3(0f, speed, 0f)
            };
        }

        // A suborbital hop that never leaves the air: below every state-vector create threshold.
        private static Recording AirRecording(string id)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Air " + id,
                TerminalStateValue = TerminalState.SubOrbital,
                Points = new List<TrajectoryPoint>
                {
                    Pt(100, 50, 10f),
                    Pt(500, 1000, 40f),
                    Pt(900, 400, 20f),
                }
            };
        }

        // Two orbit segments with an air-free gap (a burn) between them; the points in the gap
        // are slow, so the state-vector source declines there too.
        private static Recording GapRecording(string id)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Gap " + id,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 800000,
                TerminalOrbitEccentricity = 0.01,
                TerminalOrbitInclination = 0.3,
                TerminalOrbitEpoch = 100,
                Points = new List<TrajectoryPoint>
                {
                    Pt(100, 80000, 0f),
                    Pt(450, 120000, 0f),
                    Pt(900, 200000, 0f),
                },
                OrbitSegments = new List<OrbitSegment> { Seg(200, 300, 700000), Seg(500, 600, 800000) },
            };
        }

        private static Source Resolve(IPlaybackTrajectory traj, double ut, bool allowPlaced,
            out string skipReason, out TrajectoryPoint point, bool isSuppressed = false,
            bool materialized = false, bool loopMemberInWindow = false,
            bool liveAnchorOfActiveMember = false, bool transferDescentContinuation = false)
        {
            int cached = -1;
            return GhostMapPresence.ResolveMapPresenceGhostSource(
                traj, isSuppressed, materialized, ut, true, "whole-life-test",
                ref cached, out OrbitSegment _, out point, out skipReason,
                recordingIndex: 0,
                loopMemberInWindow: loopMemberInWindow,
                liveLaunchMatchedAnchorOfActiveMember: liveAnchorOfActiveMember,
                transferMemberDescentContinuation: transferDescentContinuation,
                allowPlacedSource: allowPlaced);
        }

        private static Dictionary<int, Vessel> GhostsByIndex()
        {
            return (Dictionary<int, Vessel>)typeof(GhostMapPresence)
                .GetField("vesselsByRecordingIndex",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .GetValue(null);
        }

        private int CountLines(string fragment)
        {
            return logLines.Count(l => l.Contains(fragment));
        }

        // ---------------------------------------------------------------- the life rule

        [Theory]
        [InlineData(100.0, 100.0, true, true)]   // at the activation start
        [InlineData(99.9, 100.0, true, false)]   // before it
        [InlineData(500.0, 100.0, false, false)] // past the points and the tail
        [InlineData(500.0, 100.0, true, true)]
        [InlineData(double.NaN, 100.0, true, false)]
        [InlineData(double.PositiveInfinity, 100.0, true, false)]
        public void LifeRule_IsActivationStartAndPointsOrTail(
            double ut, double start, bool insidePointsOrTail, bool expected)
        {
            Assert.Equal(expected, GhostMapPresence.IsInsideGhostLife(ut, start, insidePointsOrTail));
        }

        [Fact]
        public void LifeRule_OverATrajectory_ReadsTheMarkersTimeGate()
        {
            var rec = AirRecording("life");
            Assert.False(GhostMapPresence.IsInsideGhostLife(rec, 99.0));
            Assert.True(GhostMapPresence.IsInsideGhostLife(rec, 100.0));
            Assert.True(GhostMapPresence.IsInsideGhostLife(rec, 900.0));
            Assert.False(GhostMapPresence.IsInsideGhostLife(rec, 901.0)); // no orbit tail
            Assert.False(GhostMapPresence.IsInsideGhostLife(null, 500.0));
        }

        // ---------------------------------------------------------------- the presence decision

        [Theory]
        // Refusals that also refuse presence inside the life (audit A F5 "keep").
        [InlineData("before-activation", true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipChainContinued, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipBranchContinued, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipVesselRemoved, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipBodyFixedPrimaryUnavailable, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipActiveReFlyRelativeLookahead, true)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipActiveReFlyRelativeUpdate, true)]
        // Reasons that only say the conic is not the path (audit A F5 "RELAX: Placed").
        [InlineData("no-orbit-data", false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipRelativeStateVectorSegmentGap, false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipStateVectorThreshold, false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipEndpointConflict, false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipUnseedableTerminalOrbit, false)]
        [InlineData("before-terminal-orbit", false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipRelativeAnchorUnresolved, false)]
        [InlineData(null, false)]
        public void PresenceRefusal_KeepsOnlyTheRefusalsThatEndOrHoldTheLife(string reason, bool refuses)
        {
            Assert.Equal(refuses, GhostMapPresence.IsPresenceRefusalReason(reason));
        }

        [Theory]
        [InlineData("no-current-segment", true, true, (int)GhostMapPresence.PlacedPresenceVerdict.Placed)]
        [InlineData("no-current-segment", false, true, (int)GhostMapPresence.PlacedPresenceVerdict.OutsideLife)]
        [InlineData("before-activation", true, true, (int)GhostMapPresence.PlacedPresenceVerdict.KeptRefusal)]
        [InlineData("no-current-segment", true, false, (int)GhostMapPresence.PlacedPresenceVerdict.NoPoint)]
        [InlineData("before-activation", false, false, (int)GhostMapPresence.PlacedPresenceVerdict.OutsideLife)]
        public void DecidePlacedPresence_Table(
            string reason, bool insideLife, bool hasPoint, int expected)
        {
            Assert.Equal((GhostMapPresence.PlacedPresenceVerdict)expected,
                GhostMapPresence.DecidePlacedPresence(reason, insideLife, hasPoint));
        }

        [Theory]
        // R1 (flight Pass 2, no covering segment)
        [InlineData("gap-between-orbit-segments", true)]
        [InlineData("left-orbit-segments", true)]
        [InlineData("continuation-taken-over", false)]
        // R2 / R5 (state-vector threshold)
        [InlineData("below-state-vector-threshold", true)]
        // R4, R6, R7 (Tracking Station refresh)
        [InlineData("tracking-station-expired", true)]
        [InlineData("tracking-station-state-vector-expired", true)]
        // Not "no conic here": loops, chain re-point (step 9), Re-Fly, bookkeeping.
        [InlineData("mission-loop-out-of-window", false)]
        [InlineData("chain-segment-replaced", false)]
        [InlineData(GhostMapPresence.TrackingStationGhostSkipActiveReFlyRelativeUpdate, false)]
        [InlineData(GhostMapPresence.PlacedToTerminalOrbitReason, false)]
        [InlineData(null, false)]
        public void ChurnRemovalReasons_AreTheSixRemovalsThatBecomeModeSwitches(string reason, bool churn)
        {
            Assert.Equal(churn, GhostMapPresence.IsWithinLifeChurnRemovalReason(reason));
        }

        [Theory]
        [InlineData((int)Source.Placed, (int)GhostMapPresence.PlacedModeOutcome.KeptPlaced)]
        [InlineData((int)Source.Segment, (int)GhostMapPresence.PlacedModeOutcome.ToConic)]
        [InlineData((int)Source.TerminalOrbit, (int)GhostMapPresence.PlacedModeOutcome.ToConic)]
        [InlineData((int)Source.EndpointTail, (int)GhostMapPresence.PlacedModeOutcome.ToConic)]
        [InlineData((int)Source.StateVector, (int)GhostMapPresence.PlacedModeOutcome.ToStateVector)]
        [InlineData((int)Source.StateVectorSoiGap, (int)GhostMapPresence.PlacedModeOutcome.ToStateVector)]
        [InlineData((int)Source.None, (int)GhostMapPresence.PlacedModeOutcome.Remove)]
        public void PlacedModeOutcome_Table(int source, int expected)
        {
            Assert.Equal((GhostMapPresence.PlacedModeOutcome)expected,
                GhostMapPresence.DecidePlacedModeOutcome((Source)source));
        }

        [Fact]
        public void PlacedRemoval_RequeuesOnlyForAnActiveReFlyHold()
        {
            Assert.True(GhostMapPresence.ShouldRequeuePlacedRemoval(
                GhostMapPresence.TrackingStationGhostSkipActiveReFlyRelativeLookahead));
            Assert.True(GhostMapPresence.ShouldRequeuePlacedRemoval(
                GhostMapPresence.TrackingStationGhostSkipActiveReFlyRelativeUpdate));
            Assert.False(GhostMapPresence.ShouldRequeuePlacedRemoval("no-state-vector-point"));
            Assert.False(GhostMapPresence.ShouldRequeuePlacedRemoval(null));
        }

        [Fact]
        public void PlacedSource_IsAMapCreateSourceButNotAConicOne()
        {
            Assert.True(GhostMapPresence.IsMapCreateAcceptedSource(Source.Placed));
            Assert.False(GhostMapPresence.IsStateVectorGhostSource(Source.Placed));
            Assert.False(GhostMapPresence.IsSegmentBearingGhostSource(Source.Placed));
            Assert.Equal("placed", GhostMapPresence.FormatTrackingStationGhostSource(Source.Placed));
        }

        // ---------------------------------------------------------------- the create point

        [Fact]
        public void CreatePoint_BracketsInsideThePointsAndHoldsTheLastOnTheTail()
        {
            var rec = AirRecording("pt");
            int cached = -1;
            Assert.False(GhostMapPresence.TrySelectPlacedCreatePoint(rec, 50.0, ref cached, out _));
            Assert.True(GhostMapPresence.TrySelectPlacedCreatePoint(rec, 300.0, ref cached, out TrajectoryPoint mid));
            Assert.Equal("Kerbin", mid.bodyName);
            Assert.True(GhostMapPresence.TrySelectPlacedCreatePoint(rec, 5000.0, ref cached, out TrajectoryPoint last));
            Assert.Equal(900.0, last.ut);
            Assert.False(GhostMapPresence.TrySelectPlacedCreatePoint(new Recording(), 300.0, ref cached, out _));
        }

        // ---------------------------------------------------------------- audit A F5, one row per gate

        // null trajectory: keep (no presence).
        [UnityEntryFact]
        public void F5_NullTrajectory_None()
        {
            Assert.Equal(Source.None, Resolve(null, 500.0, true, out _, out _));
        }

        // debris: KEEP (spent stages stay hidden).
        [UnityEntryFact]
        public void F5_Debris_None()
        {
            var rec = AirRecording("debris");
            rec.IsDebris = true;
            Assert.Equal(Source.None, Resolve(rec, 500.0, true, out string reason, out _));
            Assert.Equal("debris", reason);
        }

        // playback toggle: keep.
        [UnityEntryFact]
        public void F5_PlaybackToggleOff_None()
        {
            var rec = AirRecording("toggle");
            rec.PlaybackEnabled = false;
            Assert.Equal(Source.None, Resolve(rec, 500.0, true, out _, out _));
        }

        // isSuppressed: keep.
        [UnityEntryFact]
        public void F5_Suppressed_None()
        {
            Assert.Equal(Source.None,
                Resolve(AirRecording("supp"), 500.0, true, out _, out _, isSuppressed: true));
        }

        // already spawned / materialized: keep (a real vessel exists; never two icons).
        [UnityEntryFact]
        public void F5_Materialized_None()
        {
            Assert.Equal(Source.None,
                Resolve(AirRecording("mat"), 500.0, true, out _, out _, materialized: true));
        }

        // live-anchor-double (a loop member whose launch-matched live vessel is the live docking
        // anchor): keep.
        [UnityEntryFact]
        public void F5_LiveAnchorDouble_None()
        {
            Assert.Equal(Source.None, Resolve(AirRecording("anchor"), 500.0, true, out string reason, out _,
                materialized: true, loopMemberInWindow: true, liveAnchorOfActiveMember: true));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipLiveAnchorDouble, reason);
        }

        // transfer-member-descent-continuation: keep (the descent set owns the visual).
        [UnityEntryFact]
        public void F5_TransferMemberDescentContinuation_None()
        {
            Assert.Equal(Source.None, Resolve(AirRecording("descent"), 500.0, true, out string reason, out _,
                transferDescentContinuation: true));
            Assert.Equal("transfer-member-descent-continuation", reason);
        }

        // state-vector threshold: RELAX for presence (below it the vessel is Placed); KEEP the
        // threshold as the conic test (above it the state-vector orbit is the source).
        [UnityEntryFact]
        public void F5_StateVectorThreshold_PlacedBelowStateVectorAbove()
        {
            var rec = AirRecording("threshold");
            rec.Points[1] = Pt(500, 80000, 2200f);
            Assert.Equal(Source.StateVector, Resolve(rec, 500.0, true, out _, out _));
            Assert.Equal(Source.None, Resolve(rec, 100.0, false, out string below, out _));
            Assert.False(GhostMapPresence.IsPresenceRefusalReason(below));
            Assert.Equal(Source.Placed, Resolve(rec, 100.0, true, out _, out _));
        }

        // The F5 rows decided outside this resolver call: chain-continued / terminal-spawn-
        // superseded, body-fixed-primary-unavailable and the two active Re-Fly holds are presence
        // refusals by reason (PresenceRefusal_KeepsOnlyTheRefusalsThatEndOrHoldTheLife), as are
        // endpoint-conflict, terminal-orbit-unseedable and relative-anchor-unresolved relaxations;
        // the create-time Re-Fly deferral is the Placed create's own gate
        // (CreateGhostVesselFromPlacedPoint); the re-aim trim gap stays a Pass 1 skip before any
        // resolve; BUG-B historical-not-replayed overrides every non-None source, Placed included,
        // after the resolver in ResolveTrackingStationGhostSourceCore.

        // terminal-<X>: step 9 (MAP-ICON-GROUND-ENDINGS) flipped this row. A Landed, Splashed or
        // Destroyed ending now passes the presence gate, so inside its life the air flight takes
        // the Placed source like any open one; Recovered (the vessel leaves the map) stays None.
        [UnityEntryFact]
        public void F5_GroundEnding_PlacedInsideTheLife_RecoveredStaysNone()
        {
            var rec = AirRecording("landed");
            rec.TerminalStateValue = TerminalState.Landed;
            Assert.Equal(Source.Placed, Resolve(rec, 500.0, true, out _, out _));

            var recovered = AirRecording("recovered");
            recovered.TerminalStateValue = TerminalState.Recovered;
            Assert.Equal(Source.None, Resolve(recovered, 500.0, true, out string reason, out _));
            Assert.StartsWith("terminal", reason);
        }

        // no covering segment, no state vector, no terminal orbit ("no orbit data"): RELAX -> Placed.
        [UnityEntryFact]
        public void F5_NoOrbitDataInsideTheLife_Placed()
        {
            var rec = AirRecording("air");
            Assert.Equal(Source.None, Resolve(rec, 500.0, false, out _, out _));
            Assert.Equal(Source.Placed, Resolve(rec, 500.0, true, out _, out TrajectoryPoint point));
            Assert.Equal("Kerbin", point.bodyName);
            Assert.Contains(logLines, l => l.Contains("placed=True life=inside"));
        }

        // before-activation: keep (the ghost has not started; before its first point the
        // state-vector phase names it no-state-vector-point, which the life rule refuses too).
        [UnityEntryFact]
        public void F5_BeforeActivation_None()
        {
            Assert.Equal(Source.None, Resolve(AirRecording("early"), 50.0, true, out string reason, out _));
            Assert.False(GhostMapPresence.IsInsideGhostLife(AirRecording("early"), 50.0));
            Assert.NotNull(reason);
        }

        // gap between orbit segments, below the state-vector floor: RELAX -> Placed.
        [UnityEntryFact]
        public void F5_SegmentGap_Placed()
        {
            var rec = GapRecording("gap");
            Assert.Equal(Source.Segment, Resolve(rec, 250.0, true, out _, out _));
            Assert.NotEqual(Source.Placed, Resolve(rec, 450.0, false, out _, out _));
            Assert.Equal(Source.Placed, Resolve(rec, 450.0, true, out _, out _));
            Assert.Equal(Source.Segment, Resolve(rec, 550.0, true, out _, out _));
        }

        // before-terminal-orbit (an orbit-ending flight still in the air): RELAX -> Placed.
        [UnityEntryFact]
        public void F5_BeforeTerminalOrbit_Placed()
        {
            var rec = AirRecording("orbit-end");
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitSemiMajorAxis = 700000;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitInclination = 0.3;
            rec.TerminalOrbitEpoch = 100;
            Assert.Equal(Source.Placed, Resolve(rec, 500.0, true, out _, out _));
        }

        // no-state-vector-point outside the life: keep (the life ends with the points).
        [UnityEntryFact]
        public void F5_PastTheEndWithNoTail_None()
        {
            Assert.Equal(Source.None, Resolve(AirRecording("late"), 950.0, true, out _, out _));
        }

        // The opt-in: every caller that does not ask for Placed resolves exactly as before.
        [UnityEntryFact]
        public void F5_WithoutTheOptIn_NoRowEverResolvesPlaced()
        {
            foreach (double ut in new[] { 50.0, 100.0, 300.0, 500.0, 900.0, 950.0 })
            {
                Assert.NotEqual(Source.Placed, Resolve(AirRecording("o"), ut, false, out _, out _));
                Assert.NotEqual(Source.Placed, Resolve(GapRecording("g"), ut, false, out _, out _));
            }
        }

        // ---------------------------------------------------------------- carrier line rule

        [Fact]
        public void LineRule_CarrierOrbitIsNeverTheConicBranch()
        {
            Assert.Equal(GhostStockLineRule.Carrier,
                GhostIconPlacement.ResolveLineRule(true, true, true, carrierOrbit: true));
            Assert.Equal(GhostStockLineRule.NotAsked,
                GhostIconPlacement.ResolveLineRule(false, true, true, carrierOrbit: true));
            Assert.False(GhostIconPlacement.IsConicAfterLineRule(true, GhostStockLineRule.Carrier));
            Assert.Equal("carrier", GhostIconPlacement.LineRuleToken(GhostStockLineRule.Carrier));
            Assert.Equal(GhostStockLineRule.AboveSurface,
                GhostIconPlacement.ResolveLineRule(true, true, false, carrierOrbit: false));
        }

        [Fact]
        public void RendererState_CarrierWithNoPlacementThisFrame_DrawsNothing()
        {
            GhostOrbitLinePatch.ResolveRendererState(false, true, GhostIconMode.Conic, true,
                OrbitRendererBase.DrawIcons.ALL, out bool line, out OrbitRendererBase.DrawIcons icons);
            Assert.False(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.NONE, icons);

            GhostOrbitLinePatch.ResolveRendererState(true, true, GhostIconMode.Placed, true,
                OrbitRendererBase.DrawIcons.ALL, out line, out icons);
            Assert.False(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.OBJ, icons);
        }

        [Fact]
        public void CarrierSeed_NudgesAStillOrRadialVelocityOnly()
        {
            var pos = new Vector3d(600000, 0, 0);
            var spin = new Vector3d(0, 1, 0);
            Vector3d still = GhostIconPlacement.ComputeCarrierSeedVelocity(pos, Vector3d.zero, spin, out bool n1);
            Assert.True(n1);
            Assert.Equal(GhostIconPlacement.CarrierSeedNudgeSpeed, still.magnitude, 6);
            Assert.Equal(0.0, Vector3d.Dot(still, pos), 6);

            Vector3d radial = GhostIconPlacement.ComputeCarrierSeedVelocity(pos, new Vector3d(50, 0, 0), spin, out bool n2);
            Assert.True(n2);
            Assert.True(Vector3d.Cross(radial, pos).magnitude > 0.0);

            var fine = new Vector3d(0, 0, 2200);
            Vector3d kept = GhostIconPlacement.ComputeCarrierSeedVelocity(pos, fine, spin, out bool n3);
            Assert.False(n3);
            Assert.Equal(fine.z, kept.z);
        }

        // ---------------------------------------------------------------- lifecycle: zero removes

        [UnityEntryFact]
        public void Flight_SegmentGap_SwitchesToPlacedWithZeroRemoveCalls()
        {
            var rec = GapRecording("fgap");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4242u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            GhostMapPresence.flightLastMapOrbitByIndex[0] = ("Kerbin", 700000.0, 0.01);

            List<KeyValuePair<int, (string body, double sma, double ecc)>> updates = null;
            List<int> remove = null;
            List<(int idx, string expectedBody)> requeue = null;
            GhostMapPresence.ResolveFlightMapNoSegmentArm(
                0, rec, 450.0, 450.0, 0.0, ("Kerbin", 700000.0, 0.01), rec.OrbitSegments,
                ref updates, ref remove, ref requeue);

            Assert.Equal(0, CountLines("destroy"));
            Assert.Same(ghost, GhostsByIndex()[0]);
            Assert.True(GhostMapPresence.IsPlacedCarrierGhostPid(4242u));
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(0));
            Assert.Equal(new[] { 0 }, remove); // only the conic key leaves
            Assert.Null(requeue);
            Assert.Contains(logLines, l => l.Contains("Map ghost mode switch: idx=0 pid=4242 conic -> placed")
                && l.Contains("gap-between-orbit-segments"));
        }

        [UnityEntryFact]
        public void Flight_StateVectorThreshold_SwitchesToPlacedWithZeroRemoveCalls()
        {
            var rec = AirRecording("fthr");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4343u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);

            Assert.True(GhostMapPresence.TrySwitchFlightGhostToPlaced(
                0, rec, 500.0, 0.0, "below-state-vector-threshold", false, null));

            Assert.Equal(0, CountLines("destroy"));
            Assert.True(GhostMapPresence.IsPlacedCarrierGhostPid(4343u));
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(0));
        }

        [UnityEntryFact]
        public void Flight_SwitchDeclinedOutsideTheLife_TheRemovalStands()
        {
            var rec = AirRecording("fout");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4444u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);

            Assert.False(GhostMapPresence.TrySwitchFlightGhostToPlaced(
                0, rec, 950.0, 0.0, "left-orbit-segments", false, null));
            Assert.False(GhostMapPresence.TrySwitchFlightGhostToPlaced(
                0, rec, 500.0, 0.0, "mission-loop-out-of-window", false, null));
            Assert.False(GhostMapPresence.IsPlacedCarrierGhostPid(4444u));
            Assert.Contains(logLines, l => l.Contains("Map ghost mode switch declined: idx=0"));
        }

        [UnityEntryFact]
        public void Flight_NoVessel_NoSwitch()
        {
            Assert.False(GhostMapPresence.TrySwitchFlightGhostToPlaced(
                0, AirRecording("nov"), 500.0, 0.0, "below-state-vector-threshold", false, null));
            Assert.Empty(GhostMapPresence.flightPlacedMapVessels);
        }

        [UnityEntryFact]
        public void TrackingStation_SegmentGap_SwitchesToPlacedWithZeroRemoveCalls()
        {
            var rec = GapRecording("tgap");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4545u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);

            Assert.True(GhostMapPresence.TrySwitchTrackingStationGhostToPlaced(
                0, RecordingStore.CommittedRecordings, new HashSet<string>(), 450.0,
                GhostPlaybackLogic.LoopUnitSet.Empty, "gap-between-orbit-segments"));

            Assert.Equal(0, CountLines("destroy"));
            Assert.True(GhostMapPresence.IsPlacedCarrierGhostPid(4545u));
            Assert.True(GhostMapPresence.trackingStationPlacedTrajectories.ContainsKey(0));
        }

        // catches: the map vessel removed and made anew when a flight ends in orbit, which took the camera and the
        // selected row off the ship (todo MAP-GHOST-MADE-ANEW-AT-THE-END).
        [UnityEntryFact]
        public void TrackingStation_FlightEndsInOrbit_TheSameVesselGoesOntoItsEndOrbit()
        {
            var rec = GapRecording("tend");
            StateVectorOrbitUpdateCharacterizationTests.Alive(kerbin);
            MapRenderTrace.FrameCounterOverrideForTesting = () => 7;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4646u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            bool Stay(string reason, double ut) => GhostMapPresence.TrySwitchTrackingStationGhostToPlaced(
                0, RecordingStore.CommittedRecordings, new HashSet<string>(), ut, GhostPlaybackLogic.LoopUnitSet.Empty, reason);

            // Never replayed since the last rewind: the create loop draws nothing, so the removal stands.
            Assert.False(Stay("tracking-station-state-vector-expired", 901.0));
            PlaybackScopeTracker.NotePlayhead("tend", 50.0, 100.0);
            // Hidden by the player: the same.
            rec.PlaybackEnabled = false;
            Assert.False(Stay("tracking-station-state-vector-expired", 901.0));
            rec.PlaybackEnabled = true;
            // Stock's propagation of the orbit, the next step, needs a running game: lane WSH-13 flies the rest.
            Assert.Throws<NullReferenceException>(() => { Stay("tracking-station-state-vector-expired", 901.0); });
            Assert.Equal(800000.0, ghost.orbitDriver.orbit.semiMajorAxis, 3);
            Assert.Equal(0, CountLines("destroy"));
            Assert.Same(ghost, GhostsByIndex()[0]);
        }

        [Theory]
        [InlineData(Source.TerminalOrbit, "tracking-station-state-vector-expired", 900.0, false, false, true)]
        [InlineData(Source.EndpointTail, "tracking-station-expired", 901.0, false, false, true)]
        [InlineData(Source.None, "tracking-station-expired", 901.0, false, false, false)]
        [InlineData(Source.Segment, "tracking-station-expired", 901.0, false, false, false)]
        [InlineData(Source.TerminalOrbit, "gap-between-orbit-segments", 901.0, false, false, false)]
        [InlineData(Source.TerminalOrbit, "tracking-station-expired", 899.0, false, false, false)]
        [InlineData(Source.TerminalOrbit, "tracking-station-expired", 901.0, true, false, false)]
        [InlineData(Source.TerminalOrbit, "tracking-station-expired", 901.0, false, true, false)]
        public void StaysOnItsEndOrbit_OnlyPastTheEndWhereTheCreateLoopWouldDrawIt(
            object sourceValue, string reason, double ut, bool loopReplay, bool neverReplayed, bool stays)
        {
            Assert.Equal(stays, GhostMapPresence.ShouldStayOnEndOrbitInPlace((Source)sourceValue, reason, ut, 900.0, loopReplay, neverReplayed));
        }

        [UnityEntryFact]
        public void TrackingStation_PlacedRefresh_KeepsInsideTheLifeAndRemovesPastIt()
        {
            var rec = AirRecording("tref");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4646u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            GhostMapPresence.trackingStationPlacedTrajectories[0] = rec;

            Assert.Null(GhostMapPresence.RefreshTrackingStationPlacedGhost(
                0, rec, new HashSet<string>(), 500.0, 500.0, GhostPlaybackLogic.LoopUnitSet.Empty));
            Assert.NotNull(GhostMapPresence.RefreshTrackingStationPlacedGhost(
                0, rec, new HashSet<string>(), 950.0, 950.0, GhostPlaybackLogic.LoopUnitSet.Empty));
        }

        [UnityEntryFact]
        public void ModeSwitch_DropsTheStaleConicBoundsAndBackLogsTheSource()
        {
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, 4747u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            GhostMapPresence.ghostOrbitBounds[4747u] = (200.0, 300.0);

            GhostMapPresence.MarkGhostVesselPlaced(0, "gap-between-orbit-segments", 450.0);
            Assert.False(GhostMapPresence.ghostOrbitBounds.ContainsKey(4747u));
            GhostMapPresence.MarkGhostVesselPlaced(0, "gap-between-orbit-segments", 451.0);
            Assert.Equal(1, CountLines("conic -> placed"));

            GhostMapPresence.ClearGhostVesselPlaced(0, Source.Segment, 500.0);
            Assert.False(GhostMapPresence.IsPlacedCarrierGhostPid(4747u));
            Assert.Contains(logLines, l => l.Contains("placed -> conic source=Segment"));
        }

        [UnityEntryFact]
        public void IndexShift_MovesThePlacedStores()
        {
            var rec = AirRecording("shift");
            GhostMapPresence.flightPlacedMapVessels[2] = new GhostMapPresence.PendingMapVessel(rec, false, null);
            GhostMapPresence.trackingStationPlacedTrajectories[2] = rec;

            GhostMapPresence.ReindexPresenceAfterInsert(1);
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(3));
            Assert.True(GhostMapPresence.trackingStationPlacedTrajectories.ContainsKey(3));

            GhostMapPresence.ReindexPresenceAfterDelete(0);
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(2));
            Assert.True(GhostMapPresence.trackingStationPlacedTrajectories.ContainsKey(2));
        }

        [Fact]
        public void ResetForTesting_ClearsThePlacedStores()
        {
            GhostMapPresence.placedCarrierGhostPids.Add(1u);
            GhostMapPresence.flightPlacedMapVessels[0] = new GhostMapPresence.PendingMapVessel(null, false, null);
            GhostMapPresence.trackingStationPlacedTrajectories[0] = null;
            GhostMapPresence.ResetForTesting();
            Assert.Empty(GhostMapPresence.placedCarrierGhostPids);
            Assert.Empty(GhostMapPresence.flightPlacedMapVessels);
            Assert.Empty(GhostMapPresence.trackingStationPlacedTrajectories);
        }
    }
}
