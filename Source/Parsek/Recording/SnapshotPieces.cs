using System.Collections.Generic;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// A ghost file's text cut into pieces that are parsed one by one, so that a big craft does not stop
    /// the game for as long as stock's parser needs for all of it. Stock's parser takes a text line by line
    /// (decompiled ConfigNode.PreFormatConfig and RecurseFormat, KSP 1.12.5), so a node reads the same
    /// wherever it stands, as long as it is cut out as whole lines.
    /// </summary>
    internal static class SnapshotPieces
    {
        // The craft stands inside the codec's wrapper, so its own nodes, the parts, open at this depth.
        private const int CraftDepth = 2;

        private enum TextLine { Blank, Open, Close, Name, Other, SharedBrace }

        /// <summary>
        /// The craft without its nodes, then the nodes in their order, as many to a piece as reach
        /// <paramref name="pieceBytes"/>. One piece, the whole text, when it is not laid out as the codec
        /// writes it: one craft in one wrapper, its values before its nodes, every brace on a line of its own
        /// and the name of a node on the line before.
        /// </summary>
        internal static List<string> Cut(byte[] text, int pieceBytes)
        {
            var whole = new List<string> { Encoding.UTF8.GetString(text) };
            var nodes = new List<string>();
            int depth = 0;
            int opened = 0;
            int nodesFrom = -1;
            int nodesTo = -1;
            int pieceFrom = -1;
            int nameFrom = -1;
            for (int at = 0, next; at < text.Length; at = next)
            {
                int end = at;
                while (end < text.Length && text[end] != (byte)'\n' && text[end] != (byte)'\r')
                    end++;
                next = end < text.Length ? end + 1 : end;
                TextLine line = Read(text, at, end);
                if (line == TextLine.Blank)
                    continue;
                bool named = nameFrom >= 0 && line == TextLine.Open;
                // Between the craft's nodes there is nothing but the next node's name.
                if (line == TextLine.SharedBrace || line == TextLine.Open && !named
                    || depth == CraftDepth && nodesFrom >= 0 && (line == TextLine.Other || nameFrom >= 0 && !named))
                    return whole;
                if (line == TextLine.Open)
                {
                    if (depth < CraftDepth && opened++ != depth)
                        return whole;
                    if (depth == CraftDepth && pieceFrom < 0)
                        pieceFrom = nameFrom;
                    if (nodesFrom < 0)
                        nodesFrom = pieceFrom;
                    depth++;
                }
                else if (line == TextLine.Close)
                {
                    if (--depth < 0)
                        return whole;
                    if (depth == CraftDepth)
                    {
                        nodesTo = next;
                        if (next - pieceFrom >= pieceBytes)
                        {
                            nodes.Add(Encoding.UTF8.GetString(text, pieceFrom, next - pieceFrom));
                            pieceFrom = -1;
                        }
                    }
                }
                nameFrom = line == TextLine.Name ? at : -1;
            }
            if (depth != 0 || nodesTo < 0)
                return whole;
            if (pieceFrom >= 0)
                nodes.Add(Encoding.UTF8.GetString(text, pieceFrom, nodesTo - pieceFrom));
            nodes.Insert(0, Encoding.UTF8.GetString(text, 0, nodesFrom)
                + Encoding.UTF8.GetString(text, nodesTo, text.Length - nodesTo));
            return nodes;
        }

        private static TextLine Read(byte[] text, int from, int to)
        {
            while (from < to && IsSpace(text[from]))
                from++;
            while (from < to && IsSpace(text[to - 1]))
                to--;
            if (from == to)
                return TextLine.Blank;
            var line = TextLine.Name;
            for (int i = from; i < to; i++)
            {
                byte c = text[i];
                if (c == (byte)'{' || c == (byte)'}')
                    return to - from > 1 ? TextLine.SharedBrace : c == (byte)'{' ? TextLine.Open : TextLine.Close;
                // A value, a comment, or a character the parser may trim or drop.
                if (c == (byte)'=' || c == (byte)'/' || c >= 0x7F || c < (byte)' ' && c != (byte)'\t')
                    line = TextLine.Other;
            }
            return line;
        }

        private static bool IsSpace(byte c) => c == (byte)' ' || c == (byte)'\t';
    }
}
