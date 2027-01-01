using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The record a ship snapshot keeps of the stand-ins aboard: who sat in a seat that the snapshot writes under the name
    /// of the kerbal it is held for. <see cref="KerbalsModule"/> writes it; the cabin view reads it too. Pure.
    /// </summary>
    internal static class StandInSeatRecord
    {
        internal const string NodeName = "PARSEK_SEATED_STANDINS";
        internal const string ValueName = "seat";

        /// <summary>The seat record of a whole flight: the start snapshot's, and of the end snapshot's
        /// that of an owner the start has none for.</summary>
        internal static List<KeyValuePair<string, string>> Read(ConfigNode start, ConfigNode end)
        {
            List<KeyValuePair<string, string>> record = Read(start);
            int atStart = record.Count;
            foreach (KeyValuePair<string, string> atEnd in Read(end))
                if (record.FindIndex(0, atStart, s => s.Key == atEnd.Key) < 0) record.Add(atEnd);
            return record;
        }

        /// <summary>The seat record of one snapshot, as owner and stand-in pairs in recorded
        /// order. Empty when there is none.</summary>
        internal static List<KeyValuePair<string, string>> Read(ConfigNode snapshot)
        {
            var seats = new List<KeyValuePair<string, string>>();
            string[] values = snapshot?.GetNode(NodeName)?.GetValues(ValueName);
            for (int i = 0; values != null && i < values.Length; i++)
            {
                int bar = values[i] == null ? -1 : values[i].IndexOf('|');
                if (bar > 0 && bar < values[i].Length - 1)
                    seats.Add(new KeyValuePair<string, string>(
                        values[i].Substring(0, bar), values[i].Substring(bar + 1)));
            }
            return seats;
        }

        /// <summary>Takes the first stand-in recorded for <paramref name="ownerName"/> off the
        /// list, or returns null when none is left for him.</summary>
        internal static string TakeFor(List<KeyValuePair<string, string>> seats, string ownerName)
        {
            for (int i = 0; i < seats.Count; i++)
            {
                if (!string.Equals(seats[i].Key, ownerName, StringComparison.Ordinal))
                    continue;
                string standIn = seats[i].Value;
                seats.RemoveAt(i);
                return standIn;
            }
            return null;
        }
    }
}
