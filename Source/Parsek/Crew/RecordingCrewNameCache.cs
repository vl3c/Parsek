using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The crew names the kerbals walk reads from each recording's snapshot (the ghost visual
    /// snapshot, else the vessel snapshot, else the EVA crew name), kept from one ledger
    /// recalculation to the next. Reading them visits every value of every part of every
    /// snapshot, the largest single cost of a recalculation on a long career, and a warp or a
    /// rewatch that crosses committed rows recalculates many times over the same recordings.
    ///
    /// No version number moves when a snapshot is edited in place (crew swaps and stand-in
    /// reverse maps rewrite its crew values), so every answer is checked against the snapshot
    /// before it is given: the same snapshot node and EVA name, the same child nodes in the
    /// same order with the same names, the same number of values in each PART, and each crew
    /// value read last time still the same value object at the same place with the same text.
    /// Every crew write in Parsek removes the part's crew values and adds new ones (new value
    /// objects) or sets one (new text), so each of them fails the check and the names are
    /// read again. Keyed by recording instance through a weak table: a recording that is gone
    /// takes its entry with it.
    /// </summary>
    internal sealed class RecordingCrewNameCache
    {
        private const string CrewKey = "crew";
        private const string PartNodeName = "PART";

        private sealed class Entry
        {
            internal ConfigNode Snapshot;
            internal string EvaCrewName;
            internal ConfigNode[] Children;
            internal string[] ChildNames;
            // Per child: the PART's value count, or -1 for a child that is not a PART.
            internal int[] PartValueCounts;
            internal int[] CrewChildIndex;
            internal int[] CrewValueIndex;
            internal ConfigNode.Value[] CrewValues;
            internal string[] CrewTexts;
            internal List<string> Frozen;
            internal List<string> Names;
        }

        private readonly ConditionalWeakTable<Recording, Entry> entries =
            new ConditionalWeakTable<Recording, Entry>();

        /// <summary>Answers given from a checked entry since the last <see cref="TakeCounts"/>.</summary>
        private int reused;
        /// <summary>Answers read from the snapshot since the last <see cref="TakeCounts"/>.</summary>
        private int read;

        /// <summary>
        /// The crew names of <paramref name="rec"/>, in snapshot order (the EVA crew name when
        /// the snapshot has none). Callers must not change the list.
        /// </summary>
        internal List<string> Get(Recording rec)
        {
            if (rec == null)
                return new List<string>();
            ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
            Entry entry;
            if (entries.TryGetValue(rec, out entry) && StillMatches(entry, snapshot, rec.EvaCrewName))
            {
                reused++;
                return entry.Names;
            }
            entry = Read(snapshot, rec.EvaCrewName);
            entries.Remove(rec);
            entries.Add(rec, entry);
            read++;
            return entry.Names;
        }

        /// <summary>The reused / read counts since the last call, then zeroes them.</summary>
        internal void TakeCounts(out int reusedCount, out int readCount)
        {
            reusedCount = reused;
            readCount = read;
            reused = 0;
            read = 0;
        }

        /// <summary>
        /// Pure over the node: the crew names <see cref="CrewReservationManager.ExtractCrewFromSnapshot"/>
        /// reads (every non-empty <c>crew</c> value of every PART, in order, then the kerbals frozen
        /// aboard), else the EVA name.
        /// </summary>
        private static Entry Read(ConfigNode snapshot, string evaCrewName)
        {
            var entry = new Entry
            {
                Snapshot = snapshot,
                EvaCrewName = evaCrewName,
                Names = new List<string>(),
            };
            var crewChild = new List<int>();
            var crewValue = new List<int>();
            var crewValues = new List<ConfigNode.Value>();
            var crewTexts = new List<string>();
            if (snapshot != null)
            {
                int childCount = snapshot.nodes.Count;
                entry.Children = new ConfigNode[childCount];
                entry.ChildNames = new string[childCount];
                entry.PartValueCounts = new int[childCount];
                for (int c = 0; c < childCount; c++)
                {
                    ConfigNode child = snapshot.nodes[c];
                    entry.Children[c] = child;
                    entry.ChildNames[c] = child.name;
                    if (!string.Equals(child.name, PartNodeName, StringComparison.Ordinal))
                    {
                        entry.PartValueCounts[c] = -1;
                        continue;
                    }
                    ConfigNode.ValueList values = child.values;
                    int valueCount = values.Count;
                    entry.PartValueCounts[c] = valueCount;
                    for (int v = 0; v < valueCount; v++)
                    {
                        ConfigNode.Value value = values[v];
                        if (!string.Equals(value.name, CrewKey, StringComparison.Ordinal))
                            continue;
                        crewChild.Add(c);
                        crewValue.Add(v);
                        crewValues.Add(value);
                        crewTexts.Add(value.value);
                        if (!string.IsNullOrEmpty(value.value))
                            entry.Names.Add(value.value);
                    }
                }
            }
            entry.CrewChildIndex = crewChild.ToArray();
            entry.CrewValueIndex = crewValue.ToArray();
            entry.CrewValues = crewValues.ToArray();
            entry.CrewTexts = crewTexts.ToArray();
            entry.Frozen = FrozenCrewSnapshot.Names(snapshot);
            entry.Names.AddRange(entry.Frozen);
            if (entry.Names.Count == 0 && !string.IsNullOrEmpty(evaCrewName))
                entry.Names.Add(evaCrewName);
            return entry;
        }

        private static bool StillMatches(Entry entry, ConfigNode snapshot, string evaCrewName)
        {
            if (!ReferenceEquals(entry.Snapshot, snapshot)
                || !string.Equals(entry.EvaCrewName, evaCrewName, StringComparison.Ordinal))
                return false;
            if (snapshot == null)
                return true;

            int childCount = snapshot.nodes.Count;
            if (childCount != entry.Children.Length)
                return false;
            for (int c = 0; c < childCount; c++)
            {
                ConfigNode child = snapshot.nodes[c];
                if (!ReferenceEquals(child, entry.Children[c])
                    || !string.Equals(child.name, entry.ChildNames[c], StringComparison.Ordinal))
                    return false;
                if (entry.PartValueCounts[c] >= 0 && child.values.Count != entry.PartValueCounts[c])
                    return false;
            }
            for (int i = 0; i < entry.CrewValues.Length; i++)
            {
                ConfigNode.Value value = entry.Children[entry.CrewChildIndex[i]].values[entry.CrewValueIndex[i]];
                if (!ReferenceEquals(value, entry.CrewValues[i])
                    || !string.Equals(value.name, CrewKey, StringComparison.Ordinal)
                    || !string.Equals(value.value, entry.CrewTexts[i], StringComparison.Ordinal))
                    return false;
            }
            if (entry.Frozen.Count == 0 && !FrozenCrewSnapshot.HasCapture(snapshot))
                return true;
            List<string> frozen = FrozenCrewSnapshot.Names(snapshot);
            if (frozen.Count != entry.Frozen.Count)
                return false;
            for (int i = 0; i < frozen.Count; i++)
                if (!string.Equals(frozen[i], entry.Frozen[i], StringComparison.Ordinal))
                    return false;
            return true;
        }
    }
}
