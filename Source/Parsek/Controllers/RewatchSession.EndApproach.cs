using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The end of the watched line, as the approach reads it (design-mission-rewatch.md 11.21).</summary>
    internal struct RewatchLineEnd
    {
        /// <summary>The line's end UT, or NaN (no early start: the far watch's end starts the countdown).</summary>
        internal double EndUT;
        internal string LineId;
        /// <summary>Why the end is what it is (<see cref="RewatchJumpRows.WatchedLineEndUT"/>'s token).</summary>
        internal string Why;
    }

    /// <summary>
    /// The approach to the watched line's end (docs/dev/design-mission-rewatch.md 4, 11.21; owner,
    /// 2026-12-02 18:57Z): in Watching the end countdown starts
    /// <see cref="RewatchDecisions.EndCountdownSeconds"/> game seconds before the end UT of the
    /// line the far watch follows, at 1x, with the ghost still drawn and followed. Before it the
    /// clock runs <see cref="RewatchDecisions.EndSettleRealSeconds"/> at 1x: a time warp above 1x
    /// steps down one eased, held rung at a time to reach 1x as the settle begins, silently (no
    /// stock rate message), and a warp raised inside the settle goes back to 1x at once with the
    /// reason on the Watching box's hint line. The line's end comes from the mission's Profile, built the way the Profile window
    /// builds it and rebuilt only when the watched recording or the committed state changes.
    /// Pure decisions in <see cref="RewatchEndApproach"/>.
    /// </summary>
    internal static partial class RewatchSession
    {
        // The cached line end and its key (the visit's tree, the watched recording, the committed state).
        private static bool endApproachCached;
        private static string endApproachTreeId;
        private static string endApproachRecordingId;
        private static int endApproachStateVersion = -1;
        private static RewatchLineEnd endApproachEnd = new RewatchLineEnd { EndUT = double.NaN };
        private static int endApproachBuilds;
        private static int endApproachCaps;
        private static bool endApproachStarted;
        // The settle window's one opening line was logged this visit.
        private static bool endApproachWindowLogged;
        // The real time of the last warp clamp (the hint stays up a second after it), NaN for none.
        private static double endApproachLastClampReal = double.NaN;
        // The hint line says the warp is held (set each approach Update).
        private static bool endApproachHintActive;

        /// <summary>Test seam: the watched line's end for (tree, watched recording) (null = build the mission's Profile).</summary>
        internal static Func<string, string, RewatchLineEnd> WatchedLineEndForTesting;
        /// <summary>Test seam: stock's physics (LOW) rate ladder (null = the game's).</summary>
        internal static Func<IList<float>> PhysicsWarpRatesForTesting;
        /// <summary>Test seam: the most real seconds one Update can advance, max(fixedDeltaTime, maximumDeltaTime) (null = the game's).</summary>
        internal static Func<double> FrameBoundRealSForTesting;

        /// <summary>Profile builds the approach ran this visit (the cache's own count).</summary>
        internal static int EndApproachBuilds => endApproachBuilds;
        /// <summary>Warp clamps the approach made this visit (each logged at Info).</summary>
        internal static int EndApproachCaps => endApproachCaps;
        /// <summary>This visit's Ending was started by the approach (before the far watch's end).</summary>
        internal static bool EndingStartedByApproach => endApproachStarted;
        /// <summary>The Watching box's hint says the warp is held for the end.</summary>
        internal static bool EndApproachHintActive => endApproachHintActive;

        /// <summary>The real seconds a hint stays up after a warp clamp before the settle.</summary>
        private const double EndApproachHintLingerRealS = 1.0;

        /// <summary>One Watching Update of the approach (from <see cref="Tick"/>).</summary>
        private static void TickEndApproach()
        {
            endApproachHintActive = false;
            if (state != RewatchState.Watching || restoreQueued || pendingLeave)
                return;
            RewatchLineEnd end = ReadWatchedLineEnd(ReadWatchedRecordingId());
            if (!RewatchEndApproach.HasEnd(end.EndUT))
                return;
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            bool low = ReadLowWarpMode();
            double realNow = RealNow();
            // The most game time one Update can advance, in real seconds: Unity caps a frame's
            // delta at Time.maximumDeltaTime (KSP's max physics delta-time setting), so a hitch
            // can never carry the clock further than this at the current rate.
            double tick = ReadFrameBoundRealS();
            IList<float> rates = low ? ReadPhysicsWarpRates() : ReadWarpRates();
            var inputs = new RewatchEndApproachInputs
            {
                EndUT = end.EndUT,
                NowUT = NowUT(),
                JumpRunning = jumpRunning || jumpPending,
                Paused = ReadPaused(),
                LowMode = low,
                CurrentRateIndex = rateIndex,
                CurrentRate = rate,
                Rates = rates,
                TickRealS = tick,
                SettleRealS = RewatchDecisions.EndSettleRealSeconds,
            };
            RewatchEndApproachResult result = RewatchEndApproach.Decide(inputs);
            switch (result.Step)
            {
                case RewatchEndApproachStep.StartEnding:
                    endApproachStarted = true;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "End approach: the watched line ends at endUT={0} line={1} watched={2} ({3}); now={4}, {5}: Ending starts {6} s before the end{7}",
                        RewatchDecisions.FormatUT(end.EndUT), end.LineId ?? "(none)", endApproachRecordingId ?? "(none)",
                        end.Why ?? "", RewatchDecisions.FormatUT(inputs.NowUT),
                        result.Overshoot
                            ? "overshot at rateIndex=" + rateIndex.ToString(ic) + " rate=" + rate.ToString("0.##", ic)
                            : "at 1x",
                        (end.EndUT - inputs.NowUT).ToString("0.0", ic),
                        endApproachCaps > 0 ? " (warp held " + endApproachCaps.ToString(ic) + " times on the way)" : ""));
                    BeginEnding(RewatchLeaveReason.MissionEnded);
                    return;
                case RewatchEndApproachStep.CapWarp:
                    endApproachCaps++;
                    endApproachLastClampReal = realNow;
                    if (!endApproachWindowLogged)
                    {
                        endApproachWindowLogged = true;
                        ParsekLog.Info(Tag, string.Format(ic,
                            "End approach: warp step-down begins remainingS={0} rate={1} rateIndex={2} ladderTopRate={3} settleRealS={4} tickS={5} mode={6} countdownAt={7} (endUT={8} line={9}) holdS={10} easeS={11}: the warp steps down one rung at a time, silently, each eased over {11} s and held {10} s, then {4} s at 1x before the countdown",
                            result.RemainingSeconds.ToString("0.0", ic), rate.ToString("0.##", ic), rateIndex,
                            rates != null && rates.Count > 0 ? rates[rates.Count - 1].ToString("0.##", ic) : "?",
                            RewatchDecisions.EndSettleRealSeconds.ToString("0.0", ic), tick.ToString("0.000", ic),
                            low ? "physics" : "rails",
                            RewatchDecisions.FormatUT(RewatchEndApproach.CountdownStartUT(end.EndUT)),
                            RewatchDecisions.FormatUT(end.EndUT), end.LineId ?? "(none)",
                            RewatchDecisions.WarpStepSettleRealSeconds.ToString("0.0", ic),
                            RewatchDecisions.WarpStepEaseRealSeconds.ToString("0.0", ic)));
                    }
                    // Rate-limited per (from, to) pair: a new pair prints at once, but an auto
                    // warp (the harness WarpToUT, a stock warp-to) re-raising the same rung every
                    // Update inside the settle would otherwise print about 60 lines a second.
                    ParsekLog.InfoRateLimited(Tag,
                        "end-approach-clamp-" + rateIndex.ToString(ic) + "-" + result.RateIndex.ToString(ic),
                        string.Format(ic,
                        "End approach: warp held rateIndex={0} -> {1} rate={2} remainingS={3} inSettle={4} mode={5} (step {6}; silent, {7})",
                        rateIndex, result.RateIndex, rate.ToString("0.##", ic), result.RemainingSeconds.ToString("0.00", ic),
                        result.InSettleWindow, low ? "physics" : "rails", endApproachCaps,
                        result.Instant ? "instant" : "eased"),
                        1.0);
                    // A planned one-rung step from a settled rate eases like stock; anything else
                    // (a raised warp, the settle) goes straight back, because stock's ease starts
                    // from its previous target rate, not the live one.
                    SetWarpRateSilent(result.RateIndex, result.Instant);
                    endApproachHintActive = true;
                    return;
                default:
                    endApproachHintActive = result.InSettleWindow
                        || (!double.IsNaN(endApproachLastClampReal)
                            && realNow - endApproachLastClampReal < EndApproachHintLingerRealS);
                    return;
            }
        }

        /// <summary>The Watching box's hint line in a rewatch: the end approach's hold, else the default.</summary>
        private static string ReadEndApproachHint(double nowUT)
        {
            if (!EndApproachHintActive || !RewatchEndApproach.HasEnd(endApproachEnd.EndUT))
                return RewatchDecisions.OverlayHintText;
            return RewatchDecisions.OverlayHint(true, endApproachEnd.EndUT - nowUT);
        }

        private static IList<float> ReadPhysicsWarpRates()
        {
            return PhysicsWarpRatesForTesting != null ? PhysicsWarpRatesForTesting() : ReadPhysicsWarpRatesCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<float> ReadPhysicsWarpRatesCore()
        {
            try
            {
                TimeWarp tw = TimeWarp.fetch;
                return tw != null ? tw.physicsWarpRates : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static double ReadFrameBoundRealS()
        {
            return FrameBoundRealSForTesting != null ? FrameBoundRealSForTesting() : ReadFrameBoundRealSCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadFrameBoundRealSCore()
        {
            try
            {
                double dt = Math.Max(UnityEngine.Time.fixedDeltaTime, UnityEngine.Time.maximumDeltaTime);
                return dt > 0.0 ? dt : RewatchEndApproach.DefaultTickRealS;
            }
            catch (Exception)
            {
                return RewatchEndApproach.DefaultTickRealS;
            }
        }

        /// <summary>
        /// The watched line's end, cached on (the visit's tree, the watched recording,
        /// <see cref="RecordingStore.StateVersion"/>): the Profile is built once per change, never per frame.
        /// </summary>
        private static RewatchLineEnd ReadWatchedLineEnd(string watchedRecordingId)
        {
            int version = RecordingStore.StateVersion;
            if (endApproachCached && endApproachStateVersion == version
                && string.Equals(endApproachTreeId, missionTreeId, StringComparison.Ordinal)
                && string.Equals(endApproachRecordingId, watchedRecordingId, StringComparison.Ordinal))
                return endApproachEnd;
            endApproachCached = true;
            endApproachTreeId = missionTreeId;
            endApproachRecordingId = watchedRecordingId;
            endApproachStateVersion = version;
            endApproachBuilds++;
            RewatchLineEnd end;
            if (string.IsNullOrEmpty(watchedRecordingId) || string.IsNullOrEmpty(missionTreeId))
                end = new RewatchLineEnd { EndUT = double.NaN, Why = "no-watched-recording" };
            else if (WatchedLineEndForTesting != null)
                end = WatchedLineEndForTesting(missionTreeId, watchedRecordingId);
            else
                end = BuildWatchedLineEndCore(missionTreeId, watchedRecordingId);
            endApproachEnd = end;
            ParsekLog.Info(Tag, string.Format(ic,
                "End approach: watched={0} line={1} endUT={2} ({3}) tree={4} stateVersion={5} build={6}{7}",
                watchedRecordingId ?? "(none)", end.LineId ?? "(none)",
                RewatchEndApproach.HasEnd(end.EndUT) ? RewatchDecisions.FormatUT(end.EndUT) : "none", end.Why ?? "",
                missionTreeId ?? "(none)", version.ToString(ic), endApproachBuilds.ToString(ic),
                RewatchEndApproach.HasEnd(end.EndUT)
                    ? "; the countdown starts at " + RewatchDecisions.FormatUT(RewatchEndApproach.CountdownStartUT(end.EndUT))
                    : "; the far watch's end starts the countdown"));
            return end;
        }

        /// <summary>The mission's Profile, built as the Profile window and the seam build it, and its watched line's end.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RewatchLineEnd BuildWatchedLineEndCore(string treeId, string watchedRecordingId)
        {
            try
            {
                RecordingTree tree = null;
                List<RecordingTree> trees = RecordingStore.CommittedTrees;
                for (int i = 0; trees != null && i < trees.Count; i++)
                    if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    {
                        // The first match, as the Profile window's own lookup takes it.
                        tree = trees[i];
                        break;
                    }
                if (tree == null)
                    return new RewatchLineEnd { EndUT = double.NaN, Why = "no-tree" };
                Mission mission = MissionStore.FindOriginalMission(treeId);
                MissionProfile profile = MissionProfileBuilder.BuildProfile(
                    StructureListWindowUI.BuildProfileRequest(mission, tree));
                string lineId;
                string why;
                double endUT = RewatchJumpRows.WatchedLineEndUT(profile, watchedRecordingId, out lineId, out why);
                return new RewatchLineEnd { EndUT = endUT, LineId = lineId, Why = why };
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "End approach: the Profile build threw " + ex.GetType().Name + ": " + ex.Message
                    + "; the far watch's end starts the countdown");
                return new RewatchLineEnd { EndUT = double.NaN, Why = "build-threw" };
            }
        }

        /// <summary>The approach's state leaves with the visit.</summary>
        private static void ClearEndApproach()
        {
            if (EndApproachBuilds > 0)
                ParsekLog.Info(Tag, string.Format(ic,
                    "End approach: visit summary builds={0} warpHeld={1} startedEarly={2} lastEndUT={3} line={4}",
                    EndApproachBuilds, EndApproachCaps, EndingStartedByApproach,
                    RewatchEndApproach.HasEnd(endApproachEnd.EndUT) ? RewatchDecisions.FormatUT(endApproachEnd.EndUT) : "none",
                    endApproachEnd.LineId ?? "(none)"));
            endApproachCached = false;
            endApproachTreeId = null;
            endApproachRecordingId = null;
            endApproachStateVersion = -1;
            endApproachEnd = new RewatchLineEnd { EndUT = double.NaN };
            endApproachBuilds = 0;
            endApproachCaps = 0;
            endApproachStarted = false;
            endApproachWindowLogged = false;
            endApproachLastClampReal = double.NaN;
            endApproachHintActive = false;
        }
    }
}
