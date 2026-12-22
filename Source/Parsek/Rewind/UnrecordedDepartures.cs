using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// When vessels no Parsek recording covers left the world (todo
    /// REWIND-RESTORED-WORLD-PHASE-3 part B, the mirror of the copy pass): the player recovered
    /// or terminated one, or it was destroyed. Keyed by persistent id and launch guid. A later
    /// rewind, Re-Fly start or Discard Re-fly whose restored world still holds such a vessel
    /// removes it when it left at or before the landing UT, and holds it until its departure
    /// when it left after (<see cref="UnrecordedWorldVessels.ClassifyRestoredVesselDeparture"/>),
    /// so a recovery is never paid twice. Saved in the PARSEK node
    /// (<see cref="NodeName"/>, <see cref="LoadStateCategory.UnrecordedDepartures"/>).
    /// </summary>
    internal static class UnrecordedDepartures
    {
        internal const string Tag = "RestoredWorld";
        internal const string NodeName = "UNRECORDED_DEPARTURES";
        internal const string EntryNodeName = "DEPARTURE";

        internal const string KindRecovered = "recovered";
        internal const string KindTerminated = "terminated";
        internal const string KindDestroyed = "destroyed";

        /// <summary>A recovery or termination fires a destroy event too; within this many
        /// seconds the two collapse into one departure.</summary>
        internal const double DuplicateWindowSeconds = 5.0;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>One departure.</summary>
        internal sealed class Entry
        {
            internal uint Pid;
            /// <summary>Normalized "N" launch guid.</summary>
            internal string Guid;
            internal string Name;
            internal double UT;
            internal string Kind;
        }

        /// <summary>
        /// A vessel a dock absorbed (todo REWIND-RESTORED-WORLD-PHASE-3 part B), keyed by its own
        /// identity and its root part flightID. It leaves the world with whatever vessel holds
        /// that root part when that vessel departs: the departure decides membership from its
        /// own parts (<see cref="SelectAbsorbedLeaving"/>), so a load back to before the dock, an
        /// undock, a decouple or a later dock needs no bookkeeping here.
        /// </summary>
        internal sealed class Absorption
        {
            internal uint Pid;
            /// <summary>Normalized "N" launch guid of the absorbed vessel.</summary>
            internal string Guid;
            internal string Name;
            /// <summary>The absorbed vessel's type name (its departure is judged by it).</summary>
            internal string TypeName;
            /// <summary>The absorbed vessel's root part flightID at the dock.</summary>
            internal uint RootPartUId;
        }

        internal const string AbsorptionNodeName = "ABSORBED";

        private static readonly List<Entry> entries = new List<Entry>();
        private static readonly List<Absorption> absorptions = new List<Absorption>();

        internal static IReadOnlyList<Entry> Entries => entries;

        internal static IReadOnlyList<Absorption> Absorptions => absorptions;

        internal static int Count => entries.Count;

        // The set at the last flight entry (Revert-to-Launch target) and at the last fresh
        // launch (Revert-to-editor target), as ParsekScenario remembers the ledger's rows: a
        // stock revert goes back to exactly the departures its target held (owner ruling O2).
        private static Snapshot flightEntrySnapshot;
        private static Snapshot prelaunchSnapshot;

        private sealed class Snapshot
        {
            internal List<Entry> Entries;
            internal List<Absorption> Absorptions;
        }

        internal static void ResetForTesting()
        {
            entries.Clear();
            absorptions.Clear();
            flightEntrySnapshot = null;
            prelaunchSnapshot = null;
        }

        internal static bool HasFlightEntrySnapshotForTesting => flightEntrySnapshot != null;

        private static List<Entry> CopyOf(IList<Entry> list)
        {
            var copy = new List<Entry>(list != null ? list.Count : 0);
            for (int i = 0; list != null && i < list.Count; i++)
            {
                Entry e = list[i];
                if (e != null)
                    copy.Add(new Entry { Pid = e.Pid, Guid = e.Guid, Name = e.Name, UT = e.UT, Kind = e.Kind });
            }
            return copy;
        }

        private static List<Absorption> CopyOf(IList<Absorption> list)
        {
            var copy = new List<Absorption>(list != null ? list.Count : 0);
            for (int i = 0; list != null && i < list.Count; i++)
            {
                Absorption a = list[i];
                if (a != null)
                    copy.Add(new Absorption
                    {
                        Pid = a.Pid, Guid = a.Guid, Name = a.Name, TypeName = a.TypeName, RootPartUId = a.RootPartUId,
                    });
            }
            return copy;
        }

        private static Snapshot TakeSnapshot()
            => new Snapshot { Entries = CopyOf(entries), Absorptions = CopyOf(absorptions) };

        /// <summary>
        /// Remembers the set at a flight entry (called with the ledger's flight entry): the
        /// Revert-to-Launch target, and at a fresh launch the Revert-to-editor target too.
        /// </summary>
        internal static void RememberFlightEntry(bool freshLaunch, string reason)
        {
            flightEntrySnapshot = TakeSnapshot();
            if (freshLaunch)
                prelaunchSnapshot = TakeSnapshot();
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Unrecorded departures at the flight entry remembered ({0}): departures={1} absorptions={2} freshLaunch={3}",
                reason ?? "unspecified", entries.Count, absorptions.Count, freshLaunch));
        }

        /// <summary>
        /// A stock revert: the set goes back to what its target held (the departures the
        /// reverted flight noted are dropped, one it upgraded reads as before, every older one
        /// stays whatever its UT). With no remembered target (never in normal play) it falls back
        /// to <see cref="DropAfter"/> at <paramref name="loadedWorldUT"/>, with a Warn. Returns
        /// how many departures were dropped.
        /// </summary>
        internal static int RevertToFlightEntry(bool prelaunch, double loadedWorldUT, string reason)
        {
            Snapshot target = prelaunch ? prelaunchSnapshot : flightEntrySnapshot;
            if (target == null)
            {
                if (entries.Count > 0)
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Unrecorded departures ({0}): no revert-target set remembered ({1}); dropping the ones "
                        + "after the loaded UT instead", reason ?? "unspecified", prelaunch ? "prelaunch" : "launch"));
                return DropAfter(loadedWorldUT, reason);
            }
            int before = entries.Count;
            entries.Clear();
            entries.AddRange(CopyOf(target.Entries));
            absorptions.Clear();
            absorptions.AddRange(CopyOf(target.Absorptions));
            int dropped = Math.Max(0, before - entries.Count);
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Unrecorded departures reverted to the {0} target ({1}): before={2} after={3} dropped={4} absorptions={5}",
                prelaunch ? "prelaunch" : "launch", reason ?? "unspecified", before, entries.Count, dropped,
                absorptions.Count));
            return dropped;
        }

        /// <summary>
        /// Pure: does a vessel leaving the world count as an unrecorded departure? Not a ghost
        /// map vessel or the camera drone, not while a rewind strips its world, not Parsek's own
        /// removal, not debris or a flag (debris follows its recorded parent, flags have their
        /// own tombstones; a kerbal on EVA leaves by boarding and a dropped part by a pick-up,
        /// neither a departure), not a vessel a recording covers (the ledger owns those), and only
        /// with a positive identity (pid and launch guid).
        /// </summary>
        internal static bool ShouldRecord(
            uint pid, string guid, string vesselTypeName, bool isGhostOrDrone, bool rewinding,
            bool parsekRemoving, bool recorded)
            => SkipReason(pid, guid, vesselTypeName, isGhostOrDrone, rewinding, parsekRemoving, recorded) == null;

        /// <summary>
        /// Pure: why <see cref="ShouldRecord"/> refuses a departure (a short log reason), or null
        /// when it counts.
        /// </summary>
        internal static string SkipReason(
            uint pid, string guid, string vesselTypeName, bool isGhostOrDrone, bool rewinding,
            bool parsekRemoving, bool recorded)
        {
            if (pid == 0u)
                return "no-persistent-id";
            if (VesselLaunchIdentity.NormalizeGuid(guid) == null)
                return "no-launch-guid";
            if (isGhostOrDrone)
                return "ghost-or-drone";
            if (rewinding)
                return "rewinding";
            if (parsekRemoving)
                return "parsek-removal";
            if (recorded)
                return "recorded";
            if (string.Equals(vesselTypeName, "Debris", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "Flag", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "EVA", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "DroppedPart", StringComparison.Ordinal))
                return "type-" + vesselTypeName;
            return null;
        }

        /// <summary>
        /// Records a departure. A second report of the same vessel within
        /// <see cref="DuplicateWindowSeconds"/> collapses into the first; a recovery or
        /// termination wins over a destroy. A non-finite UT or a missing identity is ignored.
        /// Returns true when the set changed.
        /// </summary>
        internal static bool Record(Entry e)
        {
            if (e == null || e.Pid == 0u || double.IsNaN(e.UT) || double.IsInfinity(e.UT))
                return false;
            e.Guid = VesselLaunchIdentity.NormalizeGuid(e.Guid);
            if (e.Guid == null)
                return false;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry x = entries[i];
                if (x.Pid != e.Pid || !string.Equals(x.Guid, e.Guid, StringComparison.Ordinal)
                    || Math.Abs(x.UT - e.UT) > DuplicateWindowSeconds)
                    continue;
                if (string.Equals(x.Kind, KindDestroyed, StringComparison.Ordinal)
                    && !string.Equals(e.Kind, KindDestroyed, StringComparison.Ordinal))
                {
                    x.Kind = e.Kind;
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "Unrecorded departure pid={0} guid={1} ('{2}') now reads {3}", x.Pid, x.Guid, x.Name ?? "", x.Kind));
                    return true;
                }
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Unrecorded departure pid={0} guid={1} already recorded ({2}); {3} report ignored",
                    x.Pid, x.Guid, x.Kind, e.Kind ?? "?"));
                return false;
            }
            entries.Add(e);
            ParsekLog.Info(Tag, string.Format(ic,
                "Unrecorded vessel left the world: pid={0} guid={1} ('{2}') {3} at ut={4}; a rewind to before "
                + "then holds it until then, a rewind to after removes it (departures={5})",
                e.Pid, e.Guid, e.Name ?? "", e.Kind ?? "?", e.UT.ToString("F1", ic), entries.Count));
            return true;
        }

        /// <summary>
        /// A dock absorbed <paramref name="a"/> into the vessel <paramref name="intoPid"/>. A row
        /// already naming the absorbed vessel is replaced. Needs its identity (pid and launch
        /// guid) and its root part flightID. Returns true when the set changed.
        /// </summary>
        internal static bool RecordAbsorption(Absorption a, uint intoPid)
        {
            if (a == null)
                return false;
            a.Guid = VesselLaunchIdentity.NormalizeGuid(a.Guid);
            if (a.Pid == 0u || a.Guid == null || a.RootPartUId == 0u)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Dock absorption of pid={0} ('{1}') into pid={2} not kept: identity or root part missing "
                    + "(guid={3} rootUid={4})",
                    a.Pid, a.Name ?? "", intoPid, a.Guid ?? "<none>", a.RootPartUId));
                return false;
            }
            int replaced = absorptions.RemoveAll(x => x.Pid == a.Pid && string.Equals(x.Guid, a.Guid, StringComparison.Ordinal));
            absorptions.Add(a);
            ParsekLog.Info(Tag, string.Format(ic,
                "Dock absorbed pid={0} guid={1} ('{2}') rootUid={3} into pid={4}: it leaves the world with the vessel "
                + "holding that part (replaced={5} absorptions={6})",
                a.Pid, a.Guid, a.Name ?? "", a.RootPartUId, intoPid, replaced, absorptions.Count));
            return true;
        }

        /// <summary>
        /// Pure: the absorbed ships leaving with a departing vessel: a row whose root part is one
        /// of <paramref name="departingPartUIds"/>, that is not the departing vessel itself, and
        /// whose own identity is no vessel of the current world (<paramref name="isOwnVesselInWorld"/>:
        /// a load back to before the dock, or an undock that kept the identity, left it separate).
        /// </summary>
        internal static List<Absorption> SelectAbsorbedLeaving(
            IReadOnlyList<Absorption> rows, uint departingPid, string departingGuid,
            ICollection<uint> departingPartUIds, Func<uint, string, bool> isOwnVesselInWorld)
        {
            var result = new List<Absorption>();
            if (rows == null || departingPartUIds == null || departingPartUIds.Count == 0)
                return result;
            string dg = VesselLaunchIdentity.NormalizeGuid(departingGuid);
            for (int i = 0; i < rows.Count; i++)
            {
                Absorption a = rows[i];
                if (a == null || a.RootPartUId == 0u || !departingPartUIds.Contains(a.RootPartUId))
                    continue;
                if (a.Pid == departingPid && string.Equals(a.Guid, dg, StringComparison.Ordinal))
                    continue;
                if (isOwnVesselInWorld != null && isOwnVesselInWorld(a.Pid, a.Guid))
                {
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "Dock absorption of pid={0} ('{1}') not leaving with pid={2}: it is a vessel of its own in the world",
                        a.Pid, a.Name ?? "", departingPid));
                    continue;
                }
                result.Add(a);
            }
            return result;
        }

        /// <summary>Drops every absorption whose own departure is noted; returns how many.</summary>
        internal static int PruneDepartedAbsorptions(string reason)
        {
            int pruned = absorptions.RemoveAll(a => FindPositive(entries, a.Pid, a.Guid) != null);
            if (pruned > 0)
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Dock absorptions pruned ({0}): their ship's departure is noted: pruned={1} kept={2}",
                    reason ?? "unspecified", pruned, absorptions.Count));
            return pruned;
        }

        /// <summary>
        /// Pure: the earliest departure of the vessel with <paramref name="pid"/> and the same
        /// known launch guid (positive identity: both guids known and equal), or null.
        /// </summary>
        internal static Entry FindPositive(IReadOnlyList<Entry> list, uint pid, string guid)
        {
            string g = VesselLaunchIdentity.NormalizeGuid(guid);
            if (list == null || pid == 0u || g == null)
                return null;
            Entry best = null;
            for (int i = 0; i < list.Count; i++)
            {
                Entry e = list[i];
                if (e == null || e.Pid != pid || !string.Equals(VesselLaunchIdentity.NormalizeGuid(e.Guid), g, StringComparison.Ordinal))
                    continue;
                if (best == null || e.UT < best.UT)
                    best = e;
            }
            return best;
        }

        /// <summary>
        /// Drops every departure after <paramref name="loadedWorldUT"/> (a stock revert: the
        /// reverted flight, and with it the departure, never happened). A non-finite UT drops
        /// nothing. Returns how many were dropped.
        /// </summary>
        internal static int DropAfter(double loadedWorldUT, string reason)
        {
            if (double.IsNaN(loadedWorldUT) || double.IsInfinity(loadedWorldUT))
            {
                if (entries.Count > 0)
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Unrecorded departures not reconciled ({0}): the loaded UT is unknown, kept {1}",
                        reason ?? "unspecified", entries.Count));
                return 0;
            }
            int dropped = entries.RemoveAll(e => e.UT > loadedWorldUT);
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Unrecorded departures after the loaded UT dropped ({0}): loadedUT={1} dropped={2} kept={3}",
                reason ?? "unspecified", loadedWorldUT.ToString("R", ic), dropped, entries.Count));
            return dropped;
        }

        /// <summary>Replaces the set with a save's copy (a cold load).</summary>
        internal static void Replace(IList<Entry> next, IList<Absorption> nextAbsorptions, string reason)
        {
            int before = entries.Count;
            entries.Clear();
            absorptions.Clear();
            if (nextAbsorptions != null)
                absorptions.AddRange(nextAbsorptions);
            // The Revert-to-Launch target belongs to the flight the load leaves; the load's
            // flight entry remembers the new one. The prelaunch target survives, as stock's
            // PreLaunchState survives an F9.
            flightEntrySnapshot = null;
            if (next != null)
                entries.AddRange(next);
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Unrecorded departures replaced ({0}): before={1} after={2} absorptions={3}",
                reason ?? "unspecified", before, entries.Count, absorptions.Count));
        }

        /// <summary>
        /// Writes the set as a <see cref="NodeName"/> child (nothing when empty). Returns how many
        /// rows it wrote: departures plus absorptions.
        /// </summary>
        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            if (entries.Count == 0 && absorptions.Count == 0)
                return 0;
            ConfigNode root = parsekNode.AddNode(NodeName);
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                ConfigNode n = root.AddNode(EntryNodeName);
                n.AddValue("pid", e.Pid.ToString(ic));
                n.AddValue("guid", e.Guid ?? "");
                n.AddValue("ut", e.UT.ToString("R", ic));
                n.AddValue("kind", e.Kind ?? KindDestroyed);
                if (!string.IsNullOrEmpty(e.Name))
                    n.AddValue("name", e.Name);
            }
            for (int i = 0; i < absorptions.Count; i++)
            {
                Absorption a = absorptions[i];
                ConfigNode n = root.AddNode(AbsorptionNodeName);
                n.AddValue("pid", a.Pid.ToString(ic));
                n.AddValue("guid", a.Guid ?? "");
                n.AddValue("rootUid", a.RootPartUId.ToString(ic));
                if (!string.IsNullOrEmpty(a.TypeName))
                    n.AddValue("type", a.TypeName);
                if (!string.IsNullOrEmpty(a.Name))
                    n.AddValue("name", a.Name);
            }
            return entries.Count + absorptions.Count;
        }

        /// <summary>Reads what <see cref="SaveInto"/> wrote; skips an entry with a missing or unparsable field.</summary>
        internal static List<Entry> LoadFrom(ConfigNode parsekNode)
        {
            var result = new List<Entry>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return result;
            ConfigNode[] nodes = root.GetNodes(EntryNodeName);
            int skipped = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                ConfigNode n = nodes[i];
                uint pid;
                double ut;
                string guid = VesselLaunchIdentity.NormalizeGuid(n.GetValue("guid"));
                if (!uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out pid) || pid == 0u
                    || guid == null
                    || !double.TryParse(n.GetValue("ut"), NumberStyles.Float, ic, out ut)
                    || double.IsNaN(ut) || double.IsInfinity(ut))
                {
                    skipped++;
                    continue;
                }
                string kind = n.GetValue("kind");
                result.Add(new Entry
                {
                    Pid = pid,
                    Guid = guid,
                    UT = ut,
                    Kind = string.IsNullOrEmpty(kind) ? KindDestroyed : kind,
                    Name = n.GetValue("name"),
                });
            }
            if (skipped > 0)
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Unrecorded departures load: skipped {0} unreadable entr{1}, read {2}",
                    skipped, skipped == 1 ? "y" : "ies", result.Count));
            return result;
        }

        /// <summary>Reads the absorptions <see cref="SaveInto"/> wrote; skips a row with a missing identity.</summary>
        internal static List<Absorption> LoadAbsorptionsFrom(ConfigNode parsekNode)
        {
            var result = new List<Absorption>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return result;
            ConfigNode[] nodes = root.GetNodes(AbsorptionNodeName);
            int skipped = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                ConfigNode n = nodes[i];
                uint pid, rootUid;
                string guid = VesselLaunchIdentity.NormalizeGuid(n.GetValue("guid"));
                if (!uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out pid) || pid == 0u || guid == null
                    || !uint.TryParse(n.GetValue("rootUid"), NumberStyles.Integer, ic, out rootUid) || rootUid == 0u)
                {
                    skipped++;
                    continue;
                }
                result.Add(new Absorption
                {
                    Pid = pid, Guid = guid, RootPartUId = rootUid, TypeName = n.GetValue("type"), Name = n.GetValue("name"),
                });
            }
            if (skipped > 0)
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Unrecorded departures load: skipped {0} unreadable absorption{1}, read {2}",
                    skipped, skipped == 1 ? "" : "s", result.Count));
            return result;
        }
    }
}
