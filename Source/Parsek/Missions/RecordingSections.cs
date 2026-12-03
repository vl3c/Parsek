using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One Mission Profile section as the recording-to-sections lookup returns it
    /// (docs/dev/design-mission-profile.md 4.9 and 4.10): a top-level phase of one vessel line's
    /// plan, with the label the Profile window prints for it. A Prelaunch phase is folded into
    /// the section after it, as the window folds it into Launch.
    /// </summary>
    internal sealed class RecordingSection
    {
        public string LineId;
        /// <summary>Position among its line's sections, from 0: the identity inside the line.</summary>
        public int Index;
        public double StartUT;
        public double EndUT;
        public string Label;
        public ProfilePhaseKind Kind;
        public string Body;
        public string TargetBody;
    }

    /// <summary>Why a recording has no sections (<see cref="RecordingSectionSlice.NoneReason"/>).
    /// Kept apart from the builder so the answer types name nothing of the Profile build.</summary>
    internal static class RecordingSectionReason
    {
        internal const string NoRecordingId = "no-recording-id";
        internal const string NoTree = "tree-not-committed";
        internal const string BuildFailed = "build-failed";
        internal const string NotOnALine = "not-on-a-line";
        internal const string PartnerLeg = "partner-leg";
        internal const string CollapsedToEvent = "collapsed-to-event";
        internal const string MergedLine = "merged-into-another-line";
        internal const string HiddenLine = "hidden-line";
        internal const string NoPlan = "no-plan";
        internal const string LineHasNoSection = "line-has-no-section";
    }

    /// <summary>
    /// One drawn Profile line as the lookup returns it: every section of the line, first to
    /// last, shared by every recording that is a piece of it (a line spans pieces). A
    /// consumer that draws a whole line (the map) reads <see cref="Sections"/>; one that draws
    /// a recording reads the slice's own <see cref="RecordingSectionSlice.Sections"/>.
    /// </summary>
    internal sealed class RecordingSectionLine
    {
        public string LineId;
        public IReadOnlyList<RecordingSection> Sections;
    }

    /// <summary>
    /// One recording's answer, never null: the line that holds it and the sections that cover
    /// the recording's own UT range (the lookup's covering rule), or a "none"
    /// answer whose <see cref="NoneReason"/> says why there are no sections (one of the
    /// <see cref="RecordingSectionReason"/> values), so every consumer can log it. Built once per
    /// plan and shared, never mutated after the build.
    /// </summary>
    internal sealed class RecordingSectionSlice
    {
        public string RecordingId;
        /// <summary>The line that holds the recording; null on a none answer that has no line.</summary>
        public RecordingSectionLine Line;
        public double StartUT;
        public double EndUT;
        /// <summary>The sections over the recording's own UT range; empty on a none answer.</summary>
        public IReadOnlyList<RecordingSection> Sections = Array.Empty<RecordingSection>();
        /// <summary>Null when the recording reads a line with sections; else why not.</summary>
        public string NoneReason;

        public string LineId => Line?.LineId;
        public IReadOnlyList<RecordingSection> LineSections => Line?.Sections ?? Array.Empty<RecordingSection>();
        public bool HasSections => NoneReason == null && Sections != null && Sections.Count > 0;

        internal static RecordingSectionSlice None(string recordingId, string reason, RecordingSectionLine line = null)
            => new RecordingSectionSlice { RecordingId = recordingId, Line = line, NoneReason = reason,
                StartUT = double.NaN, EndUT = double.NaN };
    }

    /// <summary>The answers of one tree, by recording id, and what the build counted.</summary>
    internal sealed class RecordingSectionMap
    {
        public readonly string TreeId;
        internal readonly Dictionary<string, RecordingSectionSlice> ByRecording =
            new Dictionary<string, RecordingSectionSlice>(StringComparer.Ordinal);
        /// <summary>Why the whole tree has no answer (no committed tree, a failed build); null
        /// when it was built.</summary>
        public string NoneReason;
        public int Lines;
        public int Sections;
        // Recordings that are a piece of more than one drawn line (a docked leg).
        public int SharedRecordings;
        public double BuildMilliseconds;

        internal RecordingSectionMap(string treeId, string noneReason = null)
        {
            TreeId = treeId;
            NoneReason = noneReason;
        }

        /// <summary>
        /// The answer for a recording, never null: its slice, or a none answer with a reason
        /// (the tree's own reason, or <see cref="RecordingSectionReason.NotOnALine"/> for an id
        /// no line of the tree holds: debris, a recording outside every plan). A none answer
        /// for an unnamed id is remembered, so a repeated question is a dictionary read.
        /// </summary>
        internal RecordingSectionSlice ForRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return RecordingSectionSlice.None(recordingId, RecordingSectionReason.NoRecordingId);
            if (ByRecording.TryGetValue(recordingId, out RecordingSectionSlice slice)) return slice;
            slice = RecordingSectionSlice.None(recordingId, NoneReason ?? RecordingSectionReason.NotOnALine);
            ByRecording[recordingId] = slice;
            return slice;
        }
    }

    /// <summary>What invalidates a plan: the committed list (a commit, merge, split, delete or
    /// a trajectory edit), the supersede rows (Re-Fly, which the effective set follows), and
    /// every displayed name (a vessel or mission rename moves no StateVersion and the labels
    /// carry partner names).</summary>
    internal struct RecordingSectionCacheKey : IEquatable<RecordingSectionCacheKey>
    {
        public int StateVersion;
        public int SupersedeVersion;
        public int DisplayNamesVersion;

        public RecordingSectionCacheKey(int stateVersion, int supersedeVersion, int displayNamesVersion)
        {
            StateVersion = stateVersion;
            SupersedeVersion = supersedeVersion;
            DisplayNamesVersion = displayNamesVersion;
        }

        public bool Equals(RecordingSectionCacheKey o)
            => StateVersion == o.StateVersion && SupersedeVersion == o.SupersedeVersion
               && DisplayNamesVersion == o.DisplayNamesVersion;

        public override bool Equals(object obj) => obj is RecordingSectionCacheKey k && Equals(k);

        public override int GetHashCode()
        {
            unchecked { return (StateVersion * 397 ^ SupersedeVersion) * 397 ^ DisplayNamesVersion; }
        }

        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "state={0} supersede={1} names={2}",
                StateVersion, SupersedeVersion, DisplayNamesVersion);
    }

    /// <summary>
    /// The recording-to-sections lookup (design 4.9, read by the Recordings table now and by
    /// the map and Tracking Station lines later, 4.10): per RECORDING, the sections of the
    /// Profile line that contains its id, over the recording's own UT range. A table block is
    /// not a Profile line (a docked leg carries the partner's pid, an undock re-pids), so the
    /// lookup never goes through a block. Pure: the caller hands in the profile request (the
    /// Missions module reads no store), and the only side effect is one Verbose line per tree
    /// build.
    /// </summary>
    internal static class RecordingSections
    {
        /// <summary>A phase edge and a row boundary this close are one instant.</summary>
        internal const double EdgeToleranceSeconds = RecordingSectionGrouping.EdgeToleranceSeconds;

        internal const string Tag = "Profile";

        /// <summary>
        /// The sections of one plan: its top-level phases in order, each with the Profile
        /// window's label. A Prelaunch phase is folded into the next section (the window shows
        /// it as the Launch event of the line), and a line of nothing but a prelaunch has no
        /// section. Sub-phases (a Flyby, a Drive) are inside their section. Pure.
        /// </summary>
        internal static List<RecordingSection> SectionsOfPlan(string lineId, PhasePlan plan, string launchBody)
        {
            var list = new List<RecordingSection>();
            if (plan == null) return list;
            double prelaunchStart = double.NaN;
            foreach (ProfilePhase p in plan.Phases)
            {
                if (p == null) continue;
                if (p.Kind == ProfilePhaseKind.Prelaunch)
                {
                    if (double.IsNaN(prelaunchStart)) prelaunchStart = p.StartUT;
                    continue;
                }
                double start = double.IsNaN(prelaunchStart) ? p.StartUT : Math.Min(prelaunchStart, p.StartUT);
                prelaunchStart = double.NaN;
                list.Add(new RecordingSection
                {
                    LineId = lineId,
                    Index = list.Count,
                    StartUT = start,
                    EndUT = p.EndUT,
                    Label = ProfileLabels.PhaseLabel(p, launchBody, p.Anchor?.RefName),
                    Kind = p.Kind,
                    Body = p.Body,
                    TargetBody = p.TargetBody,
                });
            }
            return list;
        }

        /// <summary>
        /// The sections of a line that cover <c>[startUT, endUT]</c>, first to last. A section
        /// covers the range when it overlaps it by MORE than the edge tolerance, or by more
        /// than half its own length (a short section wholly inside), so a section that pokes
        /// up to the tolerance past a row boundary does not land in the next row's header. The
        /// strict test agrees with the grouping's boundary window, which counts an edge exactly
        /// the tolerance away from a row boundary as on it. A range
        /// no longer than the tolerance (an instant leg) takes the one section its middle sits
        /// in. Pure.
        /// </summary>
        internal static List<RecordingSection> Covering(IReadOnlyList<RecordingSection> lineSections,
            double startUT, double endUT)
        {
            var list = new List<RecordingSection>();
            if (lineSections == null || lineSections.Count == 0 || double.IsNaN(startUT) || double.IsNaN(endUT))
                return list;
            if (endUT < startUT)
            {
                double t = startUT;
                startUT = endUT;
                endUT = t;
            }
            if (endUT - startUT <= EdgeToleranceSeconds)
            {
                RecordingSection at = SectionAt(lineSections, (startUT + endUT) * 0.5);
                if (at != null) list.Add(at);
                return list;
            }
            foreach (RecordingSection s in lineSections)
            {
                double overlap = Math.Min(endUT, s.EndUT) - Math.Max(startUT, s.StartUT);
                if (overlap <= 0) continue;
                double need = Math.Min(EdgeToleranceSeconds, 0.5 * (s.EndUT - s.StartUT));
                if (overlap > need) list.Add(s);
            }
            return list;
        }

        // The section an instant sits in: start inclusive, end exclusive except the last.
        private static RecordingSection SectionAt(IReadOnlyList<RecordingSection> sections, double ut)
        {
            for (int i = 0; i < sections.Count; i++)
            {
                RecordingSection s = sections[i];
                bool last = i == sections.Count - 1;
                if (ut >= s.StartUT && (ut < s.EndUT || (last && ut <= s.EndUT))) return s;
            }
            return null;
        }

        /// <summary>
        /// Builds the slices of one tree from its profile request: the drawn lines with their
        /// plans (<see cref="MissionProfileBuilder.BuildAnalyzedLines"/>, the Profile window's
        /// own path), then each piece's slice. A recording that is a piece of several drawn
        /// lines (a docked leg) takes the line whose pieces share its vessel pid most, so the
        /// leg reads the sections of the vessel the table draws it under; ties keep line order.
        /// Never throws on malformed data (an empty map).
        /// </summary>
        internal static RecordingSectionMap BuildForTree(MissionProfileRequest req)
        {
            var watch = Stopwatch.StartNew();
            string treeId = req?.Tree?.Id;
            if (req?.Tree == null) return new RecordingSectionMap(treeId, RecordingSectionReason.NoTree);
            var map = new RecordingSectionMap(treeId);
            List<MissionProfileLine> lines;
            string launchBody;
            try
            {
                lines = MissionProfileBuilder.BuildAnalyzedLines(req, out launchBody, out MissionProfileLineTally _);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Recording sections: build failed tree=" + (treeId ?? "<none>")
                    + " " + ex.GetType().Name + ": " + ex.Message);
                map.NoneReason = RecordingSectionReason.BuildFailed;
                return map;
            }

            var bestScore = new Dictionary<string, int>(StringComparer.Ordinal);
            var seenIn = new Dictionary<string, int>(StringComparer.Ordinal);
            var undrawn = new Dictionary<string, string>(StringComparer.Ordinal);
            int noneAnswers = 0;
            foreach (MissionProfileLine line in MissionProfileLineBuilder.All(lines))
            {
                string lineReason = UndrawnReason(line);
                if (lineReason != null)
                {
                    foreach (Recording piece in line.Pieces)
                        if (piece != null && !string.IsNullOrEmpty(piece.RecordingId) && !undrawn.ContainsKey(piece.RecordingId))
                            undrawn[piece.RecordingId] = lineReason;
                    continue;
                }
                List<RecordingSection> sections = SectionsOfPlan(line.LineId, line.Plan, launchBody);
                var sectionLine = new RecordingSectionLine { LineId = line.LineId, Sections = sections };
                map.Lines++;
                map.Sections += sections.Count;
                foreach (Recording piece in line.Pieces)
                {
                    if (piece == null || string.IsNullOrEmpty(piece.RecordingId)) continue;
                    seenIn.TryGetValue(piece.RecordingId, out int n);
                    seenIn[piece.RecordingId] = n + 1;
                    int score = SamePidPieces(line, piece);
                    if (bestScore.TryGetValue(piece.RecordingId, out int prior) && prior >= score) continue;
                    bestScore[piece.RecordingId] = score;
                    RecordingSectionSlice slice = sections.Count == 0
                        ? RecordingSectionSlice.None(piece.RecordingId, RecordingSectionReason.LineHasNoSection, sectionLine)
                        : new RecordingSectionSlice
                        {
                            RecordingId = piece.RecordingId,
                            Line = sectionLine,
                            StartUT = piece.StartUT,
                            EndUT = piece.EndUT,
                            Sections = Covering(sections, piece.StartUT, piece.EndUT),
                        };
                    map.ByRecording[piece.RecordingId] = slice;
                }
            }
            // A piece of an undrawn line (a partner leg, a collapsed EVA) that no drawn line
            // also holds answers with that line's reason.
            foreach (KeyValuePair<string, string> kv in undrawn)
            {
                if (map.ByRecording.ContainsKey(kv.Key)) continue;
                map.ByRecording[kv.Key] = RecordingSectionSlice.None(kv.Key, kv.Value);
            }
            foreach (KeyValuePair<string, int> kv in seenIn)
                if (kv.Value > 1) map.SharedRecordings++;
            foreach (RecordingSectionSlice s in map.ByRecording.Values)
                if (s.NoneReason != null) noneAnswers++;
            watch.Stop();
            map.BuildMilliseconds = watch.Elapsed.TotalMilliseconds;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Recording sections built: tree={0} lines={1} sections={2} recordings={3} none={4} shared={5} ms={6:F2}",
                treeId ?? "<none>", map.Lines, map.Sections, map.ByRecording.Count, noneAnswers, map.SharedRecordings,
                map.BuildMilliseconds));
            return map;
        }

        /// <summary>Why a line gives its pieces no sections, or null for a drawn line with a
        /// plan. Pure.</summary>
        internal static string UndrawnReason(MissionProfileLine line)
        {
            if (line == null) return RecordingSectionReason.NotOnALine;
            if (line.IsPartner) return RecordingSectionReason.PartnerLeg;
            if (line.CollapsedToEvent) return RecordingSectionReason.CollapsedToEvent;
            if (line.MergedIntoLineId != null) return RecordingSectionReason.MergedLine;
            if (line.Hidden) return RecordingSectionReason.HiddenLine;
            if (line.Plan == null) return RecordingSectionReason.NoPlan;
            return null;
        }

        private static int SamePidPieces(MissionProfileLine line, Recording piece)
        {
            int n = 0;
            foreach (Recording r in line.Pieces)
                if (r != null && r.VesselPersistentId == piece.VesselPersistentId) n++;
            return n;
        }
    }

    /// <summary>
    /// The lookup's cache, one per consumer: the answers of each tree, built on the first
    /// question after an invalidation and then answered by two dictionary reads. Every tree is
    /// dropped together when the <see cref="RecordingSectionCacheKey"/> moves. The tree builder
    /// is the consumer's (the UI fills the profile request from the stores and the live bodies,
    /// the way the Profile window does, and builds the tree with the lookup's own builder);
    /// the cache itself reads nothing global.
    /// </summary>
    internal sealed class RecordingSectionCache
    {
        private const string Tag = "Profile";

        private readonly Func<string, RecordingSectionMap> buildTree;
        private readonly Dictionary<string, RecordingSectionMap> trees =
            new Dictionary<string, RecordingSectionMap>(StringComparer.Ordinal);
        private RecordingSectionCacheKey key;
        private bool hasKey;

        internal RecordingSectionCache(Func<string, RecordingSectionMap> buildTree)
        {
            this.buildTree = buildTree;
        }

        /// <summary>Drops every tree when <paramref name="current"/> differs from the key the
        /// answers were built under; true when it dropped (or first keyed).</summary>
        internal bool Sync(RecordingSectionCacheKey current)
        {
            if (hasKey && key.Equals(current)) return false;
            int dropped = trees.Count;
            trees.Clear();
            bool first = !hasKey;
            key = current;
            hasKey = true;
            if (!first && dropped > 0)
                ParsekLog.Verbose(Tag,
                    "Recording sections invalidated: trees=" + dropped.ToString(CultureInfo.InvariantCulture)
                    + " key=" + current);
            return true;
        }

        /// <summary>
        /// The answer for one recording of one committed tree, never null (a none answer with
        /// a reason when no drawn line with sections holds it). Call <see cref="Sync"/> first in
        /// the same frame. The first question for a tree builds it through the tree builder;
        /// every later one is a dictionary read.
        /// </summary>
        internal RecordingSectionSlice ForRecording(string treeId, string recordingId)
        {
            if (string.IsNullOrEmpty(treeId))
                return RecordingSectionSlice.None(recordingId, RecordingSectionReason.NoTree);
            if (!trees.TryGetValue(treeId, out RecordingSectionMap map))
            {
                map = BuildTree(treeId);
                trees[treeId] = map;
            }
            return map.ForRecording(recordingId);
        }

        private RecordingSectionMap BuildTree(string treeId)
        {
            RecordingSectionMap map = null;
            try
            {
                map = buildTree?.Invoke(treeId);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Recording sections: build failed tree=" + treeId
                    + " " + ex.GetType().Name + ": " + ex.Message);
                return new RecordingSectionMap(treeId, RecordingSectionReason.BuildFailed);
            }
            if (map == null)
            {
                ParsekLog.Verbose(Tag, "Recording sections: no committed tree=" + treeId);
                return new RecordingSectionMap(treeId, RecordingSectionReason.NoTree);
            }
            return map;
        }
    }
}
