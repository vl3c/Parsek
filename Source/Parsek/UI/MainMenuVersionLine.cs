using System;

namespace Parsek
{
    /// <summary>
    /// The pure half of the main menu's "&lt;version&gt; Parsek" line (owner request 2026-12-14):
    /// one more line at the end of stock's version readout, the bottom-right block that reads
    /// the KSP build and one line per installed DLC, above the separate copyright line.
    ///
    /// <para>Stock builds that block in <c>VersionReadout.Start</c> (decompiled, KSP 1.12.5):
    /// <c>Versioning.GetVersionStringFull() + " " + Localizer.CurrentLanguage</c>, then
    /// <c>"\n" + ExpansionsLoader.GetInstalledExpansionsString("\n", true)</c>, whose every DLC
    /// entry is <c>version + " " + displayName + " "</c>. The Parsek line copies that entry's
    /// shape, so it lines up exactly like a DLC line, and goes after whatever is last, so it
    /// sits under the KSP line with no DLC, under the one DLC, or under both, and under any
    /// line another mod appended before it.</para>
    /// </summary>
    internal static class MainMenuVersionLine
    {
        internal const string Tag = "MainMenuVersion";

        internal const string ProductName = "Parsek";

        /// <summary>
        /// The line for an assembly version: <c>major.minor.build + " Parsek "</c>, the DLC
        /// entry's shape (trailing space included). Null for a null version.
        /// </summary>
        internal static string FormatLine(Version version)
        {
            if (version == null)
                return null;
            return version.ToString(3) + " " + ProductName + " ";
        }

        /// <summary>
        /// The readout text with the line appended on its own last line. Trailing line breaks
        /// of the stock text are dropped first (the expansion string of an install with no DLC
        /// can leave one), so the line never sits under a blank line; the trailing spaces of a
        /// DLC entry stay. Returns null when there is nothing to do: the line is null or empty,
        /// or the text already holds it (a second pass over the same readout).
        /// </summary>
        internal static string AppendLine(string existing, string line)
        {
            if (string.IsNullOrEmpty(line))
                return null;
            if (string.IsNullOrEmpty(existing))
                return line;
            if (ContainsLine(existing, line))
                return null;
            return existing.TrimEnd('\r', '\n') + "\n" + line;
        }

        /// <summary>True when one line of <paramref name="text"/> is the line, compared without
        /// surrounding whitespace.</summary>
        internal static bool ContainsLine(string text, string line)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(line))
                return false;
            string wanted = line.Trim();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.Equals(lines[i].Trim(), wanted, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }
}
