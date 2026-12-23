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

        /// <summary>The longest name of a player or race.</summary>
        internal const int MaxNameLength = 64;
        /// <summary>The longest name inside a sentence.</summary>
        internal const int ShortNameLength = 24;
        internal const string UnknownDay = "day ?";

        /// <summary>The longest name of a vessel or mission.</summary>
        internal const int MaxVesselNameLength = 100;

        /// <summary>A player's or a race's name on one line.</summary>
        internal static string CleanName(string text)
        {
            return Clean(text, MaxNameLength, 1);
        }

        /// <summary><see cref="CleanName"/>, or <see cref="TypedName"/>, for a sentence: a long one ends in dots.</summary>
        internal static string ShortName(string text, bool typed = false)
        {
            string name = typed ? TypedName(text) : CleanName(text);
            return name.Length <= ShortNameLength ? name : name.Substring(0, ShortNameLength - 3).TrimEnd() + "...";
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

        /// <summary><c>day 31, 2:14:05</c>.</summary>
        internal static string DayAndTime(RaceDate date)
        {
            return !date.IsKnown ? UnknownDay : string.Format(CultureInfo.InvariantCulture, "{0}, {1}:{2:00}:{3:00}",
                Day(date), date.Hour, date.Minute, date.Second);
        }

        /// <summary>
        /// The name with the <c>&lt;</c> and <c>&gt;</c> its player typed: only for a label that reads no
        /// rich text (<c>richText = false</c>) and is not passed through KSP's <c>Localizer</c>.
        /// </summary>
        internal static string TypedName(string text)
        {
            return Clean(text, MaxNameLength, 1, true);
        }

        /// <summary>
        /// The text without <c>&lt;</c> and <c>&gt;</c> (Unity's rich text and KSP's
        /// <c>&lt;&lt;1&gt;&gt;</c> both read them), without control characters and invisible ones
        /// that turn or hide what follows, in at most <paramref name="maxLines"/> lines and
        /// <paramref name="maxLength"/> characters. A tab and a line break too many become a space.
        /// <see cref="NoText"/> when nothing is left. <paramref name="keepAngles"/> leaves <c>&lt;</c>
        /// and <c>&gt;</c> in.
        /// </summary>
        internal static string Clean(string text, int maxLength, int maxLines, bool keepAngles = false)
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
                    clean.Append(c).Append(text[++i]);
                }
                else if ((keepAngles || (c != '<' && c != '>')) && !char.IsControl(c) && !char.IsSurrogate(c)
                    && char.GetUnicodeCategory(c) != UnicodeCategory.Format)
                    clean.Append(c);
            }
            string result = clean.ToString().Trim();
            return result.Length > 0 ? result : NoText;
        }
    }
}
