using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Writes the exact text of stock's <c>ConfigNode.ToString()</c> into one buffer. Stock joins
    /// a new string for every line (KSP 1.12.5, <c>ConfigNode.ToStringRecursive</c>), so a node of
    /// n lines copies its text n times over; a vessel snapshot has thousands of lines.
    /// </summary>
    internal static class ConfigNodeText
    {
        /// <summary>The text of <paramref name="node"/>, character for character stock's.</summary>
        internal static string Write(ConfigNode node)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            var text = new StringBuilder(4096);
            Append(text, node, node.name, 0);
            return text.ToString();
        }

        /// <summary>
        /// The text of a node named <paramref name="wrapperName"/> that holds nothing but
        /// <paramref name="child"/> under the name <paramref name="childName"/>, without copying
        /// or renaming the child.
        /// </summary>
        internal static string WriteWrapped(string wrapperName, string childName, ConfigNode child)
        {
            if (child == null)
                throw new ArgumentNullException(nameof(child));
            var text = new StringBuilder(64 * 1024);
            text.Append(wrapperName).Append("\n{\n");
            Append(text, child, childName, 1);
            text.Append("}\n");
            return text.ToString();
        }

        private static void Append(StringBuilder text, ConfigNode node, string name, int depth)
        {
            text.Append('\t', depth).Append(name);
            if (node.id != "")
                text.Append(" (").Append(node.id).Append(')');
            AppendComment(text, node.comment);
            text.Append('\n').Append('\t', depth).Append("{\n");
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value value = node.values[i];
                text.Append('\t', depth + 1).Append(value.name).Append(" = ").Append(value.value);
                AppendComment(text, value.comment);
                text.Append('\n');
            }
            for (int i = 0; i < node.nodes.Count; i++)
                Append(text, node.nodes[i], node.nodes[i].name, depth + 1);
            text.Append('\t', depth).Append("}\n");
        }

        private static void AppendComment(StringBuilder text, string comment)
        {
            if (!string.IsNullOrEmpty(comment))
                text.Append(" // ").Append(comment);
        }

        /// <summary>
        /// True when the file at <paramref name="path"/> is what <c>ConfigNode.Save</c> writes for
        /// the node whose text is <paramref name="nodeText"/>: the same lines without the node's own
        /// name and braces and one indent less. False for anything else, a file that is missing or
        /// cannot be read included.
        /// </summary>
        internal static bool FileHoldsContentsOf(string nodeText, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(nodeText) || string.IsNullOrEmpty(path) || !File.Exists(path))
                    return false;
                string[] node = nodeText.Split('\n');
                // name, "{", contents, "}", and the empty piece after the last line end.
                int contents = node.Length - 4;
                IList<string> file = File.ReadAllLines(path);
                if (contents < 0 || file.Count != contents)
                    return false;
                for (int i = 0; i < contents; i++)
                {
                    string line = node[i + 2];
                    if (line.Length == 0 || line[0] != '\t' || file[i].Length != line.Length - 1
                        || string.CompareOrdinal(line, 1, file[i], 0, file[i].Length) != 0)
                        return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
