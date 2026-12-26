using System;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The bytes stock's <c>ConfigNode.Save</c> writes to a file, built in one buffer. Stock joins
    /// a new string for every line and makes a node, a value and three cleaned copies for every
    /// number (KSP 1.12.5, <c>ConfigNode.WriteRootNode</c>, <c>WriteNodeString</c>,
    /// <c>AddValue</c>); a recording's readable copy has a hundred thousand of them.
    ///
    /// <para>The same rules as stock's: UTF-8 without a byte order mark, the system's line end, the
    /// outer node's own name and braces left out, a tab per level.</para>
    /// </summary>
    internal sealed class ConfigNodeFileText
    {
        private static readonly string LineEnd = Environment.NewLine;

        private byte[] bytes;
        private int depth;

        internal ConfigNodeFileText(int capacity = 4096)
        {
            bytes = new byte[Math.Max(16, capacity)];
        }

        /// <summary>The text so far: the first <see cref="Length"/> bytes.</summary>
        internal byte[] Bytes => bytes;

        internal int Length { get; private set; }

        /// <summary>Drops everything after the first <paramref name="length"/> bytes.</summary>
        internal void Truncate(int length)
        {
            if (length < 0 || length > Length)
                throw new ArgumentOutOfRangeException(nameof(length));
            Length = length;
        }

        internal void Clear()
        {
            Length = 0;
            depth = 0;
        }

        /// <summary>How many nodes are open; a line gets a tab for each.</summary>
        internal int Depth
        {
            get => depth;
            set => depth = value;
        }

        internal void OpenNode(string name)
        {
            Tabs();
            Append(name);
            Append(LineEnd);
            Tabs();
            AppendAscii('{');
            Append(LineEnd);
            depth++;
        }

        internal void CloseNode()
        {
            depth--;
            Tabs();
            AppendAscii('}');
            Append(LineEnd);
        }

        /// <summary>One value as <c>ConfigNode.AddValue(name, value)</c> keeps it: null is the empty
        /// text, line ends are dropped, a tab becomes a space and a curly bracket a square one
        /// (<c>CleanupInput</c>, <c>Value.SanitizeString</c>). The name is one of ours: stock's
        /// rules for an odd name are not applied.</summary>
        internal void Value(string name, string value)
        {
            Tabs();
            Append(name);
            Append(" = ");
            Append(Clean(value));
            Append(LineEnd);
        }

        /// <summary>What <c>node.Save</c> writes: the node's values and child nodes, without the
        /// node's own name and braces.</summary>
        internal void ContentsOf(ConfigNode node)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value value = node.values[i];
                Tabs();
                Append(value.name);
                Append(" = ");
                Append(value.value);
                Comment(value.comment);
                Append(LineEnd);
            }
            for (int i = 0; i < node.nodes.Count; i++)
            {
                ConfigNode child = node.nodes[i];
                Tabs();
                Append(child.name);
                Comment(child.comment);
                Append(LineEnd);
                Tabs();
                AppendAscii('{');
                Append(LineEnd);
                depth++;
                ContentsOf(child);
                CloseNode();
            }
        }

        internal void AppendBytes(ConfigNodeFileText other)
        {
            Reserve(other.Length);
            Buffer.BlockCopy(other.bytes, 0, bytes, Length, other.Length);
            Length += other.Length;
        }

        private static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\n' || c == '\r' || c == '\t' || c == '{' || c == '}')
                    return value.Replace("\n", "").Replace("\r", "").Replace("\t", " ")
                        .Replace('{', '[').Replace('}', ']');
            }
            return value;
        }

        private void Comment(string comment)
        {
            if (string.IsNullOrEmpty(comment))
                return;
            Append(" // ");
            Append(comment);
        }

        private void Tabs()
        {
            for (int i = 0; i < depth; i++)
                AppendAscii('\t');
        }

        private void AppendAscii(char c)
        {
            Reserve(1);
            bytes[Length++] = (byte)c;
        }

        private void Append(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            Reserve(text.Length);
            byte[] target = bytes;
            int at = Length;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 0x80)
                {
                    // Encoded whole, so a surrogate pair is never cut in two.
                    byte[] encoded = Encoding.UTF8.GetBytes(text);
                    Reserve(encoded.Length);
                    Buffer.BlockCopy(encoded, 0, bytes, Length, encoded.Length);
                    Length += encoded.Length;
                    return;
                }
                target[at + i] = (byte)c;
            }
            Length += text.Length;
        }

        private void Reserve(int more)
        {
            if (Length + more <= bytes.Length)
                return;
            Array.Resize(ref bytes, Math.Max(Length + more, bytes.Length * 2));
        }
    }
}
