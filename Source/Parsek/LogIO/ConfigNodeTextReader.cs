using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads the plain text <see cref="ConfigNodeText"/> writes into the tree stock's
    /// <c>ConfigNode.Parse</c> gives for it, or refuses. Stock (KSP 1.12.5,
    /// <c>ConfigNode.PreFormatConfig</c>) searches every line three times by the culture's rules
    /// for "//", "}" and "{", which is most of the cost of a snapshot of thousands of lines.
    /// <para>It takes only text whose reading leaves no choice: printable ASCII; braces alone on
    /// their lines; every node named, by a name without spaces and brackets (stock splits those into
    /// name and id); no "//" (stock's comment); no tab inside a name or value. Anything else is
    /// refused and the caller asks stock, so a difference in an odd case cannot arise here.</para>
    /// </summary>
    internal static class ConfigNodeTextReader
    {
        /// <summary>
        /// The root node <c>ConfigNode.Parse(text)</c> returns, or false with a null root for text
        /// outside what this reader takes. No node of the tree would change in a
        /// <c>ConfigNode.CreateCopy</c>.
        /// </summary>
        internal static bool TryRead(string text, out ConfigNode root)
        {
            root = null;
            if (text == null)
                return false;

            var top = new ConfigNode("root");
            var parents = new Stack<ConfigNode>();
            ConfigNode node = top;
            string nodeName = null;
            int next = 0;
            while (next < text.Length)
            {
                int start = next;
                int equals = -1;
                bool brace = false;
                int end = start;
                for (; end < text.Length; end++)
                {
                    char c = text[end];
                    if (c == '\n' || c == '\r')
                        break;
                    if ((c < ' ' && c != '\t') || c > '~')
                        return false;
                    if (c == '=')
                    {
                        if (equals < 0)
                            equals = end;
                    }
                    else if (c == '{' || c == '}')
                    {
                        brace = true;
                    }
                    else if (c == '/' && MayReadAsComment(text, end))
                    {
                        return false;
                    }
                }
                next = end + 1;

                Trim(text, ref start, ref end);
                if (start == end)
                    continue;

                if (brace)
                {
                    if (end - start != 1)
                        return false;
                    if (text[start] == '{')
                    {
                        if (nodeName == null)
                            return false;
                        var child = new ConfigNode(nodeName);
                        nodeName = null;
                        node.nodes.Add(child);
                        parents.Push(node);
                        node = child;
                        continue;
                    }
                    // Stock stops reading at a closing brace that closes nothing.
                    if (nodeName != null || parents.Count == 0)
                        return false;
                    node = parents.Pop();
                    continue;
                }

                // A line that is no value must name the node whose brace is on the next line.
                if (nodeName != null)
                    return false;
                if (equals < 0)
                {
                    for (int i = start; i < end; i++)
                    {
                        char c = text[i];
                        if (c == ' ' || c == '\t' || c == '(' || c == ')')
                            return false;
                    }
                    nodeName = text.Substring(start, end - start);
                    continue;
                }

                int nameEnd = equals;
                Trim(text, ref start, ref nameEnd);
                int valueStart = equals + 1;
                Trim(text, ref valueStart, ref end);
                if (text.IndexOf('\t', start, nameEnd - start) >= 0
                    || text.IndexOf('\t', valueStart, end - valueStart) >= 0)
                    return false;
                node.values.Add(new ConfigNode.Value(
                    text.Substring(start, nameEnd - start), text.Substring(valueStart, end - valueStart)));
            }

            if (nodeName != null || parents.Count != 0)
                return false;
            root = top;
            return true;
        }

        /// <summary>A second slash after this one, also past the characters a culture's comparison
        /// gives little or no weight.</summary>
        private static bool MayReadAsComment(string text, int slash)
        {
            for (int i = slash + 1; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '/')
                    return true;
                if (c != '-' && c != '\'' && c != '\t')
                    return false;
            }
            return false;
        }

        private static void Trim(string text, ref int start, ref int end)
        {
            while (start < end && (text[start] == ' ' || text[start] == '\t'))
                start++;
            while (end > start && (text[end - 1] == ' ' || text[end - 1] == '\t'))
                end--;
        }
    }
}
