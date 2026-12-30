using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The purchase button of stock's "Unavailable Experimental Parts" launch window (owner
    /// ruling 2026-12-30, design 3.13 "Buying a ship's missing parts at launch"). Stock lists
    /// every part of the ship the career does not own and offers only "Unable to Launch". When
    /// some of them are unlocked in the tech tree and only not bought, the window gets one
    /// more button above it that buys those. A part whose tech is not researched is never
    /// bought: it stays in stock's list.
    ///
    /// <para>This file is the pure model: which listed parts the button buys, its label, its
    /// price, and the text it adds. The price counts each part type once, as stock's purchase
    /// does. The live reads and stock's window are <c>Patches/MissingPartsPurchasePatches.cs</c>.</para>
    /// </summary>
    internal static class StockUiMissingParts
    {
        internal const string Tag = "MissingParts";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One part type stock's window lists.</summary>
        internal struct ListedPart
        {
            /// <summary><c>AvailablePart.name</c>.</summary>
            internal string Name;
            internal string Title;
            /// <summary>The entry cost stock charges now (0 with entry purchases bypassed).</summary>
            internal double Cost;
            /// <summary>True when its tech is researched.</summary>
            internal bool Unlocked;
            /// <summary>Why a committed purchase that holds it refuses buying it, or null.</summary>
            internal string HeldWhy;
            /// <summary>The committed purchase an earlier one replaces, or null.</summary>
            internal CommittedFutureEntry LaterPurchase;
            /// <summary>The part names stock gives free with it (same tech), or null.</summary>
            internal IList<string> FreeWithIt;
        }

        /// <summary>What the window offers.</summary>
        internal struct Offer
        {
            /// <summary>The parts the button buys, in the window's order.</summary>
            internal List<ListedPart> Buy;
            /// <summary>How many part types the window lists.</summary>
            internal int Listed;
            internal double Total;
            /// <summary>The button's label, or null for no button.</summary>
            internal string Label;
            /// <summary>Why the button is greyed, or null.</summary>
            internal string Refusal;
            /// <summary>The text the window gains under stock's list, or null.</summary>
            internal string Note;

            internal bool HasButton { get { return Label != null; } }
            internal bool CanClick { get { return Label != null && Refusal == null; } }
        }

        /// <summary>The names in stock's comma-separated <c>identicalParts</c>, in the runtime
        /// form <c>PartLoader</c> looks up (stock's own replace and trim).</summary>
        internal static List<string> ParseIdenticalParts(string identicalParts)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(identicalParts)) return names;
            string[] raw = identicalParts.Split(',');
            for (int i = 0; i < raw.Length; i++)
            {
                string name = raw[i].Replace('_', '.').Trim();
                if (name.Length > 0) names.Add(name);
            }
            return names;
        }

        /// <summary>The identical parts stock gives free with a part: only those of the same
        /// tech node (PartListTooltipController.onPurchaseProceed). One of another node is
        /// bought, and charged, on its own.</summary>
        internal static List<string> FreeTwins(string identicalParts, string tech, Func<string, string> techOf)
        {
            List<string> names = ParseIdenticalParts(identicalParts);
            names.RemoveAll(n => !string.Equals(techOf(n), tech, StringComparison.Ordinal));
            return names;
        }

        /// <summary>What the parts cost together: each once, a part stock gives free with one
        /// bought before it at nothing.</summary>
        internal static double TotalCost(IList<ListedPart> buy)
        {
            double total = 0.0;
            var owned = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < buy.Count; i++)
            {
                if (!owned.Add(buy[i].Name)) continue;
                total += buy[i].Cost;
                if (buy[i].FreeWithIt == null) continue;
                for (int j = 0; j < buy[i].FreeWithIt.Count; j++) owned.Add(buy[i].FreeWithIt[j]);
            }
            return total;
        }

        /// <summary>
        /// The button's label. "Buy all parts" only when every listed part is bought; with some
        /// left (locked in the tech tree, or held by a committed purchase) it names the number.
        /// </summary>
        internal static string FormatLabel(int buyCount, int listedCount, double total)
        {
            if (buyCount <= 0) return null;
            string what = buyCount >= listedCount
                ? "all parts"
                : buyCount.ToString(IC) + (buyCount == 1 ? " unlocked part" : " unlocked parts");
            return "Buy " + what + " for " + ClickReservation.FormatAmount(StockPool.Funds, total) + " funds";
        }

        /// <summary>The parts the button would buy: unlocked and not held.</summary>
        internal static List<ListedPart> SelectBuyable(IList<ListedPart> listed)
        {
            var buy = new List<ListedPart>();
            for (int i = 0; i < listed.Count; i++)
                if (listed[i].Unlocked && listed[i].HeldWhy == null) buy.Add(listed[i]);
            return buy;
        }

        /// <summary>
        /// The offer over stock's list. <paramref name="funds"/> is what the player has now
        /// (NaN: no funds in this game), <paramref name="reserve"/> the click reservation's
        /// answer for the total, <paramref name="rndClosed"/> true while the R&amp;D building is
        /// destroyed (stock refuses every part purchase then).
        /// </summary>
        internal static Offer Build(IList<ListedPart> listed, double funds,
            Func<double, PurchaseRefusal> reserve, bool rndClosed, Func<double, string> formatDate)
        {
            var offer = new Offer { Listed = listed.Count, Buy = SelectBuyable(listed) };
            offer.Total = TotalCost(offer.Buy);
            offer.Label = FormatLabel(offer.Buy.Count, offer.Listed, offer.Total);

            var note = new StringBuilder();
            for (int i = 0; i < listed.Count; i++)
                if (listed[i].Unlocked && listed[i].HeldWhy != null)
                    AppendLine(note, listed[i].Title + ": " + listed[i].HeldWhy);

            if (offer.HasButton)
            {
                offer.Refusal = DecideRefusal(offer.Total, funds, reserve, rndClosed);
                // The refusal wins over an allowed-earlier note (owner ruling 2026-12-06).
                AppendLine(note, offer.Refusal ?? ReservationExplanation.PurchasesEarlierNote(
                    LaterPurchases(offer.Buy), offer.Buy.Count, formatDate));
            }
            offer.Note = note.Length > 0 ? note.ToString() : null;
            return offer;
        }

        private static string DecideRefusal(double total, double funds,
            Func<double, PurchaseRefusal> reserve, bool rndClosed)
        {
            if (rndClosed) return ReservationExplanation.PartPurchaseRnDClosed;
            if (double.IsNaN(funds) || !(total > 0.0)) return null;
            if (funds < total)
                return ReservationExplanation.NotEnoughFunds + " "
                    + ReservationExplanation.ClickReservePurchaseDetail(StockPool.Funds, total, funds);
            PurchaseRefusal r = reserve != null ? reserve(total) : default(PurchaseRefusal);
            return r.Refused ? ClickReservationGate.PurchaseReason(r) : null;
        }

        private static List<CommittedFutureEntry> LaterPurchases(IList<ListedPart> buy)
        {
            var rows = new List<CommittedFutureEntry>();
            for (int i = 0; i < buy.Count; i++)
                if (buy[i].LaterPurchase != null) rows.Add(buy[i].LaterPurchase);
            return rows;
        }

        private static void AppendLine(StringBuilder sb, string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }

        /// <summary>
        /// Whether a click may go ahead with <paramref name="now"/>, the offer re-read at the
        /// click: the button is still live and buys the same number of parts for no more than
        /// the window <paramref name="shown"/> said. Otherwise the window is shown again.
        /// </summary>
        internal static bool ClickMatches(Offer shown, Offer now)
        {
            return now.CanClick && now.Buy.Count == shown.Buy.Count && now.Total <= shown.Total;
        }

        internal static string Describe(Offer o)
        {
            var names = new List<string>();
            if (o.Buy != null)
                for (int i = 0; i < o.Buy.Count; i++) names.Add(o.Buy[i].Name);
            return "listed=" + o.Listed.ToString(IC) + " buyable=" + names.Count.ToString(IC)
                + " total=" + o.Total.ToString("R", IC)
                + " button=" + (o.HasButton ? (o.Refusal == null ? "live" : "greyed") : "none")
                + " label=\"" + (o.Label ?? "") + "\""
                + " parts=[" + string.Join(", ", names.ToArray()) + "]"
                + (o.Note != null ? " note=\"" + o.Note.Replace("\n", " | ") + "\"" : "");
        }
    }
}
