using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Committed recording trees the recording schema gate rejected on load (another recording
    /// schema generation, older or newer), kept INERT (todo GC3-SCHEMA-REJECTED-TREES-LOSE-EARNED-VALUE,
    /// owner ruling 2026-10-21 "Keep them inert, untouched").
    ///
    /// <para>This is a pass-through, not a migration. The holder keeps a deep copy of each rejected
    /// committed RECORDING_TREE node exactly as the save held it and writes it back node-verbatim on
    /// every save (each node unchanged; inert nodes follow the committed trees, so the order of the
    /// save's tree nodes can differ from the loaded save). Recording ids of inert trees are known to
    /// the ledger reconcile but neither trigger nor feed the old-save ledger migration, and their tree
    /// ids survive the route-candidate sweeps. Nothing reads, plays or interprets an inert tree beyond the keys collected here: its
    /// tree id, the <c>recordingId</c> of each RECORDING child (so the ledger reconcile, the load-time
    /// sweeps, the rewind-point reaper and the file collector treat those recordings as known), the
    /// RECORDING children's <c>recordingGroup</c> values (so the group hierarchy prune keeps their
    /// nesting) and the content-hash / rewind-save keys the file collector's own save scanner reads.
    /// Nothing writes to an inert node, so the matching Parsek build reads the save exactly as it
    /// wrote it.</para>
    ///
    /// <para>Held flights (todo LOAD-UNREADABLE-FILE-DROPS-RECORDING): an active or pending tree
    /// whose ROOT recording's file could not be read at a cold load is kept here too, its marker
    /// replaced by <see cref="HeldFlightKey"/> (<see cref="HoldFlight"/>). Unlike every other entry
    /// it leaves: <c>ParsekScenario.ReturnHeldFlights</c> commits it as its own mission on a later
    /// cold load that can read the root (<see cref="Release"/>). Rules:
    /// <c>docs/dev/design-load-restores-the-save.md</c> 4.4.</para>
    ///
    /// <para>Scope otherwise: COMMITTED trees only. A schema-rejected active (isActive) or pending (isPending) node is
    /// an uncommitted flight and stays dropped (a partly rejected one keeps the per-recording prune,
    /// <c>RecordingTree.PruneRejectedRecordingReferences</c>). A committed current-generation tree
    /// with only SOME recordings of another generation is set aside whole, like a fully rejected one
    /// (audit T6): loading its readable members would prune the rejected ones and rewrite its branch
    /// points, and the next save would then drop them for good.</para>
    ///
    /// <para>Unreadable sidecars (owner ruling 2026-12-05, which replaces ruling O3 for this case): a
    /// committed tree that passes the gate but holds a committed recording whose sidecar file is
    /// there and cannot be read (torn or zero-filled bytes, a read exception such as a lock, bytes
    /// that are not the ones the save names) is set aside here too, with a reason starting
    /// <see cref="UnreadableSidecarReasonPrefix"/>. It is not a different version: the node is the
    /// current one, so the next cold load reads it again normally and a file that has become
    /// readable restores the tree. A MISSING trajectory sidecar keeps the load's own handling (the
    /// recording loads empty with its named hashes and is retried), a failing Re-Fly provisional
    /// (<c>NotCommitted</c>) keeps the per-recording drop the load sweep expects, and so does every
    /// unreadable recording of a tree whose active or pending node the same save also
    /// holds with a readable root (a restore attempt or a resumed Re-Fly session restores against the committed original, and
    /// <see cref="AppendTo"/> would skip the inert node once the clone commits under its id;
    /// <c>ParsekScenario.ResolveUnreadableSidecarSetAside</c>).</para>
    ///
    /// <para>Lifetime: the same as the committed trees. <c>ParsekScenario.LoadRecordingTrees</c>
    /// replaces the holder (it is where the committed trees are cleared and reloaded); the cold-load
    /// session reset clears it; every other load keeps it, as it keeps the committed trees.</para>
    /// </summary>
    internal static class InertRecordingTrees
    {
        internal const string Tag = "InertTrees";

        /// <summary>
        /// Prefix of the reason of a tree set aside because a committed recording's sidecar could
        /// not be read (the first failure reason follows), as opposed to a schema rejection.
        /// </summary>
        internal const string UnreadableSidecarReasonPrefix = "sidecar-unreadable-";

        /// <summary>Pure: true for a reason <see cref="UnreadableSidecarReasonPrefix"/> starts.</summary>
        internal static bool IsUnreadableSidecarReason(string reason)
        {
            return reason != null
                && reason.StartsWith(UnreadableSidecarReasonPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// The tree-node key that marks a held flight: <c>active</c> or <c>pending</c>, the marker
        /// the node had when its root could not be read. Additive: a build that does not know it
        /// reads the node as a committed tree.
        /// </summary>
        internal const string HeldFlightKey = "heldFlight";
        internal const string HeldActiveKind = "active";
        internal const string HeldPendingKind = "pending";

        /// <summary>Prefix of the reason of a held flight's entry.</summary>
        internal const string HeldFlightReasonPrefix = "held-flight-";

        /// <summary>Pure: true for a RECORDING_TREE node that carries <see cref="HeldFlightKey"/>.</summary>
        internal static bool IsHeldFlightNode(ConfigNode treeNode)
        {
            return treeNode != null && !string.IsNullOrEmpty(treeNode.GetValue(HeldFlightKey));
        }

        /// <summary>Tree ids listed in the load summary line before "and N more".</summary>
        private const int MaxListedTrees = 20;

        internal sealed class Entry
        {
            public string TreeId;
            public string TreeName;
            /// <summary>Why the gate rejected it: <c>tree-&lt;reason&gt;</c> or <c>recordings-&lt;reason&gt;</c>.</summary>
            public string Reason;
            /// <summary>The generation the node carries, as written (diagnostics only).</summary>
            public string Generation;
            /// <summary>Deep copy of the node as loaded; never mutated, copied again on every write.</summary>
            public ConfigNode Node;
            public List<string> RecordingIds = new List<string>();
            public List<string> GroupNames = new List<string>();
            /// <summary><see cref="HeldActiveKind"/> / <see cref="HeldPendingKind"/> for a held
            /// flight, null for every other entry.</summary>
            public string HeldFlightKind;
            /// <summary>The flight was held by this very load, so this load does not return it.</summary>
            public bool HeldThisLoad;
        }

        // The save-scoped state: the held trees and their notice latch. Every reset (the Cold
        // reset, BeginLoad, the test reset) replaces the whole object, so a field added here is
        // forgotten with the rest.
        private sealed class ColdResetState
        {
            internal readonly List<Entry> Entries = new List<Entry>();
            internal readonly HashSet<string> RecordingIds = new HashSet<string>(StringComparer.Ordinal);
            internal readonly HashSet<string> TreeIds = new HashSet<string>(StringComparer.Ordinal);
            internal bool LoadNoticeTaken;
        }

        private static ColdResetState state = new ColdResetState();

        private static List<Entry> entries => state.Entries;
        private static HashSet<string> recordingIds => state.RecordingIds;
        private static HashSet<string> treeIds => state.TreeIds;

        private static bool loadNoticeTaken
        {
            get => state.LoadNoticeTaken;
            set => state.LoadNoticeTaken = value;
        }

        internal static int Count => entries.Count;

        internal static IReadOnlyList<Entry> Entries => entries;

        internal static bool ContainsRecordingId(string recordingId)
        {
            return !string.IsNullOrEmpty(recordingId) && recordingIds.Contains(recordingId);
        }

        internal static bool ContainsTreeId(string treeId)
        {
            return !string.IsNullOrEmpty(treeId) && treeIds.Contains(treeId);
        }

        /// <summary>
        /// True when a committed tree with this id was set aside because its sidecar could not be
        /// read (the committed original of a parked copy the same save holds).
        /// </summary>
        internal static bool HoldsUnreadableCommittedTree(string treeId)
        {
            if (!ContainsTreeId(treeId))
                return false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (IsUnreadableSidecarReason(entries[i].Reason)
                    && string.Equals(entries[i].TreeId, treeId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- held flights

        /// <summary>
        /// Holds the flight of an active / pending tree node whose root could not be read: a copy
        /// of the node with its <c>isActive</c> / <c>isPending</c> marker replaced by
        /// <see cref="HeldFlightKey"/>, everything else as the save held it, plus
        /// <paramref name="shipEnds"/> (or null): the ships of the flight at that save, which its
        /// return reads. A build that does not know that child ignores it.
        /// </summary>
        internal static Entry HoldFlight(ConfigNode treeNode, string kind, string reason, ConfigNode shipEnds = null)
        {
            if (treeNode == null)
                return null;
            ConfigNode held = treeNode.CreateCopy();
            held.RemoveValues("isActive");
            held.RemoveValues("isPending");
            held.RemoveValues(HeldFlightKey);
            held.AddValue(HeldFlightKey, kind);
            if (shipEnds != null)
                held.AddNode(shipEnds);
            Entry entry = SetAside(held, HeldFlightReasonPrefix + (reason ?? "unknown"));
            entry.HeldThisLoad = true;
            return entry;
        }

        /// <summary>
        /// Takes a held flight out of the holder (its return is committing it) and rebuilds the
        /// known-id sets from the entries left.
        /// </summary>
        internal static bool Release(Entry entry)
        {
            if (entry == null || !entries.Remove(entry))
                return false;
            RebuildIds();
            return true;
        }

        /// <summary>Puts an entry <see cref="Release"/> took out back (its commit did not happen).</summary>
        internal static void PutBack(Entry entry)
        {
            if (entry == null || entries.Contains(entry))
                return;
            entries.Add(entry);
            RebuildIds();
        }

        private static void RebuildIds()
        {
            treeIds.Clear();
            recordingIds.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrEmpty(entries[i].TreeId))
                    treeIds.Add(entries[i].TreeId);
                for (int r = 0; r < entries[i].RecordingIds.Count; r++)
                    recordingIds.Add(entries[i].RecordingIds[r]);
            }
        }

        // ---------------------------------------------------------------- classification

        /// <summary>
        /// Pure: why the recording schema gate rejected <paramref name="treeNode"/> as a whole, or
        /// null when it did not. Two shapes count: the tree-level gate in
        /// <see cref="RecordingTree.Load"/> (the tree's <c>recordingSchemaGeneration</c> is not the
        /// current one; reason <c>tree-generation-older|newer|missing</c>; or its
        /// <c>treeFormatVersion</c> is newer than this build's, reason <c>tree-format-newer</c>, see
        /// <see cref="RecordingTree.TreeFormatRejectReason"/>), and a tree whose
        /// recordings the per-recording gate rejected so that nothing loaded (every recording, or
        /// the root and with it the whole tree; reason <c>recordings-&lt;first reason&gt;</c>).
        /// The per-recording gate is the schema stamps plus
        /// <see cref="RecordingTreeRecordCodec.ClassifyUnreadableRecordingNode"/> (no id, an
        /// unknown merge state).
        /// <paramref name="loaded"/> is what <see cref="RecordingTree.Load"/> returned for the node;
        /// when null, only the node is read and "nothing loaded" means every RECORDING child failed
        /// the gate. A tree with no recordings at all, or with at least one loaded recording, is
        /// not rejected.
        /// </summary>
        internal static string ClassifySchemaRejection(ConfigNode treeNode, RecordingTree loaded)
        {
            if (treeNode == null)
                return null;

            var ic = CultureInfo.InvariantCulture;
            int treeGeneration;
            if (!int.TryParse(treeNode.GetValue("recordingSchemaGeneration"), NumberStyles.Integer, ic,
                    out treeGeneration))
                treeGeneration = 0;
            if (!RecordingStore.IsRecordingSchemaCompatible(
                    RecordingStore.CurrentRecordingFormatVersion, treeGeneration, out string treeReason))
                return "tree-" + (treeReason ?? "generation-mismatch");

            string treeFormatReason = RecordingTree.TreeFormatRejectReason(
                SaveFormat.ParseStored(treeNode.GetValue("treeFormatVersion")), out _);
            if (treeFormatReason != null)
                return treeFormatReason;

            int recordingCount = CountRejectedRecordings(treeNode, out int rejected, out string firstReason);
            if (rejected == 0)
                return null;

            bool nothingLoaded = loaded != null
                ? loaded.Recordings == null || loaded.Recordings.Count == 0
                : rejected == recordingCount;
            return nothingLoaded ? "recordings-" + firstReason : null;
        }

        /// <summary>
        /// Pure: why a COMMITTED tree node must be kept inert, or null when it loads normally. Every
        /// reason <see cref="ClassifySchemaRejection"/> gives, plus a tree that loaded but had at
        /// least one recording rejected by the per-recording gate (reason
        /// <c>some-recordings-&lt;first reason&gt;</c>, audit T6): its rejected members pass through
        /// with the rest of the node instead of being pruned and lost on the next save.
        /// </summary>
        internal static string ClassifyCommittedTreeSchemaRejection(ConfigNode treeNode, RecordingTree loaded)
        {
            string whole = ClassifySchemaRejection(treeNode, loaded);
            if (whole != null)
                return whole;
            if (treeNode == null)
                return null;
            CountRejectedRecordings(treeNode, out int rejected, out string firstReason);
            return rejected > 0 ? "some-recordings-" + firstReason : null;
        }

        /// <summary>
        /// Counts the RECORDING children of <paramref name="treeNode"/> the per-recording gate
        /// rejects: the schema stamps (format version and generation, read as
        /// <c>RecordingTree.Load</c> reads them), then
        /// <see cref="RecordingTreeRecordCodec.ClassifyUnreadableRecordingNode"/>.
        /// Returns the number of RECORDING children.
        /// </summary>
        private static int CountRejectedRecordings(ConfigNode treeNode, out int rejected, out string firstReason)
        {
            var ic = CultureInfo.InvariantCulture;
            ConfigNode[] recNodes = treeNode.GetNodes("RECORDING");
            rejected = 0;
            firstReason = null;
            for (int i = 0; i < recNodes.Length; i++)
            {
                int format;
                if (!int.TryParse(recNodes[i].GetValue("recordingFormatVersion"), NumberStyles.Integer, ic,
                        out format))
                    format = 0;
                int generation;
                if (!int.TryParse(recNodes[i].GetValue("recordingSchemaGeneration"), NumberStyles.Integer, ic,
                        out generation))
                    generation = 0;
                string reason;
                if (!RecordingStore.IsRecordingSchemaCompatible(format, generation, out reason))
                    reason = reason ?? "schema-mismatch";
                else
                    reason = RecordingTreeRecordCodec.ClassifyUnreadableRecordingNode(recNodes[i]);
                if (reason != null)
                {
                    rejected++;
                    if (firstReason == null)
                        firstReason = reason;
                }
            }
            return recNodes.Length;
        }

        // ---------------------------------------------------------------- load

        /// <summary>
        /// Called by <c>ParsekScenario.LoadRecordingTrees</c> before it reads the save's trees: the
        /// holder is replaced, never appended to.
        /// </summary>
        internal static void BeginLoad()
        {
            int previous = entries.Count;
            Clear();
            if (previous > 0)
                ParsekLog.Verbose(Tag,
                    $"BeginLoad: dropped {previous.ToString(CultureInfo.InvariantCulture)} inert tree(s) " +
                    "of the previous load; the trees being loaded replace them");
        }

        /// <summary>
        /// Keeps a deep copy of a rejected committed tree node and collects its tree id, recording
        /// ids and group names. Returns the entry (null for a null node).
        /// </summary>
        internal static Entry SetAside(ConfigNode treeNode, string reason)
        {
            if (treeNode == null)
                return null;

            var entry = new Entry
            {
                TreeId = treeNode.GetValue("id") ?? "",
                TreeName = treeNode.GetValue("treeName") ?? "",
                Reason = reason ?? "unknown",
                Generation = treeNode.GetValue("recordingSchemaGeneration") ?? "(missing)",
                Node = treeNode.CreateCopy(),
                HeldFlightKind = IsHeldFlightNode(treeNode) ? treeNode.GetValue(HeldFlightKey) : null,
            };

            ConfigNode[] recNodes = treeNode.GetNodes("RECORDING");
            var generations = new List<string>();
            for (int i = 0; i < recNodes.Length; i++)
            {
                string id = recNodes[i].GetValue("recordingId");
                if (!string.IsNullOrEmpty(id) && !entry.RecordingIds.Contains(id))
                    entry.RecordingIds.Add(id);
                string[] groups = recNodes[i].GetValues("recordingGroup");
                for (int g = 0; g < groups.Length; g++)
                {
                    if (!string.IsNullOrEmpty(groups[g]) && !entry.GroupNames.Contains(groups[g]))
                        entry.GroupNames.Add(groups[g]);
                }
                string generation = recNodes[i].GetValue("recordingSchemaGeneration") ?? "(missing)";
                if (!generations.Contains(generation))
                    generations.Add(generation);
            }
            // For a tree whose recordings were rejected, the recordings' generations are the news.
            if ((entry.Reason.StartsWith("recordings-", StringComparison.Ordinal)
                    || entry.Reason.StartsWith("some-recordings-", StringComparison.Ordinal))
                && generations.Count > 0)
                entry.Generation = string.Join("/", generations.ToArray());

            entries.Add(entry);
            if (!string.IsNullOrEmpty(entry.TreeId))
                treeIds.Add(entry.TreeId);
            for (int i = 0; i < entry.RecordingIds.Count; i++)
                recordingIds.Add(entry.RecordingIds[i]);

            if (entries.Count <= MaxListedTrees)
                ParsekLog.Verbose(Tag,
                    $"Set aside inert tree id={entry.TreeId} name='{entry.TreeName}' reason={entry.Reason} " +
                    $"generation={entry.Generation} recordings={entry.RecordingIds.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"groups={entry.GroupNames.Count.ToString(CultureInfo.InvariantCulture)}: node kept verbatim, " +
                    "recording ids counted as known");
            return entry;
        }

        /// <summary>
        /// Called by <c>LoadRecordingTrees</c> for an active / pending marker node: a rejected one
        /// is an uncommitted flight and is NOT kept (its restore drops it, as before). Logs the
        /// decision so the drop is not silent. Returns the rejection reason, or null.
        /// </summary>
        internal static string NoteDroppedParkedNode(ConfigNode treeNode, string kind)
        {
            string reason = ClassifySchemaRejection(treeNode, null);
            if (reason == null)
                return null;
            ParsekLog.Warn(Tag,
                $"LoadRecordingTrees: {kind} tree node id={treeNode.GetValue("id") ?? "<none>"} " +
                $"generation={treeNode.GetValue("recordingSchemaGeneration") ?? "(missing)"} reason={reason} " +
                "is an uncommitted flight from a different Parsek version and is not kept " +
                "(only committed trees are kept inert)");
            return reason;
        }

        /// <summary>
        /// The Info lines after a load that set trees aside: one for the trees of another schema
        /// generation (count, tree ids and generations), one for the trees held back by an
        /// unreadable sidecar (count, tree ids and reasons) and one for the held flights. No line
        /// for a kind with no tree.
        /// </summary>
        internal static void LogLoadSummary()
        {
            if (entries.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            var schema = new List<Entry>();
            var unreadable = new List<Entry>();
            var flights = new List<Entry>();
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].HeldFlightKind != null)
                    flights.Add(entries[i]);
                else if (IsUnreadableSidecarReason(entries[i].Reason))
                    unreadable.Add(entries[i]);
                else
                    schema.Add(entries[i]);
            }
            if (schema.Count > 0)
            {
                ParsekLog.Info(Tag,
                    $"{schema.Count.ToString(ic)} committed tree(s) from a different recording schema generation " +
                    $"kept inert (current generation={RecordingStore.CurrentRecordingSchemaGeneration.ToString(ic)}, " +
                    $"recordings={CountRecordingIds(schema).ToString(ic)}): {DescribeEntries(schema, true)}. " +
                    "Their nodes are written back verbatim and " +
                    "their recording ids count as known; nothing plays or changes them");
            }
            if (unreadable.Count > 0)
            {
                ParsekLog.Info(Tag,
                    $"{unreadable.Count.ToString(ic)} committed tree(s) with an unreadable sidecar file kept inert " +
                    $"(recordings={CountRecordingIds(unreadable).ToString(ic)}): {DescribeEntries(unreadable, false)}. " +
                    "Their nodes are written back verbatim, their recording ids count as known, and the next " +
                    "cold load reads them again");
            }
            if (flights.Count > 0)
            {
                ParsekLog.Info(Tag,
                    $"{flights.Count.ToString(ic)} held flight(s) in this save " +
                    $"(recordings={CountRecordingIds(flights).ToString(ic)}): {DescribeEntries(flights, false)}. " +
                    "Their nodes are written back verbatim until a cold load outside flight can read their root");
            }
        }

        private static int CountRecordingIds(List<Entry> list)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                for (int r = 0; r < list[i].RecordingIds.Count; r++)
                    ids.Add(list[i].RecordingIds[r]);
            }
            return ids.Count;
        }

        private static string DescribeEntries(List<Entry> list, bool withGeneration)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            int listed = Math.Min(list.Count, MaxListedTrees);
            for (int i = 0; i < listed; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(list[i].TreeId).Append('(');
                if (withGeneration)
                    sb.Append("generation=").Append(list[i].Generation).Append(' ');
                sb.Append("reason=").Append(list[i].Reason).Append(')');
            }
            if (list.Count > listed)
                sb.Append(" and ").Append((list.Count - listed).ToString(ic)).Append(" more");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- save

        /// <summary>
        /// Re-emits every inert node verbatim (a fresh copy) into <paramref name="scenarioNode"/>,
        /// after the committed trees. A node whose id a committed tree now carries is skipped
        /// (logged): one id never appears twice in a save. Returns the number written.
        /// </summary>
        internal static int AppendTo(ConfigNode scenarioNode, IList<RecordingTree> committedTrees)
        {
            if (scenarioNode == null || entries.Count == 0)
                return 0;

            var committedIds = new HashSet<string>(StringComparer.Ordinal);
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    string id = committedTrees[i]?.Id;
                    if (!string.IsNullOrEmpty(id))
                        committedIds.Add(id);
                }
            }

            int written = 0;
            int skipped = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                if (entry?.Node == null)
                    continue;
                if (!string.IsNullOrEmpty(entry.TreeId) && committedIds.Contains(entry.TreeId))
                {
                    skipped++;
                    ParsekLog.Warn(Tag,
                        $"OnSave: skipped inert tree id={entry.TreeId} (generation={entry.Generation}): a " +
                        "committed tree with the same id is written instead");
                    continue;
                }
                scenarioNode.AddNode(entry.Node.CreateCopy());
                written++;
            }

            ParsekLog.Info(Tag,
                $"OnSave: re-emitted {written.ToString(CultureInfo.InvariantCulture)} inert RECORDING_TREE " +
                $"node(s) verbatim (skipped={skipped.ToString(CultureInfo.InvariantCulture)})");
            return written;
        }

        // ---------------------------------------------------------------- known ids

        internal static void AddRecordingIdsTo(ICollection<string> target)
        {
            if (target == null)
                return;
            foreach (string id in recordingIds)
                target.Add(id);
        }

        internal static void AddTreeIdsTo(ICollection<string> target)
        {
            if (target == null)
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                string id = entries[i]?.TreeId;
                if (!string.IsNullOrEmpty(id) && !target.Contains(id))
                    target.Add(id);
            }
        }

        internal static void AddGroupNamesTo(ICollection<string> target)
        {
            if (target == null)
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                List<string> groups = entries[i]?.GroupNames;
                if (groups == null)
                    continue;
                for (int g = 0; g < groups.Count; g++)
                {
                    if (!target.Contains(groups[g]))
                        target.Add(groups[g]);
                }
            }
        }

        /// <summary>
        /// Adds what the inert nodes keep alive under <c>Parsek/</c> to the file collector's memory
        /// reference set, with the same keys <see cref="SaveReferenceScanner"/> reads from a save
        /// file: each RECORDING's id and content hashes, and every <c>rewindSave</c> /
        /// <c>resumeRewindSave</c> value at any depth.
        /// </summary>
        internal static void AddReferencesTo(SaveReferences refs)
        {
            if (refs == null)
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i]?.Node != null)
                    AddNodeReferences(refs, entries[i].Node);
            }
        }

        private static void AddNodeReferences(SaveReferences refs, ConfigNode node)
        {
            refs.AddRewindSave(node.GetValue("rewindSave"));
            refs.AddRewindSave(node.GetValue("resumeRewindSave"));
            if (string.Equals(node.name, "RECORDING", StringComparison.Ordinal))
            {
                refs.AddRecording(
                    node.GetValue("recordingId"),
                    node.GetValue("precHash"),
                    node.GetValue("vesselHash"),
                    node.GetValue("ghostHash"));
            }
            foreach (ConfigNode child in node.GetNodes())
                AddNodeReferences(refs, child);
        }

        // ---------------------------------------------------------------- notice

        /// <summary>
        /// Pure: the one-shot screen message for a load that set trees aside, or null for none:
        /// <paramref name="count"/> of another schema generation, then
        /// <paramref name="unreadable"/> with a sidecar file that could not be read (owner,
        /// 2026-12-29). ParsekLog prefixes "[Parsek] ".
        /// </summary>
        internal static string BuildLoadNotice(int count, int unreadable = 0)
        {
            string schema = BuildSchemaNotice(count);
            string damaged = BuildUnreadableNotice(unreadable);
            if (schema == null || damaged == null)
                return schema ?? damaged;
            return schema + " " + damaged;
        }

        // "Read again when you load the save": the next cold load reads the node again
        // (LoadRecordingTrees). "Does not bring back its ships": an inert tree is no committed
        // row, so a rewind's restored-world reconcile leaves its ships out
        // (UnrecordedWorldVessels counts them as recorded, and nothing replays them).
        private static string BuildUnreadableNotice(int count)
        {
            if (count <= 0)
                return null;
            if (count == 1)
                return "1 recorded mission could not be read. It is kept and read again when you load the save; "
                    + "until then a rewind does not bring back its ships.";
            return count.ToString(CultureInfo.InvariantCulture)
                + " recorded missions could not be read. They are kept and read again when you load the save; "
                + "until then a rewind does not bring back their ships.";
        }

        private static string BuildSchemaNotice(int count)
        {
            if (count <= 0)
                return null;
            if (count == 1)
                return "1 recorded mission was made by a different Parsek version. "
                    + "It is kept unchanged in this save but not loaded.";
            return count.ToString(CultureInfo.InvariantCulture)
                + " recorded missions were made by a different Parsek version. "
                + "They are kept unchanged in this save but not loaded.";
        }

        /// <summary>
        /// The load notice for the trees the last <c>LoadRecordingTrees</c> set aside (another
        /// schema generation, or an unreadable sidecar file), at most once per load (a second
        /// call returns null), or null when none. A held flight posts no notice.
        /// </summary>
        internal static string TakeLoadNotice()
        {
            if (loadNoticeTaken)
                return null;
            int schemaCount = 0, unreadableCount = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].HeldFlightKind != null)
                    continue;
                if (IsUnreadableSidecarReason(entries[i].Reason))
                    unreadableCount++;
                else
                    schemaCount++;
            }
            string notice = BuildLoadNotice(schemaCount, unreadableCount);
            if (notice == null)
                return null;
            loadNoticeTaken = true;
            ParsekLog.Info(Tag,
                $"Load notice queued: {schemaCount.ToString(CultureInfo.InvariantCulture)} inert tree(s) of another schema, " +
                $"{unreadableCount.ToString(CultureInfo.InvariantCulture)} with an unreadable sidecar file");
            return notice;
        }

        // ---------------------------------------------------------------- reset

        /// <summary>Cold-load session reset (the save being loaded provides the inert trees).</summary>
        internal static void ResetForLoad(string reason)
        {
            int previous = entries.Count;
            Clear();
            if (previous > 0)
                ParsekLog.Verbose(Tag,
                    $"Reset ({reason ?? "<none>"}): dropped {previous.ToString(CultureInfo.InvariantCulture)} " +
                    "inert tree(s) held for the previous save");
        }

        internal static void ResetForTesting()
        {
            Clear();
        }

        private static void Clear()
        {
            state = new ColdResetState();
        }
    }
}
