using System;

namespace Parsek
{
    /// <summary>
    /// Which stock notices a Mission Rewatch hides (todo REWATCH-SCIENCE-NOTICES,
    /// docs/dev/design-mission-rewatch.md 16). The rewatch flight is the real game: a ground
    /// station left on another world, a Sentinel telescope or a loaded lab goes on working while
    /// the clock warps through years, and stock tells the player about it. The visit ends on a
    /// copy of the save, so the progress behind such a notice is thrown away; only the notice is
    /// hidden, stock's own event runs on.
    /// <para>On screen the hiding goes by SOURCE, not by text: the patched stock methods open a
    /// scope (<see cref="EnterSource"/>) and a message posted inside it is hidden, in every game
    /// language. The mailbox (stock's <c>MessageSystem</c>) takes no new message at all in the
    /// visit: every stock post there reports career progress (contracts, strategies, world firsts,
    /// anomalies, the kept copy of a science message). Parsek posts nothing there, and a Parsek
    /// screen message is never hidden, whatever scope is open.</para>
    /// </summary>
    internal static class RewatchStockNotices
    {
        /// <summary>The prefix every Parsek screen message carries.</summary>
        internal const string ParsekPrefix = "[Parsek]";

        private static int sourceDepth;
        private static string sourceName;

        /// <summary>The outermost stock source now posting, or null.</summary>
        internal static string OpenSource => sourceDepth > 0 ? sourceName : null;

        /// <summary>A stock source starts. A nested one (a transmission submitting its science) keeps the outer name.</summary>
        internal static void EnterSource(string name)
        {
            if (sourceDepth == 0)
                sourceName = name;
            sourceDepth++;
        }

        internal static void ExitSource()
        {
            if (sourceDepth > 0)
                sourceDepth--;
            if (sourceDepth == 0)
                sourceName = null;
        }

        /// <summary>
        /// Pure: whether a screen message is hidden: only in the visit's flight, only when a
        /// listed stock source is posting it, and never a Parsek one (a Parsek handler of a
        /// stock event can post inside the scope).
        /// </summary>
        internal static bool ShouldHideScreen(string text, bool inVisitFlight, string openSource)
        {
            return inVisitFlight && openSource != null
                && (text == null || !text.StartsWith(ParsekPrefix, StringComparison.Ordinal));
        }

        /// <summary>Pure: whether a mailbox message is refused.</summary>
        internal static bool ShouldHideMail(bool inVisitFlight)
        {
            return inVisitFlight;
        }

        internal static string FormatHiddenScreen(string source, string text)
        {
            return "Stock notice hidden during the rewatch: source=" + source + " '" + OneLine(text) + "'";
        }

        internal static string FormatHiddenMail(string title, string source)
        {
            return "Mailbox message hidden during the rewatch: '" + OneLine(title) + "' source=" + (source ?? "(stock)");
        }

        private static string OneLine(string text)
        {
            return (text ?? "").Replace("\r", "").Replace("\n", " ");
        }
    }
}
