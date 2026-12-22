using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>One recording the forward pass may take its groups from (a member of the chain
    /// run, design-map-lines-by-section.md 2.6), in the order it is asked.</summary>
    internal struct MapGroupCandidate
    {
        public string TreeId;
        public string RecordingId;

        public MapGroupCandidate(string treeId, string recordingId)
        {
            TreeId = treeId;
            RecordingId = recordingId;
        }
    }

    /// <summary>What the lookup answered for one run this frame: the head's group, or the
    /// fallback reason (2.8). Every string is a cached instance, so a frame allocates nothing.</summary>
    internal struct MapGroupAnswer
    {
        /// <summary>The head's group; null on a fallback.</summary>
        public MapLineGroup Group;
        public int GroupIndex;
        /// <summary>How many groups the line has; 0 when no line was found.</summary>
        public int GroupCount;
        /// <summary>The group's rule name, or <c>none</c>.</summary>
        public string Kind;
        /// <summary><c>profile</c>, or <c>fallback:&lt;reason&gt;</c>.</summary>
        public string Src;
        /// <summary>Null when <see cref="Src"/> is <c>profile</c>.</summary>
        public string Reason;
        /// <summary>Every recording of the group's line in flight order (2.6); null on a fallback.</summary>
        public IReadOnlyList<MapLinePiece> Pieces;

        public bool FromProfile => Group != null;
    }

    /// <summary>
    /// The map's group lookup (docs/dev/design-map-lines-by-section.md 2.2, 2.7, 2.8, 7.1): an
    /// INSTANCE owned by a scene controller (the flight map, the Tracking Station) over that
    /// controller's section cache, read through <see cref="IRecordingSectionSource"/> so this
    /// module names no Missions type. Groups are built per tree, lazily, at most one tree per
    /// frame (<see cref="MapGroupFallback.NotReady"/> until then), and kept per line until the
    /// owner calls <see cref="Invalidate"/> (its section cache dropped its trees). A question
    /// on a ready tree is dictionary reads plus one binary search, and allocates nothing.
    ///
    /// From step 4 of the design the answer decides the forward pass's window (3.1) and is
    /// printed (<c>Map group:</c>, <c>Map group fallback:</c>, the <c>Render run:</c> tokens).
    /// After an <see cref="Invalidate"/> a recording keeps its last line's groups while its
    /// tree is rebuilt (2.7: one tree per frame), so a cache-key move never draws today's window
    /// between two group windows.
    /// </summary>
    internal sealed class MapGroupLookup
    {
        internal const string Tag = "GhostMap";
        internal const string ProfileSrc = "profile";
        internal const string NoneKind = "none";
        internal const string PieceStay = "stay";
        internal const string PieceOpen = "open";
        internal const string PieceNone = "none";
        /// <summary>A line whose group build threw: the none answer's own build-failed reason.</summary>
        internal const string BuildFailedReason = MapGroupFallback.NonePrefix + RecordingSectionReason.BuildFailed;
        /// <summary>A candidate with no tree id: answered here, never asked of the source (whose
        /// answer would be a fresh none slice per call).</summary>
        internal const string NoTreeReason = MapGroupFallback.NonePrefix + RecordingSectionReason.NoTree;

        private sealed class LineEntry
        {
            public MapLineGroup[] Groups;
            /// <summary>Why the line has no groups (<see cref="MapLineGroups.Build"/>'s reason), or null.</summary>
            public string Reason;
            /// <summary>Per group: the rule name and the change key of the <c>Map group:</c> line.</summary>
            public string[] Kinds;
            public string[] StateKeys;
            /// <summary>The line's recordings in flight order (2.6).</summary>
            public List<MapLinePiece> Pieces;
        }

        private sealed class RecordingLogState
        {
            public string OnChangeIdentity;
            public LineEntry Entry;
            public int Index = -2;
            public string Src;
            /// <summary>The reason the last <c>Map group fallback:</c> line named; null after a profile answer.</summary>
            public string FallbackReason;
            /// <summary>The line a ready tree last answered with (null: none), whatever the log level.</summary>
            public LineEntry Last;
            /// <summary>The line that answered before the last <see cref="Invalidate"/>, served
            /// while the tree is not rebuilt yet; null once a ready tree answers.</summary>
            public LineEntry Stale;
            public bool StaleLogged;
        }

        private struct MapGroupLogLine
        {
            public string RecordingId;
            public int Index;
            public int Count;
            public MapLineGroup Group;
            public string Kind;
            public string Src;
            public int Skipped;
        }

        private readonly IRecordingSectionSource source;
        private readonly Func<string, RecordingOptimizer.BodyFacts> bodyFacts;
        private readonly HashSet<string> readyTrees = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<RecordingSectionLine, LineEntry> lines =
            new Dictionary<RecordingSectionLine, LineEntry>();
        private readonly Dictionary<string, RecordingLogState> recordingStates =
            new Dictionary<string, RecordingLogState>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> noneReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> fallbackSrcs = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<RecordingSectionSlice> treeScratch = new List<RecordingSectionSlice>();
        // A body's facts read once per lookup: the live reader names Unity objects (a string per
        // read), and the piece test asks every frame.
        private readonly Dictionary<string, RecordingOptimizer.BodyFacts> bodyFactsByName =
            new Dictionary<string, RecordingOptimizer.BodyFacts>(StringComparer.Ordinal);
        private readonly Func<string, RecordingOptimizer.BodyFacts> cachedBodyFacts;
        private int lastBuildFrame = int.MinValue;

        internal MapGroupLookup(IRecordingSectionSource source, Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
        {
            this.source = source;
            this.bodyFacts = bodyFacts;
            cachedBodyFacts = bodyFacts == null ? null : new Func<string, RecordingOptimizer.BodyFacts>(BodyFactsOf);
        }

        private RecordingOptimizer.BodyFacts BodyFactsOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return bodyFacts(name);
            if (!bodyFactsByName.TryGetValue(name, out RecordingOptimizer.BodyFacts f))
            {
                f = bodyFacts(name);
                bodyFactsByName[name] = f;
            }
            return f;
        }

        /// <summary>Drops every built group; the owner calls it when its section cache dropped
        /// its trees (the cache key moved), so the next question rebuilds.</summary>
        internal void Invalidate()
        {
            int trees = readyTrees.Count;
            readyTrees.Clear();
            lines.Clear();
            lastBuildFrame = int.MinValue;
            bodyFactsByName.Clear();
            foreach (RecordingLogState st in recordingStates.Values)
            {
                if (st.Last != null) st.Stale = st.Last;
                st.Last = null;
                st.StaleLogged = false;
                st.Entry = null;
            }
            if (trees > 0 && ParsekLog.IsVerboseEnabled)
                ParsekLog.Verbose(Tag, "Map groups invalidated: trees=" + trees.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The group of a run's head this frame (2.6, 2.8): the candidates' answers in order
        /// (the member holding the head first), the first one on a line with groups wins; then
        /// the per-frame fallback over <paramref name="facts"/> (its loop, overlap and shift
        /// facts; the tree and line facts are filled here). Logs <c>Map group:</c> on a change
        /// and <c>Map group fallback:</c> (when the recording's fallback reason changes) under
        /// <paramref name="logRecordingId"/>. Builds at most one tree per
        /// <paramref name="frame"/>.
        /// </summary>
        internal MapGroupAnswer Resolve(string logRecordingId, IReadOnlyList<MapGroupCandidate> candidates,
            MapGroupFrameFacts facts, double headUT, int frame)
        {
            LineEntry entry = null;
            string firstReason = null;
            bool ready = true;
            int n = candidates?.Count ?? 0;
            for (int i = 0; i < n; i++)
            {
                MapGroupCandidate c = candidates[i];
                if (string.IsNullOrEmpty(c.TreeId))
                {
                    if (firstReason == null) firstReason = NoTreeReason;
                    continue;
                }
                if (!EnsureTree(c.TreeId, frame))
                {
                    ready = false;
                    break;
                }
                RecordingSectionSlice slice = source?.ForRecording(c.TreeId, c.RecordingId);
                string sliceReason = SliceReason(slice);
                if (sliceReason == null && lines.TryGetValue(slice.Line, out LineEntry e))
                {
                    entry = e;
                    break;
                }
                if (firstReason == null) firstReason = sliceReason ?? MapGroupFallback.Empty;
            }
            RecordingLogState st = StateOf(logRecordingId);
            if (ready)
            {
                if (st != null)
                {
                    st.Stale = null;
                    st.Last = entry;
                }
            }
            else if (st != null && st.Stale != null)
            {
                // The tree is rebuilt on a later frame (2.7); until then the run keeps the line
                // it was drawn from, so the window does not fall back to today's for those
                // frames and come back.
                entry = st.Stale;
                ready = true;
                if (!st.StaleLogged)
                {
                    st.StaleLogged = true;
                    if (ParsekLog.IsVerboseEnabled)
                        ParsekLog.Verbose(Tag, "Map group kept while its tree is rebuilt: rec=" + logRecordingId);
                }
            }
            facts.TreeReady = ready;
            facts.LineReason = entry != null ? entry.Reason : (firstReason ?? MapGroupFallback.Empty);
            string reason = MapLineGroups.FrameFallbackReason(facts, entry?.Groups, headUT, out int index);

            var answer = new MapGroupAnswer { GroupIndex = index, Kind = NoneKind, Reason = reason };
            if (reason == null && entry != null && index >= 0)
            {
                answer.Group = entry.Groups[index];
                answer.GroupCount = entry.Groups.Length;
                answer.Kind = entry.Kinds[index];
                answer.Src = ProfileSrc;
                answer.Pieces = entry.Pieces;
            }
            else
            {
                answer.GroupIndex = -1;
                answer.GroupCount = entry?.Groups?.Length ?? 0;
                answer.Src = FallbackSrc(reason ?? MapGroupFallback.Empty);
            }
            LogAnswer(st, logRecordingId, entry, answer);
            return answer;
        }

        // The recording's change-logged state, made on its first question; null with no id.
        private RecordingLogState StateOf(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            if (!recordingStates.TryGetValue(recordingId, out RecordingLogState st))
            {
                st = new RecordingLogState();
                recordingStates[recordingId] = st;
            }
            return st;
        }

        /// <summary>
        /// The <c>piece=</c> token (2.5): <c>stay</c> when the head is on a conic the map draws
        /// as a full stay ellipse in an orbit group (<see cref="MapLineGroups.IsStayConic"/>), or
        /// on no conic in an orbit group the Profile gives bound, clear elements; <c>open</c>
        /// for any other head with a group; <c>none</c> with no group.
        /// </summary>
        internal string PieceOf(MapLineGroup group, bool headOnConic, OrbitSegment headConic)
        {
            if (group == null) return PieceNone;
            if (group.Rule != MapGroupRule.Orbit) return PieceOpen;
            if (!headOnConic) return group.HasStayElements ? PieceStay : PieceOpen;
            if (cachedBodyFacts == null) return PieceOpen;
            RecordingOptimizer.BodyFacts f = cachedBodyFacts(headConic.bodyName);
            if (!f.Known) return PieceOpen;
            return MapLineGroups.IsStayConic(group, headConic.semiMajorAxis, headConic.eccentricity, f.Radius,
                f.AtmosphereDepth, f.SoiRadius) ? PieceStay : PieceOpen;
        }

        // True when the tree's groups are built (or the id names no tree, which the source
        // answers without a build); false when another tree was built this frame.
        private bool EnsureTree(string treeId, int frame)
        {
            if (string.IsNullOrEmpty(treeId) || readyTrees.Contains(treeId)) return true;
            if (lastBuildFrame == frame) return false;
            lastBuildFrame = frame;
            BuildTree(treeId);
            readyTrees.Add(treeId);
            return true;
        }

        private void BuildTree(string treeId)
        {
            treeScratch.Clear();
            source?.CollectTree(treeId, treeScratch);
            var watch = Stopwatch.StartNew();
            int lineCount = 0, groups = 0, fallbackLines = 0, recordings = 0;
            foreach (RecordingSectionSlice slice in treeScratch)
            {
                if (slice == null || slice.NoneReason != null || slice.Line == null) continue;
                recordings++;
                if (lines.TryGetValue(slice.Line, out LineEntry held))
                {
                    held.Pieces.Add(PieceOf(slice));
                    continue;
                }
                MapLineGroup[] built;
                string why;
                try
                {
                    built = MapLineGroups.Build(slice.Line, cachedBodyFacts, out why);
                }
                catch (Exception ex)
                {
                    // The lookup runs inside the map's draw pass: a line it cannot group falls
                    // back, it never throws into the draws.
                    built = Array.Empty<MapLineGroup>();
                    why = BuildFailedReason;
                    // Once per tree build, so once per section cache key: a Warn on the harness
                    // WRN surface (a lane reds on a real failure, by design).
                    ParsekLog.Warn(Tag, "Map groups: build failed tree=" + treeId + " line="
                        + (slice.Line.LineId ?? "-") + " " + ex.GetType().Name + ": " + ex.Message);
                }
                var e = new LineEntry
                {
                    Groups = built,
                    Reason = why,
                    Kinds = new string[built.Length],
                    StateKeys = new string[built.Length],
                    Pieces = new List<MapLinePiece> { PieceOf(slice) },
                };
                string lineKey = treeId + "/" + (slice.Line.LineId ?? "-");
                for (int i = 0; i < built.Length; i++)
                {
                    e.Kinds[i] = built[i].Rule.ToString();
                    e.StateKeys[i] = lineKey + "#" + i.ToString(CultureInfo.InvariantCulture);
                }
                lines[slice.Line] = e;
                lineCount++;
                groups += built.Length;
                if (why != null) fallbackLines++;
            }
            foreach (RecordingSectionSlice slice in treeScratch)
                if (slice != null && slice.NoneReason == null && slice.Line != null
                    && lines.TryGetValue(slice.Line, out LineEntry e))
                    e.Pieces.Sort(MapLinePieces.Compare);
            treeScratch.Clear();
            watch.Stop();
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Map groups built: tree={0} lines={1} recordings={2} groups={3} fallbackLines={4} ms={5:F2}",
                    treeId, lineCount, recordings, groups, fallbackLines, watch.Elapsed.TotalMilliseconds));
        }

        private static MapLinePiece PieceOf(RecordingSectionSlice slice)
            => new MapLinePiece { RecordingId = slice.RecordingId, StartUT = slice.StartUT, EndUT = slice.EndUT };

        // The none answer's fallback reason (none:<reason>), cached per reason.
        private string SliceReason(RecordingSectionSlice slice)
        {
            if (slice == null) return MapGroupFallback.NotReady;
            if (slice.NoneReason != null)
            {
                if (!noneReasons.TryGetValue(slice.NoneReason, out string r))
                {
                    r = MapGroupFallback.NonePrefix + slice.NoneReason;
                    noneReasons[slice.NoneReason] = r;
                }
                return r;
            }
            return slice.Line == null ? MapGroupFallback.Empty : null;
        }

        private string FallbackSrc(string reason)
        {
            if (!fallbackSrcs.TryGetValue(reason, out string src))
            {
                src = "fallback:" + reason;
                fallbackSrcs[reason] = src;
            }
            return src;
        }

        // Formats nothing unless verbose is on (the forward pass asks on every frame).
        private void LogAnswer(RecordingLogState st, string recordingId, LineEntry entry, MapGroupAnswer answer)
        {
            if (st == null || !ParsekLog.IsVerboseEnabled) return;
            if (st.OnChangeIdentity == null)
                st.OnChangeIdentity = ParsekLog.ComposeKey(Tag, "map-group." + recordingId);
            int index = answer.FromProfile ? answer.GroupIndex : -1;
            int skipped = 0;
            if (st.Entry != null && ReferenceEquals(st.Entry, entry) && st.Index >= 0 && index >= 0)
                skipped = Math.Max(0, Math.Abs(index - st.Index) - 1);
            if (!ReferenceEquals(st.Entry, entry) || st.Index != index || !ReferenceEquals(st.Src, answer.Src))
            {
                st.Entry = entry;
                st.Index = index;
                st.Src = answer.Src;
            }
            else
            {
                skipped = 0;
            }
            string stateKey = answer.FromProfile ? entry.StateKeys[index] : answer.Src;
            ParsekLog.VerboseOnChangeComposed(Tag, st.OnChangeIdentity, stateKey,
                new MapGroupLogLine
                {
                    RecordingId = recordingId, Index = index, Count = answer.GroupCount, Group = answer.Group,
                    Kind = answer.Kind, Src = answer.Src, Skipped = skipped,
                },
                line => FormatMapGroupLine(line.RecordingId, line.Index, line.Count, line.Group, line.Kind,
                    line.Src, line.Skipped));

            string fallbackReason = answer.FromProfile ? null : (answer.Reason ?? string.Empty);
            bool print = ShouldLogFallback(st.FallbackReason, fallbackReason);
            st.FallbackReason = fallbackReason;
            if (print && ParsekLog.IsVerboseEnabled) ParsekLog.Verbose(Tag, FormatFallbackLine(recordingId, fallbackReason));
        }

        /// <summary>
        /// Whether the <c>Map group fallback:</c> line prints (7.1): only when the recording's
        /// fallback reason changes, a profile answer between two fallbacks counting as a change
        /// (<paramref name="reason"/> null). A head that stays outside its line keeps one reason
        /// for minutes in map view, so a timed repeat only re-printed the same state. Pure.
        /// </summary>
        internal static bool ShouldLogFallback(string lastReason, string reason)
            => reason != null && !string.Equals(lastReason, reason, StringComparison.Ordinal);

        /// <summary>The <c>Map group:</c> line (7.1). Pure.</summary>
        internal static string FormatMapGroupLine(string recordingId, int index, int count, MapLineGroup group,
            string kind, string src, int skipped)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Map group: rec={0} idx={1}/{2} kind={3} phase={4} body={5} span=[{6:F1},{7:F1}] openedBy={8} " +
                "closedBy={9} src={10} skipped={11}",
                recordingId, index, count, kind ?? NoneKind,
                group != null ? group.Phase.ToString() : NoneKind,
                group?.Body ?? "-",
                group != null ? group.StartUT : double.NaN,
                group != null ? group.EndUT : double.NaN,
                group != null ? group.OpenedBy.ToString() : NoneKind,
                group != null ? group.ClosedBy.ToString() : NoneKind,
                src, skipped);
        }

        /// <summary>The <c>Map group fallback:</c> line (7.1). Pure.</summary>
        internal static string FormatFallbackLine(string recordingId, string reason)
            => "Map group fallback: rec=" + recordingId + " reason=" + reason;

        /// <summary>The tokens appended to the end of the <c>Render run:</c> line (7.1), after
        /// <c>drawStop=</c>, so every pinned prefix still matches. Pure.</summary>
        internal static string FormatRenderRunTokens(MapGroupAnswer answer, string piece)
        {
            MapLineGroup g = answer.Group;
            return string.Format(CultureInfo.InvariantCulture,
                " group={0} groupStart={1:F1} groupEnd={2:F1} piece={3} groupSrc={4}",
                answer.Kind ?? NoneKind,
                g != null ? g.StartUT : double.NaN,
                g != null ? g.EndUT : double.NaN,
                piece ?? PieceNone,
                answer.Src ?? "fallback:" + MapGroupFallback.NotReady);
        }
    }
}
