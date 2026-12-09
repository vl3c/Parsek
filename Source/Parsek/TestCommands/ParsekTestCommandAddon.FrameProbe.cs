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
    /// <para>The first sample is taken on the frame after the arm, so every sample spans one
    /// whole frame of the timed passes. A frame the seam does not poll (a scene settle)
    /// folds its timed sections into the next sample.</para>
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
            frameProbeGcStart = GC.CollectionCount(0);
            FrameCostProbe.Arm();
            ParsekLog.Info(Tag, $"frameprobe armed label={label} frames={frames} frame={Time.frameCount}");
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFrameProbe(double now)
        {
            FrameProbeSamples samples = frameProbeSamples;
            if (samples != null && samples.Count < frameProbeFrames)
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

            List<KeyValuePair<string, string>> fields = TestCommandFrameProbe.BuildFields(
                label, frames, HighLogic.LoadedScene.ToString(), MapView.MapIsEnabled,
                samples.Summarize(), GC.CollectionCount(0) - gcStart);
            ParsekLog.Info(Tag, TestCommandFrameProbe.FormatLine(fields));
            EmitExecutedTerminal(id, seq, verb, "OK", fields, null, dequeueHead: true);
        }

        // Closes the window: disarms the timers and drops the samples. Also run from
        // ClearTwoPhase, so a completion that throws never leaves the timers armed.
        private void ResetFrameProbeState()
        {
            FrameCostProbe.Disarm();
            frameProbeSamples = null;
            frameProbeLabel = null;
            frameProbeFrames = 0;
        }
    }
}
