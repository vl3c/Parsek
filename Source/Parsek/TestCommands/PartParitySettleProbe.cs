using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using WaveCase = Parsek.TestCommands.PartParitySweepRunner.WaveCase;
using StepContext = Parsek.TestCommands.PartParitySweepRunner.StepContext;

namespace Parsek.TestCommands
{
    /// <summary>One look at a case that waits for a moving animation: when (seconds into the
    /// wait), the part's local pose and its material colours as digests, the animation states,
    /// and, where a full capture followed, its figures.</summary>
    internal sealed class PartParitySettleReading
    {
        internal double AtSeconds;
        internal string Pose;
        internal string Colours;
        internal string States;
        internal PartParityCaseSummary Capture;
        internal int CoveragePx;

        internal bool SameLook(PartParitySettleReading o)
            => o != null && string.Equals(Pose, o.Pose, StringComparison.Ordinal) && string.Equals(Colours, o.Colours, StringComparison.Ordinal);
    }

    /// <summary>The step's settle probe totals over the finished waits.</summary>
    internal sealed class PartParitySettleTotals
    {
        internal int Cases;
        internal int Released;
        internal int Wrong;
        internal int MaxCoverageDelta;
        internal int MaxShapeDelta;
        internal int MaxColorDelta;
        internal double MaxIouDelta;
        internal int RendererDiffers;
    }

    /// <summary>
    /// The report-only measurement of the 5 s settle cap (<c>settleProbe=true</c>, off by default,
    /// design 4.1, todo PARTPARITY-SETTLE-LOOPING-ANIMATION): would a case whose animation still
    /// moves read the same if it were photographed as soon as its look had stayed the same for
    /// <see cref="StillSeconds"/>? It reads the look at the 0.5 s minimum and again
    /// <see cref="StillSeconds"/> later, captures there (the earliest frame such a rule could
    /// take), and reads and captures again when today's rule ends the wait. It changes no
    /// sidecar and no wait: the case itself is captured afterwards exactly as without it.
    /// </summary>
    internal sealed class PartParitySettleProbe
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        internal const string WaitStowed = "stowed";
        internal const string WaitState = "state";
        internal const double StillSeconds = 0.2;

        /// <summary>The probe's log lines start with this (the per-wait line, then the step line).</summary>
        internal const string Literal = "settle probe";

        private string wait;
        private PartParitySettleReading first;
        private PartParitySettleReading early;
        private PartParitySettleReading late;
        private bool captureDue;

        /// <summary>Whether this frame of the wait <paramref name="since"/> seconds in takes a
        /// reading: the first at the minimum settle, the early one <see cref="StillSeconds"/>
        /// after it, the late one when the wait ends, only for a wait that had an early one.</summary>
        internal static bool ReadingDue(double since, bool waitEnds, double? firstAt, bool hasEarly)
        {
            if (waitEnds) return hasEarly;
            if (firstAt == null) return since >= PartParitySweepPlan.MinSettleSeconds;
            return !hasEarly && since - firstAt.Value >= StillSeconds;
        }

        /// <summary>One frame of a wait, before the case is released.</summary>
        internal void Note(WaveCase wc, string waitName, double since, bool waitEnds)
        {
            if (wait != waitName)
            {
                wait = waitName;
                first = early = late = null;
                captureDue = false;
            }
            if (late != null || !ReadingDue(since, waitEnds, first?.AtSeconds, early != null)) return;
            PartParitySettleReading r = Read(wc.Real.rootPart, since);
            if (waitEnds) late = r;
            else if (first == null) { first = r; return; }
            else early = r;
            captureDue = true;
        }

        /// <summary>Takes every capture the last frame's notes asked for, one case at a time.</summary>
        internal static IEnumerator CaptureDue(StepContext ctx, List<WaveCase> wave)
        {
            foreach (WaveCase wc in wave)
            {
                PartParitySettleProbe p = wc.Probe;
                if (p == null || !p.captureDue) continue;
                p.captureDue = false;
                if (wc.Status != null || wc.Real == null) continue;
                PartParitySettleReading r = p.late ?? p.early;
                WaveCase copy = wc.ProbeCopy();
                IEnumerator one = PartParitySweepRunner.RunCaseCapture(ctx, copy);
                try { while (one.MoveNext()) yield return one.Current; }
                finally
                {
                    PartParitySweepRunner.DisposeNested(one);
                    InGameTests.GhostCoOrbitalRig.DestroyLiveGhost(copy.Ghost);
                }
                r.Capture = PartParitySweepPlan.Summarize(wc.Index, PartParityCaseCapture.BuildSidecar(ctx, copy));
                foreach (PartParityViewRecord v in copy.ViewRecords) r.CoveragePx += v.Measures?.RealPx ?? 0;
                if (p.late == null) continue;
                Add(ctx.SettleTotals, p.first, p.early, p.late);
                ParsekLog.Info(PartParitySweepRunner.Tag, Format(wc.CaseId, p.wait, p.first, p.early, p.late));
            }
        }

        private static PartParitySettleReading Read(Part part, double since)
        {
            var pose = new StringBuilder();
            foreach (Transform t in part.GetComponentsInChildren<Transform>(true))
            {
                if (t == part.transform) continue;
                Vector3 p = t.localPosition, s = t.localScale;
                Quaternion q = t.localRotation;
                pose.Append(t.gameObject.activeSelf ? '1' : '0');
                foreach (float f in new[] { p.x, p.y, p.z, q.x, q.y, q.z, q.w, s.x, s.y, s.z })
                    pose.Append(f.ToString("R", Ic)).Append(',');
            }
            var colours = new StringBuilder();
            var block = new MaterialPropertyBlock();
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
            {
                colours.Append(r.enabled ? '1' : '0');
                r.GetPropertyBlock(block);
                foreach (string name in ColourProperties)
                {
                    AppendColour(colours, block.GetColor(name));
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.HasProperty(name)) AppendColour(colours, m.GetColor(name));
                }
            }
            return new PartParitySettleReading
            {
                AtSeconds = since,
                Pose = TestCommandPartParitySweep.Fnv1a32Hex(pose.ToString()),
                Colours = TestCommandPartParitySweep.Fnv1a32Hex(colours.ToString()),
                States = PartParityAnimationHold.Describe(PartParitySweepRunner.ReadPlayingClips(part)),
            };
        }

        /// <summary>The colours an animation, a light or a colour changer drives. The part's own
        /// heat tint is left out: it follows the temperature, never the animation.</summary>
        private static readonly string[] ColourProperties = { "_Color", "_EmissiveColor", "_TintColor" };

        private static void AppendColour(StringBuilder sb, Color c)
        {
            foreach (float f in new[] { c.r, c.g, c.b, c.a }) sb.Append(f.ToString("R", Ic)).Append(',');
        }

        /// <summary>Counts one finished wait: <c>Released</c> when the rule under test would have
        /// taken the early frame, <c>Wrong</c> when that frame's look was not the final one, and
        /// over the released ones the largest difference of each figure.</summary>
        internal static void Add(PartParitySettleTotals t, PartParitySettleReading first, PartParitySettleReading early, PartParitySettleReading late)
        {
            t.Cases++;
            if (!early.SameLook(first)) return;
            t.Released++;
            if (!early.SameLook(late)) t.Wrong++;
            t.MaxCoverageDelta = Math.Max(t.MaxCoverageDelta, Math.Abs(early.CoveragePx - late.CoveragePx));
            PartParityCaseSummary a = early.Capture, b = late.Capture;
            if (a == null || b == null) return;
            t.MaxShapeDelta = Math.Max(t.MaxShapeDelta, Math.Abs((a.MaxShapeBlobPx ?? 0) - (b.MaxShapeBlobPx ?? 0)));
            t.MaxColorDelta = Math.Max(t.MaxColorDelta, Math.Abs((a.MaxColorBlobPx ?? 0) - (b.MaxColorBlobPx ?? 0)));
            t.MaxIouDelta = Math.Max(t.MaxIouDelta, Math.Abs((a.MinIou ?? 0.0) - (b.MinIou ?? 0.0)));
            if (a.MissingRendered != b.MissingRendered || a.ExtraRendered != b.ExtraRendered) t.RendererDiffers++;
        }

        /// <summary>One finished wait: the three looks, then each figure early / late.</summary>
        internal static string Format(string caseId, string wait, PartParitySettleReading first, PartParitySettleReading early, PartParitySettleReading late)
        {
            PartParityCaseSummary a = early.Capture, b = late.Capture;
            return $"{Literal} {caseId}: wait={wait} released={(early.SameLook(first) ? "true" : "false")} " +
                $"sameLook={(early.SameLook(late) ? "true" : "false")} " +
                $"at={S(first.AtSeconds)}/{S(early.AtSeconds)}/{S(late.AtSeconds)}s " +
                $"pose={first.Pose}/{early.Pose}/{late.Pose} colours={first.Colours}/{early.Colours}/{late.Colours} " +
                $"coverage={early.CoveragePx.ToString(Ic)}/{late.CoveragePx.ToString(Ic)} " +
                $"maxShapeBlob={N(a?.MaxShapeBlobPx)}/{N(b?.MaxShapeBlobPx)} maxColorBlob={N(a?.MaxColorBlobPx)}/{N(b?.MaxColorBlobPx)} " +
                $"minIou={N(a?.MinIou)}/{N(b?.MinIou)} missing={N(a?.MissingRendered)}/{N(b?.MissingRendered)} " +
                $"extra={N(a?.ExtraRendered)}/{N(b?.ExtraRendered)} states[{first.States}] end[{late.States}]";
        }

        /// <summary>The step's answer: <c>wrong=0</c> with small deltas lets the rule change.</summary>
        internal static string FormatTotals(string label, PartParitySettleTotals t)
            => $"{Literal} step label={label}: cases={t.Cases.ToString(Ic)} released={t.Released.ToString(Ic)} wrong={t.Wrong.ToString(Ic)} " +
               $"maxCoverageDelta={t.MaxCoverageDelta.ToString(Ic)} maxShapeDelta={t.MaxShapeDelta.ToString(Ic)} " +
               $"maxColorDelta={t.MaxColorDelta.ToString(Ic)} maxIouDelta={t.MaxIouDelta.ToString("0.0000", Ic)} " +
               $"rendererDiffers={t.RendererDiffers.ToString(Ic)}";

        private static string S(double v) => v.ToString("0.00", Ic);
        private static string N(int? v) => v.HasValue ? v.Value.ToString(Ic) : "-";
        private static string N(double? v) => v.HasValue ? v.Value.ToString("0.0000", Ic) : "-";
    }
}
