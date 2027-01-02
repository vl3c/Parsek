using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The optional <c>FLIGHT_NOTES</c> child node of a recording's metadata node: one line <c>n = kind ut value world</c> per
    /// <see cref="FlightNote"/>. Additive under design-save-format-policy.md (no format bump): no list, no node.
    /// </summary>
    internal static class FlightNotesCodec
    {
        internal const string NodeName = "FLIGHT_NOTES";
        internal const string NoteKey = "n";
        private const string Tag = "FlightNotes";
        private static readonly char[] Blank = { ' ' };

        internal static void Serialize(ConfigNode recNode, List<FlightNote> list)
        {
            if (recNode == null || list == null || list.Count == 0)
                return;
            ConfigNode node = recNode.AddNode(NodeName);
            for (int i = 0; i < list.Count; i++)
                node.AddValue(NoteKey, Write(list[i]));
        }

        internal static string Write(FlightNote note)
        {
            string line = (note.Kind == FlightNoteKind.Unknown ? note.KindName : note.Kind.ToString()) + " "
                + note.UT.ToString("R", CultureInfo.InvariantCulture) + " " + note.Value.ToString("R", CultureInfo.InvariantCulture);
            return note.World != null ? line + " " + note.World : line;
        }

        /// <summary>Reads the list back, null when there is none. A damaged line is dropped: one Warn per recording says how many and why the
        /// first. A kind this build does not know is no damage and stays.</summary>
        internal static List<FlightNote> Deserialize(ConfigNode recNode, string recordingId)
        {
            string[] lines = recNode?.GetNode(NodeName)?.GetValues(NoteKey);
            if (lines == null || lines.Length == 0)
                return null;
            List<FlightNote> list = null;
            int dropped = 0;
            string firstReason = null;
            for (int i = 0; i < lines.Length; i++)
            {
                FlightNote note;
                string reason;
                if (TryRead(lines[i], out note, out reason))
                {
                    FlightNoteList.Insert(ref list, note);
                    continue;
                }
                dropped++;
                firstReason = firstReason ?? reason + " '" + lines[i] + "'";
            }
            if (dropped > 0)
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture, "Recording {0}: dropped {1} of {2} note(s), the first for {3}",
                    recordingId ?? "(no id)", dropped, lines.Length, firstReason));
            return list;
        }

        internal static bool TryRead(string line, out FlightNote note, out string reason)
        {
            note = default(FlightNote);
            string[] words = (line ?? "").Split(Blank, 4);
            reason = "too few words";
            if (words.Length < 3 || words[0].Length == 0)
                return false;
            reason = "no date";
            if (!TryNumber(words[1], out note.UT))
                return false;
            reason = "no value";
            if (!TryNumber(words[2], out note.Value))
                return false;
            note.World = words.Length > 3 && words[3].Length > 0 ? words[3] : null;
            note.Kind = KindOf(words[0]);
            note.KindName = note.Kind == FlightNoteKind.Unknown ? words[0] : null;
            reason = null;
            return true;
        }

        /// <summary>By its name alone: the parser would take a number, or several names with commas, too.</summary>
        private static FlightNoteKind KindOf(string name)
        {
            FlightNoteKind kind;
            return Enum.TryParse(name, out kind) && kind.ToString() == name ? kind : FlightNoteKind.Unknown;
        }

        private static bool TryNumber(string word, out double number)
        {
            return double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !double.IsNaN(number) && !double.IsInfinity(number);
        }
    }
}
