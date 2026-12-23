using System;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// What a race name and a display name may hold, and the save folder name made from the two.
    /// A name is written into cfg files, where a brace or <c>//</c> cuts the value and a control
    /// character makes <see cref="RaceCfgText"/> refuse the whole file. Invisible characters are
    /// refused too: two names could look the same and differ, and some of them count as blanks to one
    /// text function and not to another.
    /// </summary>
    internal static class RaceNames
    {
        internal const string Empty = "empty";
        internal const string TooLong = "too-long";
        internal const string Characters = "characters";
        internal const string Invisible = "invisible";
        internal const string Reserved = "reserved";
        /// <summary>
        /// No player's name: a rival's flight is labelled <c>name: ship</c>, and the player's own replays read
        /// <c>Ghost: ship</c>.
        /// </summary>
        private const string OwnReplays = "Ghost";

        private const string SaveNameSeparator = " - ";

        /// <summary>
        /// Null when <paramref name="name"/> may be a new name of a player, else one of the reasons above.
        /// <paramref name="trimmed"/> is the name as it is stored.
        /// </summary>
        internal static string CheckPlayer(string name, out string trimmed)
        {
            // As it is shown: a label leaves < > and the backslash out.
            return Check(name, RaceText.MaxPlayerNameLength, out trimmed)
                ?? (string.Equals(RaceText.CleanName(trimmed), OwnReplays, StringComparison.OrdinalIgnoreCase) ? Reserved : null);
        }

        /// <summary><see cref="CheckPlayer"/>, for the name of a multiplayer game.</summary>
        internal static string CheckGame(string name, out string trimmed)
        {
            return Check(name, RaceText.MaxGameNameLength, out trimmed);
        }

        private static string Check(string name, int maxLength, out string trimmed)
        {
            trimmed = (name ?? "").Trim();
            if (trimmed.Length == 0)
                return Empty;
            if (trimmed.Length > maxLength)
                return TooLong;
            return !FitsCfgValue(trimmed) ? Characters : HasInvisible(trimmed) ? Invisible : null;
        }

        /// <summary>A line or paragraph separator, or a format character (zero-width, direction, joiner, tag).</summary>
        private static bool HasInvisible(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (category == UnicodeCategory.Format || category == UnicodeCategory.LineSeparator
                    || category == UnicodeCategory.ParagraphSeparator)
                    return true;
                if (char.IsHighSurrogate(text[i]))
                    i++;
            }
            return false;
        }

        /// <summary>Whether a race cfg file holding the text as a value reads back.</summary>
        internal static bool FitsCfgValue(string text)
        {
            if (text.IndexOf("//", StringComparison.Ordinal) >= 0)
                return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '{' || c == '}' || char.IsControl(c))
                    return false;
                // Half of a two-part character cannot be written as UTF-8.
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    i++;
                else if (char.IsSurrogate(c))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// <c>&lt;race&gt; - &lt;player&gt;</c> as a folder name of at most <paramref name="maxLength"/>
        /// characters. The race's name gives way first, so two players' saves on one PC differ.
        /// The replaced characters are the ones stock's <c>KSPUtil.SanitizeString</c> replaces in a
        /// new game's name (a dot too: Windows drops one at the end), and <c>#</c>, because
        /// <c>GamePersistence.CreateNewGame</c> looks the name up as a text tag.
        /// </summary>
        internal static string BuildSaveName(string raceName, string displayName, int maxLength)
        {
            int forNames = maxLength - SaveNameSeparator.Length;
            string player = Cut(displayName, Math.Max(forNames / 2, forNames - raceName.Length));
            return Clean(Cut(raceName, forNames - player.Length) + SaveNameSeparator + player);
        }

        /// <summary>
        /// <see cref="BuildSaveName"/>'s name, with a number after it when <paramref name="isTaken"/>
        /// says it is in use. After 99 the last one comes back, taken: the caller refuses it.
        /// </summary>
        internal static string BuildFreshSaveName(string raceName, string displayName, int maxLength, Func<string, bool> isTaken)
        {
            string name = BuildSaveName(raceName, displayName, maxLength);
            for (int n = 2; n <= 99 && isTaken(name); n++)
            {
                string number = " " + n.ToString(CultureInfo.InvariantCulture);
                name = BuildSaveName(raceName, displayName, maxLength - number.Length) + number;
            }
            return name;
        }

        /// <summary>
        /// A typed text without the half of a two-part character at its end: a text field that is full
        /// takes the first half and not the second.
        /// </summary>
        internal static string WithoutHalf(string typed)
        {
            return !string.IsNullOrEmpty(typed) && char.IsHighSurrogate(typed[typed.Length - 1])
                ? typed.Substring(0, typed.Length - 1) : typed;
        }

        internal static string Cut(string text, int length)
        {
            if (text.Length <= length)
                return text;
            if (length > 0 && char.IsHighSurrogate(text[length - 1]))
                length--;
            return text.Substring(0, length).TrimEnd();
        }

        private static string Clean(string text)
        {
            var clean = new StringBuilder(text.Length);
            foreach (char c in text)
                clean.Append(SafeFileId.IsInvalidChar(c) || c == '.' || c == '#' || c == '{' || c == '}' ? '_' : c);
            return clean.ToString().Trim();
        }
    }
}
