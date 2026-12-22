using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The expand / collapse caret of Parsek's tree rows, and the one rule that keeps a row with
    /// no caret in line with its siblings that have one: a caret-less row reserves the caret's
    /// slot, so every label of one tree level starts at the same x (owner, 2026-12-03).
    ///
    /// A caret drawn as its own control pairs <see cref="DrawSlot"/> with
    /// <see cref="ReserveSlot"/>: the empty slot is a layout rect measured in the caret's own
    /// style and width, never a <c>GUILayout.Space</c>. A space carries no margin, so a label
    /// after it becomes the first margined cell of its group, and IMGUI drops that label's left
    /// margin (the group's own margin comes from the space, which has none): the label then
    /// starts a margin left of a sibling whose label follows a caret. A caret drawn inside a label's own text (caret, space, name) pairs
    /// with <see cref="InlineEmptySlot"/>, the same prefix drawn invisible.
    /// </summary>
    internal static class TreeCaret
    {
        internal const string ExpandedGlyph = "\u25bc";
        internal const string CollapsedGlyph = "\u25b6";

        /// <summary>The inline prefix a caret-in-text row writes in front of its label.</summary>
        internal const string InlinePrefixCollapsed = CollapsedGlyph + " ";

        // What the empty slot is measured with: the caret glyph itself, so the reserved rect is
        // the caret's own height in that style as well as its width.
        private static readonly GUIContent SlotMeasure = new GUIContent(CollapsedGlyph);

        /// <summary>Down while open, right while closed. Pure.</summary>
        internal static string Glyph(bool expanded)
        {
            return expanded ? ExpandedGlyph : CollapsedGlyph;
        }

        /// <summary>
        /// A caret style made from a body cell style: the cell's font, vertical padding and
        /// vertical margins, so the glyph shares the text's line box and a caret row keeps the
        /// row pitch of every other row (a horizontal group takes the smallest vertical margin
        /// among its cells); no horizontal padding or margin, so the slot is exactly its width;
        /// never wrapped, so a glyph wider than the slot's content area cannot drop to a second
        /// line under the label.
        /// </summary>
        internal static GUIStyle BuildSlotStyle(GUIStyle cell)
        {
            return new GUIStyle(cell)
            {
                padding = new RectOffset(0, 0, cell.padding.top, cell.padding.bottom),
                margin = new RectOffset(0, 0, cell.margin.top, cell.margin.bottom),
                wordWrap = false,
                clipping = TextClipping.Overflow,
            };
        }

        /// <summary>
        /// Draws one row's caret slot: the caret button when the row has one, else the empty
        /// slot. True when the caret was clicked this event.
        /// </summary>
        internal static bool DrawSlot(bool hasCaret, GUIContent caret, GUIStyle style, float width)
        {
            if (!hasCaret)
            {
                ReserveSlot(style, width);
                return false;
            }
            return GUILayout.Button(caret, style, GUILayout.Width(width));
        }

        /// <summary>
        /// Reserves the rect a caret of this style and width takes, margins included, and draws
        /// nothing in it.
        /// </summary>
        internal static void ReserveSlot(GUIStyle style, float width)
        {
            GUILayoutUtility.GetRect(SlotMeasure, style, GUILayout.Width(width));
        }

        /// <summary>
        /// What a caret-less row writes where a sibling writes its inline caret (glyph and space): the same
        /// glyphs at zero alpha, so they take exactly the caret's width in whatever font the
        /// style draws, and nothing shows. Needs a rich-text style (<see cref="RichTextCopy"/>),
        /// and every piece of player text on that label passed through
        /// <see cref="MissionPresentation.EscapeRichText"/>.
        /// </summary>
        internal const string InlineEmptySlot = "<color=#00000000>" + InlinePrefixCollapsed + "</color>";

        /// <summary>The inline caret (glyph and space) of a row that has one, else the invisible
        /// <see cref="InlineEmptySlot"/>. Pure.</summary>
        internal static string InlineCaret(bool hasCaret, bool expanded)
        {
            return hasCaret ? Glyph(expanded) + " " : InlineEmptySlot;
        }

        /// <summary>A copy of a style that reads rich text, for a label that carries
        /// <see cref="InlineEmptySlot"/>.</summary>
        internal static GUIStyle RichTextCopy(GUIStyle style)
        {
            return new GUIStyle(style) { richText = true };
        }
    }
}
