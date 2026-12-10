using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>What one poll of an armed frame probe concludes.</summary>
    internal enum FrameProbePollOutcome
    {
        /// <summary>Fewer samples than asked for: sample again next frame.</summary>
        NotYet,

        /// <summary>Every frame sampled: summarize, log and answer OK.</summary>
        Report,

        /// <summary>The verb's deferral budget expired first: terminal ERROR.</summary>
        TimedOut,
    }

    /// <summary>One window's numbers, as the <c>frameprobe</c> line prints them. A section
    /// average or maximum is null when the section was never entered in the window.</summary>
    internal sealed class FrameProbeSummary
    {
        internal int Frames;
        internal double FrameMsAvg;
        internal double FrameMsP50;
        internal double FrameMsP95;
        internal double FrameMsMax;
        internal long GhostMapVesselsMax;
        internal long GhostStatesMax;
        internal double? PresenceMsAvg;
        internal double? PresenceMsMax;
        internal double? DirectorMsAvg;
        internal double? DirectorMsMax;
        internal double? PlacementMsAvg;
        internal double? PlacementMsMax;

        /// <summary>The per-vessel patch sections (<see cref="FrameCostSection.IconDrive"/> and
        /// after), indexed by <c>section - FirstPatchSection</c>. Averaged over EVERY sampled
        /// frame (a frame the section did not run in adds 0: a physics-tick patch runs zero, one
        /// or two times a frame), null when the section never ran in the window.</summary>
        internal readonly double?[] PatchMsAvg = new double?[TestCommandFrameProbe.PatchSectionCount];
        internal readonly double?[] PatchMsMax = new double?[TestCommandFrameProbe.PatchSectionCount];
        internal readonly double?[] PatchCallsAvg = new double?[TestCommandFrameProbe.PatchSectionCount];

        /// <summary>The average per frame of every timed section's self time added up (the
        /// sections never overlap, see <see cref="FrameCostProbe"/>), over every sampled frame;
        /// <c>frameMsAvg - probedMsAvg</c> is the time outside every timed Parsek body.</summary>
        internal double? ProbedMsAvg;

        /// <summary>The stock-cost timers (<see cref="StockCostTimer"/>): INCLUSIVE milliseconds
        /// and calls averaged over every sampled frame, for the ghost map vessels' instances and
        /// for every instance; null for a timer whose patch did not go on (the Ghost values also
        /// for the singletons, which have no ghost bucket).</summary>
        internal readonly double?[] StockGhostMsAvg = new double?[StockCostProbe.TimerCount];
        internal readonly double?[] StockGhostCallsAvg = new double?[StockCostProbe.TimerCount];
        internal readonly double?[] StockAllMsAvg = new double?[StockCostProbe.TimerCount];
        internal readonly double?[] StockAllCallsAvg = new double?[StockCostProbe.TimerCount];

        /// <summary>The entry timers (never nested in each other) added up, ghost and all; null
        /// when no entry timer was on.</summary>
        internal double? StockEntryGhostMsAvg;
        internal double? StockEntryAllMsAvg;

        /// <summary>How many stock timers were on for the window.</summary>
        internal int StockTimersOn;
    }

    /// <summary>
    /// The per-frame samples of one FrameProbe window, in arrays sized at arm time so a sample
    /// allocates nothing. Pure: the applier reads the live numbers and adds them.
    /// </summary>
    internal sealed class FrameProbeSamples
    {
        private readonly double[] frameMs;
        private readonly long[] ghostMapVessels;
        private readonly long[] ghostStates;
        private readonly double[][] sectionMs;
        private readonly int[][] sectionCalls;

        internal FrameProbeSamples(int capacity)
        {
            if (capacity < 1) capacity = 1;
            frameMs = new double[capacity];
            ghostMapVessels = new long[capacity];
            ghostStates = new long[capacity];
            sectionMs = new double[FrameCostProbe.SectionCount][];
            sectionCalls = new int[FrameCostProbe.SectionCount][];
            for (int s = 0; s < FrameCostProbe.SectionCount; s++)
            {
                sectionMs[s] = new double[capacity];
                sectionCalls[s] = new int[capacity];
            }
        }

        internal int Capacity => frameMs.Length;
        internal int Count { get; private set; }

        /// <summary>Adds one frame. <paramref name="sectionMsIn"/> and
        /// <paramref name="sectionCallsIn"/> are indexed by <see cref="FrameCostSection"/>; a
        /// section with zero calls counts as not entered. Ignored once full.</summary>
        internal void Add(double frameMsIn, long ghostMapVesselsIn, long ghostStatesIn,
            double[] sectionMsIn, int[] sectionCallsIn)
        {
            if (Count >= frameMs.Length) return;
            int i = Count;
            frameMs[i] = frameMsIn;
            ghostMapVessels[i] = ghostMapVesselsIn;
            ghostStates[i] = ghostStatesIn;
            for (int s = 0; s < FrameCostProbe.SectionCount; s++)
            {
                int calls = sectionCallsIn != null && s < sectionCallsIn.Length ? sectionCallsIn[s] : 0;
                sectionCalls[s][i] = calls > 0 ? calls : 0;
                sectionMs[s][i] = calls > 0 && sectionMsIn != null && s < sectionMsIn.Length
                    ? sectionMsIn[s] : 0.0;
            }
            Count = i + 1;
        }

        /// <summary>The window's summary over the frames added so far.</summary>
        internal FrameProbeSummary Summarize()
        {
            int n = Count;
            var summary = new FrameProbeSummary { Frames = n };
            if (n == 0)
            {
                summary.GhostMapVesselsMax = TestCommandFrameProbe.Unavailable;
                summary.GhostStatesMax = TestCommandFrameProbe.Unavailable;
                return summary;
            }
            var frames = new double[n];
            Array.Copy(frameMs, frames, n);
            double sum = 0.0;
            double max = double.MinValue;
            long mapMax = long.MinValue;
            long statesMax = long.MinValue;
            for (int i = 0; i < n; i++)
            {
                sum += frames[i];
                if (frames[i] > max) max = frames[i];
                if (ghostMapVessels[i] > mapMax) mapMax = ghostMapVessels[i];
                if (ghostStates[i] > statesMax) statesMax = ghostStates[i];
            }
            Array.Sort(frames);
            summary.FrameMsAvg = sum / n;
            summary.FrameMsP50 = TestCommandFrameProbe.Percentile(frames, 50.0);
            summary.FrameMsP95 = TestCommandFrameProbe.Percentile(frames, 95.0);
            summary.FrameMsMax = max;
            summary.GhostMapVesselsMax = mapMax;
            summary.GhostStatesMax = statesMax;
            SummarizeSection(FrameCostSection.Presence, n, out summary.PresenceMsAvg, out summary.PresenceMsMax);
            SummarizeSection(FrameCostSection.Director, n, out summary.DirectorMsAvg, out summary.DirectorMsMax);
            SummarizeSection(FrameCostSection.Placement, n, out summary.PlacementMsAvg, out summary.PlacementMsMax);
            for (int p = 0; p < TestCommandFrameProbe.PatchSectionCount; p++)
            {
                SummarizePatchSection(TestCommandFrameProbe.FirstPatchSection + p, n,
                    out summary.PatchMsAvg[p], out summary.PatchMsMax[p], out summary.PatchCallsAvg[p]);
            }
            double probed = 0.0;
            for (int i = 0; i < n; i++)
            {
                for (int s = 0; s < FrameCostProbe.SectionCount; s++)
                    probed += sectionMs[s][i];
            }
            summary.ProbedMsAvg = probed / n;
            return summary;
        }

        // A per-vessel patch section: average and maximum milliseconds and average calls over
        // EVERY sampled frame; all three null when the section never ran in the window.
        private void SummarizePatchSection(int s, int n, out double? avg, out double? max, out double? callsAvg)
        {
            long calls = 0;
            double sum = 0.0;
            double best = 0.0;
            for (int i = 0; i < n; i++)
            {
                calls += sectionCalls[s][i];
                sum += sectionMs[s][i];
                if (sectionMs[s][i] > best) best = sectionMs[s][i];
            }
            if (calls == 0)
            {
                avg = null;
                max = null;
                callsAvg = null;
                return;
            }
            avg = sum / n;
            max = best;
            callsAvg = (double)calls / n;
        }

        // Average and maximum over the frames that entered the section; both null when none did.
        private void SummarizeSection(FrameCostSection section, int n, out double? avg, out double? max)
        {
            int s = (int)section;
            int entered = 0;
            double sum = 0.0;
            double best = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (sectionCalls[s][i] <= 0) continue;
                entered++;
                sum += sectionMs[s][i];
                if (sectionMs[s][i] > best) best = sectionMs[s][i];
            }
            if (entered == 0)
            {
                avg = null;
                max = null;
                return;
            }
            avg = sum / entered;
            max = best;
        }
    }

    /// <summary>
    /// Pure half of the ADDITIVE, automation-only <c>FrameProbe label=&lt;l&gt;
    /// [frames=&lt;N&gt;]</c> seam verb: N consecutive frames of frame time, the ghost map
    /// vessel count, the engine ghost state count and the per-frame cost of three Parsek passes
    /// (<see cref="FrameCostSection"/>: the map presence drive, the map-render Director and the
    /// icon placement pass), logged as ONE greppable line (map icons plan step 12, the cost
    /// check flown by lane GUI-9).
    ///
    /// <para><b>NON-MUTATING.</b> The probe arms <see cref="FrameCostProbe"/>, reads and logs;
    /// it drives none of the passes it times and writes nothing a save captures.</para>
    ///
    /// <para><b>Line.</b> <c>frameprobe label=&lt;l&gt; frames=&lt;N&gt; scene=&lt;scene&gt;
    /// mapView=&lt;True|False&gt; frameMsAvg= frameMsP50= frameMsP95= frameMsMax=
    /// ghostMapVesselsMax= ghostStatesMax= presenceMsAvg= presenceMsMax= directorMsAvg=
    /// directorMsMax= placementMsAvg= placementMsMax= gcGen0=</c> then, per per-vessel patch
    /// section (icon drive, orbit line, orbit arc, the small vessel patches),
    /// <c>&lt;name&gt;MsAvg= &lt;name&gt;MsMax= &lt;name&gt;CallsAvg=</c> and last
    /// <c>probedMsAvg=</c>, on the TestCommands tag, Info, invariant culture, milliseconds with 3
    /// decimals and calls with 1 (<see cref="BuildFields"/>). A section never entered in the
    /// window prints <c>n/a</c> for its values, so a build without the placement pass reads
    /// <c>placementMsAvg=n/a</c>. Every section is its self time (<see cref="FrameCostProbe"/>).
    /// The three passes average over the frames that entered them; the patch sections and
    /// <c>probedMsAvg</c> average over every sampled frame, so they add to the frame time. Then
    /// the stock-cost timers (<see cref="StockCostTimer"/>, <see cref="ApplyStockTotals"/>):
    /// per per-vessel stock method <c>stk&lt;Name&gt;GhostMsAvg= stk&lt;Name&gt;GhostCallsAvg=
    /// stk&lt;Name&gt;AllMsAvg= stk&lt;Name&gt;AllCallsAvg=</c>, per once-a-frame singleton the
    /// two <c>All</c> keys, then <c>stkEntryGhostMsAvg= stkEntryAllMsAvg= stkTimers=</c>. Stock
    /// times are INCLUSIVE (the whole method, Parsek's patch bodies on it and any timed stock
    /// method it calls included), so they are not added to <c>probedMsAvg</c> and only the
    /// entry timers are summed. The OK payload carries the same keys and values.</para>
    /// </summary>
    internal static class TestCommandFrameProbe
    {
        internal const string Verb = "FrameProbe";
        internal const string LabelArgKey = "label";
        internal const string FramesArgKey = "frames";

        internal const int DefaultFrames = 600;
        internal const int MinFrames = 30;
        internal const int MaxFrames = 3000;

        /// <summary>The deferral budget: <see cref="MaxFrames"/> at 10 fps, the floor of a
        /// dense map scene on a slow machine. Unmeasured: the verb has not flown yet.</summary>
        internal const double BudgetSeconds = 300.0;

        /// <summary>The label rule is CaptureScreenshot's (filename-safe, one log token).</summary>
        internal const string LabelArgMissingReason = TestCommandCaptureScreenshot.LabelArgMissingReason;
        internal const string LabelArgInvalidReason = TestCommandCaptureScreenshot.LabelArgInvalidReason;

        /// <summary>REJECTED: <c>frames=</c> is present and not a decimal integer in
        /// [<see cref="MinFrames"/>, <see cref="MaxFrames"/>].</summary>
        internal const string FramesArgInvalidReason = "frameprobe-frames-invalid";

        /// <summary>ERROR: the budget ran out before every frame was sampled.</summary>
        internal const string TimeoutReason = "frameprobe-timeout";

        /// <summary>The REJECTED vocabulary, in parse order. hlib.FRAMEPROBE_REASONS mirrors
        /// it (FrameProbeSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "label-arg-missing",
            "label-arg-invalid",
            "frameprobe-frames-invalid",
        };

        /// <summary>The ERROR vocabulary. hlib.FRAMEPROBE_ERROR_REASONS mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "frameprobe-timeout",
        };

        /// <summary>The first token of the log line; hlib.FRAMEPROBE_LINE_PREFIX mirrors it.</summary>
        internal const string LinePrefix = "frameprobe";

        /// <summary>The token printed for a section never entered in the window.</summary>
        internal const string NotApplicable = "n/a";

        /// <summary>The value printed for a count the scene cannot supply.</summary>
        internal const long Unavailable = -1L;

        /// <summary>The line's keys after the prefix, in order. hlib.FRAMEPROBE_LINE_KEYS
        /// mirrors it.</summary>
        internal static readonly string[] LineKeys =
        {
            "label", "frames", "scene", "mapView", "frameMsAvg", "frameMsP50", "frameMsP95",
            "frameMsMax", "ghostMapVesselsMax", "ghostStatesMax", "presenceMsAvg",
            "presenceMsMax", "directorMsAvg", "directorMsMax", "placementMsAvg",
            "placementMsMax", "gcGen0",
            "iconDriveMsAvg", "iconDriveMsMax", "iconDriveCallsAvg",
            "orbitLineMsAvg", "orbitLineMsMax", "orbitLineCallsAvg",
            "orbitArcMsAvg", "orbitArcMsMax", "orbitArcCallsAvg",
            "vesselPatchesMsAvg", "vesselPatchesMsMax", "vesselPatchesCallsAvg",
            "probedMsAvg",
            "stkOrbitRendererGhostMsAvg", "stkOrbitRendererGhostCallsAvg",
            "stkOrbitRendererAllMsAvg", "stkOrbitRendererAllCallsAvg",
            "stkVesselUpdateGhostMsAvg", "stkVesselUpdateGhostCallsAvg",
            "stkVesselUpdateAllMsAvg", "stkVesselUpdateAllCallsAvg",
            "stkVesselLateUpdateGhostMsAvg", "stkVesselLateUpdateGhostCallsAvg",
            "stkVesselLateUpdateAllMsAvg", "stkVesselLateUpdateAllCallsAvg",
            "stkVesselFixedUpdateGhostMsAvg", "stkVesselFixedUpdateGhostCallsAvg",
            "stkVesselFixedUpdateAllMsAvg", "stkVesselFixedUpdateAllCallsAvg",
            "stkPrecalcFixedGhostMsAvg", "stkPrecalcFixedGhostCallsAvg",
            "stkPrecalcFixedAllMsAvg", "stkPrecalcFixedAllCallsAvg",
            "stkPrecalcUpdateGhostMsAvg", "stkPrecalcUpdateGhostCallsAvg",
            "stkPrecalcUpdateAllMsAvg", "stkPrecalcUpdateAllCallsAvg",
            "stkOrbitDriverFixedGhostMsAvg", "stkOrbitDriverFixedGhostCallsAvg",
            "stkOrbitDriverFixedAllMsAvg", "stkOrbitDriverFixedAllCallsAvg",
            "stkDrawOrbitGhostMsAvg", "stkDrawOrbitGhostCallsAvg",
            "stkDrawOrbitAllMsAvg", "stkDrawOrbitAllCallsAvg",
            "stkUpdateSplineGhostMsAvg", "stkUpdateSplineGhostCallsAvg",
            "stkUpdateSplineAllMsAvg", "stkUpdateSplineAllCallsAvg",
            "stkNodeUpdateGhostMsAvg", "stkNodeUpdateGhostCallsAvg",
            "stkNodeUpdateAllMsAvg", "stkNodeUpdateAllCallsAvg",
            "stkUpdateFromParamsGhostMsAvg", "stkUpdateFromParamsGhostCallsAvg",
            "stkUpdateFromParamsAllMsAvg", "stkUpdateFromParamsAllCallsAvg",
            "stkMapUpdateAllMsAvg", "stkMapUpdateAllCallsAvg",
            "stkMapNodeSpreadAllMsAvg", "stkMapNodeSpreadAllCallsAvg",
            "stkFloatingOriginAllMsAvg", "stkFloatingOriginAllCallsAvg",
            "stkCanvasUpdateAllMsAvg", "stkCanvasUpdateAllCallsAvg",
            "stkEntryGhostMsAvg", "stkEntryAllMsAvg", "stkTimers",
        };

        /// <summary>The first per-vessel patch section; the patch sections run from it to the
        /// last <see cref="FrameCostSection"/>, in <see cref="LineKeys"/> order.</summary>
        internal const int FirstPatchSection = (int)FrameCostSection.IconDrive;

        /// <summary>How many per-vessel patch sections the line carries (three keys each).</summary>
        internal const int PatchSectionCount = FrameCostProbe.SectionCount - FirstPatchSection;

        /// <summary>The first stock-cost key in <see cref="LineKeys"/> (after <c>probedMsAvg</c>).</summary>
        internal const int FirstStockKey = 30;

        /// <summary>How many stock-cost keys the line carries: four per per-vessel timer, two per
        /// singleton, the two entry sums and <c>stkTimers</c>.</summary>
        internal const int StockKeyCount = 4 * StockCostProbe.PerVesselCount
            + 2 * (StockCostProbe.TimerCount - StockCostProbe.PerVesselCount) + 3;

        /// <summary>The name of the stock-cost key at <paramref name="timer"/> and
        /// <paramref name="part"/> (<c>GhostMsAvg</c>, <c>GhostCallsAvg</c>, <c>AllMsAvg</c>,
        /// <c>AllCallsAvg</c>): <c>stk&lt;Name&gt;&lt;part&gt;</c>.</summary>
        internal static string StockKey(StockCostTimer timer, string part)
            => "stk" + StockCostProbe.Names[(int)timer] + part;

        /// <summary>
        /// Parses the REQUIRED <c>label=</c> and the OPTIONAL <c>frames=</c> (default
        /// <see cref="DefaultFrames"/>; ASCII digits only, in [<see cref="MinFrames"/>,
        /// <see cref="MaxFrames"/>]).
        /// </summary>
        internal static bool TryParseArgs(string rawLabel, string rawFrames,
            out string label, out int frames, out string rejectReason)
        {
            label = null;
            frames = DefaultFrames;
            if (rawLabel == null)
            {
                rejectReason = LabelArgMissingReason;
                return false;
            }
            if (!TestCommandCaptureScreenshot.IsValidLabel(rawLabel))
            {
                rejectReason = LabelArgInvalidReason;
                return false;
            }
            if (rawFrames != null)
            {
                if (!int.TryParse(rawFrames, NumberStyles.None, CultureInfo.InvariantCulture, out int v)
                    || v < MinFrames || v > MaxFrames)
                {
                    rejectReason = FramesArgInvalidReason;
                    return false;
                }
                frames = v;
            }
            label = rawLabel;
            rejectReason = null;
            return true;
        }

        /// <summary>
        /// One poll of an armed probe. A full window is decided BEFORE the budget, so a window
        /// that completes on the frame the budget expired is still OK (the MemoryProbe rule).
        /// </summary>
        internal static FrameProbePollOutcome DecidePoll(int samplesTaken, int framesWanted, bool budgetExpired)
        {
            if (samplesTaken >= framesWanted)
                return FrameProbePollOutcome.Report;
            if (budgetExpired)
                return FrameProbePollOutcome.TimedOut;
            return FrameProbePollOutcome.NotYet;
        }

        /// <summary>
        /// The nearest-rank percentile of an ascending array: the value at rank
        /// <c>ceil(p / 100 * n)</c> (1-based), clamped to [1, n]. NaN for an empty array.
        /// </summary>
        internal static double Percentile(double[] sortedAscending, double p)
        {
            if (sortedAscending == null || sortedAscending.Length == 0) return double.NaN;
            int n = sortedAscending.Length;
            int rank = (int)Math.Ceiling(p / 100.0 * n);
            if (rank < 1) rank = 1;
            if (rank > n) rank = n;
            return sortedAscending[rank - 1];
        }

        /// <summary>Milliseconds with 3 decimals, invariant; <see cref="NotApplicable"/> for null
        /// or a non-finite value.</summary>
        internal static string FormatMs(double? ms)
        {
            if (!ms.HasValue || double.IsNaN(ms.Value) || double.IsInfinity(ms.Value))
                return NotApplicable;
            return ms.Value.ToString("F3", CultureInfo.InvariantCulture);
        }

        /// <summary>Calls per frame with 1 decimal, invariant; <see cref="NotApplicable"/> for
        /// null or a non-finite value.</summary>
        internal static string FormatCalls(double? calls)
        {
            if (!calls.HasValue || double.IsNaN(calls.Value) || double.IsInfinity(calls.Value))
                return NotApplicable;
            return calls.Value.ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>The line's key / value pairs, in <see cref="LineKeys"/> order. The OK
        /// payload is exactly this list.</summary>
        internal static List<KeyValuePair<string, string>> BuildFields(string label, int frames,
            string scene, bool mapView, FrameProbeSummary summary, long gcGen0)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            FrameProbeSummary s = summary ?? new FrameProbeSummary
            {
                FrameMsAvg = double.NaN, FrameMsP50 = double.NaN, FrameMsP95 = double.NaN,
                FrameMsMax = double.NaN, GhostMapVesselsMax = Unavailable, GhostStatesMax = Unavailable,
            };
            bool anyFrame = summary != null && summary.Frames > 0;
            string[] values =
            {
                label ?? string.Empty,
                frames.ToString(ic),
                string.IsNullOrEmpty(scene) ? "?" : scene,
                mapView ? "True" : "False",
                FormatMs(anyFrame ? s.FrameMsAvg : (double?)null),
                FormatMs(anyFrame ? s.FrameMsP50 : (double?)null),
                FormatMs(anyFrame ? s.FrameMsP95 : (double?)null),
                FormatMs(anyFrame ? s.FrameMsMax : (double?)null),
                s.GhostMapVesselsMax.ToString(ic),
                s.GhostStatesMax.ToString(ic),
                FormatMs(s.PresenceMsAvg),
                FormatMs(s.PresenceMsMax),
                FormatMs(s.DirectorMsAvg),
                FormatMs(s.DirectorMsMax),
                FormatMs(s.PlacementMsAvg),
                FormatMs(s.PlacementMsMax),
                gcGen0.ToString(ic),
                FormatMs(s.PatchMsAvg[0]),
                FormatMs(s.PatchMsMax[0]),
                FormatCalls(s.PatchCallsAvg[0]),
                FormatMs(s.PatchMsAvg[1]),
                FormatMs(s.PatchMsMax[1]),
                FormatCalls(s.PatchCallsAvg[1]),
                FormatMs(s.PatchMsAvg[2]),
                FormatMs(s.PatchMsMax[2]),
                FormatCalls(s.PatchCallsAvg[2]),
                FormatMs(s.PatchMsAvg[3]),
                FormatMs(s.PatchMsMax[3]),
                FormatCalls(s.PatchCallsAvg[3]),
                FormatMs(anyFrame ? s.ProbedMsAvg : null),
            };
            var fields = new List<KeyValuePair<string, string>>(LineKeys.Length);
            for (int i = 0; i < values.Length; i++)
                fields.Add(new KeyValuePair<string, string>(LineKeys[i], values[i]));
            // The stock-cost timers, in LineKeys order: per-vessel timers four values, the
            // singletons two, then the entry sums and the count of timers that were on.
            int k = values.Length;
            for (int t = 0; t < StockCostProbe.TimerCount; t++)
            {
                if (t < StockCostProbe.PerVesselCount)
                {
                    fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatMs(s.StockGhostMsAvg[t])));
                    fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatCalls(s.StockGhostCallsAvg[t])));
                }
                fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatMs(s.StockAllMsAvg[t])));
                fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatCalls(s.StockAllCallsAvg[t])));
            }
            fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatMs(s.StockEntryGhostMsAvg)));
            fields.Add(new KeyValuePair<string, string>(LineKeys[k++], FormatMs(s.StockEntryAllMsAvg)));
            fields.Add(new KeyValuePair<string, string>(LineKeys[k++], s.StockTimersOn.ToString(ic)));
            return fields;
        }

        /// <summary>
        /// Folds a window's stock-cost totals into <paramref name="summary"/>: each timer's
        /// totals divided by <paramref name="frames"/> (every sampled frame), null for a timer
        /// that was off; the entry sums add the entry timers that were on. A no-op for a null
        /// summary or totals, or no frames.
        /// </summary>
        internal static void ApplyStockTotals(FrameProbeSummary summary, StockCostTotals totals, int frames)
        {
            if (summary == null || totals == null || frames <= 0) return;
            double ghostEntry = 0.0;
            double allEntry = 0.0;
            bool anyEntry = false;
            int on = 0;
            for (int t = 0; t < StockCostProbe.TimerCount; t++)
            {
                if (!totals.On[t])
                {
                    summary.StockGhostMsAvg[t] = null;
                    summary.StockGhostCallsAvg[t] = null;
                    summary.StockAllMsAvg[t] = null;
                    summary.StockAllCallsAvg[t] = null;
                    continue;
                }
                on++;
                summary.StockAllMsAvg[t] = totals.AllMs[t] / frames;
                summary.StockAllCallsAvg[t] = (double)totals.AllCalls[t] / frames;
                if (t < StockCostProbe.PerVesselCount)
                {
                    summary.StockGhostMsAvg[t] = totals.GhostMs[t] / frames;
                    summary.StockGhostCallsAvg[t] = (double)totals.GhostCalls[t] / frames;
                }
                if (t < StockCostProbe.EntryCount)
                {
                    anyEntry = true;
                    ghostEntry += totals.GhostMs[t];
                    allEntry += totals.AllMs[t];
                }
            }
            summary.StockTimersOn = on;
            summary.StockEntryGhostMsAvg = anyEntry ? ghostEntry / frames : (double?)null;
            summary.StockEntryAllMsAvg = anyEntry ? allEntry / frames : (double?)null;
        }

        /// <summary>The one log line: <see cref="LinePrefix"/> then every field as
        /// <c>key=value</c>, space-separated.</summary>
        internal static string FormatLine(IList<KeyValuePair<string, string>> fields)
        {
            var sb = new StringBuilder(LinePrefix);
            if (fields != null)
            {
                for (int i = 0; i < fields.Count; i++)
                {
                    if (string.IsNullOrEmpty(fields[i].Key)) continue;
                    sb.Append(' ').Append(fields[i].Key).Append('=').Append(fields[i].Value ?? string.Empty);
                }
            }
            return sb.ToString();
        }
    }
}
