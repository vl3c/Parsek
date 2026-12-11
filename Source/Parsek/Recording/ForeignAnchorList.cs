using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One live vessel outside the recording's tree that the active recorder anchored a
    /// Relative section to (another mission's station). A foreign-anchored section names the
    /// vessel by pid only (<see cref="ForeignAnchorSection.IsForeignAnchored"/>); this record
    /// carries the launch guid that turns that pid into an identity, because
    /// <c>persistentId</c> is craft-baked and a pid alone is never proof of the same vessel.
    /// </summary>
    internal struct ForeignAnchorRecord
    {
        public uint Pid;
        public string Guid;
        public string Name;
        public double FirstUT;
    }

    /// <summary>
    /// The optional <c>FOREIGN_ANCHOR</c> child nodes of a recording's metadata node
    /// (<c>pid</c>, <c>guid</c>, <c>name</c>, <c>firstUT</c>), one per foreign anchor the
    /// recording's sections name. Additive under design-save-format-policy.md: absent nodes
    /// mean no foreign anchor, an empty list writes no node, so a recording without one stays
    /// byte-identical. Pure helpers plus the codec; the recorder adds entries, the optimizer
    /// partitions them on a split and unions them on a merge.
    /// </summary>
    internal static class ForeignAnchorList
    {
        internal const string NodeName = "FOREIGN_ANCHOR";

        /// <summary>
        /// Adds an entry for the vessel unless one with the same pid and a guid that does not
        /// conclusively differ is already there (a known guid then fills an unknown one).
        /// Returns true when the list changed.
        /// </summary>
        internal static bool AddOrKeep(
            ref List<ForeignAnchorRecord> entries, uint pid, string guid, string name, double ut)
        {
            if (pid == 0u)
                return false;
            string normalized = VesselLaunchIdentity.NormalizeGuid(guid);
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    ForeignAnchorRecord existing = entries[i];
                    if (existing.Pid != pid)
                        continue;
                    if (VesselLaunchIdentity.GuidsConclusivelyDiffer(existing.Guid, normalized))
                        continue;
                    if (existing.Guid == null && normalized != null)
                    {
                        existing.Guid = normalized;
                        entries[i] = existing;
                        return true;
                    }
                    return false;
                }
            }
            if (entries == null)
                entries = new List<ForeignAnchorRecord>();
            entries.Add(new ForeignAnchorRecord
            {
                Pid = pid,
                Guid = normalized,
                Name = name,
                FirstUT = ut
            });
            return true;
        }

        /// <summary>
        /// The entry a foreign-anchored section that starts at <paramref name="sectionStartUT"/>
        /// names by <paramref name="pid"/>: of the entries with that pid, the one with the
        /// latest first use at or before the section start, else the earliest one. False when
        /// the recording carries no entry for the pid.
        /// </summary>
        internal static bool TryFind(
            List<ForeignAnchorRecord> entries, uint pid, double sectionStartUT,
            out ForeignAnchorRecord found)
        {
            found = default(ForeignAnchorRecord);
            if (entries == null || pid == 0u)
                return false;
            bool haveAtOrBefore = false;
            bool haveAny = false;
            ForeignAnchorRecord earliest = default(ForeignAnchorRecord);
            for (int i = 0; i < entries.Count; i++)
            {
                ForeignAnchorRecord entry = entries[i];
                if (entry.Pid != pid)
                    continue;
                if (!haveAny || entry.FirstUT < earliest.FirstUT)
                    earliest = entry;
                haveAny = true;
                if (entry.FirstUT <= sectionStartUT + 1e-6
                    && (!haveAtOrBefore || entry.FirstUT > found.FirstUT))
                {
                    found = entry;
                    haveAtOrBefore = true;
                }
            }
            if (!haveAtOrBefore && haveAny)
                found = earliest;
            return haveAny;
        }

        /// <summary>The guid of <see cref="TryFind"/>'s entry, or null.</summary>
        internal static string FindGuid(List<ForeignAnchorRecord> entries, uint pid, double sectionStartUT)
        {
            return TryFind(entries, pid, sectionStartUT, out ForeignAnchorRecord found)
                ? found.Guid
                : null;
        }

        /// <summary>
        /// True when the two lists name the same set of (pid, guid) identities, order and
        /// name / first use ignored; null and empty are the same set.
        /// </summary>
        internal static bool SetsEqual(List<ForeignAnchorRecord> a, List<ForeignAnchorRecord> b)
        {
            HashSet<string> keysA = BuildKeySet(a);
            HashSet<string> keysB = BuildKeySet(b);
            return keysA.SetEquals(keysB);
        }

        private static HashSet<string> BuildKeySet(List<ForeignAnchorRecord> entries)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (entries == null)
                return keys;
            for (int i = 0; i < entries.Count; i++)
            {
                string guid = VesselLaunchIdentity.NormalizeGuid(entries[i].Guid) ?? "";
                keys.Add(entries[i].Pid.ToString(CultureInfo.InvariantCulture)
                    + "|" + guid.ToLowerInvariant());
            }
            return keys;
        }

        /// <summary>
        /// The entries whose pid a foreign-anchored section of <paramref name="sections"/>
        /// names, in their original order; null when none does. A split hands each half the
        /// entries its own sections use.
        /// </summary>
        internal static List<ForeignAnchorRecord> RetainReferencedBy(
            List<ForeignAnchorRecord> entries, List<TrackSection> sections, uint loopAnchorVesselId)
        {
            if (entries == null || entries.Count == 0 || sections == null || sections.Count == 0)
                return null;
            var pids = new HashSet<uint>();
            for (int i = 0; i < sections.Count; i++)
            {
                if (ForeignAnchorSection.IsForeignAnchored(sections[i], loopAnchorVesselId))
                    pids.Add(sections[i].anchorVesselId);
            }
            if (pids.Count == 0)
                return null;
            List<ForeignAnchorRecord> kept = null;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!pids.Contains(entries[i].Pid))
                    continue;
                if (kept == null)
                    kept = new List<ForeignAnchorRecord>();
                kept.Add(entries[i]);
            }
            return kept;
        }

        /// <summary>
        /// <paramref name="target"/> followed by every entry of <paramref name="absorbed"/>
        /// it does not already name (same pid, guids not conclusively different); null when
        /// both are empty. Neither input is changed.
        /// </summary>
        internal static List<ForeignAnchorRecord> Union(
            List<ForeignAnchorRecord> target, List<ForeignAnchorRecord> absorbed)
        {
            List<ForeignAnchorRecord> result = target != null && target.Count > 0
                ? new List<ForeignAnchorRecord>(target)
                : null;
            if (absorbed == null)
                return result;
            for (int i = 0; i < absorbed.Count; i++)
            {
                ForeignAnchorRecord entry = absorbed[i];
                AddOrKeep(ref result, entry.Pid, entry.Guid, entry.Name, entry.FirstUT);
            }
            return result;
        }

        internal static string FormatPids(List<ForeignAnchorRecord> entries)
        {
            if (entries == null || entries.Count == 0)
                return "none";
            var parts = new string[entries.Count];
            for (int i = 0; i < entries.Count; i++)
                parts[i] = entries[i].Pid.ToString(CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }

        internal static void Serialize(ConfigNode recNode, List<ForeignAnchorRecord> entries)
        {
            if (recNode == null || entries == null || entries.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < entries.Count; i++)
            {
                ForeignAnchorRecord entry = entries[i];
                if (entry.Pid == 0u)
                    continue;
                ConfigNode node = recNode.AddNode(NodeName);
                node.AddValue("pid", entry.Pid.ToString(ic));
                if (!string.IsNullOrEmpty(entry.Guid))
                    node.AddValue("guid", entry.Guid);
                if (!string.IsNullOrEmpty(entry.Name))
                    node.AddValue("name", entry.Name);
                node.AddValue("firstUT", entry.FirstUT.ToString("R", ic));
            }
        }

        /// <summary>
        /// Reads the entries back, or null when no readable node is present. A node with no
        /// parseable non-zero pid is skipped; one Warn per recording names the count.
        /// </summary>
        internal static List<ForeignAnchorRecord> Deserialize(ConfigNode recNode, string recordingId)
        {
            if (recNode == null)
                return null;
            ConfigNode[] nodes = recNode.GetNodes(NodeName);
            if (nodes == null || nodes.Length == 0)
                return null;
            var ic = CultureInfo.InvariantCulture;
            List<ForeignAnchorRecord> result = null;
            int skipped = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                ConfigNode node = nodes[i];
                if (!uint.TryParse(node.GetValue("pid"), NumberStyles.Integer, ic, out uint pid)
                    || pid == 0u)
                {
                    skipped++;
                    continue;
                }
                double firstUT = 0.0;
                string firstUTText = node.GetValue("firstUT");
                if (firstUTText != null
                    && !double.TryParse(firstUTText, NumberStyles.Float, ic, out firstUT))
                    firstUT = 0.0;
                if (result == null)
                    result = new List<ForeignAnchorRecord>();
                string guid = node.GetValue("guid");
                result.Add(new ForeignAnchorRecord
                {
                    Pid = pid,
                    Guid = string.IsNullOrEmpty(guid) ? null : guid,
                    Name = node.GetValue("name"),
                    FirstUT = firstUT
                });
            }
            if (skipped > 0)
            {
                ParsekLog.Warn("RecordingTree",
                    $"LoadRecordingFrom: recording {recordingId ?? "<no-id>"} has {skipped.ToString(ic)} " +
                    $"unreadable {NodeName} node(s) (no non-zero pid); skipped");
            }
            return result;
        }
    }
}
