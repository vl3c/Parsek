using System;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Turns the bytes of a race cfg file into a <c>ConfigNode</c>, or says why not, and back.
    ///
    /// <para>Stock's reader cannot be handed another player's file as it is (decompiled
    /// <c>ConfigNode.Parse</c>, <c>PreFormatConfig</c>, <c>RecurseFormat</c>, KSP 1.12.5): it takes
    /// half a file for a whole one, ignores a line it does not understand, cuts a value at
    /// <c>//</c>, splits a value at a brace, recurses once per open brace (a stack overflow no
    /// handler catches) and inserts into and removes from one list per brace and blank line, which
    /// a crafted file makes take minutes. So the text must first have the layout
    /// <c>ConfigNode.Save</c> writes: UTF-8 text, a line end after every line, each brace alone on
    /// its line and closed, and every other line <c>key = value</c>, a node name in front of its
    /// brace, blank or a whole-line comment.</para>
    /// </summary>
    internal static class RaceCfgText
    {
        /// <summary>The most bytes a race.cfg, player.cfg or local.cfg may hold (a long mod list is about 30 KB).</summary>
        internal const int MaxBytes = 256 * 1024;

        internal const int MaxLines = 10000;
        internal const int MaxDepth = 16;

        internal const string ReasonEmpty = "empty";
        internal const string ReasonNotText = "not-text";
        /// <summary>No line end after the last line, or a brace that never closes: the file is still arriving or was cut.</summary>
        internal const string ReasonTruncated = "truncated";
        internal const string ReasonTooManyLines = "too-many-lines";
        internal const string ReasonTooDeep = "too-deep";
        /// <summary>Followed by the 1-based line number.</summary>
        internal const string BadLinePrefix = "bad-line:";
        /// <summary>Followed by the exception's type name.</summary>
        internal const string ParsePrefix = "parse:";

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        internal static bool TryParse(byte[] bytes, out ConfigNode node, out string reason)
        {
            node = null;
            if (bytes == null || bytes.Length == 0)
            {
                reason = ReasonEmpty;
                return false;
            }
            string text;
            try
            {
                text = StrictUtf8.GetString(bytes);
            }
            catch (ArgumentException)
            {
                reason = ReasonNotText;
                return false;
            }
            if (text[0] == '\uFEFF')
                text = text.Substring(1);
            text = text.Replace("\r\n", "\n");
            reason = CheckLayout(text);
            if (reason != null)
                return false;
            try
            {
                node = ConfigNode.Parse(text);
            }
            catch (Exception ex)
            {
                reason = ParsePrefix + ex.GetType().Name;
                return false;
            }
            return true;
        }

        /// <summary>
        /// The text <c>ConfigNode.Save</c> writes for the node's contents, as UTF-8 bytes. False with
        /// a reason of <see cref="TryParse"/> when that text would not read back here.
        /// </summary>
        internal static bool TryFormat(ConfigNode contents, out byte[] bytes, out string reason)
        {
            var text = new StringBuilder();
            AppendContents(contents, "", text);
            bytes = Encoding.UTF8.GetBytes(text.ToString());
            ConfigNode back;
            if (TryParse(bytes, out back, out reason) && bytes.Length > MaxBytes)
                reason = RaceReadReasons.TooLarge;
            if (reason != null)
                bytes = null;
            return reason == null;
        }

        private static void AppendContents(ConfigNode node, string indent, StringBuilder text)
        {
            foreach (ConfigNode.Value value in node.values)
                text.Append(indent).Append(value.name).Append(" = ").Append(value.value).Append("\r\n");
            foreach (ConfigNode child in node.nodes)
            {
                text.Append(indent).Append(child.name).Append("\r\n").Append(indent).Append("{\r\n");
                AppendContents(child, indent + "\t", text);
                text.Append(indent).Append("}\r\n");
            }
        }

        /// <summary>
        /// Text from outside Parsek (a mod's name) made safe for a value: control characters, braces
        /// and slashes become <c>_</c>.
        /// </summary>
        internal static string CleanValue(string value)
        {
            var clean = new StringBuilder(value.Length);
            foreach (char c in value)
                clean.Append(char.IsControl(c) || char.IsSurrogate(c) || c == '{' || c == '}' || c == '/' ? '_' : c);
            return clean.ToString().Trim();
        }

        /// <summary>Pure: null when <paramref name="text"/> has the layout above, else the reason.</summary>
        private static string CheckLayout(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsControl(text[i]) && text[i] != '\n' && text[i] != '\t')
                    return ReasonNotText;
            }
            if (text.Length == 0)
                return ReasonEmpty;
            if (text[text.Length - 1] != '\n')
                return ReasonTruncated;

            string[] lines = text.Split(new[] { '\n' }, MaxLines + 2);
            if (lines.Length > MaxLines + 1)
                return ReasonTooManyLines;
            int depth = 0;
            bool nodeNamed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                    continue;
                bool ok;
                if (line == "{")
                {
                    ok = nodeNamed;
                    nodeNamed = false;
                    if (++depth > MaxDepth)
                        return ReasonTooDeep;
                }
                else if (line == "}")
                {
                    ok = !nodeNamed && --depth >= 0;
                }
                else
                {
                    ok = !nodeNamed && line.IndexOf('{') < 0 && line.IndexOf('}') < 0
                        && line.IndexOf("//", StringComparison.Ordinal) < 0;
                    nodeNamed = line.IndexOf('=') < 0;
                }
                if (!ok)
                    return BadLinePrefix + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return depth != 0 || nodeNamed ? ReasonTruncated : null;
        }
    }
}
