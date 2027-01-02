using System;
using System.Collections.Generic;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE, the coordinated decision TAKEN: watch auto-select
    /// accepts a same-body, in-range ghost whose CACHED body reading is stale.
    ///
    /// <para>The sibling file <see cref="WatchModeTargetLossTests"/> pins the MECHANISM (the
    /// spawn seed a render-zone-hidden ghost holds indefinitely, and the engine-level cache read
    /// that reports it). This file pins the DECISION built on top of it: the body term resolves
    /// from the recording's own trajectory when the cache is not current, a genuinely cross-body
    /// ghost still refuses (design E5), an unresolvable trajectory falls back to exactly the
    /// pre-change answer, and the loop-phase reset stands down when the ghost's current phase is
    /// itself the watchable thing.</para>
    ///
    /// <para>Distances and body names are V7M-minmus-player-loop's measured values: a 98,463.595 m
    /// Minmus park, an observer 144,356 m away (44,356 m here, inside the 50 km range of today), and a ghost seeded <c>Kerbin</c> at spawn.</para>
    /// </summary>
    [Collection("Sequential")]
    public class WatchEntryAcceptanceTests : IDisposable
    {
        /// <summary>V7Mc run `_1607`'s cycle-1 park reading less 100 km.</summary>
        private const double V7mParkSeparationMeters = 44356.0;

        private readonly List<string> logLines = new List<string>();

        public WatchEntryAcceptanceTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // ---------------------------------------------------------------
        // Seam 1 - the body term answers from trajectory, not cache
        // ---------------------------------------------------------------

        /// <summary>
        /// THE SHAPE THAT USED TO REFUSE. Ghost seeded <c>Kerbin</c> at spawn, never re-positioned
        /// because the render zone hid it, observer at Minmus 144,356 m away - and the ghost's own
        /// replay was at Minmus the whole time. The trajectory says so, so the term accepts, and
        /// the range term was always going to pass (144 km &lt; the 300 km entry cutoff).
        /// </summary>
        [Fact]
        public void StaleCacheSameBodyInRange_IsAccepted()
        {
            WatchModeController.WatchBodyDecision decision =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Kerbin",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: true,
                    trajectoryBodyName: "Minmus",
                    activeBodyName: "Minmus");

            Assert.True(decision.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.TrajectoryResolved, decision.Evidence);
            Assert.Equal("Minmus", decision.GhostBodyName);

            // The other two conjuncts at the measured V7M values, so the acceptance is the
            // conjunction's and not just this term's.
            Assert.True(WatchModeController.IsWithinWatchEntryRange(V7mParkSeparationMeters));
            var candidates = new List<TestCommandEnterWatchMode.WatchCandidate>
            {
                new TestCommandEnterWatchMode.WatchCandidate
                {
                    Index = 0, InScope = true,
                    HasActiveGhost = true,
                    OnSameBody = decision.OnSameBody,
                    WithinVisualRange = WatchModeController.IsWithinWatchEntryRange(
                        V7mParkSeparationMeters),
                },
            };
            Assert.Equal(0, TestCommandEnterWatchMode.ResolveAutoWatchIndex(candidates));
        }

        /// <summary>
        /// The refusal the design still WANTS (E5): FloatingOrigin is centred on the active
        /// vessel, so a ghost genuinely at another body has no usable camera frame. The stale
        /// cache happens to agree here - the point is that the TRAJECTORY is what says no, so the
        /// refusal survives even when the cache is the thing that is wrong.
        /// </summary>
        [Fact]
        public void GenuinelyCrossBody_IsStillRefused()
        {
            WatchModeController.WatchBodyDecision refused =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Kerbin",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: true,
                    trajectoryBodyName: "Kerbin",
                    activeBodyName: "Minmus");

            Assert.False(refused.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.TrajectoryResolved, refused.Evidence);

            // ...and the mirror: a cache that wrongly says SAME body cannot rescue a ghost the
            // trajectory places elsewhere. The stale reading is never the deciding evidence in
            // EITHER direction.
            WatchModeController.WatchBodyDecision staleCacheAgrees =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Minmus",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: true,
                    trajectoryBodyName: "Kerbin",
                    activeBodyName: "Minmus");

            Assert.False(staleCacheAgrees.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.TrajectoryResolved,
                staleCacheAgrees.Evidence);
        }

        /// <summary>
        /// PINS TODAY'S BEHAVIOUR for recordings nothing can resolve. When the trajectory cannot
        /// answer at the playback UT the cache decides, which reproduces the pre-change
        /// <c>GhostPlaybackEngine.IsGhostOnBody</c> answer exactly - both ways round.
        /// </summary>
        [Fact]
        public void TrajectoryResolutionFailure_FallsBackToTheCache()
        {
            WatchModeController.WatchBodyDecision staleSaysNo =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Kerbin",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: false,
                    trajectoryBodyName: null,
                    activeBodyName: "Minmus");
            Assert.False(staleSaysNo.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.CacheFallback, staleSaysNo.Evidence);

            WatchModeController.WatchBodyDecision staleSaysYes =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Minmus",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: false,
                    trajectoryBodyName: null,
                    activeBodyName: "Minmus");
            Assert.True(staleSaysYes.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.CacheFallback, staleSaysYes.Evidence);

            // A resolver that returns true with no body name is not an answer either.
            WatchModeController.WatchBodyDecision resolvedButNameless =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Minmus",
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: true,
                    trajectoryBodyName: null,
                    activeBodyName: "Minmus");
            Assert.True(resolvedButNameless.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.CacheFallback, resolvedButNameless.Evidence);

            // Never-seeded ghost, unresolvable trajectory: still no, exactly as before.
            WatchModeController.WatchBodyDecision neverSeeded =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: null,
                    zone: RenderingZone.Beyond,
                    trajectoryResolved: false,
                    trajectoryBodyName: null,
                    activeBodyName: "Minmus");
            Assert.False(neverSeeded.OnSameBody);
            Assert.Equal(
                WatchModeController.WatchBodyEvidence.CacheFallback, neverSeeded.Evidence);
        }

        /// <summary>
        /// A ghost that IS being positioned answers from its cache, which is the freshest truth
        /// there is - the trajectory resolution is a fallback for the un-positioned, not a
        /// replacement for the positioner.
        /// </summary>
        [Fact]
        public void CurrentReading_DecidesAheadOfTheTrajectory()
        {
            foreach (RenderingZone zone in new[] { RenderingZone.Physics, RenderingZone.Visual })
            {
                WatchModeController.WatchBodyDecision decision =
                    WatchModeController.ResolveWatchSameBodyDecision(
                        hasState: true,
                        cachedBodyName: "Minmus",
                        zone: zone,
                        trajectoryResolved: true,
                        trajectoryBodyName: "Kerbin",
                        activeBodyName: "Minmus");
                Assert.True(decision.OnSameBody);
                Assert.Equal(
                    WatchModeController.WatchBodyEvidence.CacheCurrent, decision.Evidence);
            }
        }

        /// <summary>
        /// WATCH-REFUSED-ON-STALE-BODY-50-120-KM, lane V17M's reading: a ghost arriving at Vall,
        /// 110 km from the ship there, hidden by the distance LOD inside the Visual zone, still
        /// held the Jool it was last positioned at and refused the watch. Its own path answers.
        /// </summary>
        [Theory]
        [InlineData("Vall", true)]
        [InlineData("Jool", false)]
        public void GhostHiddenByDistanceInsideVisual_AnswersFromItsPathNotItsOldBody(
            string trajectoryBody, bool expectedOnSameBody)
        {
            WatchModeController.WatchBodyDecision decision =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true,
                    cachedBodyName: "Jool",
                    zone: RenderingZone.Visual,
                    trajectoryResolved: true,
                    trajectoryBodyName: trajectoryBody,
                    activeBodyName: "Vall",
                    hiddenByZone: true);
            Assert.Equal(expectedOnSameBody, decision.OnSameBody);
            Assert.Equal(WatchModeController.WatchBodyEvidence.TrajectoryResolved, decision.Evidence);
            Assert.Equal(trajectoryBody, decision.GhostBodyName);
        }

        /// <summary>
        /// WATCH-REFUSED-WHILE-THE-SHIP-IS-BUILT, lanes V7M and V17M: a ghost near enough to be drawn whose mesh
        /// is still being built was not placed yet, so the body it had far away does not decide.
        /// </summary>
        [Fact]
        public void GhostNearButNotBuiltYet_IsNotPlaced()
        {
            var state = new GhostPlaybackState { currentZone = RenderingZone.Visual, hiddenByZone = false };
            state.SetInterpolated(new InterpolationResult { bodyName = "Jool" });
            Assert.True(WatchModeController.IsGhostNotPlaced(state));
            Assert.False(WatchModeController.IsWatchBodyReadingCurrent(
                state.lastInterpolatedBodyName, state.currentZone, WatchModeController.IsGhostNotPlaced(state)));
        }

        /// <summary>
        /// No ghost state is not a body answer, and a null active body cannot match anything -
        /// both were false before this change and stay false.
        /// </summary>
        [Fact]
        public void NoStateAndNoActiveBody_BothRefuse()
        {
            WatchModeController.WatchBodyDecision noState =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: false,
                    cachedBodyName: "Minmus",
                    zone: RenderingZone.Visual,
                    trajectoryResolved: true,
                    trajectoryBodyName: "Minmus",
                    activeBodyName: "Minmus");
            Assert.False(noState.OnSameBody);
            Assert.Equal(WatchModeController.WatchBodyEvidence.NoState, noState.Evidence);
            Assert.Null(noState.GhostBodyName);

            foreach (string activeBody in new[] { null, string.Empty })
            {
                WatchModeController.WatchBodyDecision noActive =
                    WatchModeController.ResolveWatchSameBodyDecision(
                        hasState: true,
                        cachedBodyName: "Minmus",
                        zone: RenderingZone.Beyond,
                        trajectoryResolved: true,
                        trajectoryBodyName: "Minmus",
                        activeBodyName: activeBody);
                Assert.False(noActive.OnSameBody);
            }
        }

        /// <summary>
        /// The decision line names the evidence that decided. Which reading answered is the whole
        /// finding - two documentation passes and a wrong mechanism claim were spent on
        /// attributing a refusal by guesswork - so the log says it outright.
        /// </summary>
        [Fact]
        public void DecisionLine_NamesTheEvidenceThatDecided()
        {
            WatchModeController.ResolveAndLogWatchSameBodyDecision(
                index: 1,
                recordingId: "775188af",
                hasState: true,
                cachedBodyName: "Kerbin",
                zone: RenderingZone.Beyond,
                trajectoryResolved: true,
                trajectoryBodyName: "Minmus",
                activeBodyName: "Minmus");

            Assert.Contains(logLines, l =>
                l.Contains("[CameraFollow]")
                && l.Contains("Watch same-body term:")
                && l.Contains("rec=#1")
                && l.Contains("id=775188af")
                && l.Contains("sameBody=T")
                && l.Contains("evidence=trajectory-resolved")
                && l.Contains("ghostBody=Minmus")
                && l.Contains("activeBody=Minmus")
                && l.Contains("cached=Kerbin")
                && l.Contains("zone=Beyond"));

            // Change-keyed, not per-frame: the same answer repeated does not re-emit.
            int afterFirst = logLines.Count;
            for (int i = 0; i < 5; i++)
            {
                WatchModeController.ResolveAndLogWatchSameBodyDecision(
                    index: 1, recordingId: "775188af", hasState: true,
                    cachedBodyName: "Kerbin", zone: RenderingZone.Beyond,
                    trajectoryResolved: true, trajectoryBodyName: "Minmus",
                    activeBodyName: "Minmus");
            }
            Assert.Equal(afterFirst, logLines.Count);

            // ...but a flip in the evidence or the answer does.
            logLines.Clear();
            WatchModeController.ResolveAndLogWatchSameBodyDecision(
                index: 1, recordingId: "775188af", hasState: true,
                cachedBodyName: "Kerbin", zone: RenderingZone.Beyond,
                trajectoryResolved: false, trajectoryBodyName: null,
                activeBodyName: "Minmus");
            Assert.Contains(logLines, l =>
                l.Contains("evidence=cache-fallback") && l.Contains("sameBody=F"));
        }

        [Fact]
        public void EvidenceTokens_AreTheGrepStableStrings()
        {
            Assert.Equal("no-state", WatchModeController.DescribeWatchBodyEvidence(
                WatchModeController.WatchBodyEvidence.NoState));
            Assert.Equal("cache-current", WatchModeController.DescribeWatchBodyEvidence(
                WatchModeController.WatchBodyEvidence.CacheCurrent));
            Assert.Equal("trajectory-resolved", WatchModeController.DescribeWatchBodyEvidence(
                WatchModeController.WatchBodyEvidence.TrajectoryResolved));
            Assert.Equal("cache-fallback", WatchModeController.DescribeWatchBodyEvidence(
                WatchModeController.WatchBodyEvidence.CacheFallback));
        }

        /// <summary>
        /// The resolver the live term calls, driven headlessly on the V7M shape: a Minmus park the
        /// ghost is flying at the sampled UT, resolved WITHOUT positioning the ghost. This is the
        /// evidence the term now decides on, so it is worth proving it answers at all rather than
        /// only mocking its result.
        /// </summary>
        [Fact]
        public void TrajectoryResolver_AnswersMinmusForAParkedGhostWithoutPositioningIt()
        {
            var traj = new MockTrajectory
            {
                VesselName = "Kerbal X",
                RecordingId = "775188af",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 267000, bodyName = "Minmus", altitude = 98463.595,
                        velocity = Vector3.zero, rotation = Quaternion.identity,
                    },
                    new TrajectoryPoint
                    {
                        ut = 268000, bodyName = "Minmus", altitude = 98463.595,
                        velocity = Vector3.zero, rotation = Quaternion.identity,
                    },
                },
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 267563.7, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Minmus", result.bodyName);

            // Fed through the term with the stale Kerbin seed, that is an acceptance.
            WatchModeController.WatchBodyDecision decision =
                WatchModeController.ResolveWatchSameBodyDecision(
                    hasState: true, cachedBodyName: "Kerbin", zone: RenderingZone.Beyond,
                    trajectoryResolved: resolved, trajectoryBodyName: result.bodyName,
                    activeBodyName: "Minmus");
            Assert.True(decision.OnSameBody);
        }

        /// <summary>
        /// THE CROSS-INDEX SHAPE. Seam 1 made <c>ResolveWatchPlaybackUT</c> run for EVERY
        /// committed row on every frame rather than only the watched one, so the index it
        /// resolves a loop schedule with stopped being a formality. <c>recIdx</c> is a DATA KEY:
        /// <c>TryResolveAutoLoopLaunchSchedule</c> uses it to find that recording's OWN slot in
        /// the sorted global launch queue, and the slot is what sets <c>LaunchStartUT</c>.
        ///
        /// <para>This cell sizes the divergence the fix removes: a row resolved with a DIFFERENT
        /// row's index comes back with that other row's schedule, off by
        /// <c>(slotOther - slotOwn) * launchGap</c> - exactly what <c>ResolveWatchPlaybackUT</c>
        /// did while it read the <c>watchedRecordingIndex</c> FIELD instead of its
        /// <c>recordingIndex</c> PARAMETER. On a multi-body loop a shifted playback UT lands the
        /// resolved body on the wrong side of an SOI change, and because the selector and the
        /// entry gate share the term they agree on the wrong answer - silently wrong, not a
        /// timeout.</para>
        /// </summary>
        [Fact]
        public void LoopScheduleIsKeyedByTheRowsOwnIndex_NotTheWatchedOne()
        {
            var watched = MakeAutoLoopRec(startUT: 100, endUT: 150, id: "watched-X");
            var other = MakeAutoLoopRec(startUT: 110, endUT: 160, id: "other-Y");
            var third = MakeAutoLoopRec(startUT: 120, endUT: 170, id: "third-Z");
            var trajectories = new List<IPlaybackTrajectory> { watched, other, third };
            const double launchGap = 30.0;

            // Each row's OWN index gives its OWN slot, and the slots are distinct.
            Assert.True(GhostPlaybackLogic.TryResolveAutoLoopLaunchSchedule(
                trajectories, 0, launchGap, out var watchedSchedule));
            Assert.True(GhostPlaybackLogic.TryResolveAutoLoopLaunchSchedule(
                trajectories, 1, launchGap, out var otherSchedule));
            Assert.Equal(0, watchedSchedule.SlotIndex);
            Assert.Equal(1, otherSchedule.SlotIndex);
            Assert.Equal(100.0, watchedSchedule.LaunchStartUT, 6);
            Assert.Equal(130.0, otherSchedule.LaunchStartUT, 6);

            // THE BUG, stated as an equality: resolving row Y "with the watched index" is not a
            // near-miss - it returns row X's schedule verbatim, a full launch gap out here.
            Assert.NotEqual(otherSchedule.LaunchStartUT, watchedSchedule.LaunchStartUT);
            Assert.Equal(
                launchGap * (otherSchedule.SlotIndex - watchedSchedule.SlotIndex),
                otherSchedule.LaunchStartUT - watchedSchedule.LaunchStartUT,
                6);

            // ...and the -1 the field carries before a watch session is assigned is not a
            // harmless "unknown" either: it drops the auto-schedule entirely, so the caller
            // silently falls back to the un-queued base interval.
            Assert.False(GhostPlaybackLogic.TryResolveAutoLoopLaunchSchedule(
                trajectories, -1, launchGap, out _));
        }

        private static Recording MakeAutoLoopRec(double startUT, double endUT, string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                PlaybackEnabled = true,
                LoopPlayback = true,
                LoopIntervalSeconds = 999,
                LoopTimeUnit = LoopTimeUnit.Auto,
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = startUT, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = Vector3.zero,
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = endUT, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = Vector3.zero,
            });
            return rec;
        }

        // ---------------------------------------------------------------
        // Seam 2 - the loop-phase reset stands down for a watchable current phase
        // ---------------------------------------------------------------

        /// <summary>
        /// THE TRAP SEAM 1 OPENS. A non-overlap looping ghost at <c>zone=Beyond</c> gets its loop
        /// phase reset to <c>EffectiveLoopStartUT</c> on entry - designed for an observer near the
        /// loop start. For an observer at an arrival park the loop start is another body ~46,000 km
        /// away: the reset would teleport the camera cross-body and the 305 km exit debounce would
        /// auto-exit within frames, worse than refusing and with a loop-phase reset left behind.
        /// </summary>
        [Fact]
        public void ResetLoopPhase_SkippedWhenTheCurrentPhaseIsItselfWatchable()
        {
            Assert.False(WatchModeController.ShouldResetLoopPhaseForWatch(
                zoneBeyond: true,
                shouldLoopPlayback: true,
                usesOverlapLooping: false,
                currentPhaseOnSameBody: true,
                currentPhaseWithinEntryRange: true));
        }

        /// <summary>
        /// The same shape stated the other way round, which is how V7M presents: the LOOP START is
        /// cross-body (Kerbin pad) while the current phase is the Minmus park alongside the
        /// observer. Entry proceeds on the current phase; nothing is reset.
        /// </summary>
        [Fact]
        public void ResetLoopPhase_SkippedWhenTheLoopStartIsCrossBodyButThePhaseIsNot()
        {
            bool currentPhaseOnSameBody = WatchModeController.ResolveWatchSameBodyDecision(
                hasState: true, cachedBodyName: "Kerbin", zone: RenderingZone.Beyond,
                trajectoryResolved: true, trajectoryBodyName: "Minmus",
                activeBodyName: "Minmus").OnSameBody;

            Assert.True(currentPhaseOnSameBody);
            Assert.False(WatchModeController.ShouldResetLoopPhaseForWatch(
                zoneBeyond: true,
                shouldLoopPlayback: true,
                usesOverlapLooping: false,
                currentPhaseOnSameBody: currentPhaseOnSameBody,
                currentPhaseWithinEntryRange: WatchModeController.IsWithinWatchEntryRange(
                    V7mParkSeparationMeters)));
        }

        /// <summary>
        /// THE RESET'S OWN CASE, PRESERVED. The observer is near the loop start and the ghost is
        /// mid-flight elsewhere - either at another body, or same-body but far outside the entry
        /// cutoff. Restarting the ghost at the pad next to the player is exactly what they asked
        /// for, so the reset still fires.
        /// </summary>
        [Theory]
        // cross-body current phase
        [InlineData(false, false)]
        [InlineData(false, true)]
        // same body, but the current phase is beyond the 300 km entry cutoff
        [InlineData(true, false)]
        public void ResetLoopPhase_PreservedWhenTheCurrentPhaseIsNotWatchable(
            bool currentPhaseOnSameBody, bool currentPhaseWithinEntryRange)
        {
            Assert.True(WatchModeController.ShouldResetLoopPhaseForWatch(
                zoneBeyond: true,
                shouldLoopPlayback: true,
                usesOverlapLooping: false,
                currentPhaseOnSameBody: currentPhaseOnSameBody,
                currentPhaseWithinEntryRange: currentPhaseWithinEntryRange));
        }

        /// <summary>
        /// The three pre-existing gate terms are untouched. Overlap looping in particular already
        /// skipped the reset (each cycle ghost carries its own phase) and must keep doing so
        /// regardless of what the new terms say.
        /// </summary>
        [Fact]
        public void ResetLoopPhase_PreExistingTermsAreUnchanged()
        {
            // In-zone ghost: never reset (the ghost is already rendered where it is).
            Assert.False(WatchModeController.ShouldResetLoopPhaseForWatch(
                zoneBeyond: false, shouldLoopPlayback: true, usesOverlapLooping: false,
                currentPhaseOnSameBody: false, currentPhaseWithinEntryRange: false));

            // Non-looping recording: there is no loop phase to reset.
            Assert.False(WatchModeController.ShouldResetLoopPhaseForWatch(
                zoneBeyond: true, shouldLoopPlayback: false, usesOverlapLooping: false,
                currentPhaseOnSameBody: false, currentPhaseWithinEntryRange: false));

            // Overlap looping: skipped before this change and skipped after, on every combination
            // of the two new terms.
            foreach (bool sameBody in new[] { false, true })
            {
                foreach (bool inRange in new[] { false, true })
                {
                    Assert.False(WatchModeController.ShouldResetLoopPhaseForWatch(
                        zoneBeyond: true, shouldLoopPlayback: true, usesOverlapLooping: true,
                        currentPhaseOnSameBody: sameBody, currentPhaseWithinEntryRange: inRange));
                }
            }
        }
    }
}
