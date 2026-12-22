using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Which Parsek window is in front, for the Esc key (<see cref="ParsekEscapeClose"/>).
    /// IMGUI keeps its own window order but exposes no read of it, so Parsek keeps a
    /// matching one: a window moves to the front when it appears (the first draw after it
    /// was not drawn) and when a mouse press lands on it. Every window draws through
    /// ParsekUiScale.Window, which feeds both.
    ///
    /// <para>A rank is a counter value: higher is further in front. A window that was
    /// never drawn has no rank (-1). Entries are never removed; a closed window simply
    /// stops being drawn, and the Esc router only considers windows drawn within
    /// <see cref="OpenMaxFrameAge"/> frames.</para>
    /// </summary>
    internal static class ParsekWindowFocus
    {
        /// <summary>
        /// Frames a window's last draw keeps it counted as open. The Esc check runs in
        /// Update, before the frame's OnGUI, so the newest draw it can see is last frame's;
        /// one frame of slack on top. Equal to ParsekUiScale.DrawnWindowRectMaxFrameAge (a
        /// unit test pins the two); a literal so this class names no other window type.
        /// </summary>
        internal const int OpenMaxFrameAge = 2;

        private static readonly Dictionary<int, int> lastDrawFrameById = new Dictionary<int, int>();
        private static readonly Dictionary<int, long> rankById = new Dictionary<int, long>();
        private static long nextRank;
        private static int lastAnyDrawFrame = int.MinValue;
        private static int layerResumeFrame = int.MinValue;
        private static int lastMouseDownFrame = int.MinValue;
        private static Vector2 lastMouseDownPoint;

        /// <summary>
        /// Records a draw of window <paramref name="id"/> at <paramref name="frame"/>. A
        /// window not drawn within <see cref="OpenMaxFrameAge"/> frames before this one
        /// has just appeared, so it moves to the front, unless the whole Parsek layer was
        /// hidden and is coming back (the pause menu, the hidden game UI): then every
        /// window that had a place keeps it, and only a window never seen goes in front.
        /// </summary>
        internal static void NoteDrawn(int id, int frame)
        {
            if (frame != lastAnyDrawFrame)
            {
                if (lastAnyDrawFrame != int.MinValue && frame - lastAnyDrawFrame > OpenMaxFrameAge)
                    layerResumeFrame = frame;
                lastAnyDrawFrame = frame;
            }
            int last;
            bool seen = lastDrawFrameById.TryGetValue(id, out last);
            bool reappeared = seen && frame - last > OpenMaxFrameAge;
            if (!seen || (reappeared && frame != layerResumeFrame))
                BringToFront(id);
            lastDrawFrameById[id] = frame;
        }

        /// <summary>Whether window <paramref name="id"/> was drawn within
        /// <see cref="OpenMaxFrameAge"/> frames of <paramref name="frame"/>.</summary>
        internal static bool WasDrawnRecently(int id, int frame)
        {
            int last;
            if (!lastDrawFrameById.TryGetValue(id, out last))
                return false;
            int age = frame - last;
            return age >= 0 && age <= OpenMaxFrameAge;
        }

        /// <summary>The window's rank (higher is further in front), or -1 when it never drew.</summary>
        internal static long RankOf(int id)
        {
            long rank;
            return rankById.TryGetValue(id, out rank) ? rank : -1;
        }

        internal static void BringToFront(int id)
        {
            rankById[id] = ++nextRank;
        }

        /// <summary>
        /// A mouse press at <paramref name="physicalPoint"/>: the front-most of
        /// <paramref name="idsUnderPoint"/> (the windows drawn there) moves to the front,
        /// the way IMGUI raises the window a press lands on. One press is handled once,
        /// however many window calls see the same event. Returns the raised id, or null
        /// when the press hit no Parsek window or was already handled.
        /// </summary>
        internal static int? NoteMouseDown(Vector2 physicalPoint, int frame, IList<int> idsUnderPoint)
        {
            if (frame == lastMouseDownFrame && physicalPoint == lastMouseDownPoint)
                return null;
            lastMouseDownFrame = frame;
            lastMouseDownPoint = physicalPoint;
            int? front = FrontMost(idsUnderPoint);
            if (front.HasValue)
                BringToFront(front.Value);
            return front;
        }

        /// <summary>Pure: the id with the highest rank in <paramref name="ids"/>; ties
        /// (two unranked windows) go to the later one. Null for an empty list.</summary>
        internal static int? FrontMost(IList<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return null;
            int best = ids[0];
            long bestRank = RankOf(best);
            for (int i = 1; i < ids.Count; i++)
            {
                long r = RankOf(ids[i]);
                if (r >= bestRank)
                {
                    best = ids[i];
                    bestRank = r;
                }
            }
            return best;
        }

        internal static void ResetForTesting()
        {
            lastDrawFrameById.Clear();
            rankById.Clear();
            nextRank = 0;
            lastAnyDrawFrame = int.MinValue;
            layerResumeFrame = int.MinValue;
            lastMouseDownFrame = int.MinValue;
            lastMouseDownPoint = default(Vector2);
        }
    }
}
