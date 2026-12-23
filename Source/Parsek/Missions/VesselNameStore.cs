// [ERS-exempt] VesselNameStore applies a vessel's player-chosen name to every recording
// leg of that physical vessel, superseded legs included (a decision names the ship, whatever
// the timeline; design-vessel-and-mission-names.md 6.2), so it reads the raw committed list
// for the recordings no tree holds.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>Who made a vessel name decision. Persisted by name; values are stable.</summary>
    internal enum VesselNameSource
    {
        StockDialog = 0,
        StockPartNaming = 1,
        ParsekRename = 2,
    }

    /// <summary>
    /// One player decision naming one vessel identity (design 6.1). <see cref="Seq"/> is the
    /// order of player choices (never game UT, which moves backwards on rewind and F9).
    /// Coverage: the legs that take <see cref="Name"/> and the later legs stock named
    /// automatically, each classified once by id.
    /// </summary>
    internal sealed class VesselNameDecision
    {
        internal long Seq;
        internal readonly List<string> Guids = new List<string>();
        internal string Name;
        internal readonly List<string> PriorNames = new List<string>();
        internal readonly HashSet<string> CoveredLegIds = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> UncoveredLegIds = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>
        /// Each covered leg's own captured name from before any decision applied to it (leg
        /// id -> name). The destructive rewind owner strip reads the owner leg's entry so its
        /// name fallback matches exactly what it matched before the rename, never the other
        /// names the identity's legs carried (<see cref="PriorNames"/> is wider: it drives
        /// coverage only).
        /// </summary>
        internal readonly Dictionary<string, string> CapturedNames = new Dictionary<string, string>(StringComparer.Ordinal);
        internal VesselNameSource Source;
        /// <summary>Diagnostics only.</summary>
        internal double DecidedUT;
        /// <summary>
        /// <see cref="VesselNameStore.FlightEpoch"/> when the decision was recorded (the revert
        /// rule, design 7.6). Memory only: a revert never crosses a cold load.
        /// </summary>
        internal int FlightEpoch;
        /// <summary>
        /// False for a decision that carries only a type (design 6.1, ruling 11): the player
        /// changed the ship's type and never named it, so the name row is absent. <see cref="Name"/>
        /// then holds the name the ship carried (logs and the codec only); no leg is renamed, no
        /// live vessel or spawn node takes it, and the name coverage sets stay empty. Persisted
        /// as a <c>TYPE_DECISION</c> node instead of a <c>DECISION</c> node.
        /// </summary>
        internal bool NameChosen = true;
        /// <summary>The ship's chosen type (ruling 11), or null when the player never chose one.</summary>
        internal VesselTypeRow TypeRow;
        /// <summary>
        /// The <see cref="Seq"/> of the choice that set the name row (0: no name row). A type-only
        /// choice copies the name row of the decision it replaces, so the row keeps the seq of
        /// the choice that made it; the revert undo (design 7.6) reads it to undo a stock name
        /// made in the reverted flight while keeping a later Parsek type choice, and the mirror
        /// (<see cref="VesselTypeRow.OriginSeq"/>). Memory only, like the undo entries: a cold
        /// load sets it to the decision's own seq.
        /// </summary>
        internal long NameRowSeq;

        internal bool IsClassified(string legId)
            => legId != null && (CoveredLegIds.Contains(legId) || UncoveredLegIds.Contains(legId));

        /// <summary>
        /// The coverage rule for a leg the decision has not seen yet: its own captured name is
        /// the decision name or one the decision replaced (it continues the vessel the player
        /// named); any other name is stock's automatic naming (ruling 4). Raw ordinal compare.
        /// </summary>
        internal bool CoversCapturedName(string capturedName)
        {
            if (string.IsNullOrEmpty(capturedName)) return false;
            if (string.Equals(capturedName, Name, StringComparison.Ordinal)) return true;
            for (int i = 0; i < PriorNames.Count; i++)
                if (string.Equals(capturedName, PriorNames[i], StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>
    /// The one authority for a vessel identity's current name (design-vessel-and-mission-names.md
    /// 6.1): player decisions keyed by every launch guid the identity carried when the decision
    /// was made. <see cref="Recording.VesselName"/> is a derived copy the apply pass
    /// (<see cref="ApplyTo"/>) re-writes on every covered leg. Static memory like
    /// <see cref="RecordingStore"/>: a cold load reads the save's <c>VESSEL_NAMES</c> node,
    /// every in-session load keeps memory (<c>LoadReconcilePolicy</c> category
    /// <see cref="LoadStateCategory.VesselNames"/>).
    ///
    /// <para>Phase 2a: stock renames are captured as decisions (<c>VesselRenameCapturePatch</c>),
    /// decisions are written through to live vessels (<see cref="VesselNameLiveSync"/>), and a
    /// revert undoes the cancelled flight's stock decisions (<c>VesselNameStore.RevertUndo.cs</c>).
    /// Phase 2b: link rows join re-keyed guids (spawn, resume, undock return) to the identity
    /// they continue, and dock-absorb rows remember an absorbed vessel's guid for its undock
    /// (<c>VesselNameStore.Links.cs</c>).</para>
    /// </summary>
    internal static partial class VesselNameStore
    {
        internal const string Tag = "VesselNames";
        internal const string NodeName = "VESSEL_NAMES";
        internal const string DecisionNodeName = "DECISION";
        internal const string CapturedNodeName = "CAPTURED";
        internal const string TypeNodeName = "TYPE";
        /// <summary>
        /// A decision that carries only a type (ruling 11) is written under this node name, not
        /// <see cref="DecisionNodeName"/>, so a build before ruling 11 never reads it as a name
        /// decision: it ignores the node and drops it on its next save.
        /// </summary>
        internal const string TypeDecisionNodeName = "TYPE_DECISION";

        internal const string RefusalBlank = "blank";
        internal const string RefusalUnchanged = "unchanged";
        internal const string RefusalEva = "eva";
        internal const string RefusalNoGuid = "no-guid";
        internal const string RefusalNoRecording = "no-recording";
        internal const string RefusalResolveFailed = "resolve-failed";
        internal const string RefusalConfigNodeComment = "holds-double-slash";

        private static readonly List<VesselNameDecision> decisions = new List<VesselNameDecision>();
        private static readonly Dictionary<string, VesselNameDecision> byGuid =
            new Dictionary<string, VesselNameDecision>(StringComparer.OrdinalIgnoreCase);
        private static long nextSeq = 1;

        // Self-heal bookkeeping: the inputs the last apply pass saw.
        private static int lastAppliedStateVersion = int.MinValue;
        private static int lastLiveTreeSignature;
        private static float nextLiveTreeCheckRealtime;

        /// <summary>Moves on every store change (decision added / replaced / merged, a leg classified).</summary>
        internal static int Version { get; private set; }

        internal static IReadOnlyList<VesselNameDecision> Decisions => decisions;
        internal static long NextSeq => nextSeq;

        /// <summary>Decisions currently held.</summary>
        internal static int DecisionCount => decisions.Count;

        /// <summary>Test seam: the trees an apply pass resolves over (committed + pending + live in production).</summary>
        internal static Func<IEnumerable<RecordingTree>> TreesProviderForTesting;

        /// <summary>Test seam: the loose (tree-less) committed recordings.</summary>
        internal static Func<IEnumerable<Recording>> LooseRecordingsProviderForTesting;

        /// <summary>Test seam for the decision UT (diagnostics only).</summary>
        internal static Func<double> NowUtProviderForTesting;

        /// <summary>The decision indexed under <paramref name="guid"/>, or null.</summary>
        internal static VesselNameDecision FindByGuid(string guid)
        {
            string g = VesselLaunchIdentity.NormalizeGuid(guid);
            return g != null && byGuid.TryGetValue(g, out VesselNameDecision d) ? d : null;
        }

        // ------------------------------------------------------------------ resolution

        /// <summary>
        /// The decision naming <paramref name="identity"/>: every guid of the identity looked up
        /// in the guid index. When two components carrying separate decisions are now one
        /// identity, the highest <see cref="VesselNameDecision.Seq"/> wins and the loser is folded
        /// into it (its guids, its covered / uncovered legs and its names become the winner's
        /// guids, legs and prior names), with a Warn naming both.
        /// </summary>
        internal static VesselNameDecision ResolveDecision(VesselIdentity.Identity identity)
        {
            if (identity == null || identity.Guids.Count == 0 || decisions.Count == 0) return null;
            VesselNameDecision winner = null;
            List<VesselNameDecision> found = null;
            foreach (string g in identity.Guids)
            {
                if (!byGuid.TryGetValue(g, out VesselNameDecision d)) continue;
                if (found == null) found = new List<VesselNameDecision>(1);
                if (!found.Contains(d)) found.Add(d);
                if (winner == null || d.Seq > winner.Seq) winner = d;
            }
            if (found == null || found.Count < 2) return winner;

            foreach (VesselNameDecision loser in found)
            {
                if (ReferenceEquals(loser, winner)) continue;
                ParsekLog.Warn(Tag,
                    "Conflicting vessel name decisions joined in one identity=" + (identity.Key ?? "<none>") +
                    ": keeping seq=" + winner.Seq.ToString(CultureInfo.InvariantCulture) + " '" + winner.Name +
                    "', dropping seq=" + loser.Seq.ToString(CultureInfo.InvariantCulture) + " '" + loser.Name + "'");
                FoldInto(winner, loser);
            }
            Version++;
            return winner;
        }

        private static void FoldInto(VesselNameDecision winner, VesselNameDecision loser)
        {
            foreach (string g in loser.Guids)
            {
                if (!ContainsIgnoreCase(winner.Guids, g)) winner.Guids.Add(g);
                byGuid[g] = winner;
            }
            if (!winner.NameChosen && loser.NameChosen)
            {
                // The winner carries only a type: the loser's name row is the identity's name.
                string typeOnlyName = winner.Name;
                winner.Name = loser.Name;
                winner.NameChosen = true;
                winner.NameRowSeq = loser.NameRowSeq;
                winner.CoveredLegIds.Clear();
                winner.UncoveredLegIds.Clear();
                winner.CapturedNames.Clear();
                foreach (string id in loser.CoveredLegIds) winner.CoveredLegIds.Add(id);
                foreach (string id in loser.UncoveredLegIds) winner.UncoveredLegIds.Add(id);
                foreach (KeyValuePair<string, string> kv in loser.CapturedNames) winner.CapturedNames[kv.Key] = kv.Value;
                foreach (string p in loser.PriorNames) AddPrior(winner, p);
                AddPrior(winner, typeOnlyName);
            }
            else
            {
                foreach (string id in loser.CoveredLegIds)
                    if (!winner.UncoveredLegIds.Contains(id)) winner.CoveredLegIds.Add(id);
                foreach (string id in loser.UncoveredLegIds)
                    if (!winner.CoveredLegIds.Contains(id)) winner.UncoveredLegIds.Add(id);
                foreach (KeyValuePair<string, string> kv in loser.CapturedNames)
                    if (!winner.CapturedNames.ContainsKey(kv.Key)) winner.CapturedNames[kv.Key] = kv.Value;
                AddPrior(winner, loser.Name);
                foreach (string p in loser.PriorNames) AddPrior(winner, p);
            }
            FoldTypeRowInto(winner, loser);
            decisions.Remove(loser);
        }

        private static void AddPrior(VesselNameDecision d, string name)
        {
            if (string.IsNullOrEmpty(name) || string.Equals(name, d.Name, StringComparison.Ordinal)) return;
            for (int i = 0; i < d.PriorNames.Count; i++)
                if (string.Equals(d.PriorNames[i], name, StringComparison.Ordinal)) return;
            d.PriorNames.Add(name);
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ------------------------------------------------------------------ decisions

        /// <summary>
        /// Records a player decision naming the identity of <paramref name="rec"/> in
        /// <paramref name="res"/>. Refused (nothing written, <paramref name="refusal"/> set) for
        /// a blank name, a name the row already shows, an EVA row (ruling 6) and an identity with
        /// no known launch guid (legacy recordings: keeps their name fallbacks valid). On success
        /// every leg the identity has now is covered (ruling 7: the launch leg too), the names
        /// its legs carried and the replaced decision's names become prior names, the replaced
        /// decision is removed, and the new one is indexed under every identity guid.
        /// <para>The debris rule (owner ruling 2026-12-04, design 6.1): a decision made on a
        /// ship row (<paramref name="rec"/> not debris) does NOT cover the identity's debris
        /// legs (a booster that kept the launch guid, 8.17): they are classified uncovered and
        /// keep their stock "X Debris" name, their names are not prior names, and a debris
        /// leg the replaced decision had renamed gets its captured name back. A decision made
        /// on a debris row (the player renamed the debris itself) covers every leg, as
        /// before.</para>
        /// </summary>
        internal static bool TryRecordDecision(
            VesselIdentity.Resolution res, Recording rec, string name, VesselNameSource source,
            double ut, out VesselNameDecision decision, out string refusal,
            IEnumerable<string> extraPriorNames = null, bool refuseUnchangedRow = true,
            VesselType? type = null, IEnumerable<VesselType> extraPriorTypes = null)
        {
            decision = null;
            refusal = null;
            string trimmed = name?.Trim();
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) refusal = RefusalNoRecording;
            else if (string.IsNullOrEmpty(trimmed)) refusal = RefusalBlank;
            else if (!string.IsNullOrEmpty(rec.EvaCrewName)) refusal = RefusalEva;
            else if (refuseUnchangedRow && string.Equals(trimmed, rec.VesselName, StringComparison.Ordinal))
                refusal = RefusalUnchanged;
            // A name typed in Parsek's own rows holding "//" would come back cut on the next load
            // (stock's ConfigNode reader starts a comment there; todo FOLDER-NAME-DOUBLE-SLASH).
            // A stock rename is captured as stock already applied it: stock's own save cuts it the
            // same way, so refusing it would only make the two disagree.
            else if (source == VesselNameSource.ParsekRename
                && RecordingGroupStore.ContainsConfigNodeComment(trimmed))
                refusal = RefusalConfigNodeComment;
            if (refusal != null) return false;

            if (res == null || !res.TryGetIdentity(rec.RecordingId, out VesselIdentity.Identity identity))
            {
                refusal = RefusalNoRecording;
                return false;
            }
            if (!identity.HasGuid)
            {
                refusal = RefusalNoGuid;
                return false;
            }

            VesselNameDecision replaced = ResolveDecision(identity);
            // The revert undo restores the replaced decision exactly as it was (7.6).
            VesselNameDecision replacedCopy = replaced != null ? CloneDecision(replaced) : null;
            var d = new VesselNameDecision
            {
                Seq = nextSeq++,
                Name = trimmed,
                Source = source,
                DecidedUT = ut,
                FlightEpoch = FlightEpoch,
            };
            d.NameRowSeq = d.Seq;
            var guids = new List<string>(identity.Guids);
            guids.Sort(StringComparer.OrdinalIgnoreCase);
            d.Guids.AddRange(guids);
            var priors = new List<string>();
            bool coverDebris = rec.IsDebris;
            int debrisUncovered = 0;
            foreach (string legId in identity.LegIds)
            {
                List<Recording> copies = res.Copies(legId);
                if (!coverDebris && IsDebrisLeg(copies))
                {
                    d.UncoveredLegIds.Add(legId);
                    debrisUncovered++;
                    RestoreReplacedDebrisLegName(replaced, legId, copies);
                    continue;
                }
                d.CoveredLegIds.Add(legId);
                // The leg's captured name is the name it was recorded with (ruling 10), never
                // the display name a decision put over it; the replaced decision's entry only
                // serves a leg whose copies carry none.
                string recordedName = FirstRecordedName(copies);
                if (!string.IsNullOrEmpty(recordedName))
                    d.CapturedNames[legId] = recordedName;
                else if (replaced != null && replaced.CapturedNames.TryGetValue(legId, out string kept))
                    d.CapturedNames[legId] = kept;
                if (copies == null) continue;
                foreach (Recording copy in copies)
                {
                    if (copy == null || string.IsNullOrEmpty(copy.VesselName)) continue;
                    priors.Add(copy.VesselName);
                }
            }
            if (replaced != null)
            {
                priors.Add(replaced.Name);
                priors.AddRange(replaced.PriorNames);
            }
            // What the identity's live vessels carry right now (design 7.1 / 7.2): the name a
            // stock rename replaced, or a Parsek rename's live vessels, so the live write rule
            // reads their current name as stale and writes the decision through.
            if (extraPriorNames != null)
                foreach (string extra in extraPriorNames)
                    if (!string.IsNullOrEmpty(extra)) priors.Add(extra);
            priors.Sort(StringComparer.Ordinal);
            foreach (string p in priors) AddPrior(d, p);

            // The type row (ruling 11): a chosen type gets a fresh row over the identity's legs;
            // a rename with no type keeps the replaced decision's row, so renaming a ship never
            // drops the type the player chose for it. The kept row keeps the seq of the choice
            // that made it, so a revert undoes it alone when that choice was a stock one made in
            // the reverted flight.
            if (type.HasValue)
            {
                d.TypeRow = BuildTypeRow(res, identity, type.Value, replaced?.TypeRow, extraPriorTypes);
                d.TypeRow.OriginSeq = d.Seq;
            }
            else if (replaced?.TypeRow != null)
                d.TypeRow = CloneTypeRow(replaced.TypeRow);
            InstallReplacing(d, replaced, identity);
            PushUndoEntry(source, d, replacedCopy);

            ParsekLog.Info(Tag,
                "Vessel name decision recorded: identity=" + (identity.Key ?? "<none>") +
                " '" + (rec.VesselName ?? "") + "' -> '" + trimmed + "' source=" + source +
                " seq=" + d.Seq.ToString(CultureInfo.InvariantCulture) +
                " legs=" + identity.LegIds.Count.ToString(CultureInfo.InvariantCulture) +
                " debrisUncovered=" + debrisUncovered.ToString(CultureInfo.InvariantCulture) +
                " guids=" + d.Guids.Count.ToString(CultureInfo.InvariantCulture) +
                " priors=" + d.PriorNames.Count.ToString(CultureInfo.InvariantCulture) +
                " replacedSeq=" + (replaced != null ? replaced.Seq.ToString(CultureInfo.InvariantCulture) : "none") +
                " type=" + DescribeTypeRow(d.TypeRow) +
                " epoch=" + FlightEpoch.ToString(CultureInfo.InvariantCulture) +
                " rec=" + rec.RecordingId +
                " ut=" + ut.ToString("F1", CultureInfo.InvariantCulture));
            DisplayNames.NoteChanged("vessel-name-decision", rec.RecordingId);
            decision = d;
            return true;
        }

        /// <summary>
        /// Installs <paramref name="d"/> under its guids, replacing <paramref name="replaced"/> for
        /// <paramref name="identity"/>'s guids. A guid of the replaced decision the identity no
        /// longer carries (two components it once saw joined that are apart now) keeps the
        /// replaced decision: renaming one vessel never erases another's name. Bumps the version.
        /// </summary>
        private static void InstallReplacing(
            VesselNameDecision d, VesselNameDecision replaced, VesselIdentity.Identity identity)
        {
            if (replaced != null)
            {
                var remaining = new List<string>();
                foreach (string g in replaced.Guids)
                {
                    bool mine = identity.Guids.Contains(g);
                    if (byGuid.TryGetValue(g, out VesselNameDecision cur) && ReferenceEquals(cur, replaced))
                    {
                        if (mine) byGuid.Remove(g);
                        else remaining.Add(g);
                    }
                }
                replaced.Guids.Clear();
                replaced.Guids.AddRange(remaining);
                if (remaining.Count == 0)
                    decisions.Remove(replaced);
                else
                    ParsekLog.Info(Tag,
                        "Replaced decision seq=" + replaced.Seq.ToString(CultureInfo.InvariantCulture) +
                        " '" + replaced.Name + "' kept for " + remaining.Count.ToString(CultureInfo.InvariantCulture) +
                        " guid(s) outside identity=" + (identity.Key ?? "<none>"));
            }
            decisions.Add(d);
            foreach (string g in d.Guids) byGuid[g] = d;
            Version++;
        }

        /// <summary>
        /// The name a leg was recorded with (<see cref="Recording.RecordedName"/> of its first
        /// copy that has one), or null. Pure.
        /// </summary>
        internal static string FirstRecordedName(List<Recording> copies)
        {
            if (copies == null) return null;
            for (int i = 0; i < copies.Count; i++)
            {
                string n = copies[i]?.RecordedName;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            return null;
        }

        /// <summary>Whether a leg is debris: any of its object copies says so.</summary>
        internal static bool IsDebrisLeg(List<Recording> copies)
        {
            if (copies == null) return false;
            for (int i = 0; i < copies.Count; i++)
                if (copies[i] != null && copies[i].IsDebris) return true;
            return false;
        }

        /// <summary>
        /// Whether <paramref name="d"/> names its identity's debris legs too: it covers at
        /// least one debris leg. True for a decision made on a debris row, and for a decision
        /// recorded before the debris rule (2026-12-04), which keeps its coverage; false for a
        /// ship-row decision, whose later debris legs are classified uncovered.
        /// </summary>
        internal static bool DecisionCoversDebris(VesselNameDecision d, VesselIdentity.Resolution res)
        {
            if (d == null || res == null) return false;
            foreach (string legId in d.CoveredLegIds)
                if (IsDebrisLeg(res.Copies(legId))) return true;
            return false;
        }

        // A debris leg a ship-row decision leaves uncovered: when the decision it replaces had
        // renamed the leg (a decision from before the debris rule), its copies still show that
        // name; put the leg's own captured name back so it reads as stock named it.
        private static void RestoreReplacedDebrisLegName(
            VesselNameDecision replaced, string legId, List<Recording> copies)
        {
            if (replaced == null || copies == null || !replaced.CoveredLegIds.Contains(legId)) return;
            replaced.CapturedNames.TryGetValue(legId, out string fallback);
            foreach (Recording copy in copies)
            {
                if (copy == null || !string.Equals(copy.VesselName, replaced.Name, StringComparison.Ordinal))
                    continue;
                // The leg's own recorded name; the captured entry for a copy that has none.
                string captured = copy.RecordedVesselName ?? fallback;
                if (string.IsNullOrEmpty(captured) || string.Equals(captured, copy.VesselName, StringComparison.Ordinal))
                    continue;
                copy.SetDisplayVesselName(captured);
                ParsekLog.Verbose(Tag, "Debris leg " + legId + " name restored to '" + captured +
                    "' (the new decision leaves debris uncovered; replaced seq=" +
                    replaced.Seq.ToString(CultureInfo.InvariantCulture) + ")");
            }
        }

        /// <summary>
        /// A Parsek row rename (design 7.2; Recordings tab commit and seam
        /// <c>op=edit field=recordingname</c>, the Missions tab ship row, and a ghost renamed in
        /// the stock rename dialog, 7.12): resolves the row's identity over the live trees (or
        /// <paramref name="universeForTesting"/>), records a ParsekRename decision, runs the apply
        /// pass, then the live write rule over the identity's live vessels
        /// (<see cref="VesselNameLiveSync"/>; with <paramref name="universeForTesting"/> only its
        /// test provider's vessels). <paramref name="newType"/> is the type the player chose with
        /// the name (the ghost dialog; null: the name alone, the type the ship has stays): a type
        /// the ship already shows changes nothing, a refused kind or a debris / refused-kind row
        /// drops the type with an Info line and keeps the rename, and an unchanged name with a
        /// new type records the type alone (ruling 11). False with a logged refusal otherwise.
        /// </summary>
        internal static bool RecordParsekRename(
            Recording rec, string newName, IEnumerable<RecordingTree> universeForTesting, out string refusal,
            VesselType? newType = null)
        {
            VesselIdentity.Resolution res;
            try
            {
                res = ResolveRowUniverse(rec, universeForTesting);
            }
            catch (Exception ex)
            {
                // Called from the Recordings-tab commit: a resolver fault refuses the rename
                // through the ordinary refusal path, never throws into the UI.
                refusal = RefusalResolveFailed;
                ParsekLog.Warn(Tag, "Parsek rename refused: rec=" + (rec?.RecordingId ?? "<null>") +
                    " name='" + (newName ?? "") + "' reason=" + refusal + ": " +
                    ex.GetType().Name + ": " + ex.Message);
                return false;
            }

            string oldName = rec?.VesselName;
            VesselType? typeToRecord = DecideParsekTypeChoice(res, rec, newType, out VesselType? shownType, out string typeRefusal);
            if (typeRefusal != null)
                ParsekLog.Info(Tag, "Parsek type choice dropped: rec=" + (rec?.RecordingId ?? "<null>") +
                    " type=" + (newType.HasValue ? newType.Value.ToString() : "<none>") +
                    " shown=" + (shownType.HasValue ? shownType.Value.ToString() : "<unknown>") +
                    " reason=" + typeRefusal + " (the name is still recorded)");
            string trimmed = newName?.Trim();
            bool nameChange = !string.IsNullOrEmpty(trimmed) && rec != null
                && !string.Equals(trimmed, rec.VesselName, StringComparison.Ordinal);
            List<VesselType> priorTypes = shownType.HasValue ? new List<VesselType> { shownType.Value } : null;
            VesselNameDecision decision;
            if (!nameChange && typeToRecord.HasValue)
            {
                if (!TryRecordTypeDecision(res, rec, typeToRecord.Value, VesselNameSource.ParsekRename, ReadNowUT(),
                        out decision, out refusal, extraPriorTypes: priorTypes))
                {
                    ParsekLog.Info(Tag, "Parsek type change refused: rec=" + (rec?.RecordingId ?? "<null>") +
                        " type=" + typeToRecord.Value + " reason=" + refusal);
                    return false;
                }
            }
            else
            {
                // The live vessels of the row's identity may carry a name none of its legs shows
                // (a stock rename before this build, an automatic stock name): it is a prior name
                // too, so the write-through reaches them (ruling 3).
                List<string> liveNames = null;
                if (rec != null && res.TryGetIdentity(rec.RecordingId, out VesselIdentity.Identity liveIdentity))
                    liveNames = VesselNameLiveSync.LiveNamesOfIdentity(res, liveIdentity, headless: universeForTesting != null);
                if (!TryRecordDecision(res, rec, newName, VesselNameSource.ParsekRename, ReadNowUT(),
                        out decision, out refusal, extraPriorNames: liveNames,
                        type: typeToRecord, extraPriorTypes: priorTypes))
                {
                    // Blank and unchanged are the commit of an untouched editor: quiet.
                    string line = "Parsek rename refused: rec=" + (rec?.RecordingId ?? "<null>") +
                        " name='" + (newName ?? "") + "' reason=" + refusal;
                    if (refusal == RefusalBlank || refusal == RefusalUnchanged)
                        ParsekLog.Verbose(Tag, line);
                    else
                        ParsekLog.Info(Tag, line);
                    return false;
                }
            }

            res.TryGetIdentity(rec.RecordingId, out VesselIdentity.Identity identity);
            ParsekLog.Info("UI",
                "Recording '" + (oldName ?? "") + "' " + (nameChange ? "renamed to '" + decision.Name + "'" : "retyped") +
                " identity=" +
                (identity?.Key ?? "<none>") + " legs=" +
                (identity != null ? identity.LegIds.Count : 0).ToString(CultureInfo.InvariantCulture) +
                (typeToRecord.HasValue ? " type=" + typeToRecord.Value : ""));
            ApplyTo(res, "parsek-rename");
            VesselNameLiveSync.RunLiveWritePass(res, "parsek-rename", VesselNameLiveScope.Auto,
                headless: universeForTesting != null);
            return true;
        }

        /// <summary>
        /// The identity resolution a Parsek row rename works over: the live trees (or
        /// <paramref name="universeForTesting"/>) and the loose committed recordings, plus
        /// <paramref name="rec"/> as its own identity when no tree holds it. May throw.
        /// </summary>
        internal static VesselIdentity.Resolution ResolveRowUniverse(
            Recording rec, IEnumerable<RecordingTree> universeForTesting)
        {
            List<RecordingTree> trees = universeForTesting != null
                ? new List<RecordingTree>(universeForTesting)
                : GatherTrees();
            List<Recording> loose = universeForTesting != null ? new List<Recording>() : GatherLoose(trees);
            VesselIdentity.Resolution res = ResolveUniverse(trees, loose);
            if (rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && !res.ByRecordingId.ContainsKey(rec.RecordingId) && VesselIdentity.IsVesselLeg(rec))
            {
                // A row the resolver's universe does not hold (a recording outside every tree
                // the store knows): it is its own identity.
                loose.Add(rec);
                res = ResolveUniverse(trees, loose);
            }
            return res;
        }

        /// <summary>
        /// The type <paramref name="rec"/>'s ship shows now, as a Parsek rename compares it
        /// (<see cref="TryResolveShipType"/> over <see cref="ResolveRowUniverse"/>: the chosen
        /// type when a type row covers the leg, else the leg's captured type from its vessel
        /// snapshot or its ghost visual snapshot). False when none is known or the resolution
        /// threw: never a default. Never throws.
        /// </summary>
        internal static bool TryResolveRowShipType(
            Recording rec, IEnumerable<RecordingTree> universeForTesting, out VesselType type)
        {
            type = VesselType.Ship;
            if (rec == null) return false;
            try
            {
                return TryResolveShipType(ResolveRowUniverse(rec, universeForTesting), rec, out type);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ship type of rec=" + (rec.RecordingId ?? "<null>") + " unresolved: " +
                    ex.GetType().Name + ": " + ex.Message);
                type = VesselType.Ship;
                return false;
            }
        }

        /// <summary>
        /// The type half of a Parsek rename (ruling 11): <paramref name="newType"/> when it is a
        /// change the ship may take, else null. <paramref name="shownType"/> is the type the ship
        /// shows now (decision or captured). <paramref name="typeRefusal"/> is set when a type
        /// was asked for and dropped (a refused kind chosen, a debris or refused-kind row); a type
        /// equal to the shown one is no change, not a refusal. Pure over the resolution and the store.
        /// </summary>
        internal static VesselType? DecideParsekTypeChoice(
            VesselIdentity.Resolution res, Recording rec, VesselType? newType,
            out VesselType? shownType, out string typeRefusal)
        {
            shownType = null;
            typeRefusal = null;
            if (!newType.HasValue || rec == null) return null;
            if (TryResolveShipType(res, rec, out VesselType shown)) shownType = shown;
            if (shownType.HasValue && shownType.Value == newType.Value) return null;
            if (IsRefusedTypeKind(newType.Value)) { typeRefusal = RefusalTypeKind; return null; }
            if (rec.IsDebris || (shownType.HasValue && IsRefusedTypeKind(shownType.Value)))
            {
                typeRefusal = RefusalTypeRowKind;
                return null;
            }
            if (!string.IsNullOrEmpty(rec.EvaCrewName)) { typeRefusal = RefusalEva; return null; }
            return newType;
        }

        // ------------------------------------------------------------------ apply pass

        /// <summary>What one apply pass did, for its summary line and the tests.</summary>
        internal struct ApplyResult
        {
            internal bool Ran;
            internal int Identities;
            internal int IdentitiesWithDecision;
            internal int NewlyCovered;
            internal int NewlyUncovered;
            internal int LegsRenamed;
            internal int TypeNewlyCovered;
            internal int TypeNewlyUncovered;
        }

        /// <summary>
        /// The apply pass over the live recordings (committed trees, pending tree, live active
        /// tree, loose committed recordings), then the live write rule (design 7.4 step 3) over
        /// the vessels <paramref name="scope"/> names: the OnLoad tails pass
        /// <see cref="VesselNameLiveScope.ProtosOnly"/> (the save's proto vessels, before stock
        /// builds Vessel objects from them); every other caller the scene's own vessels. A no-op
        /// when the store holds no decision.
        /// </summary>
        internal static ApplyResult ApplyAll(string reason, VesselNameLiveScope scope = VesselNameLiveScope.Auto)
        {
            lastAppliedStateVersion = RecordingStore.StateVersion;
            linkApplyDue = false;
            if (decisions.Count == 0) return default;
            try
            {
                lastLiveTreeSignature = ComputeRecordingIdSetSignature(ReadLiveTreeIdsSafe());
                List<RecordingTree> trees = GatherTrees();
                VesselIdentity.Resolution res = ResolveUniverse(trees, GatherLoose(trees));
                ApplyResult result = ApplyTo(res, reason);
                VesselNameLiveSync.RunLiveWritePass(res, reason, scope, headless: false);
                return result;
            }
            catch (Exception ex)
            {
                // Runs inside OnLoad, CommitTree and the optimizer: a naming fault must never
                // take them down. Names fall back to the captured ones until the next pass.
                ParsekLog.Warn(Tag, "Apply pass (" + (reason ?? "<none>") + ") threw: " +
                    ex.GetType().Name + ": " + ex.Message);
                return default;
            }
        }

        /// <summary>
        /// The load-time names-only pass (design 7.4 steps 1, 2 and 4, NO live write; 7.6): a
        /// save holds each leg's RECORDED name (ruling 10), so right after the committed trees
        /// and the name store are in memory, and again after a tree is restored from the save,
        /// the display names are put back before any later load step compares names. Runs the
        /// recorded-name backfill first (<see cref="BackfillRecordedNames"/>). A no-op when the
        /// store holds no decision; never throws.
        /// </summary>
        internal static ApplyResult ApplyNamesForLoad(string reason)
        {
            if (decisions.Count == 0) return default;
            try
            {
                List<RecordingTree> trees = GatherTrees();
                VesselIdentity.Resolution res = ResolveUniverse(trees, GatherLoose(trees));
                BackfillRecordedNames(res, reason);
                return ApplyTo(res, reason);
            }
            catch (Exception ex)
            {
                // Runs inside OnLoad: a naming fault must never take the load down. The tail
                // apply pass retries.
                ParsekLog.Warn(Tag, "Load names pass (" + (reason ?? "<none>") + ") threw: " +
                    ex.GetType().Name + ": " + ex.Message);
                return default;
            }
        }

        /// <summary>What one recorded-name backfill did, for its summary line and the tests.</summary>
        internal struct RecordedNameBackfillResult
        {
            internal int Decisions;
            internal int CapturedEntries;
            internal int Backfilled;
            internal int AlreadyRecorded;
            internal int MissingLeg;
            internal int CoveredWithoutCaptured;
        }

        /// <summary>
        /// A save written before ruling 10 (2026-12-07) holds the DISPLAY name under a covered
        /// leg's <c>vesselName</c> key: the decision's <c>CAPTURED</c> entry is the only record of
        /// the name the leg was recorded with. For every captured entry whose leg's copies carry
        /// another recorded name, set <see cref="Recording.RecordedVesselName"/> to it (the
        /// display name is left to the apply pass). A covered leg with no captured entry keeps
        /// the file's value. One Info summary line per pass. Idempotent: a save written by this
        /// build already agrees, so nothing moves.
        /// </summary>
        internal static RecordedNameBackfillResult BackfillRecordedNames(VesselIdentity.Resolution res, string reason)
        {
            var r = new RecordedNameBackfillResult();
            if (res == null || decisions.Count == 0) return r;
            string firstBackfilled = null;
            string firstWithoutCaptured = null;
            foreach (VesselNameDecision d in decisions)
            {
                r.Decisions++;
                foreach (KeyValuePair<string, string> kv in d.CapturedNames)
                {
                    r.CapturedEntries++;
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    List<Recording> copies = res.Copies(kv.Key);
                    if (copies == null || copies.Count == 0) { r.MissingLeg++; continue; }
                    bool moved = false;
                    foreach (Recording copy in copies)
                    {
                        if (copy == null || string.Equals(copy.RecordedName, kv.Value, StringComparison.Ordinal))
                            continue;
                        copy.RecordedVesselName = kv.Value;
                        moved = true;
                    }
                    if (moved)
                    {
                        r.Backfilled++;
                        if (firstBackfilled == null) firstBackfilled = kv.Key;
                    }
                    else r.AlreadyRecorded++;
                }
                foreach (string legId in d.CoveredLegIds)
                {
                    if (d.CapturedNames.ContainsKey(legId)) continue;
                    List<Recording> copies = res.Copies(legId);
                    if (copies == null || copies.Count == 0) continue;
                    r.CoveredWithoutCaptured++;
                    if (firstWithoutCaptured == null) firstWithoutCaptured = legId;
                }
            }
            ParsekLog.Info(Tag,
                "Recorded name backfill (" + (reason ?? "<none>") + "): decisions=" +
                r.Decisions.ToString(CultureInfo.InvariantCulture) +
                " captured=" + r.CapturedEntries.ToString(CultureInfo.InvariantCulture) +
                " backfilled=" + r.Backfilled.ToString(CultureInfo.InvariantCulture) +
                " alreadyRecorded=" + r.AlreadyRecorded.ToString(CultureInfo.InvariantCulture) +
                " missingLeg=" + r.MissingLeg.ToString(CultureInfo.InvariantCulture) +
                " coveredWithoutCaptured=" + r.CoveredWithoutCaptured.ToString(CultureInfo.InvariantCulture) +
                (firstBackfilled != null ? " firstBackfilled=" + firstBackfilled : "") +
                (firstWithoutCaptured != null
                    ? " firstWithoutCaptured=" + firstWithoutCaptured + " (file name kept)"
                    : ""));
            return r;
        }

        /// <summary>
        /// Forgets recordings that a scoped discard removed for good (a switch segment's
        /// subtree, <c>SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt</c>): their ids
        /// leave every decision's name and type coverage sets and captured entries, so a
        /// decision recorded while the segment flew does not keep naming legs no save holds
        /// (the backfill would count them as missing on every load). An id that still names a
        /// recording in <paramref name="stillKnown"/> is kept. The decision itself, its guids
        /// and its other legs stay; the revert undo's saved copies are left as they are.
        /// Returns the number of ids removed from at least one decision; one Info line when
        /// any was.
        /// </summary>
        internal static int ForgetDiscardedLegs(ICollection<string> discardedIds,
            Func<string, bool> stillKnown, string reason)
        {
            if (discardedIds == null || discardedIds.Count == 0 || decisions.Count == 0) return 0;
            int forgotten = 0;
            int keptKnown = 0;
            int decisionsTouched = 0;
            string first = null;
            var touched = new HashSet<VesselNameDecision>();
            foreach (string id in discardedIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (stillKnown != null && stillKnown(id)) { keptKnown++; continue; }
                bool removed = false;
                foreach (VesselNameDecision d in decisions)
                {
                    bool hit = d.CoveredLegIds.Remove(id);
                    hit |= d.UncoveredLegIds.Remove(id);
                    hit |= d.CapturedNames.Remove(id);
                    if (d.TypeRow != null)
                    {
                        hit |= d.TypeRow.CoveredLegIds.Remove(id);
                        hit |= d.TypeRow.UncoveredLegIds.Remove(id);
                        hit |= d.TypeRow.CapturedTypes.Remove(id);
                    }
                    if (!hit) continue;
                    removed = true;
                    if (touched.Add(d)) decisionsTouched++;
                }
                if (!removed) continue;
                forgotten++;
                if (first == null) first = id;
            }
            if (forgotten > 0)
            {
                Version++;
                ParsekLog.Info(Tag,
                    "Discarded legs forgotten (" + (reason ?? "<none>") + "): legs=" +
                    forgotten.ToString(CultureInfo.InvariantCulture) +
                    " decisions=" + decisionsTouched.ToString(CultureInfo.InvariantCulture) +
                    " keptStillKnown=" + keptKnown.ToString(CultureInfo.InvariantCulture) +
                    " first=" + first);
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    "Discarded legs forgotten (" + (reason ?? "<none>") + "): none named by a decision " +
                    "(ids=" + discardedIds.Count.ToString(CultureInfo.InvariantCulture) +
                    " keptStillKnown=" + keptKnown.ToString(CultureInfo.InvariantCulture) + ")");
            }
            return forgotten;
        }

        /// <summary>
        /// Whether a recording id still names a recording the names pass reads (the committed
        /// trees, the pending tree, the live tree, a loose committed recording). The id set is
        /// gathered on the first call.
        /// </summary>
        /// <summary>
        /// The switch segment scoped discard's name cleanup: <see cref="ForgetDiscardedLegs"/>
        /// over the ids it removed, keeping an id any loaded tree or loose recording still
        /// holds. Passed in by every caller of the scoped discard, which does not reference
        /// this store itself.
        /// </summary>
        internal static void ForgetLegsOfScopedDiscard(ICollection<string> discardedIds, string reason)
        {
            ForgetDiscardedLegs(discardedIds, BuildKnownRecordingIdPredicate(), reason);
        }

        internal static Func<string, bool> BuildKnownRecordingIdPredicate()
        {
            HashSet<string> known = null;
            return id =>
            {
                if (string.IsNullOrEmpty(id)) return false;
                if (known == null)
                {
                    known = new HashSet<string>(StringComparer.Ordinal);
                    List<RecordingTree> trees = GatherTrees();
                    foreach (RecordingTree t in trees)
                        if (t?.Recordings != null)
                            foreach (string key in t.Recordings.Keys) known.Add(key);
                    foreach (Recording r in GatherLoose(trees))
                        if (!string.IsNullOrEmpty(r?.RecordingId)) known.Add(r.RecordingId);
                }
                return known.Contains(id);
            };
        }

        /// <summary>
        /// Apply pass steps 1, 2 and 4 (design 7.4) over <paramref name="res"/>: classify every
        /// not-yet-classified leg of every identity with a decision from its own captured
        /// name (any copy), set every covered leg's <see cref="Recording.VesselName"/> (every
        /// object copy) to the decision name, bump <see cref="DisplayNames.Version"/> once when a
        /// name moved, and log one summary line. Uncovered legs keep their captured names.
        /// </summary>
        internal static ApplyResult ApplyTo(VesselIdentity.Resolution res, string reason)
        {
            var result = new ApplyResult();
            if (res == null || decisions.Count == 0) return result;
            result.Ran = true;
            result.Identities = res.Identities.Count;
            bool storeChanged = false;
            string firstRenamed = null;
            foreach (VesselIdentity.Identity identity in res.Identities)
            {
                VesselNameDecision d = ResolveDecision(identity);
                if (d == null) continue;
                result.IdentitiesWithDecision++;
                if (d.TypeRow != null)
                {
                    int typeCovered = ClassifyTypeLegs(d.TypeRow, identity, res, out int typeUncovered);
                    result.TypeNewlyCovered += typeCovered;
                    result.TypeNewlyUncovered += typeUncovered;
                    if (typeCovered + typeUncovered > 0) storeChanged = true;
                }
                // A decision that carries only a type has no name row (ruling 11).
                if (!d.NameChosen) continue;
                int coversDebris = -1; // lazily: -1 unknown, 0 no, 1 yes
                foreach (string legId in identity.LegIds)
                {
                    List<Recording> copies = res.Copies(legId);
                    if (copies == null || copies.Count == 0) continue;
                    if (!d.IsClassified(legId))
                    {
                        bool covered = false;
                        // The debris rule: a ship-row decision never covers a debris leg,
                        // whatever its captured name (TryRecordDecision).
                        bool debrisRefused = false;
                        if (IsDebrisLeg(copies))
                        {
                            if (coversDebris < 0) coversDebris = DecisionCoversDebris(d, res) ? 1 : 0;
                            debrisRefused = coversDebris == 0;
                        }
                        if (!debrisRefused)
                        {
                            // Classified from the name the leg was recorded with; the display
                            // name still counts (a copy made before the recorded name was kept),
                            // and the captured entry is always the recorded name (ruling 10).
                            foreach (Recording copy in copies)
                                if (copy != null && (d.CoversCapturedName(copy.RecordedName)
                                    || d.CoversCapturedName(copy.VesselName)))
                                {
                                    covered = true;
                                    d.CapturedNames[legId] = !string.IsNullOrEmpty(copy.RecordedName)
                                        ? copy.RecordedName
                                        : copy.VesselName;
                                    break;
                                }
                        }
                        if (covered) { d.CoveredLegIds.Add(legId); result.NewlyCovered++; }
                        else { d.UncoveredLegIds.Add(legId); result.NewlyUncovered++; }
                        storeChanged = true;
                    }
                    if (!d.CoveredLegIds.Contains(legId)) continue;
                    foreach (Recording copy in copies)
                    {
                        if (copy == null || string.Equals(copy.VesselName, d.Name, StringComparison.Ordinal))
                            continue;
                        copy.SetDisplayVesselName(d.Name);
                        result.LegsRenamed++;
                        if (firstRenamed == null) firstRenamed = legId;
                    }
                }
            }
            if (storeChanged) Version++;
            if (result.LegsRenamed > 0 || result.TypeNewlyCovered > 0)
                DisplayNames.NoteChanged("vessel-names-apply", reason);
            ParsekLog.Verbose(Tag,
                "Apply pass (" + (reason ?? "<none>") + "): identities=" +
                result.Identities.ToString(CultureInfo.InvariantCulture) +
                " withDecision=" + result.IdentitiesWithDecision.ToString(CultureInfo.InvariantCulture) +
                " newlyCovered=" + result.NewlyCovered.ToString(CultureInfo.InvariantCulture) +
                " newlyUncovered=" + result.NewlyUncovered.ToString(CultureInfo.InvariantCulture) +
                " legsRenamed=" + result.LegsRenamed.ToString(CultureInfo.InvariantCulture) +
                " typeNewlyCovered=" + result.TypeNewlyCovered.ToString(CultureInfo.InvariantCulture) +
                " typeNewlyUncovered=" + result.TypeNewlyUncovered.ToString(CultureInfo.InvariantCulture) +
                (firstRenamed != null ? " firstRenamed=" + firstRenamed : "") +
                " decisions=" + decisions.Count.ToString(CultureInfo.InvariantCulture) +
                " displayVersion=" + DisplayNames.Version.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        // ------------------------------------------------------------------ self-heal

        /// <summary>
        /// Per-frame host hook (design 7.4 "Runs"): re-runs the apply pass when
        /// <see cref="RecordingStore.StateVersion"/> moved since the last pass, or (FLIGHT only,
        /// checked once per real second) the live tree's recording-id set changed - a new
        /// split / EVA / switch leg moves no StateVersion - or a link row was added since the
        /// last pass (design 6.2: adding a link runs the apply pass). Inert while the store has
        /// no decision.
        /// </summary>
        internal static void SelfHealTick(bool inFlight, float realtime)
        {
            if (decisions.Count == 0) return;
            bool due = linkApplyDue || RecordingStore.StateVersion != lastAppliedStateVersion;
            string why = linkApplyDue ? "link-added" : "state-version";
            if (!due && inFlight && realtime >= nextLiveTreeCheckRealtime)
            {
                nextLiveTreeCheckRealtime = realtime + 1f;
                int signature = ComputeRecordingIdSetSignature(ReadLiveTreeIdsSafe());
                if (signature != lastLiveTreeSignature)
                {
                    due = true;
                    why = "live-tree-legs";
                }
            }
            if (!due) return;
            try
            {
                ApplyAll("self-heal:" + why);
            }
            catch (Exception ex)
            {
                // Never take a host's Update down; the next change retries.
                lastAppliedStateVersion = RecordingStore.StateVersion;
                ParsekLog.WarnRateLimited(Tag, "self-heal-threw",
                    "Apply pass self-heal threw: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>An order-free signature of a recording-id set (count included). Pure.</summary>
        internal static int ComputeRecordingIdSetSignature(IEnumerable<string> ids)
        {
            unchecked
            {
                int sum = 0, count = 0;
                if (ids != null)
                    foreach (string id in ids)
                    {
                        if (id == null) continue;
                        int h = StringComparer.Ordinal.GetHashCode(id);
                        sum += (h * 0x2F0B3A49) ^ (h >> 7);
                        count++;
                    }
                return sum * 31 + count;
            }
        }

        // ------------------------------------------------------------------ universe

        internal static List<RecordingTree> GatherTrees()
        {
            var trees = new List<RecordingTree>();
            if (TreesProviderForTesting != null)
            {
                IEnumerable<RecordingTree> provided = TreesProviderForTesting();
                if (provided != null)
                    foreach (RecordingTree t in provided)
                        if (t != null) trees.Add(t);
                return trees;
            }
            foreach (RecordingTree t in RecordingStore.CommittedTrees)
                if (t != null) trees.Add(t);
            if (PendingTreeSlot.PendingTree != null) trees.Add(PendingTreeSlot.PendingTree);
            RecordingTree live = ReadLiveTreeSafe();
            if (live != null && !trees.Contains(live)) trees.Add(live);
            return trees;
        }

        internal static List<Recording> GatherLoose(List<RecordingTree> trees)
        {
            var loose = new List<Recording>();
            if (TreesProviderForTesting != null || LooseRecordingsProviderForTesting != null)
            {
                IEnumerable<Recording> provided = LooseRecordingsProviderForTesting?.Invoke();
                if (provided != null)
                    foreach (Recording r in provided)
                        if (r != null) loose.Add(r);
                return loose;
            }
            var inTrees = new HashSet<Recording>();
            if (trees != null)
                foreach (RecordingTree t in trees)
                    if (t?.Recordings != null)
                        foreach (Recording r in t.Recordings.Values)
                            if (r != null) inTrees.Add(r);
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && !inTrees.Contains(committed[i])) loose.Add(committed[i]);
            return loose;
        }

        private static RecordingTree ReadLiveTreeSafe()
        {
            try
            {
                return ReadLiveTreeCore();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RecordingTree ReadLiveTreeCore()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            return object.ReferenceEquals(flight, null) ? null : flight.ActiveTreeForSerialization;
        }

        private static IEnumerable<string> ReadLiveTreeIdsSafe()
        {
            if (TreesProviderForTesting != null) return null;
            RecordingTree live = ReadLiveTreeSafe();
            return live?.Recordings?.Keys;
        }

        internal static double ReadNowUT()
        {
            Func<double> provider = NowUtProviderForTesting;
            if (provider != null) return provider();
            try
            {
                return ReadPlanetariumUT();
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadPlanetariumUT()
        {
            return Planetarium.GetUniversalTime();
        }

        // ------------------------------------------------------------------ persistence

        /// <summary>
        /// Writes the <c>VESSEL_NAMES</c> node into the ParsekScenario node (design 6.4): the
        /// next seq, every decision, every link row, every dock-absorb row and every spawn id row. Nothing is
        /// written for a store that never held any of them. Doubles use "R" + InvariantCulture.
        /// </summary>
        internal static void Save(ConfigNode scenarioNode)
        {
            if (scenarioNode == null) return;
            scenarioNode.RemoveNodes(NodeName);
            if (decisions.Count == 0 && nextSeq <= 1 && links.Count == 0 && dockAbsorbs.Count == 0
                && SpawnIdentityMap.Count == 0) return;
            scenarioNode.AddNode(EncodeNode());
            ParsekLog.Verbose(Tag,
                "Saved " + NodeName + ": decisions=" + decisions.Count.ToString(CultureInfo.InvariantCulture) +
                " links=" + links.Count.ToString(CultureInfo.InvariantCulture) +
                " dockAbsorbs=" + dockAbsorbs.Count.ToString(CultureInfo.InvariantCulture) +
                " spawnIds=" + SpawnIdentityMap.Count.ToString(CultureInfo.InvariantCulture) +
                " nextSeq=" + nextSeq.ToString(CultureInfo.InvariantCulture));
        }

        internal static ConfigNode EncodeNode()
        {
            var ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode(NodeName);
            node.AddValue("nextSeq", nextSeq.ToString(ic));
            var ordered = new List<VesselNameDecision>(decisions);
            ordered.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            foreach (VesselNameDecision d in ordered)
            {
                ConfigNode dn = node.AddNode(d.NameChosen ? DecisionNodeName : TypeDecisionNodeName);
                dn.AddValue("seq", d.Seq.ToString(ic));
                foreach (string g in d.Guids) dn.AddValue("guid", g);
                dn.AddValue("name", d.Name ?? "");
                foreach (string p in d.PriorNames) dn.AddValue("prior", p);
                foreach (string id in Sorted(d.CoveredLegIds)) dn.AddValue("covered", id);
                foreach (string id in Sorted(d.UncoveredLegIds)) dn.AddValue("uncovered", id);
                var capturedIds = new List<string>(d.CapturedNames.Keys);
                capturedIds.Sort(StringComparer.Ordinal);
                foreach (string id in capturedIds)
                {
                    ConfigNode cn = dn.AddNode(CapturedNodeName);
                    cn.AddValue("leg", id);
                    cn.AddValue("name", d.CapturedNames[id] ?? "");
                }
                dn.AddValue("source", d.Source.ToString());
                dn.AddValue("ut", d.DecidedUT.ToString("R", ic));
                if (d.TypeRow != null) EncodeTypeRow(dn, d.TypeRow);
            }
            EncodeLinks(node);
            return node;
        }

        private static List<string> Sorted(HashSet<string> set)
        {
            var list = new List<string>(set);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>
        /// Cold-path load (design 7.6: Cold = Save). Replaces the store with the save's node;
        /// an absent node is an empty store. A malformed decision is skipped with a Warn; a
        /// guid claimed by two decisions goes to the higher seq.
        /// </summary>
        internal static void Load(ConfigNode scenarioNode)
        {
            ClearState();
            ConfigNode node = scenarioNode?.GetNode(NodeName);
            if (node == null)
            {
                ParsekLog.Verbose(Tag, "Load: no " + NodeName + " node, empty store");
                Version++;
                return;
            }
            int skipped;
            try
            {
                DecodeInto(node, out skipped);
            }
            catch (Exception ex)
            {
                // Design 13: an unreadable node is an empty store; the game continues on the
                // captured names.
                ClearState();
                skipped = -1;
                ParsekLog.Warn(Tag, "Load: " + NodeName + " unreadable, empty store: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
            Version++;
            DisplayNames.NoteChanged("vessel-names-load", null);
            ParsekLog.Info(Tag,
                "Loaded " + NodeName + ": decisions=" + decisions.Count.ToString(CultureInfo.InvariantCulture) +
                " skipped=" + skipped.ToString(CultureInfo.InvariantCulture) +
                " nextSeq=" + nextSeq.ToString(CultureInfo.InvariantCulture) +
                " links=" + links.Count.ToString(CultureInfo.InvariantCulture) +
                " dockAbsorbs=" + dockAbsorbs.Count.ToString(CultureInfo.InvariantCulture));
        }

        private static void DecodeInto(ConfigNode node, out int skipped)
        {
            var ic = CultureInfo.InvariantCulture;
            skipped = 0;
            long maxSeq = 0;
            string rawNext = node.GetValue("nextSeq");
            long storedNext = 1;
            if (rawNext != null && !long.TryParse(rawNext, NumberStyles.Integer, ic, out storedNext))
            {
                ParsekLog.Warn(Tag, "Load: unreadable nextSeq '" + rawNext + "', recomputed from the decisions");
                storedNext = 1;
            }
            var loaded = new List<VesselNameDecision>();
            foreach (ConfigNode dn in node.GetNodes(DecisionNodeName))
            {
                VesselNameDecision d = DecodeDecision(dn, typeOnly: false, ref skipped);
                if (d == null) continue;
                if (d.Seq > maxSeq) maxSeq = d.Seq;
                loaded.Add(d);
            }
            // Type-only decisions (ruling 11): a node a build before ruling 11 never reads.
            foreach (ConfigNode dn in node.GetNodes(TypeDecisionNodeName))
            {
                VesselNameDecision d = DecodeDecision(dn, typeOnly: true, ref skipped);
                if (d == null) continue;
                if (d.Seq > maxSeq) maxSeq = d.Seq;
                loaded.Add(d);
            }
            InstallLoadedDecisions(loaded);
            DecodeLinks(node, ref skipped);
            nextSeq = Math.Max(storedNext, maxSeq + 1);
            if (nextSeq < 1) nextSeq = 1;
        }

        /// <summary>
        /// One DECISION (or, with <paramref name="typeOnly"/>, one TYPE_DECISION) node, or null
        /// with a Warn and <paramref name="skipped"/> counted. A type-only decision may carry a
        /// blank name (the ship's then name, logs only) and is skipped without a readable type row.
        /// </summary>
        private static VesselNameDecision DecodeDecision(ConfigNode dn, bool typeOnly, ref int skipped)
        {
            var ic = CultureInfo.InvariantCulture;
            string nodeName = typeOnly ? TypeDecisionNodeName : DecisionNodeName;
            string rawSeq = dn.GetValue("seq");
            string name = dn.GetValue("name")?.Trim();
            if (rawSeq == null || !long.TryParse(rawSeq, NumberStyles.Integer, ic, out long seq) || seq <= 0
                || (!typeOnly && string.IsNullOrEmpty(name)))
            {
                skipped++;
                ParsekLog.Warn(Tag, "Load: skipped a malformed " + nodeName + " (seq='" + (rawSeq ?? "<null>") +
                    "' name='" + (name ?? "<null>") + "')");
                return null;
            }
            var d = new VesselNameDecision
            {
                Seq = seq, Name = name ?? "", NameChosen = !typeOnly, NameRowSeq = typeOnly ? 0 : seq,
            };
            foreach (string g in dn.GetValues("guid"))
            {
                string ng = VesselLaunchIdentity.NormalizeGuid(g);
                if (ng != null && !ContainsIgnoreCase(d.Guids, ng)) d.Guids.Add(ng);
            }
            if (d.Guids.Count == 0)
            {
                skipped++;
                ParsekLog.Warn(Tag, "Load: skipped " + nodeName + " seq=" + seq.ToString(ic) + " '" + name +
                    "' with no guid");
                return null;
            }
            foreach (string p in dn.GetValues("prior")) AddPrior(d, p);
            foreach (string id in dn.GetValues("covered")) if (!string.IsNullOrEmpty(id)) d.CoveredLegIds.Add(id);
            foreach (string id in dn.GetValues("uncovered"))
                if (!string.IsNullOrEmpty(id) && !d.CoveredLegIds.Contains(id)) d.UncoveredLegIds.Add(id);
            foreach (ConfigNode cn in dn.GetNodes(CapturedNodeName))
            {
                string leg = cn.GetValue("leg");
                string captured = cn.GetValue("name");
                if (!string.IsNullOrEmpty(leg) && !string.IsNullOrEmpty(captured))
                    d.CapturedNames[leg] = captured;
            }
            string rawSource = dn.GetValue("source");
            if (rawSource != null && Enum.TryParse(rawSource, false, out VesselNameSource source)
                && Enum.IsDefined(typeof(VesselNameSource), source))
                d.Source = source;
            else
                d.Source = VesselNameSource.ParsekRename;
            string rawUt = dn.GetValue("ut");
            if (rawUt != null && double.TryParse(rawUt, NumberStyles.Float, ic, out double ut))
                d.DecidedUT = ut;
            // The additive TYPE child (ruling 11): absent = no chosen type.
            d.TypeRow = DecodeTypeRow(dn.GetNode(TypeNodeName), seq);
            if (typeOnly && d.TypeRow == null)
            {
                skipped++;
                ParsekLog.Warn(Tag, "Load: skipped " + nodeName + " seq=" + seq.ToString(ic) +
                    " with no readable TYPE row");
                return null;
            }
            return d;
        }

        // Highest seq first, so a guid's first claimer always outranks a later one, which is
        // folded into it with a Warn (the same rule as a conflict found at resolution).
        private static void InstallLoadedDecisions(List<VesselNameDecision> loaded)
        {
            loaded.Sort((a, b) => b.Seq.CompareTo(a.Seq));
            foreach (VesselNameDecision d in loaded)
            {
                VesselNameDecision claimer = null;
                foreach (string g in d.Guids)
                    if (byGuid.TryGetValue(g, out claimer)) break;
                if (claimer == null)
                {
                    decisions.Add(d);
                    foreach (string g in d.Guids) byGuid[g] = d;
                    continue;
                }
                ParsekLog.Warn(Tag, "Load: a guid is claimed by two decisions; keeping seq=" +
                    claimer.Seq.ToString(CultureInfo.InvariantCulture) + " '" + claimer.Name +
                    "', folding seq=" + d.Seq.ToString(CultureInfo.InvariantCulture) + " '" + d.Name + "'");
                decisions.Add(d);
                FoldInto(claimer, d);
            }
            decisions.Sort((a, b) => a.Seq.CompareTo(b.Seq));
        }

        private static void ClearState()
        {
            decisions.Clear();
            byGuid.Clear();
            nextSeq = 1;
            lastAppliedStateVersion = int.MinValue;
            lastLiveTreeSignature = 0;
            nextLiveTreeCheckRealtime = 0f;
            ClearLinkState();
            ClearRevertUndoState(resetEpoch: false);
            ClearTypeCacheState();
        }

        /// <summary>Test seam: an empty store and no providers.</summary>
        internal static void ResetForTesting()
        {
            ClearState();
            ClearRevertUndoState(resetEpoch: true);
            Version++;
            TreesProviderForTesting = null;
            LooseRecordingsProviderForTesting = null;
            NowUtProviderForTesting = null;
            VesselNameLiveSync.ResetForTesting();
        }
    }
}
