using System;
using System.Globalization;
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
    /// brace, blank or a whole-line comment. A text of that layout needs no parser of stock's: it is
    /// built line by line here, into the node stock's reader gives, in time that grows with its
    /// length.</para>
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

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        internal static bool TryParse(byte[] bytes, out ConfigNode node, out string reason)
        {
            return TryParse(bytes, MaxLines, out node, out reason);
        }

        /// <param name="maxLines">For the exchange's files, which hold a whole career.</param>
        internal static bool TryParse(byte[] bytes, int maxLines, out ConfigNode node, out string reason)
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
            string[] lines;
            reason = CheckLayout(text, maxLines, out lines);
            if (reason == null)
                node = Build(lines);
            return reason == null;
        }

        /// <summary>The node of a text whose layout has been checked.</summary>
        private static ConfigNode Build(string[] lines)
        {
            var root = new ConfigNode("root");
            var open = new System.Collections.Generic.Stack<ConfigNode>();
            open.Push(root);
            string name = null;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                int equals;
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                    continue;
                if (line == "{")
                    open.Push(open.Peek().AddNode(name));
                else if (line == "}")
                    open.Pop();
                else if ((equals = line.IndexOf('=')) >= 0)
                {
                    ConfigNode.ValueList values = open.Peek().values;
                    // Stock makes room for ten more each time, a copy of the whole list: two nodes of
                    // 200000 values took 27 s.
                    values.listCapacitySteps = Math.Max(values.listCapacitySteps, values.Count);
                    // Added as stock's reader adds it: AddValue makes a blank of a tab.
                    values.Add(new ConfigNode.Value(line.Substring(0, equals).Trim(), line.Substring(equals + 1).Trim()));
                }
                else
                    name = line;
            }
            return root;
        }

        /// <summary>
        /// The text <c>ConfigNode.Save</c> writes for the node's contents, as UTF-8 bytes. False with
        /// a reason of <see cref="TryParse"/> when that text would not read back here.
        /// </summary>
        internal static bool TryFormat(ConfigNode contents, out byte[] bytes, out string reason)
        {
            return TryFormat(contents, MaxBytes, MaxLines, out bytes, out reason);
        }

        /// <summary>The same for a file of the exchange, whose reader takes longer ones.</summary>
        internal static bool TryFormat(ConfigNode contents, int maxBytes, int maxLines, out byte[] bytes, out string reason)
        {
            bytes = Encoding.UTF8.GetBytes(Text(contents, "\r\n"));
            ConfigNode back;
            if (TryParse(bytes, maxLines, out back, out reason) && bytes.Length > maxBytes)
                reason = RaceReadReasons.TooLarge;
            if (reason != null)
                bytes = null;
            return reason == null;
        }

        /// <summary>The same text unchecked, with a line end of the caller's.</summary>
        internal static string Text(ConfigNode contents, string lineEnd)
        {
            var text = new StringBuilder();
            AppendContents(contents, "", lineEnd, text);
            return text.ToString();
        }

        private static void AppendContents(ConfigNode node, string indent, string lineEnd, StringBuilder text)
        {
            foreach (ConfigNode.Value value in node.values)
                text.Append(indent).Append(value.name).Append(" = ").Append(value.value).Append(lineEnd);
            foreach (ConfigNode child in node.nodes)
            {
                text.Append(indent).Append(child.name).Append(lineEnd).Append(indent).Append('{').Append(lineEnd);
                AppendContents(child, indent + "\t", lineEnd, text);
                text.Append(indent).Append('}').Append(lineEnd);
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

        /// <summary>
        /// A text a player typed, of any length and lines, as one value that <see cref="Unescape"/> reads back
        /// as typed. What a value cannot hold becomes <c>%</c> and four hex digits. Half of a two-part
        /// character becomes <c>_</c>: no text can be shown that has one.
        /// </summary>
        internal static string Escape(string text)
        {
            var escaped = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                if (pair)
                    escaped.Append(c).Append(text[++i]);
                else if (char.IsSurrogate(c))
                    escaped.Append('_');
                else if (char.IsControl(c) || c == '{' || c == '}' || c == '%' || c == '/' && i > 0 && text[i - 1] == '/'
                    || (i == 0 || i == text.Length - 1) && char.IsWhiteSpace(c))
                    escaped.Append('%').Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                else
                    escaped.Append(c);
            }
            return escaped.ToString();
        }

        internal static string Unescape(string value)
        {
            if (value.IndexOf('%') < 0)
                return value;
            var text = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                ushort code;
                if (value[i] == '%' && i + 4 < value.Length && ushort.TryParse(value.Substring(i + 1, 4),
                        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                {
                    text.Append((char)code);
                    i += 4;
                }
                else
                    text.Append(value[i]);
            }
            return text.ToString();
        }

        /// <summary>Pure: null when <paramref name="text"/> has the layout above, else the reason.</summary>
        private static string CheckLayout(string text, int maxLines, out string[] lines)
        {
            lines = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsControl(text[i]) && text[i] != '\n' && text[i] != '\t')
                    return ReasonNotText;
            }
            if (text.Length == 0)
                return ReasonEmpty;
            if (text[text.Length - 1] != '\n')
                return ReasonTruncated;

            lines = text.Split(new[] { '\n' }, maxLines + 2);
            if (lines.Length > maxLines + 1)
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
