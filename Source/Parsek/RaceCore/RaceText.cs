using System;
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

        /// <summary>The longest name of a vessel or mission.</summary>
        internal const int MaxVesselNameLength = 100;

        /// <summary>A player's or a race's name on one line.</summary>
        internal static string CleanName(string text)
        {
            return Clean(text, MaxNameLength, 1);
        }

        /// <summary>
        /// The text without <c>&lt;</c> and <c>&gt;</c> (Unity's rich text and KSP's
        /// <c>&lt;&lt;1&gt;&gt;</c> both read them), without control characters and invisible ones
        /// that turn or hide what follows, in at most <paramref name="maxLines"/> lines and
        /// <paramref name="maxLength"/> characters. A tab and a line break too many become a space.
        /// <see cref="NoText"/> when nothing is left.
        /// </summary>
        internal static string Clean(string text, int maxLength, int maxLines)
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
                else if (c != '<' && c != '>' && !char.IsControl(c) && !char.IsSurrogate(c)
                    && char.GetUnicodeCategory(c) != UnicodeCategory.Format)
                    clean.Append(c);
            }
            string result = clean.ToString().Trim();
            return result.Length > 0 ? result : NoText;
        }
    }
}
