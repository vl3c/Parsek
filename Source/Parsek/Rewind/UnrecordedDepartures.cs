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

        private static readonly List<Entry> entries = new List<Entry>();

        internal static IReadOnlyList<Entry> Entries => entries;

        internal static int Count => entries.Count;

        internal static void ResetForTesting()
        {
            entries.Clear();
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
        {
            if (pid == 0u || VesselLaunchIdentity.NormalizeGuid(guid) == null)
                return false;
            if (isGhostOrDrone || rewinding || parsekRemoving || recorded)
                return false;
            if (string.Equals(vesselTypeName, "Debris", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "Flag", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "EVA", StringComparison.Ordinal)
                || string.Equals(vesselTypeName, "DroppedPart", StringComparison.Ordinal))
                return false;
            return true;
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
        internal static void Replace(IList<Entry> next, string reason)
        {
            int before = entries.Count;
            entries.Clear();
            if (next != null)
                entries.AddRange(next);
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Unrecorded departures replaced ({0}): before={1} after={2}",
                reason ?? "unspecified", before, entries.Count));
        }

        /// <summary>Writes the set as a <see cref="NodeName"/> child (nothing when empty).</summary>
        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            if (entries.Count == 0)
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
            return entries.Count;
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
    }
}
