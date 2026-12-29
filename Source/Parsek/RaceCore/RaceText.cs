using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Text another player wrote, made safe to show: a name like <c>&lt;size=80&gt;Ana</c> would
    /// otherwise redraw every label, board and message it is part of.
    /// </summary>
    internal static class RaceText
    {
        internal const string NoText = "(no name)";

        /// <summary>For a player whose name leaves nothing to show; no longer than a name may be, so it survives a second cut.</summary>
        internal const string NoPlayerName = "no name";

        /// <summary>The longest name of a player (owner ruling 2026-12-23), as the text field counts: a two-part character is two.</summary>
        internal const int MaxPlayerNameLength = 8;
        /// <summary>The longest name of a multiplayer game.</summary>
        internal const int MaxGameNameLength = 64;
        /// <summary>The longest name of a mod, a part or a tech node.</summary>
        internal const int MaxTitleLength = 64;
        internal const string UnknownDay = "unknown day";

        /// <summary>The longest name of a vessel or mission.</summary>
        internal const int MaxVesselNameLength = 100;

        /// <summary>A player's name on one line; the game's is <see cref="TypedGameName"/> or <see cref="CleanGameName"/>.</summary>
        internal static string CleanName(string text)
        {
            return PlayerName(text, false);
        }

        /// <summary>The name of a multiplayer game on one line.</summary>
        internal static string CleanGameName(string text)
        {
            return Clean(text, MaxGameNameLength, 1);
        }

        /// <summary>The name of a mod, a part or a tech node on one line.</summary>
        internal static string CleanTitle(string text)
        {
            return Clean(text, MaxTitleLength, 1);
        }

        /// <summary><c>Ana, Bogdan and Carol</c>.</summary>
        internal static string Listed(List<string> names)
        {
            return names.Count == 1 ? names[0]
                : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
        }

        internal static string Day(RaceDate date)
        {
            return date.IsKnown ? "day " + date.Day.ToString(CultureInfo.InvariantCulture) : UnknownDay;
        }

        /// <summary><c>1st</c>. A game has at most four players.</summary>
        internal static string PlaceName(int place)
        {
            return place.ToString(CultureInfo.InvariantCulture) + (place == 1 ? "st" : place == 2 ? "nd" : place == 3 ? "rd" : "th");
        }

        /// <summary><c>day 31, 2:14:05</c>.</summary>
        internal static string DayAndTime(RaceDate date)
        {
            return !date.IsKnown ? UnknownDay : string.Format(CultureInfo.InvariantCulture, "{0}, {1}:{2:00}:{3:00}",
                Day(date), date.Hour, date.Minute, date.Second);
        }

        /// <summary>
        /// A player's name with the <c>&lt;</c>, <c>&gt;</c> and backslash he typed: only for a label that
        /// reads no rich text (<c>richText = false</c>). A label of one of KSP's dialogs takes it through <see cref="ForDialog"/>.
        /// </summary>
        internal static string TypedName(string text)
        {
            return PlayerName(text, true);
        }

        /// <summary>The name of a multiplayer game as it was typed, for a label like that of <see cref="TypedName"/>.</summary>
        internal static string TypedGameName(string text)
        {
            return Clean(text, MaxGameNameLength, 1, true);
        }

        /// <summary>
        /// A typed text for a label or a button of one of KSP's dialogs. Those pass every text through <c>Localizer.Format</c>, which
        /// makes a line break or a tab of a backslash with an n or a t after it (a folder named "new"), and puts stock's words in place
        /// of a text that is one of its tags (decompiled KSP 1.12.5, <c>TMP_Text.StringToCharArray</c>). A character without a width,
        /// which every font there has, keeps the text as it was typed.
        /// </summary>
        internal static string ForDialog(string text)
        {
            const string noWidth = "\u200B";
            text = (text ?? "").Replace("\\", "\\" + noWidth);
            return text.StartsWith("#", StringComparison.Ordinal) ? noWidth + text : text;
        }

        private static string PlayerName(string text, bool typed)
        {
            string name = Clean(text, MaxPlayerNameLength, 1, typed);
            return name == NoText ? NoPlayerName : name;
        }

        /// <summary>
        /// The text without <c>&lt;</c> and <c>&gt;</c> (Unity's rich text and KSP's
        /// <c>&lt;&lt;1&gt;&gt;</c> both read them), without a backslash (<c>Localizer.Format</c>, which every
        /// stock screen message goes through, makes a line break of one with an n after it: decompiled
        /// KSP 1.12.5), without control characters and invisible ones
        /// that turn or hide what follows, in at most <paramref name="maxLines"/> lines and
        /// <paramref name="maxLength"/> characters. A tab and a line break too many become a space.
        /// <see cref="NoText"/> when nothing is left. <paramref name="asTyped"/> leaves <c>&lt;</c>,
        /// <c>&gt;</c> and the backslash in.
        /// </summary>
        internal static string Clean(string text, int maxLength, int maxLines, bool asTyped = false)
        {
            text = (text ?? "").Replace("\r\n", "\n").Trim();
            var clean = new StringBuilder(Math.Min(text.Length, maxLength));
            int lines = 1;
            for (int i = 0; i < text.Length && clean.Length < maxLength; i++)
            {
                char c = text[i];
                if (c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029')
                    clean.Append(++lines <= maxLines ? '\n' : ' ');
                else if (c == '\t')
                    clean.Append(' ');
                else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    if (clean.Length + 2 > maxLength)
                        break;
                    if (CharUnicodeInfo.GetUnicodeCategory(text, i) != UnicodeCategory.Format)
                        clean.Append(c).Append(text[i + 1]);
                    i++;
                }
                else if ((asTyped || (c != '<' && c != '>' && c != '\\')) && !char.IsControl(c) && !char.IsSurrogate(c)
                    && char.GetUnicodeCategory(c) != UnicodeCategory.Format)
                    clean.Append(c);
            }
            string result = clean.ToString().Trim();
            return result.Length > 0 ? result : NoText;
        }
    }
}
