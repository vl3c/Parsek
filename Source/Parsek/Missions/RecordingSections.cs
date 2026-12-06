using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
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
        /// section. Sub-phases (a Flyby, a Drive) are inside their section. Each section also
        /// carries what the map reads (design-map-lines-by-section.md 2.3): its maneuvers, its
        /// SOI changes, its first and last orbit, why it is Unclassified, and the conics of
        /// <paramref name="pieces"/> (the line's recordings; null: none) and the line's
        /// atmosphere passes (<see cref="LineAirPasses"/>) that start in it. Pure.
        /// </summary>
        internal static List<RecordingSection> SectionsOfPlan(string lineId, PhasePlan plan, string launchBody,
            IReadOnlyList<Recording> pieces = null)
        {
            var list = new List<RecordingSection>();
            if (plan == null) return list;
            List<OrbitSegment> conics = LineConics(pieces);
            List<RecordingAirPass> passes = LineAirPasses(plan);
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
                    FirstOrbit = p.FirstOrbit,
                    LastOrbit = p.LastOrbit,
                    UnclassifiedReason = p.UnclassifiedReason,
                    SoiChanges = SoiChangesOf(p),
                });
            }
            for (int i = 0; i < list.Count; i++)
            {
                RecordingSection s = list[i];
                bool last = i == list.Count - 1;
                s.Maneuvers = StartingIn(plan.ManeuverSpans, m => m.FirstBurnStartUT, s.StartUT, s.EndUT, last);
                s.Conics = StartingIn(conics, c => c.startUT, s.StartUT, s.EndUT, last);
                s.AirPasses = StartingIn(passes, a => a.EntryUT, s.StartUT, s.EndUT, last);
            }
            return list;
        }

        // The line's atmosphere passes: each pass entry paired with the line's first
        // atmosphere exit after it and before the next entry (an exit can be placed in the
        // next phase, so the pairing is line-wide), in UT order.
        internal static List<RecordingAirPass> LineAirPasses(PhasePlan plan)
        {
            var entries = new List<double>();
            var exits = new List<double>();
            if (plan != null)
                foreach (ProfilePhase p in plan.Phases)
                    if (p != null) CollectAirPassEvents(p, entries, exits);
            entries.Sort();
            exits.Sort();
            var list = new List<RecordingAirPass>();
            int x = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                double next = i + 1 < entries.Count ? entries[i + 1] : double.PositiveInfinity;
                while (x < exits.Count && exits[x] <= entries[i]) x++;
                double exit = x < exits.Count && exits[x] <= next ? exits[x] : double.NaN;
                list.Add(new RecordingAirPass(entries[i], exit));
            }
            return list;
        }

        private static void CollectAirPassEvents(ProfilePhase p, List<double> entries, List<double> exits)
        {
            foreach (ProfileEvent e in p.Events)
            {
                if (e.Kind == ProfileEventKind.Pass || e.Kind == ProfileEventKind.AtmosphereEntry) entries.Add(e.UT);
                else if (e.Kind == ProfileEventKind.AtmosphereExit) exits.Add(e.UT);
            }
            foreach (ProfilePhase sub in p.SubPhases) CollectAirPassEvents(sub, entries, exits);
        }

        /// <summary>One line's answer: its sections (<see cref="SectionsOfPlan"/>) and the plan's
        /// span, EVA flag and tiling problem (design-map-lines-by-section.md 2.3). Pure.</summary>
        internal static RecordingSectionLine LineOfPlan(string lineId, PhasePlan plan, string launchBody,
            IReadOnlyList<Recording> pieces)
            => new RecordingSectionLine
            {
                LineId = lineId,
                Sections = SectionsOfPlan(lineId, plan, launchBody, pieces),
                LineStartUT = plan?.StartUT ?? double.NaN,
                LineEndUT = plan?.EndUT ?? double.NaN,
                IsEva = plan?.IsEva ?? false,
                TilingProblem = plan?.TilingProblem,
            };

        // The items whose start lies in [start, end) (or [start, end] for the line's last
        // section), in list order.
        private static List<T> StartingIn<T>(IEnumerable<T> items, Func<T, double> startOf, double start, double end,
            bool closedEnd)
        {
            var list = new List<T>();
            if (items == null) return list;
            foreach (T it in items)
            {
                double t = startOf(it);
                if (t >= start && (t < end || (closedEnd && t <= end))) list.Add(it);
            }
            return list;
        }

        // The SOI change events of a phase and its sub-phases, in UT order.
        private static List<RecordingSoiChange> SoiChangesOf(ProfilePhase p)
        {
            var list = new List<RecordingSoiChange>();
            CollectSoiChanges(p, list);
            list.Sort((a, b) => a.UT.CompareTo(b.UT));
            return list;
        }

        private static void CollectSoiChanges(ProfilePhase p, List<RecordingSoiChange> list)
        {
            foreach (ProfileEvent e in p.Events)
                if (e.Kind == ProfileEventKind.SoiEntry || e.Kind == ProfileEventKind.SoiExit)
                    list.Add(new RecordingSoiChange(e.UT, e.FromBody, e.ToBody));
            foreach (ProfilePhase sub in p.SubPhases) CollectSoiChanges(sub, list);
        }

        // The conics of a line's pieces, by start UT, one per start (a piece and its
        // continuation can both hold the conic of their shared instant: the later piece wins,
        // as the analyzer's section de-duplication does). A predicted conic of a piece that is
        // not the last, running past the next piece's start, is a prediction the next piece
        // replaced with what was flown: it is not the line's, and would cut a stay (G2b). The
        // next piece is the next NON-null one: a null entry is no piece, so it neither ends a
        // prediction nor makes the piece before it the last; a piece with no later non-null
        // piece is the last and keeps its predicted tail.
        internal static List<OrbitSegment> LineConics(IReadOnlyList<Recording> pieces)
        {
            var byStart = new SortedDictionary<double, OrbitSegment>();
            if (pieces == null) return new List<OrbitSegment>();
            for (int p = 0; p < pieces.Count; p++)
            {
                Recording r = pieces[p];
                if (r?.OrbitSegments == null) continue;
                double nextStart = double.NaN;
                for (int q = p + 1; q < pieces.Count; q++)
                    if (pieces[q] != null)
                    {
                        nextStart = pieces[q].StartUT;
                        break;
                    }
                foreach (OrbitSegment seg in r.OrbitSegments)
                {
                    if (double.IsNaN(seg.startUT)) continue;
                    if (seg.isPredicted && seg.endUT > nextStart + EdgeToleranceSeconds) continue;
                    byStart[seg.startUT] = seg;
                }
            }
            return new List<OrbitSegment>(byStart.Values);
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
                RecordingSectionLine sectionLine = LineOfPlan(line.LineId, line.Plan, launchBody, line.Pieces);
                IReadOnlyList<RecordingSection> sections = sectionLine.Sections;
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
    internal sealed class RecordingSectionCache : IRecordingSectionSource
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
        public RecordingSectionSlice ForRecording(string treeId, string recordingId)
        {
            if (string.IsNullOrEmpty(treeId))
                return RecordingSectionSlice.None(recordingId, RecordingSectionReason.NoTree);
            return MapOf(treeId).ForRecording(recordingId);
        }

        /// <summary>Every answer of one tree (built on its first question, as
        /// <see cref="ForRecording"/> builds it), appended to <paramref name="into"/>.</summary>
        public void CollectTree(string treeId, List<RecordingSectionSlice> into)
        {
            if (string.IsNullOrEmpty(treeId) || into == null) return;
            foreach (RecordingSectionSlice slice in MapOf(treeId).ByRecording.Values)
                into.Add(slice);
        }

        private RecordingSectionMap MapOf(string treeId)
        {
            if (!trees.TryGetValue(treeId, out RecordingSectionMap map))
            {
                map = BuildTree(treeId);
                trees[treeId] = map;
            }
            return map;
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
