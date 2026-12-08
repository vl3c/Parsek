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
        private readonly bool[][] sectionEntered;

        internal FrameProbeSamples(int capacity)
        {
            if (capacity < 1) capacity = 1;
            frameMs = new double[capacity];
            ghostMapVessels = new long[capacity];
            ghostStates = new long[capacity];
            sectionMs = new double[FrameCostProbe.SectionCount][];
            sectionEntered = new bool[FrameCostProbe.SectionCount][];
            for (int s = 0; s < FrameCostProbe.SectionCount; s++)
            {
                sectionMs[s] = new double[capacity];
                sectionEntered[s] = new bool[capacity];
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
                sectionEntered[s][i] = calls > 0;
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
            return summary;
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
                if (!sectionEntered[s][i]) continue;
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
    /// directorMsMax= placementMsAvg= placementMsMax= gcGen0=</c> on the TestCommands tag,
    /// Info, invariant culture, milliseconds with 3 decimals (<see cref="BuildFields"/>). A
    /// section never entered in the window prints <c>n/a</c> for its average and maximum, so a
    /// build without the placement pass reads <c>placementMsAvg=n/a</c>. The OK payload carries
    /// the same keys and values.</para>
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
        };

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
            };
            var fields = new List<KeyValuePair<string, string>>(LineKeys.Length);
            for (int i = 0; i < LineKeys.Length; i++)
                fields.Add(new KeyValuePair<string, string>(LineKeys[i], values[i]));
            return fields;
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
