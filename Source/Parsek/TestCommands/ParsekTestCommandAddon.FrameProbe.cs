using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// FrameProbe partial: the thin applier for the automation-only <c>FrameProbe</c> verb.
    /// Every decision is delegated to the pure sibling <see cref="TestCommandFrameProbe"/>;
    /// this file arms <see cref="FrameCostProbe"/>, takes one sample per polled frame (frame
    /// time, ghost map vessels, engine ghost states and the frame's timed sections), and logs
    /// the one <c>frameprobe</c> line.
    ///
    /// <para>The arm also puts the stock-cost timing patches on (<see cref="StockCostTimers"/>),
    /// which costs the arm frame a hitch, so the first polled frame after the arm is discarded
    /// (its sample and its timed sections) and the window's samples start on the frame after
    /// it; every sample spans one whole frame of the timed passes. A frame the seam does not
    /// poll (a scene settle) folds its timed sections into the next sample. The close takes
    /// the timing patches off again.</para>
    ///
    /// <para>NON-MUTATING: it reads frame time, counts and timers; it writes nothing a save
    /// captures.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Two-phase state for the in-flight probe, read only by TryCompleteFrameProbe while
        // completionVerb == TestCommandFrameProbe.Verb. The scratch arrays are allocated once
        // per window so a sample allocates nothing.
        private string frameProbeLabel;
        private int frameProbeFrames;
        private FrameProbeSamples frameProbeSamples;
        private int frameProbeGcStart;
        private readonly double[] frameProbeSectionMs = new double[FrameCostProbe.SectionCount];
        private readonly int[] frameProbeSectionCalls = new int[FrameCostProbe.SectionCount];
        // The first poll after the arm is discarded: it carries the timing patches' hitch.
        private bool frameProbeDiscardPending;

        private void FrameProbeImpl(ParsedCommand cmd)
        {
            string rawLabel = ArgOrNull(cmd, TestCommandFrameProbe.LabelArgKey);
            string rawFrames = ArgOrNull(cmd, TestCommandFrameProbe.FramesArgKey);
            if (!TestCommandFrameProbe.TryParseArgs(rawLabel, rawFrames,
                    out string label, out int frames, out string reject))
            {
                ParsekLog.Warn(Tag, $"frameprobe rejected reason={reject} label={rawLabel ?? string.Empty} "
                    + $"frames={rawFrames ?? string.Empty}");
                SetExecResult("REJECTED", null, $"{reject} label={rawLabel ?? string.Empty}");
                return;
            }

            frameProbeLabel = label;
            frameProbeFrames = frames;
            frameProbeSamples = new FrameProbeSamples(frames);
            InstallStockCostTimers(label);
            frameProbeDiscardPending = true;
            frameProbeGcStart = GC.CollectionCount(0);
            FrameCostProbe.Arm();
            ParsekLog.Info(Tag, $"frameprobe armed label={label} frames={frames} frame={Time.frameCount}");
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFrameProbe(double now)
        {
            FrameProbeSamples samples = frameProbeSamples;
            if (samples != null && frameProbeDiscardPending)
            {
                // The arm frame's hitch (the timing patches going on) lands in this frame's
                // delta: drop it and every timed section and stock total up to now.
                frameProbeDiscardPending = false;
                FrameCostProbe.TakeFrame(frameProbeSectionMs, frameProbeSectionCalls);
                StockCostProbe.ClearTotals();
                frameProbeGcStart = GC.CollectionCount(0);
            }
            else if (samples != null && samples.Count < frameProbeFrames)
            {
                FrameCostProbe.TakeFrame(frameProbeSectionMs, frameProbeSectionCalls);
                samples.Add(Time.unscaledDeltaTime * 1000.0,
                    GhostMapPresence.RegisteredGhostMapVesselCount,
                    ReadGhostStateCount(),
                    frameProbeSectionMs, frameProbeSectionCalls);
            }
            int taken = samples != null ? samples.Count : 0;
            double budget = DeferralBudget.BudgetSeconds(TestCommandFrameProbe.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            FrameProbePollOutcome outcome = TestCommandFrameProbe.DecidePoll(taken, frameProbeFrames, expired);
            if (outcome == FrameProbePollOutcome.NotYet)
                return;

            string id = completionId;
            long seq = completionSeq;
            string verb = completionVerb;
            string label = frameProbeLabel;
            int frames = frameProbeFrames;
            int gcStart = frameProbeGcStart;
            StockCostTotals stockTotals = StockCostProbe.Snapshot();
            ClearTwoPhase(); // also closes the window (ResetFrameProbeState)

            CultureInfo ic = CultureInfo.InvariantCulture;
            string elapsedText = (now - completionStartedAt).ToString("F1", ic);
            if (outcome == FrameProbePollOutcome.TimedOut)
            {
                ParsekLog.Error(Tag, $"frameprobe timed out label={label} sampled={taken}/{frames} "
                    + $"elapsed={elapsedText}s budget={budget.ToString("F0", ic)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    TestCommandFrameProbe.TimeoutReason, dequeueHead: true);
                return;
            }

            FrameProbeSummary summary = samples.Summarize();
            TestCommandFrameProbe.ApplyStockTotals(summary, stockTotals, summary.Frames);
            List<KeyValuePair<string, string>> fields = TestCommandFrameProbe.BuildFields(
                label, frames, HighLogic.LoadedScene.ToString(), MapView.MapIsEnabled,
                summary, GC.CollectionCount(0) - gcStart);
            ParsekLog.Info(Tag, TestCommandFrameProbe.FormatLine(fields));
            EmitExecutedTerminal(id, seq, verb, "OK", fields, null, dequeueHead: true);
        }

        // Closes the window: disarms the timers and drops the samples. Also run from
        // ClearTwoPhase, so a completion that throws never leaves the timers armed.
        private void ResetFrameProbeState()
        {
            FrameCostProbe.Disarm();
            RemoveStockCostTimers();
            frameProbeSamples = null;
            frameProbeLabel = null;
            frameProbeFrames = 0;
            frameProbeDiscardPending = false;
        }

        // Puts the stock-cost timing patches on for the window and logs one Info line.
        private static void InstallStockCostTimers(string label)
        {
            var failed = new List<string>();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int on = StockCostTimers.Install(failed);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0
                / System.Diagnostics.Stopwatch.Frequency;
            ParsekLog.Info(Tag, "frameprobe stock timers on label=" + label
                + " patched=" + on.ToString(CultureInfo.InvariantCulture)
                + "/" + StockCostProbe.TimerCount.ToString(CultureInfo.InvariantCulture)
                + " failed=" + failed.Count.ToString(CultureInfo.InvariantCulture)
                + (failed.Count > 0 ? " [" + string.Join(", ", failed.ToArray()) + "]" : string.Empty)
                + " ms=" + ms.ToString("F1", CultureInfo.InvariantCulture));
        }

        // Takes the stock-cost timing patches off (a no-op when none is on) and logs one Info
        // line when it took any off.
        private static void RemoveStockCostTimers()
        {
            if (!StockCostTimers.Installed)
            {
                StockCostProbe.Disarm();
                return;
            }
            var failed = new List<string>();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int off = StockCostTimers.Remove(failed);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0
                / System.Diagnostics.Stopwatch.Frequency;
            ParsekLog.Info(Tag, "frameprobe stock timers off unpatched="
                + off.ToString(CultureInfo.InvariantCulture)
                + " failed=" + failed.Count.ToString(CultureInfo.InvariantCulture)
                + (failed.Count > 0 ? " [" + string.Join(", ", failed.ToArray()) + "]" : string.Empty)
                + " ms=" + ms.ToString("F1", CultureInfo.InvariantCulture));
        }
    }
}
