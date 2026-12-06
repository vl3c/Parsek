using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KSP.UI.Screens;
using KSP.UI.Screens.Editor;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// The block half of the part-purchase reservation (P1, docs/dev/research/
    /// stock-ui-reservation-overlays-2026-09-25.md, section 10 step 9): a part the
    /// committed timeline buys later cannot be bought now, because the walk would charge
    /// its entry cost twice and the ledger is never deduped (owner ruling D4). The stock
    /// part tooltip greys its purchase button and says why; the editor / R&amp;D purchase
    /// paths refuse with the same text. Every decision reads
    /// <see cref="StockUiReservationPredicates.IsPartPurchaseBlocked"/> over the one
    /// committed-future index, so the greyed set and the refused set cannot disagree.
    /// The state half is <c>KspStatePatcher.PatchPurchasedParts</c>.
    /// </summary>
    internal static class StockUiPartPurchase
    {
        internal const string Tag = "PartPurchasePatch";

        /// <summary>The decision for one part.</summary>
        internal struct Decision
        {
            internal string PartName;
            internal bool Blocked;
            /// <summary>The explanation body, or null when not blocked.</summary>
            internal string Why;
            internal string Title;
            /// <summary>The committed purchase's UT, or NaN.</summary>
            internal double UT;
            /// <summary>The allowed-earlier note (owner ruling 2026-12-06), or null: set only
            /// on an unblocked part whose committed purchase is left to the purchase state
            /// rule. Shown in the slot <see cref="Why"/> uses; a refusal clears it.</summary>
            internal string Note;
        }

        /// <summary>Pure: the decision for one part over the index.</summary>
        internal static Decision Decide(
            CommittedFutureIndex index, string partName, double currentUT,
            bool bypassEntryPurchase, bool purchasedInStock, Func<double, string> formatDate)
        {
            var d = new Decision { PartName = partName, UT = double.NaN };
            if (!StockUiReservationPredicates.IsPartPurchaseBlocked(
                    index, partName, currentUT, bypassEntryPurchase, purchasedInStock))
            {
                if (!bypassEntryPurchase && !purchasedInStock)
                    d.Note = StockUiReservationPredicates.NotePartPurchase(index, partName, currentUT, formatDate);
                return d;
            }
            var entry = StockUiReservationPredicates.EarlierPurchaseHolders(
                index, CommittedFutureKind.PartPurchase, partName, currentUT)[0];
            var text = ReservationExplanation.PartPurchase(entry, formatDate);
            d.Blocked = true;
            d.Why = text.Body;
            d.Title = text.Title;
            d.UT = entry != null ? entry.UT : double.NaN;
            return d;
        }

        /// <summary>Test seam for the stock "already purchased" read. Null in production.</summary>
        internal static Func<AvailablePart, bool> PurchasedInStockProviderForTesting;

        /// <summary>
        /// Whether stock shows the part purchased. <c>ResearchAndDevelopment.PartModelPurchased</c>
        /// answers true when no R&amp;D exists (sandbox), which correctly never blocks.
        /// </summary>
        internal static bool IsPurchasedInStock(AvailablePart ap)
        {
            var provider = PurchasedInStockProviderForTesting;
            if (provider != null) return provider(ap);
            return ResearchAndDevelopment.PartModelPurchased(ap);
        }

        /// <summary>The live decision: the current index, clock, difficulty and stock state.</summary>
        internal static Decision DecideLive(AvailablePart ap)
        {
            if (ap == null || string.IsNullOrEmpty(ap.name))
                return new Decision { UT = double.NaN };
            bool bypass = GameStateRecorder.IsBypassEntryPurchaseAfterResearch();
            bool purchased = IsPurchasedInStock(ap);
            var d = Decide(
                CommittedFutureIndexCache.Current,
                ap.name,
                CommittedFutureIndexCache.CurrentUT(),
                bypass,
                purchased,
                ReservationExplanation.DefaultDateFormatter);
            if (d.Blocked || bypass || purchased || !(ap.entryCost > 0))
                return d;
            return LayerReserve(d, ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, ap.entryCost,
                "part purchase " + ap.name));
        }

        /// <summary>
        /// Pure: the click-reservation layer of a part decision (committed-value rule 3): a
        /// part no committed purchase blocks is refused when buying it now would spend funds
        /// a later cost on the timeline, or an open contract's penalty while such a cost lies
        /// ahead, needs. The tooltip, the editor and R&amp;D backstops and purchase-all all
        /// read the decision, so the greyed set and the refused set stay one.
        /// </summary>
        internal static Decision LayerReserve(Decision d, PurchaseRefusal r)
        {
            if (d.Blocked || !r.Refused) return d;
            d.Blocked = true;
            d.Why = ClickReservationGate.PurchaseReason(r);
            d.Title = ReservationExplanation.ClickReserve().Title;
            d.UT = double.NaN;
            // The refusal wins over an allowed-earlier note (owner ruling 2026-12-06).
            d.Note = null;
            return d;
        }

        /// <summary>
        /// Pure: the purchase-all layer of a part decision. A part the single purchase allows
        /// earlier (<see cref="StockUiReservationPredicates.IsPartPurchaseBlocked"/> false) is
        /// still skipped by R&amp;D purchase-all while any committed purchase of it is ahead
        /// (<see cref="StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll"/>):
        /// purchase-all checks no total against the free funds, so it stays conservative. The
        /// skip text names the row and says to buy the part on its own.
        /// </summary>
        internal static Decision LayerPurchaseAll(
            Decision d, CommittedFutureIndex index, double currentUT,
            bool bypassEntryPurchase, bool purchasedInStock, Func<double, string> formatDate)
        {
            if (d.Blocked) return d;
            if (!StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll(
                    index, d.PartName, currentUT, bypassEntryPurchase, purchasedInStock))
                return d;
            var entry = StockUiReservationPredicates.CommittedPartPurchaseAfter(index, d.PartName, currentUT);
            var text = ReservationExplanation.PurchaseAllEarlierSkip(entry, formatDate);
            d.Blocked = true;
            d.Why = text.Body;
            d.Title = text.Title;
            d.UT = entry != null ? entry.UT : double.NaN;
            d.Note = null;
            return d;
        }

        /// <summary>The live purchase-all decision: <see cref="DecideLive"/> with
        /// <see cref="LayerPurchaseAll"/> on top. The purchase-all button, its dialog and the
        /// per-part backstop inside the purchase-all loop read it.</summary>
        internal static Decision DecideLivePurchaseAll(AvailablePart ap)
        {
            var d = DecideLive(ap);
            if (d.Blocked || ap == null || string.IsNullOrEmpty(ap.name)) return d;
            return LayerPurchaseAll(d, CommittedFutureIndexCache.Current, CommittedFutureIndexCache.CurrentUT(),
                GameStateRecorder.IsBypassEntryPurchaseAfterResearch(), IsPurchasedInStock(ap),
                ReservationExplanation.DefaultDateFormatter);
        }

        private static string TitleOf(AvailablePart ap)
        {
            if (ap == null) return "(unknown part)";
            return string.IsNullOrEmpty(ap.title) ? ap.name : ap.title;
        }

        /// <summary>
        /// The click backstop: true when buying <paramref name="ap"/> now must be refused,
        /// with the log line and (unless <paramref name="showDialog"/> is false) the blocked
        /// dialog carrying the same text as the greyed tooltip. Bypassed during action replay.
        /// </summary>
        internal static bool TryBlockPurchase(AvailablePart ap, string source, bool showDialog)
        {
            if (ap == null) return false;
            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, "Bypassing part purchase block for '" + ap.name + "' (" + source
                    + ") - action replay in progress");
                return false;
            }

            var d = InPurchaseAll ? DecideLivePurchaseAll(ap) : DecideLive(ap);
            var ic = CultureInfo.InvariantCulture;
            if (!d.Blocked)
            {
                if (d.Note != null)
                {
                    var left = StockUiReservationPredicates.PurchasesLeftToPurchaseRule(
                        CommittedFutureIndexCache.Current, CommittedFutureKind.PartPurchase, ap.name,
                        CommittedFutureIndexCache.CurrentUT());
                    ParsekLog.Info(Tag,
                        "Allowing part purchase: '" + ap.name + "' (" + TitleOf(ap) + ") source=" + source
                        + " - " + left.Count.ToString(ic) + " committed future purchase row(s) left to the purchase state rule"
                        + (left.Count > 0
                            ? " (first ut=" + left[0].UT.ToString("F0", ic) + " cseq=" + left[0].CaptureSequence.ToString(ic)
                              + " cost=" + left[0].Amount.ToString("F0", ic) + ")"
                            : "")
                        + ": charged now, the later row is not charged, laterRowFree="
                        + (left.Count > 0 && StockUiReservationPredicates.IsFreeOnTimeline(left[0]) ? "true" : "false")
                        + " nowUT="
                        + CommittedFutureIndexCache.CurrentUT().ToString("F0", ic));
                }
                return false;
            }

            ParsekLog.Info(Tag,
                "Blocking part purchase: '" + ap.name + "' (" + TitleOf(ap) + ") source=" + source
                + (double.IsNaN(d.UT) ? " - reserved for later costs" : " - committed future purchase ut=" + d.UT.ToString("F0", ic))
                + " nowUT=" + CommittedFutureIndexCache.CurrentUT().ToString("F0", ic)
                + " dialog=" + (showDialog ? "yes" : "no"));
            if (showDialog)
                CommittedActionDialog.ShowBlocked("Cannot purchase \"" + TitleOf(ap) + "\"", d.Why, null);
            return true;
        }

        // ---------------- the tooltip purchase button ----------------

        // Tooltips whose purchase buttons PARSEK disabled. Stock never writes
        // Button.interactable on these (it toggles between the two buttons with
        // SetActive), so a tooltip reused for another part is given its buttons back only
        // when Parsek was the one that took them.
        private static readonly HashSet<int> disabledTooltips = new HashSet<int>();

        /// <summary>What the tooltip's purchase buttons must be set to, or null to leave them.</summary>
        internal static bool? PurchaseButtonsInteractable(bool blocked, bool disabledByParsek)
        {
            if (blocked) return false;
            return disabledByParsek ? true : (bool?)null;
        }

        /// <summary>
        /// <c>PartListTooltip.Setup(AvailablePart, ...)</c> postfix: disable both purchase
        /// buttons (stock shows one of them, by affordability) for a blocked part; give them
        /// back on a later Setup for an unblocked part.
        /// </summary>
        internal static void ApplyTooltipButtons(PartListTooltip tooltip, AvailablePart ap)
        {
            if (tooltip == null) return;
            var d = DecideLive(ap);
            if (d.Blocked && GameStateRecorder.IsReplayingActions)
                return;
            int id = tooltip.GetInstanceID();
            bool? write = PurchaseButtonsInteractable(d.Blocked, disabledTooltips.Contains(id));
            if (!write.HasValue) return;
            SetTooltipButtonsInteractable(tooltip, write.Value);
            if (write.Value)
            {
                ParsekLog.VerboseRateLimited(Tag, "part-tooltip-restored",
                    "Part tooltip purchase buttons given back (" + (ap != null ? ap.name : "(none)") + ")");
            }
            else
            {
                ParsekLog.InfoRateLimited(Tag, "part-tooltip-greyed-" + d.PartName,
                    "Part tooltip purchase button disabled for '" + d.PartName + "' - "
                    + (double.IsNaN(d.UT) ? "reserved for later costs" : "committed future purchase ut="
                        + d.UT.ToString("F0", CultureInfo.InvariantCulture)) + " why=\"" + d.Why + "\"");
            }
        }

        /// <summary>True when Parsek disabled this tooltip's purchase buttons.</summary>
        internal static bool IsTooltipDisabled(int tooltipInstanceId)
        {
            return disabledTooltips.Contains(tooltipInstanceId);
        }

        /// <summary>
        /// Writes both purchase buttons of <paramref name="tooltip"/> and records whether
        /// Parsek holds them disabled. One record for the part and the upgrade path, because
        /// stock reuses one tooltip for both kinds of icon.
        /// </summary>
        internal static void SetTooltipButtonsInteractable(PartListTooltip tooltip, bool interactable)
        {
            if (tooltip == null) return;
            int id = tooltip.GetInstanceID();
            SetInteractable(tooltip.buttonPurchase, interactable);
            SetInteractable(tooltip.buttonPurchaseRed, interactable);
            if (interactable) disabledTooltips.Remove(id);
            else disabledTooltips.Add(id);
        }

        /// <summary>
        /// Appends <paramref name="why"/> to the tooltip's stock <c>textGreyoutMessage</c>
        /// label, enabling the label when stock left it off.
        /// </summary>
        internal static void AppendTooltipGreyoutReason(PartListTooltip tooltip, string why, string what)
        {
            object label = StockUiText.LabelField(tooltip, typeof(PartListTooltip), "textGreyoutMessage");
            if (label == null) return;
            var behaviour = label as Behaviour;
            if (behaviour != null && !behaviour.enabled)
                behaviour.enabled = true;
            string existing = StockUiText.Get(label);
            StockUiText.Set(label, StockUiText.AppendReason(existing, why, what));
        }

        private static void SetInteractable(Button button, bool interactable)
        {
            if (button != null && button.interactable != interactable)
                button.interactable = interactable;
        }

        /// <summary>
        /// <c>PartListTooltipController.CreateTooltip</c> postfix: the reason goes in the
        /// stock <c>textGreyoutMessage</c> label. <c>CreateTooltip</c> runs <c>Setup</c> and
        /// then, for an icon that is not greyed, enables that label with an empty text
        /// (a greyed icon gets stock's greyout message instead), so the reason is written
        /// here, after both, and appended to any stock message.
        /// </summary>
        internal static void ApplyTooltipReason(PartListTooltip tooltip, EditorPartIcon partIcon)
        {
            if (tooltip == null || partIcon == null || !partIcon.isPart || partIcon.isEmptySlot) return;
            var d = DecideLive(partIcon.partInfo);
            if (!d.Blocked)
            {
                // The allowed-earlier note, text only, in the same slot (owner ruling 2026-12-06).
                if (d.Note != null)
                    AppendTooltipGreyoutReason(tooltip, d.Note, "part tooltip note");
                return;
            }
            AppendTooltipGreyoutReason(tooltip, d.Why, "part tooltip greyout message");
        }

        // ---------------- R&D "purchase all parts" ----------------

        private static int purchaseAllDepth;

        /// <summary>True while stock's R&amp;D purchase-all loop runs; the per-part
        /// backstop then skips a blocked part without its own dialog.</summary>
        internal static bool InPurchaseAll => purchaseAllDepth > 0;

        internal static void EnterPurchaseAll() { purchaseAllDepth++; }

        internal static void ExitPurchaseAll() { if (purchaseAllDepth > 0) purchaseAllDepth--; }

        /// <summary>
        /// Whether the purchase-all button is disabled: only when every part still to buy is
        /// blocked, so a click could buy nothing. With some parts free to buy the button
        /// stays live and the blocked ones are skipped with a dialog.
        /// </summary>
        internal static bool ShouldDisablePurchaseAll(int unpurchasedCount, int blockedCount)
        {
            return unpurchasedCount > 0 && blockedCount >= unpurchasedCount;
        }

        /// <summary>The unpurchased assigned parts of an R&amp;D tech, each with its purchase-all
        /// decision (<see cref="DecideLivePurchaseAll"/>).</summary>
        internal static List<KeyValuePair<AvailablePart, Decision>> UnpurchasedDecisions(RDTech tech)
        {
            var result = new List<KeyValuePair<AvailablePart, Decision>>();
            if (tech == null || tech.partsAssigned == null) return result;
            for (int i = 0; i < tech.partsAssigned.Count; i++)
            {
                var ap = tech.partsAssigned[i];
                if (ap == null) continue;
                if (tech.partsPurchased != null && tech.partsPurchased.Contains(ap)) continue;
                result.Add(new KeyValuePair<AvailablePart, Decision>(ap, DecideLivePurchaseAll(ap)));
            }
            return result;
        }

        /// <summary>
        /// The purchase-all dialog body: one line per skipped part, its title and the same
        /// sentence its own tooltip shows. Pure.
        /// </summary>
        internal static string BuildPurchaseAllSkipReason(IList<KeyValuePair<string, ReservationText>> skipped)
        {
            if (skipped == null || skipped.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < skipped.Count; i++)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(skipped[i].Key).Append(": ").Append(skipped[i].Value.Body);
            }
            return sb.ToString();
        }

        /// <summary>
        /// <c>RDController.ActionButtonClick("purchase")</c> prefix: stock buys every
        /// unpurchased part of the node through <c>RDTech.PurchasePart</c>. The blocked
        /// ones are skipped there (<see cref="InPurchaseAll"/>) and named in ONE dialog
        /// here; the rest are bought as stock would.
        /// </summary>
        internal static void BeginPurchaseAll(RDController controller)
        {
            EnterPurchaseAll();
            if (GameStateRecorder.IsReplayingActions) return;
            var node = controller != null ? controller.node_selected : null;
            var decisions = UnpurchasedDecisions(node != null ? node.tech : null);
            var skipped = new List<KeyValuePair<string, ReservationText>>();
            var names = new List<string>();
            for (int i = 0; i < decisions.Count; i++)
            {
                if (!decisions[i].Value.Blocked) continue;
                var ap = decisions[i].Key;
                names.Add(ap.name);
                skipped.Add(new KeyValuePair<string, ReservationText>(TitleOf(ap),
                    new ReservationText { Title = decisions[i].Value.Title, Fact = decisions[i].Value.Why }));
            }
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag,
                "R&D purchase all: node=" + (node != null && node.tech != null ? node.tech.techID : "(none)")
                + " unpurchased=" + decisions.Count.ToString(ic)
                + " skippedBlocked=" + skipped.Count.ToString(ic)
                + (names.Count > 0 ? " skipped=[" + string.Join(", ", names.ToArray()) + "]" : ""));
            if (skipped.Count == 0) return;
            CommittedActionDialog.ShowBlocked(
                skipped.Count == decisions.Count
                    ? "Cannot purchase these parts"
                    : "Some parts were not purchased",
                BuildPurchaseAllSkipReason(skipped),
                null);
        }

        /// <summary>
        /// <c>RDController.UpdatePanel</c> postfix, researched node: disable the
        /// purchase-all button when every part still to buy is blocked. Returns true when
        /// Parsek disabled it (the caller greys it).
        /// </summary>
        internal static bool ApplyPurchaseAllBlock(RDController controller)
        {
            if (controller == null || controller.actionButton == null) return false;
            var node = controller.node_selected;
            if (node == null || !node.IsResearched || node.tech == null) return false;
            if (GameStateRecorder.IsReplayingActions) return false;
            var decisions = UnpurchasedDecisions(node.tech);
            int blocked = 0;
            for (int i = 0; i < decisions.Count; i++)
                if (decisions[i].Value.Blocked) blocked++;
            if (!ShouldDisablePurchaseAll(decisions.Count, blocked)) return false;
            controller.actionButton.Enable(false);
            ParsekLog.InfoRateLimited(Tag, "rnd-purchase-all-disabled-" + node.tech.techID,
                "R&D purchase-all button disabled for " + node.tech.techID + " - all "
                + decisions.Count.ToString(CultureInfo.InvariantCulture)
                + " unpurchased part(s) have a committed future purchase");
            return true;
        }

        internal static void ResetForTesting()
        {
            disabledTooltips.Clear();
            purchaseAllDepth = 0;
            PurchasedInStockProviderForTesting = null;
            StockUiPartUpgradePurchase.ResetForTesting();
        }
    }
}
