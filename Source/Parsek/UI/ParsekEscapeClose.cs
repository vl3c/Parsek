using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One Parsek window the Esc key can close: its IMGUI id, whether it is open, and the
    /// action its own Close button takes. A picker names the window it belongs to in
    /// <see cref="ParentName"/>; the main window carries <see cref="IsMain"/>.
    /// </summary>
    internal sealed class EscClosableWindow
    {
        internal readonly string Name;
        internal readonly Func<int> WindowId;
        internal readonly Func<bool> IsOpen;
        internal readonly Action Close;
        internal readonly string ParentName;
        internal readonly bool IsMain;

        internal EscClosableWindow(string name, Func<int> windowId, Func<bool> isOpen, Action close,
            string parentName = null, bool isMain = false)
        {
            Name = name;
            WindowId = windowId;
            IsOpen = isOpen;
            Close = close;
            ParentName = parentName;
            IsMain = isMain;
        }
    }

    /// <summary>An open window as <see cref="ParsekEscapeClose.Decide"/> sees it.</summary>
    internal struct EscapeCloseCandidate
    {
        internal string Name;
        internal string ParentName;
        internal bool IsMain;
        internal long FocusRank;
    }

    internal enum EscapeCloseOutcome
    {
        /// <summary>Esc is not Parsek's: stock handles it as if Parsek were not there.</summary>
        None,
        /// <summary>A Parsek text field had the keyboard: Esc only leaves it.</summary>
        LeaveTextField,
        /// <summary>Close the one window in <see cref="EscapeCloseDecision.Target"/>.</summary>
        CloseWindow,
        /// <summary>Close the main window and with it every Parsek window.</summary>
        CloseAll,
    }

    internal struct EscapeCloseDecision
    {
        internal EscapeCloseOutcome Outcome;
        /// <summary>Index into the candidate list for CloseWindow / CloseAll; -1 otherwise.</summary>
        internal int Target;
        internal string Reason;

        /// <summary>Whether this press was Parsek's, so stock must not also act on it.</summary>
        internal bool Consumed => Outcome != EscapeCloseOutcome.None;
    }

    /// <summary>
    /// The Esc key for Parsek windows (the rules, player terms):
    /// <list type="number">
    /// <item>Each press closes one Parsek window, the one in front (last opened or clicked),
    /// exactly as its Close button does.</item>
    /// <item>A picker closes before the window it belongs to.</item>
    /// <item>While a Parsek text field has the keyboard, Esc only leaves the field.</item>
    /// <item>When the main window is in front, or is the last Parsek window open, Esc closes
    /// it, and closing the main window closes every Parsek window.</item>
    /// <item>A press Parsek used never also reaches stock (the pause menu, a Space Center
    /// building screen); with no Parsek window open Esc is stock's.</item>
    /// <item>The pause menu or any stock popup dialog open: Esc is theirs.</item>
    /// </list>
    /// The live side (key read, stock swallow) is <c>ParsekEscapeRouter</c> in Controllers;
    /// this file holds the pure decision and the window table read.
    /// </summary>
    internal static class ParsekEscapeClose
    {
        internal const string Tag = "EscClose";

        internal static EscapeCloseDecision Decide(bool pauseMenuOpen, bool stockDialogOpen,
            bool textFieldFocused, IList<EscapeCloseCandidate> open)
        {
            if (open == null || open.Count == 0)
                return None("no-parsek-window");
            if (pauseMenuOpen)
                return None("pause-menu-open");
            if (stockDialogOpen)
                return None("stock-dialog-open");
            if (textFieldFocused)
                return new EscapeCloseDecision
                {
                    Outcome = EscapeCloseOutcome.LeaveTextField,
                    Target = -1,
                    Reason = "text-field-focused",
                };

            int front = 0;
            for (int i = 1; i < open.Count; i++)
            {
                if (open[i].FocusRank >= open[front].FocusRank)
                    front = i;
            }

            // A picker stays in front of the window it belongs to: when that window (or a
            // picker of a picker) is in front, Esc closes the open picker first.
            string reason = "front";
            for (int guard = 0; guard < open.Count; guard++)
            {
                int child = FindOpenChild(open, open[front].Name);
                if (child < 0) break;
                front = child;
                reason = "picker-of-front";
            }

            bool onlyMainLeft = true;
            for (int i = 0; i < open.Count; i++)
            {
                if (!open[i].IsMain) { onlyMainLeft = false; break; }
            }

            if (open[front].IsMain || onlyMainLeft)
                return new EscapeCloseDecision
                {
                    Outcome = EscapeCloseOutcome.CloseAll,
                    Target = front,
                    Reason = open[front].IsMain ? "main-in-front" : "last-window",
                };
            return new EscapeCloseDecision
            {
                Outcome = EscapeCloseOutcome.CloseWindow,
                Target = front,
                Reason = reason,
            };
        }

        private static int FindOpenChild(IList<EscapeCloseCandidate> open, string parentName)
        {
            int best = -1;
            for (int i = 0; i < open.Count; i++)
            {
                if (open[i].ParentName == null || open[i].ParentName != parentName)
                    continue;
                if (best < 0 || open[i].FocusRank >= open[best].FocusRank)
                    best = i;
            }
            return best;
        }

        private static EscapeCloseDecision None(string reason)
            => new EscapeCloseDecision { Outcome = EscapeCloseOutcome.None, Target = -1, Reason = reason };

        /// <summary>
        /// The windows of <paramref name="windows"/> that are open AND drew within
        /// <see cref="ParsekWindowFocus.OpenMaxFrameAge"/> frames of
        /// <paramref name="frame"/> (what the player can see), with their focus ranks, in
        /// table order; <paramref name="openTable"/> receives the matching table rows.
        /// </summary>
        internal static List<EscapeCloseCandidate> CollectOpen(IList<EscClosableWindow> windows,
            int frame, List<EscClosableWindow> openTable)
        {
            var result = new List<EscapeCloseCandidate>();
            if (windows == null)
                return result;
            for (int i = 0; i < windows.Count; i++)
            {
                EscClosableWindow w = windows[i];
                if (w == null || !w.IsOpen())
                    continue;
                int id = w.WindowId();
                if (!ParsekWindowFocus.WasDrawnRecently(id, frame))
                    continue;
                result.Add(new EscapeCloseCandidate
                {
                    Name = w.Name,
                    ParentName = w.ParentName,
                    IsMain = w.IsMain,
                    FocusRank = ParsekWindowFocus.RankOf(id),
                });
                openTable?.Add(w);
            }
            return result;
        }

        /// <summary>The open-window names, front first, for the log line.</summary>
        internal static string FormatOpenList(IList<EscapeCloseCandidate> open)
        {
            if (open == null || open.Count == 0)
                return "none";
            var sorted = new List<EscapeCloseCandidate>(open);
            sorted.Sort((a, b) => b.FocusRank.CompareTo(a.FocusRank));
            var names = new string[sorted.Count];
            for (int i = 0; i < sorted.Count; i++)
                names[i] = sorted[i].Name;
            return string.Join(",", names);
        }
    }
}
