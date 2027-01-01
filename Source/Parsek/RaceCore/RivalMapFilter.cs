using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A rival with a filter button.</summary>
    internal struct RivalSeat
    {
        internal string PlayerId;
        /// <summary>As the rival typed it.</summary>
        internal string Name;
        /// <summary>A row of <see cref="RaceLookTable"/>.</summary>
        internal int Look;
        internal int SiteSlot;
    }

    /// <summary>
    /// The rivals' filter buttons behind stock's own (design 7.7): what a click makes of the rivals whose button
    /// is off, and what the button says. The clicks are those of a stock filter button
    /// (<c>MapViewFiltering.FilterButton</c>, decompiled KSP 1.12.5), over the rivals alone.
    /// </summary>
    internal static class RivalMapFilter
    {
        /// <summary>A left click.</summary>
        internal static HashSet<string> Toggled(ICollection<string> off, string playerId)
        {
            var next = new HashSet<string>(off, StringComparer.Ordinal);
            if (!next.Remove(playerId))
                next.Add(playerId);
            return next;
        }

        /// <summary>A right click: this rival alone, or all of them when it is alone already.</summary>
        /// <param name="all">The rivals whose buttons can be clicked; the others stay as they are.</param>
        internal static HashSet<string> Alone(ICollection<string> all, ICollection<string> off, string playerId)
        {
            bool isAlone = !off.Contains(playerId);
            foreach (string id in all)
                isAlone &= id == playerId || off.Contains(id);
            var next = new HashSet<string>(off, StringComparer.Ordinal);
            foreach (string id in all)
            {
                if (isAlone || id == playerId)
                    next.Remove(id);
                else
                    next.Add(id);
            }
            return next;
        }

        /// <summary>
        /// The button's hover: the name as it was typed. Stock's tooltip reads rich text and passes its text
        /// through <c>Localizer.Format</c>, so a tag in a name is broken with a character without a width.
        /// </summary>
        internal static string Hover(string name, bool shown)
        {
            string typed = RaceText.ForDialog(RaceText.TypedName(name)).Replace("<", "<\u200B");
            return shown ? typed : typed + ": " + HiddenInWindow;
        }

        /// <summary>The Space Race window's switch is off, so there is nothing of the rival to filter.</summary>
        internal const string HiddenInWindow = "hidden in the Space Race window";
    }
}
