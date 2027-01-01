using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The hover-carrier decision itself: WHEN a greyed-out control gets a carrier at all.
    ///
    /// <para>See <see cref="DisabledHoverEcho"/> for why the reason travels on a
    /// zero-size <c>GUI.Label</c> rather than on the button's own tooltip. The two
    /// predicates below are the whole Unity-free surface of that mechanism; the rest of
    /// the type is three lines of IMGUI that cannot run headlessly, and is covered live
    /// by the in-game <c>DisabledButtonHoverPublishesTooltip</c> cell.</para>
    /// </summary>
    public class DisabledHoverEchoCarrierTests
    {
        // catches: a carrier emitted for an ENABLED control, which would double-publish
        // over the tooltip the control itself already sets and pin the strip to the
        // disabled wording while the button is live.
        [Fact]
        public void AnEnabledControlNeverCarries()
        {
            Assert.False(DisabledHoverEcho.ShouldCarry(true, "Leave the flight first, then rewind"));
        }

        // catches: a disabled control with nothing to say blanking the strip - the
        // carrier would publish an empty tooltip and suppress whatever the pointer was
        // otherwise over.
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ADisabledControlWithNoReasonStaysSilent(string reason)
        {
            Assert.False(DisabledHoverEcho.ShouldCarry(false, reason));
        }

        [Fact]
        public void ADisabledControlWithAReasonCarriesIt()
        {
            Assert.True(DisabledHoverEcho.ShouldCarry(false, "Recording is not in the future"));
        }

        // catches: the hover test drifting from the one IMGUI itself does.
        [Fact]
        public void PointerInsideMatchesTheRect()
        {
            var rect = new Rect(10f, 20f, 100f, 30f);
            Assert.True(DisabledHoverEcho.PointerInside(rect, new Vector2(50f, 30f)));
            Assert.False(DisabledHoverEcho.PointerInside(rect, new Vector2(5f, 30f)));
            Assert.False(DisabledHoverEcho.PointerInside(rect, new Vector2(50f, 60f)));
        }

        // catches: a rect that has not been laid out yet (width or height still 0)
        // swallowing the pointer. GUILayoutUtility hands back a degenerate rect before
        // the first Repaint of a freshly opened window, and Rect.Contains on a zero-width
        // rect is false anyway - but the guard is what the house pattern in
        // SpawnControlUI.DrawSpawnControlBottomBar checks, so it is pinned here.
        [Theory]
        [InlineData(0f, 30f)]
        [InlineData(100f, 0f)]
        public void ANotYetLaidOutRectNeverSwallowsThePointer(float w, float h)
        {
            Assert.False(DisabledHoverEcho.PointerInside(new Rect(0f, 0f, w, h), Vector2.zero));
        }
    }

    /// <summary>
    /// The per-site "why is this greyed out?" wordings introduced with the hover
    /// explainer, and their fit against the strip that renders each one.
    ///
    /// <para><b>Why the budget is re-asserted here.</b> <c>TooltipEchoBudgetTests</c>
    /// pins tooltips it can SEE - <c>new GUIContent(label, "literal")</c> in a
    /// strip-hosting file. Every wording below is produced by a function instead, so that
    /// source scan cannot reach it; this class is the runtime-builder gate for the new
    /// family, in the same shape as that file's
    /// <c>RuntimeComposedLogisticsTooltips_FitTheSingleLineStrip</c>.</para>
    ///
    /// <para><b>The voice.</b> Existing why-disabled strings ("No rewind save available",
    /// "Leave the flight first, then rewind", "Recording is not in the future") are a bare
    /// capitalized clause with NO trailing period, stating either the blocking fact or
    /// the remedy, and never using the word "disabled" at the player. New wordings match
    /// that, and <see cref="EveryNewDisabledReason"/> holds every one of them to it
    /// mechanically so a copy edit cannot drift.</para>
    /// </summary>
    public class DisabledReasonWordingTests
    {
        /// <summary>Window strip budgets, mirroring TooltipEchoBudgetTests.StripWindows.</summary>
        private const int MainWindowBudget = 62;      // 250 px, 2 lines
        private const int SpawnControlBudget = 102;   // 750 px, 1 line
        private const int TimelineBudget = 112;       // 820 px, 1 line
        private const int RecordingsBudget = 189;     // 1355 px, 1 line (hosts Missions)
        private const int LogisticsBudget = 218;      // 1556 px, 1 line

        /// <summary>
        /// Every wording this change introduces, paired with the budget of the strip that
        /// actually renders it. A new reason added without a row here is invisible to the
        /// gate, so keep them in step.
        /// </summary>
        public static IEnumerable<object[]> EveryNewDisabledReason()
        {
            // The greyed Real Spawn Control rows, at their longest realistic inputs: a
            // two-digit-year date and the longest destination clause.
            yield return Row(SpawnRowReason(distance: 999, speed: 0.5),
                SpawnControlBudget, "Spawn row warp - too far");
            yield return Row(SpawnRowReason(distance: 100, speed: 19.9),
                SpawnControlBudget, "Spawn row warp - too fast");
            yield return Row(SpawnRowReason(distance: 100, speed: double.PositiveInfinity),
                SpawnControlBudget, "Spawn row warp - speed not measured");
            yield return Row(SpawnRowReason(distance: 100, speed: 0.5, endUT: 50),
                SpawnControlBudget, "Spawn row warp - spawn passed");
            yield return Row(SpawnRowReason(distance: 100, speed: 0.5, departureUT: 50,
                    kind: DepartureKind.Landing, body: "Kerbin"),
                SpawnControlBudget, "Spawn row warp - leaving now");
            foreach (NeverRealReason never in Enum.GetValues(typeof(NeverRealReason)))
                if (never != NeverRealReason.None)
                    yield return Row(SpawnControlPresentation.NeverRealReasonText(never),
                        SpawnControlBudget, "Spawn row warp - never real: " + never);
            yield return Row(ReadyMoveReason(MoveRefusal.Lands),
                SpawnControlBudget, "Spawn row warp - Ready move lands");
            // The Leaves move gates (design-realspawn-time-jump-move.md 4.3).
            yield return Row(LeavesMoveReason(MoveRefusal.Atmosphere),
                SpawnControlBudget, "Spawn row warp - move inside the atmosphere");
            yield return Row(LeavesMoveReason(MoveRefusal.BodyChange),
                SpawnControlBudget, "Spawn row warp - move body change");
            yield return Row(LeavesMoveReason(MoveRefusal.Degenerate),
                SpawnControlBudget, "Spawn row warp - move no orbit to follow");
            yield return Row(LeavesMoveReason(MoveRefusal.DestinationTaken),
                SpawnControlBudget, "Spawn row warp - move destination taken");
            // The same gates on a Ready row (plan Step 2).
            yield return Row(ReadyMoveReason(MoveRefusal.Degenerate),
                SpawnControlBudget, "Spawn row warp - Ready move no orbit to follow");
            yield return Row(ReadyMoveReason(MoveRefusal.DestinationTaken),
                SpawnControlBudget, "Spawn row warp - Ready move destination taken");
            yield return Row(ReadyMoveReason(MoveRefusal.OtherOrbit),
                SpawnControlBudget, "Spawn row warp - Ready move to another orbit");
            yield return Row(ReadyMoveReason(MoveRefusal.ElsewhereThen),
                SpawnControlBudget, "Spawn row warp - Ready move somewhere else then");

            yield return Row(TimelineWindowUI.WarpToTimeDisabledReason(false, null, false, false),
                TimelineBudget, "Timeline warp - no plan reason");
            yield return Row(TimelineWindowUI.WarpToTimeDisabledReason(true, null, true, false),
                TimelineBudget, "Timeline warp - already running");
            yield return Row(TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, true),
                TimelineBudget, "Timeline warp - deferred to KSC");
            yield return Row(TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, false, true),
                TimelineBudget, "Timeline warp - rewatching");

            yield return Row(RecordingsTableUI.LoopToggleDisabledReason(null),
                RecordingsBudget, "Loop toggle - aggregate");
            yield return Row(RecordingsTableUI.LoopPeriodDisabledReason(false, false),
                RecordingsBudget, "Loop period - loop off");
            yield return Row(RecordingsTableUI.LoopPeriodDisabledReason(true, true),
                RecordingsBudget, "Loop period - auto unit");

            yield return Row(MissionsWindowUI.MissionWatchDisabledReason(false, false),
                RecordingsBudget, "Mission watch - not in flight");
            yield return Row(MissionsWindowUI.MissionWatchDisabledReason(true, false),
                RecordingsBudget, "Mission watch - nothing flying");
            // The mission's Rewatch at the Space Center (design-mission-rewatch.md 5.1).
            yield return Row(RewatchDecisions.HoverWrongScene, RecordingsBudget, "Mission rewatch - wrong scene");
            yield return Row(RewatchDecisions.HoverSessionActive, RecordingsBudget, "Mission rewatch - running");
            yield return Row(RewatchDecisions.HoverNoRoot, RecordingsBudget, "Mission rewatch - no root");
            yield return Row(RewatchDecisions.HoverNeverLaunched, RecordingsBudget, "Mission rewatch - never launched");
            yield return Row(RewatchDecisions.HoverReFly, RecordingsBudget, "Mission rewatch - Re-Fly");
            yield return Row(RewatchDecisions.HoverMergeUnfinished, RecordingsBudget, "Mission rewatch - merge");
            yield return Row(RewatchDecisions.HoverPendingTree, RecordingsBudget, "Mission rewatch - pending tree");
            yield return Row(RewatchDecisions.HoverPreviousPending, RecordingsBudget, "Mission rewatch - previous");
            yield return Row(RewatchDecisions.HoverDiskSpace, RecordingsBudget, "Mission rewatch - disk");
            yield return Row(RewatchDecisions.HoverNoLaunchSaveFallback, RecordingsBudget, "Mission rewatch - no launch save");
            // A line that began in flight (a vessel flying before Parsek recorded it): the
            // Rewind-to-Launch reason, shown on the mission's Rewatch hover.
            yield return Row(RewindLauncher.FlewBeforeRecordingReason, RecordingsBudget,
                "Mission rewatch / rewind - ship flying before Parsek recorded it");
            yield return Row(RewindLauncher.FlewBeforeRecordingReason, TimelineBudget,
                "Timeline rewind - ship flying before Parsek recorded it");
            // A later part of a flight saved as several missions, with a long mission name.
            yield return Row(RewindLauncher.LaterPartReason(new string('W', 60)), TimelineBudget,
                "Rewatch / rewind - later part of a mission");
            // Owner ruling 7 (2026-12-18): every way back to before a reinstall is refused
            // with one reason, on the Timeline (Rewind, Fly, Warp to time) and the
            // Recordings / Missions rows (Rewind, Re-Fly).
            yield return Row(UninstallGapTakeover.BeforeReinstallReason, TimelineBudget,
                "Timeline rewind / Fly / warp - before the latest reinstall");
            yield return Row(UninstallGapTakeover.BeforeReinstallReason, RecordingsBudget,
                "Recordings rewind / Re-Fly - before the latest reinstall");
            yield return Row(MissionsWindowUI.MissionWarpToDisabledReason(false, true, false, true, true),
                RecordingsBudget, "Mission warp - wrong scene");
            yield return Row(MissionsWindowUI.MissionWarpToDisabledReason(true, false, false, true, true),
                RecordingsBudget, "Mission warp - not looping");
            yield return Row(MissionsWindowUI.MissionWarpToDisabledReason(true, false, true, true, true),
                RecordingsBudget, "Mission warp - looped by route");
            yield return Row(MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, false, true),
                RecordingsBudget, "Mission warp - no schedule");
            yield return Row(MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, false),
                RecordingsBudget, "Mission warp - launch behind");
            yield return Row(ForwardJumpLadderGate.HoverText, RecordingsBudget, "Forward / Mission warp - ladder");
            yield return Row(ForwardJumpLadderGate.HoverText, TimelineBudget, "Timeline forward - ladder");

            yield return Row(LogisticsWindowUI.LinkButtonDisabledReason(null),
                LogisticsBudget, "Logistics link - no partner");
            yield return Row(LogisticsRoutePresentation.GoToDisabledReason(false),
                LogisticsBudget, "Logistics go to - mission gone");
            yield return Row(LogisticsRoutePresentation.SendDisabledReason(true, false),
                LogisticsBudget, "Logistics send - active row");
            yield return Row(LogisticsRoutePresentation.SendDisabledReason(false, true),
                LogisticsBudget, "Logistics send - armed row");
            yield return Row(LogisticsRoutePresentation.SendDisabledReason(true, false, "destination lost"),
                LogisticsBudget, "Logistics send - broken row");
            yield return Row(LogisticsRoutePresentation.SendDisabledReason(true, true, null, true),
                LogisticsBudget, "Logistics send - sending one run");
        }

        private static object[] Row(string reason, int budget, string label)
        {
            return new object[] { reason, budget, label };
        }

        /// <summary>A greyed Real Spawn Control row's reason, at a long calendar date.</summary>
        internal static string SpawnRowReason(double distance, double speed,
            double endUT = 500, double departureUT = 0,
            DepartureKind kind = DepartureKind.None, string body = null)
        {
            var cand = new NearbySpawnCandidate
            {
                vesselName = "Spawn Control Target",
                endUT = endUT,
                distance = distance,
                relativeSpeed = speed,
                willDepart = kind != DepartureKind.None,
                departureUT = departureUT,
                departureKind = kind,
                destination = body
            };
            return SpawnControlPresentation.BuildRowPresentation(
                cand, 100, ParsekFlight.SpawnWarpRadius, ParsekFlight.MaxRelativeSpeed,
                ut => "Y12, D426, 05:59").WarpButtonDisabledReason;
        }

        /// <summary>A refused Leaves row's reason, with the long test vessel name.</summary>
        internal static string LeavesMoveReason(MoveRefusal refusal)
        {
            var cand = new NearbySpawnCandidate
            {
                vesselName = "Spawn Control Target",
                endUT = 5000,
                distance = 100,
                relativeSpeed = 0.5,
                willDepart = true,
                departureUT = 400,
                departureKind = DepartureKind.OtherBody,
                destination = "Kerbin",
                moveRefusal = refusal
            };
            return SpawnControlPresentation.BuildRowPresentation(
                cand, 100, ParsekFlight.SpawnWarpRadius, ParsekFlight.MaxRelativeSpeed,
                ut => "Y12, D426, 05:59").WarpButtonDisabledReason;
        }

        /// <summary>A refused Ready row's reason, with the long test vessel name.</summary>
        internal static string ReadyMoveReason(MoveRefusal refusal)
        {
            var cand = new NearbySpawnCandidate
            {
                vesselName = "Spawn Control Target",
                endUT = 5000,
                distance = 100,
                relativeSpeed = 0.5,
                moveRefusal = refusal
            };
            return SpawnControlPresentation.BuildRowPresentation(
                cand, 100, ParsekFlight.SpawnWarpRadius, ParsekFlight.MaxRelativeSpeed,
                ut => "Y12, D426, 05:59").WarpButtonDisabledReason;
        }

        // catches: a new why-disabled wording that clips in the strip that renders it,
        // spends a strip line on a hard newline, or drifts out of the house voice
        // (sentence case, no trailing period, never the word "disabled").
        [Theory]
        [MemberData(nameof(EveryNewDisabledReason))]
        public void NewDisabledReasons_FitTheirStripAndKeepTheVoice(
            string reason, int budget, string label)
        {
            Assert.False(string.IsNullOrEmpty(reason),
                label + ": a disabled reason must actually say something - an empty string "
                + "makes the carrier stay silent and the button explains nothing.");

            Assert.DoesNotContain("\n", reason);
            Assert.DoesNotContain("\r", reason);

            Assert.True(reason.Length <= budget, string.Format(
                "{0}: reason is {1} chars but its strip holds about {2} - the tail would "
                + "marquee-scroll in instead of reading at a glance. Reason: \"{3}\"",
                label, reason.Length, budget, reason));

            Assert.True(char.IsUpper(reason[0]), string.Format(
                "{0}: house voice is sentence case - \"{1}\"", label, reason));

            Assert.False(reason.EndsWith(".", StringComparison.Ordinal), string.Format(
                "{0}: why-disabled wordings are bare clauses and take no trailing period "
                + "(matches \"No rewind save available\" / \"Leave the flight first, "
                + "then rewind\") - \"{1}\"", label, reason));

            Assert.DoesNotContain("disabled", reason, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("greyed", reason, StringComparison.OrdinalIgnoreCase);
        }

        // catches: a reason function that keeps talking once the control is live again.
        // An enabled control must yield the empty string so ShouldCarry stays false and
        // the control's own tooltip is what reaches the strip.
        [Fact]
        public void EveryReasonFunctionGoesSilentWhenTheControlIsLive()
        {
            Assert.Equal(string.Empty, DisabledReasonWordingTests.SpawnRowReason(100, 0.5));
            Assert.Equal(string.Empty,
                TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, false));
            Assert.Equal(string.Empty, RecordingsTableUI.LoopPeriodDisabledReason(true, false));
            Assert.Equal(string.Empty, MissionsWindowUI.MissionWatchDisabledReason(true, true));
            Assert.Equal(string.Empty,
                MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, true));
            Assert.Equal(string.Empty, LogisticsWindowUI.LinkButtonDisabledReason("route-7"));
            Assert.Equal(string.Empty, LogisticsRoutePresentation.GoToDisabledReason(true));
            Assert.Equal(string.Empty, LogisticsRoutePresentation.SendDisabledReason(false, false));
        }
    }

    /// <summary>
    /// Per-function branch coverage for the new reason derivations - that each one picks
    /// the cause it is meant to report, not merely that it says something.
    /// </summary>
    public class DisabledReasonDerivationTests
    {
        // catches: an aggregate Loop toggle claiming a route name it does not have, or a
        // per-recording toggle dropping the name it does.
        [Fact]
        public void LoopToggleNamesTheRouteOnlyWhenItKnowsIt()
        {
            Assert.Equal("Looped by route: Minmus Ore Run",
                RecordingsTableUI.LoopToggleDisabledReason("Minmus Ore Run"));

            string aggregate = RecordingsTableUI.LoopToggleDisabledReason(null);
            Assert.DoesNotContain("Looped by route:", aggregate);
            Assert.Equal(aggregate, RecordingsTableUI.LoopToggleDisabledReason(""));
        }

        // catches: the loop-period cell reporting the Auto cause while Loop is off, which
        // would send the player to Settings when the fix is the Loop box on their own row.
        [Fact]
        public void LoopPeriodReportsLoopOffAheadOfAuto()
        {
            string loopOff = RecordingsTableUI.LoopPeriodDisabledReason(false, true);
            Assert.Contains("Loop", loopOff);
            Assert.DoesNotContain("Settings", loopOff);

            Assert.Contains("Settings", RecordingsTableUI.LoopPeriodDisabledReason(true, true));
        }

        // catches: the two proximity gates being reported out of order, or the clock gate
        // masking them. Distance comes first because closing it is what makes the speed
        // gate reachable; the elapsed-pass gate is last because it is the only one the
        // player can no longer act on.
        [Fact]
        public void WarpButtonReportsDistanceThenSpeedThenTheClock()
        {
            Assert.Contains("within 100 m",
                DisabledReasonWordingTests.SpawnRowReason(distance: 400, speed: 9, endUT: 50));
            Assert.Contains("relative speed",
                DisabledReasonWordingTests.SpawnRowReason(distance: 100, speed: 9, endUT: 50));
            Assert.Contains("has passed",
                DisabledReasonWordingTests.SpawnRowReason(distance: 100, speed: 0.5, endUT: 50));
        }

        // catches: the Timeline warp button echoing its ENABLED tooltip while greyed by
        // one of the two already-warping gates - the bug that made this site worth
        // touching at all.
        [Fact]
        public void TimelineWarpPrefersThePlannerReasonThenTheWarpState()
        {
            Assert.Equal("Pick a date after the current one",
                TimelineWindowUI.WarpToTimeDisabledReason(
                    false, "Pick a date after the current one", false, false));

            string running = TimelineWindowUI.WarpToTimeDisabledReason(true, null, true, false);
            Assert.Contains("already running", running);

            string deferred = TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, true);
            Assert.Contains("Space Center", deferred);
        }

        // catches: the mission-warp gates collapsing into one wording, which would send the
        // player to fix the wrong thing. The button draws in every Advanced state (owner
        // request 2026-10-01), with the Loop toggle right under it, so "turn Loop on" is a
        // reason it gives again - except on a route-bound tree, whose toggle is gone.
        [Fact]
        public void MissionWarpReportsEachGateSeparately()
        {
            string notLooping = MissionsWindowUI.MissionWarpToDisabledReason(true, false, false, true, true);
            string routeBound = MissionsWindowUI.MissionWarpToDisabledReason(true, false, true, true, true);
            var seen = new HashSet<string>(StringComparer.Ordinal)
            {
                MissionsWindowUI.MissionWarpToDisabledReason(false, true, false, true, true),
                notLooping,
                routeBound,
                MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, false, true),
                MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, false)
            };
            Assert.Equal(5, seen.Count);
            Assert.Equal("Turn Loop on to warp to the next launch", notLooping);
            Assert.Contains("route", routeBound);
            Assert.DoesNotContain("Turn Loop on", routeBound);
            // The player-facing words: the timeline, never "your timeline" / "committed".
            foreach (string reason in seen)
            {
                Assert.DoesNotContain("your timeline", reason, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("committed", reason, StringComparison.OrdinalIgnoreCase);
            }
        }

        // catches: the gates answering out of order - a wrong scene is reported before the
        // loop, and the loop before the schedule it builds.
        [Fact]
        public void MissionWarpReportsTheFirstGateToFix()
        {
            Assert.Equal(
                MissionsWindowUI.MissionWarpToDisabledReason(false, true, false, true, true),
                MissionsWindowUI.MissionWarpToDisabledReason(false, false, false, false, false));
            Assert.Equal(
                MissionsWindowUI.MissionWarpToDisabledReason(true, false, false, true, true),
                MissionsWindowUI.MissionWarpToDisabledReason(true, false, false, false, false));
        }

        // catches: the transition log keying on something that changes every frame, or an
        // enabled button logging a reason.
        [Fact]
        public void MissionWarpStateForTheTransitionLogIsStable()
        {
            Assert.Equal("enabled", MissionsWindowUI.DescribeMissionWarpState(true, "ignored"));
            Assert.Equal("greyed: Turn Loop on to warp to the next launch",
                MissionsWindowUI.DescribeMissionWarpState(false,
                    MissionsWindowUI.MissionWarpToDisabledReason(true, false, false, true, true)));
            Assert.Equal("greyed: <no reason>", MissionsWindowUI.DescribeMissionWarpState(false, ""));
        }

        // catches: the reason predicate drifting out of step with the ENABLE predicate,
        // which greys a button while leaving the strip silent - the exact failure this
        // whole change exists to remove, reintroduced one site at a time.
        //
        // It bit for real: the carrier first re-derived the clock leg as
        // `NextRelaunchUT > now`, but ShouldEnableWarpToWindow needs `now + 1.0` AND
        // finiteness. Through the last second before every scheduled relaunch - which
        // recurs forever on a looping mission - and for a NaN/Inf relaunch UT, the button
        // greyed with nothing to say. The call site now feeds the gate itself, and this
        // cell holds the two together over the boundary and the non-finite values.
        [Theory]
        // (warpScene, looping, unitBuilt, nextRelaunchUT, nowUT)
        [InlineData(true, false, true, 100.0, 0.0)]       // not looping: greyed, says Loop
        [InlineData(true, false, false, 100.0, 0.0)]      // not looping, no unit either
        [InlineData(true, true, true, 100.0, 0.0)]        // comfortably ahead: enabled
        [InlineData(true, true, true, 1.5, 0.0)]          // ahead by more than the 1.0 lead
        [InlineData(true, true, true, 1.0, 0.0)]          // exactly AT the lead: disabled
        [InlineData(true, true, true, 0.5, 0.0)]          // inside the final second: disabled
        [InlineData(true, true, true, 0.0, 0.0)]          // now
        [InlineData(true, true, true, -5.0, 0.0)]         // behind
        [InlineData(true, true, true, double.NaN, 0.0)]   // unsolved periodicity
        [InlineData(true, true, true, double.PositiveInfinity, 0.0)]
        [InlineData(true, true, true, double.NegativeInfinity, 0.0)]
        [InlineData(false, true, true, 100.0, 0.0)]       // wrong scene
        [InlineData(true, true, false, 100.0, 0.0)]       // no schedule
        public void MissionWarpReasonIsNonEmptyExactlyWhenTheButtonIsGreyed(
            bool warpScene, bool looping, bool unitBuilt, double nextRelaunchUT, double nowUT)
        {
            // Mirrors the call site: the button draws in every Advanced state, and the clock
            // leg is answered BY the enable gate, with the upstream legs pinned true so only
            // its clock + finiteness checks speak.
            bool relaunchAhead = MissionsWindowUI.ShouldEnableWarpToWindow(
                true, true, nextRelaunchUT, nowUT);
            bool actionable = warpScene && MissionsWindowUI.ShouldEnableWarpToWindow(
                looping, unitBuilt, nextRelaunchUT, nowUT);

            foreach (bool routeBound in new[] { false, true })
            {
                string reason = MissionsWindowUI.MissionWarpToDisabledReason(
                    warpScene, looping, routeBound, unitBuilt, relaunchAhead);
                Assert.Equal(!actionable, DisabledHoverEcho.ShouldCarry(actionable, reason));
            }
        }

        // catches: the not-in-flight placeholder and the nothing-flying case sharing one
        // wording - they are fixed by completely different actions.
        [Fact]
        public void MissionWatchSeparatesWrongSceneFromNothingFlying()
        {
            Assert.NotEqual(
                MissionsWindowUI.MissionWatchDisabledReason(false, false),
                MissionsWindowUI.MissionWatchDisabledReason(true, false));
        }
    }

    /// <summary>
    /// The spawn-row warp reason is not just a free function - it is stamped onto every
    /// row by the pure presentation builder, so the row the window draws carries it.
    /// </summary>
    public class SpawnRowDisabledReasonWiringTests
    {
        private static NearbySpawnCandidate Candidate(
            double distance, double relativeSpeed, double endUT)
        {
            return new NearbySpawnCandidate
            {
                vesselName = "Probe",
                recordingIndex = 0,
                distance = distance,
                relativeSpeed = relativeSpeed,
                endUT = endUT,
                willDepart = false
            };
        }

        // catches: the row builder greying the warp button without stamping the matching
        // reason, which is what leaves a player hovering a dead control.
        [Fact]
        public void ADisabledRowAlwaysCarriesAReason()
        {
            var row = SpawnControlPresentation.BuildRowPresentation(
                Candidate(distance: 9000.0, relativeSpeed: 1.0, endUT: 500.0),
                currentUT: 100.0, proximityRadius: 2000.0, maxRelativeSpeed: 50.0, formatDate: null);

            Assert.False(row.WarpButtonEnabled);
            Assert.False(string.IsNullOrEmpty(row.WarpButtonDisabledReason));
            Assert.True(DisabledHoverEcho.ShouldCarry(
                row.WarpButtonEnabled, row.WarpButtonDisabledReason));
        }

        // catches: a live row still carrying stale disabled wording.
        [Fact]
        public void AnEnabledRowCarriesNothing()
        {
            var row = SpawnControlPresentation.BuildRowPresentation(
                Candidate(distance: 500.0, relativeSpeed: 1.0, endUT: 500.0),
                currentUT: 100.0, proximityRadius: 2000.0, maxRelativeSpeed: 50.0, formatDate: null);

            Assert.True(row.WarpButtonEnabled);
            Assert.Equal(string.Empty, row.WarpButtonDisabledReason);
            Assert.False(DisabledHoverEcho.ShouldCarry(
                row.WarpButtonEnabled, row.WarpButtonDisabledReason));
        }

        // catches: a candidate inside the proximity gates whose pass has already elapsed
        // being reported as a range problem.
        [Fact]
        public void AnElapsedPassIsReportedAsTheClockNotTheRange()
        {
            var row = SpawnControlPresentation.BuildRowPresentation(
                Candidate(distance: 500.0, relativeSpeed: 1.0, endUT: 50.0),
                currentUT: 100.0, proximityRadius: 2000.0, maxRelativeSpeed: 50.0, formatDate: null);

            Assert.False(row.WarpButtonEnabled);
            Assert.Contains("has passed", row.WarpButtonDisabledReason);
        }
    }
}
