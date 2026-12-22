using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// R&amp;D tech tree annotation on stock mechanisms (docs/dev/research/
    /// stock-ui-reservation-overlays-2026-09-25.md, section 5): a node a committed future
    /// researches gets a tinted stock icon (mark), the explanation appended to its stock
    /// hover tooltip and to the side panel's stock description (why), and a
    /// non-interactable Research button (block at the control). The mark and the block
    /// read the same predicate the <c>TechResearchPatch</c> backstop reads
    /// (<see cref="StockUiReservationPredicates.IsTechResearchBlocked"/>), through
    /// <see cref="StockUiDecorationQuery.ForRnD"/>.
    /// </summary>
    internal static class StockUiRnDDecoration
    {
        private const string Tag = "StockUiOverlay";

        /// <summary>The mark tint of a node's stock icon (RGB; the stock alpha is kept).</summary>
        internal static readonly Color MarkTint = new Color(1.0f, 0.84f, 0.22f, 1.0f);

        private const float TintTolerance = 0.01f;

        /// <summary>
        /// The icon colour a node should carry after stock's <c>SetButtonState</c> ran.
        /// Marked: the mark tint at the stock alpha. Unmarked: stock's colour, except that a
        /// FADED node keeps the previous RGB (stock only rewrites its alpha), so a node whose
        /// mark cleared still carries the tint and is reset to white at the stock alpha.
        /// Returns false when the colour is already right.
        /// </summary>
        internal static bool TryComputeIconColor(bool marked, Color current, out Color next)
        {
            if (marked)
            {
                next = new Color(MarkTint.r, MarkTint.g, MarkTint.b, current.a);
                return !SameRgb(current, next);
            }
            if (SameRgb(current, MarkTint))
            {
                next = new Color(1f, 1f, 1f, current.a);
                return true;
            }
            next = current;
            return false;
        }

        internal static bool SameRgb(Color a, Color b)
        {
            return Math.Abs(a.r - b.r) <= TintTolerance
                && Math.Abs(a.g - b.g) <= TintTolerance
                && Math.Abs(a.b - b.b) <= TintTolerance;
        }

        /// <summary>
        /// Whether the side panel's Research button is disabled. The same
        /// <c>actionButton</c> is the "purchase all parts" button on a researched node and
        /// is hidden on a FADED one (<c>RDController.UpdatePanel</c>), so only the research
        /// state is touched.
        /// </summary>
        internal static bool ShouldDisableResearch(bool blocked, bool isResearched, bool isFaded)
        {
            return blocked && !isResearched && !isFaded;
        }

        /// <summary>
        /// Whether Research is disabled for a TIMELINE science shortage: a researchable node
        /// that no committed row holds, whose cost the live pool covers but the effective
        /// free science does not (<see cref="Patches.TechResearchPatch.IsScienceShort"/>, the
        /// predicate the click gate refuses with). Stock never greys Research for science
        /// (<c>RDController.UpdatePanel</c> enables it for every researchable node and
        /// <c>RDTech.ResearchTech</c> refuses at the click), so without this Parsek's refusal
        /// had no mark. A plain shortage stays stock's: no grey, no tooltip. The mark is
        /// re-derived on every <c>UpdatePanel</c>: node select, and the tree refresh
        /// (<c>RDTechTree.RefreshUI</c>) that research and the overlay's timeline-change
        /// refresh run. A live-pool change with no ledger change leaves it as drawn until
        /// the next of those.
        /// </summary>
        internal static bool ShouldDisableResearchForScience(
            bool committedBlocked, bool isResearched, bool isFaded, bool scienceShort)
        {
            return !committedBlocked && !isResearched && !isFaded && scienceShort;
        }

        /// <summary>The science-shortage reason on the disabled Research button: the
        /// refusal sentence and its numbers, the same text the refused-click dialog shows.</summary>
        internal static string ScienceShortageReason(double cost, double free)
        {
            return ReservationExplanation.ScienceShortage().Body + " "
                + ReservationExplanation.ScienceShortageDetail(cost, free);
        }

        // The science-shortage reason of the node the side panel shows, set by the
        // UpdatePanel block and read by the button tooltip sync right after it.
        private static string shortageTechId;
        private static string shortageWhy;

        // ---------------- live applicators (Harmony postfix bodies) ----------------

        private static string TechIdOf(RDNode node)
        {
            return node != null && node.tech != null ? node.tech.techID : null;
        }

        /// <summary><c>RDNode.UpdateGraphics</c> postfix: tint or un-tint the stock icon.</summary>
        internal static void ApplyNodeMark(RDNode node)
        {
            if (node == null || !node.treeNode || node.graphics == null) return;
            string techId = TechIdOf(node);
            if (string.IsNullOrEmpty(techId)) return;
            var d = StockUiLiveSnapshot.Current.Tech(techId);
            Color current = node.graphics.GetIconColor();
            Color next;
            if (TryComputeIconColor(d.Marked, current, out next))
            {
                node.graphics.SetIconColor(next);
                ParsekLog.VerboseRateLimited(Tag, "rnd-tint-" + techId,
                    "R&D node " + techId + (d.Marked ? " tinted (committed future research)" : " tint cleared")
                    + " state=" + node.state);
            }
        }

        /// <summary><c>RDNode.GetTooltipCaption</c> postfix: append the explanation.</summary>
        internal static string AppendNodeTooltip(RDNode node, string caption)
        {
            if (node == null || !node.treeNode) return caption;
            string techId = TechIdOf(node);
            if (string.IsNullOrEmpty(techId)) return caption;
            var d = StockUiLiveSnapshot.Current.Tech(techId);
            if (d.Marked) return StockUiText.AppendReason(caption, d.Why, "R&D node tooltip");
            string note = NoteToShow(node, d);
            return note != null ? StockUiText.AppendReason(caption, note, "R&D node tooltip note") : caption;
        }

        /// <summary>
        /// The allowed-earlier note a node shows (owner ruling 2026-12-06), or null: only on
        /// an unresearched, unfaded node no committed row blocks, and never while the science
        /// click check would refuse the research (the refusal text wins,
        /// <see cref="ShowsResearchNote"/>).
        /// </summary>
        private static string NoteToShow(RDNode node, StockUiDecoration d)
        {
            if (d.Note == null || node == null || node.tech == null) return null;
            double free;
            bool shortNow = !node.IsResearched && node.state != RDNode.State.FADED
                && Patches.TechResearchPatch.IsScienceShort(node.tech.scienceCost, out free);
            return ShowsResearchNote(d.Blocked, d.Note, node.IsResearched, node.state == RDNode.State.FADED, shortNow)
                ? d.Note : null;
        }

        /// <summary>Pure: whether a node shows its allowed-earlier note: a note exists, the
        /// node is not blocked, researched or faded, and science is not short.</summary>
        internal static bool ShowsResearchNote(bool blocked, string note, bool isResearched, bool isFaded, bool scienceShort)
        {
            return !string.IsNullOrEmpty(note) && !blocked && !isResearched && !isFaded && !scienceShort;
        }

        /// <summary>
        /// <c>RDController.UpdatePanel</c> postfix: stock re-enables Research every time a
        /// node is shown, so the block is re-applied after it. Returns true when Parsek
        /// disabled the button (the caller greys it, <see cref="SyncActionButtonGreyed"/>).
        /// </summary>
        internal static bool ApplyPanelBlock(RDController controller)
        {
            if (controller == null || controller.actionButton == null) return false;
            RDNode node = controller.node_selected;
            string techId = TechIdOf(node);
            if (string.IsNullOrEmpty(techId)) return false;
            var d = StockUiLiveSnapshot.Current.Tech(techId);
            bool faded = node.state == RDNode.State.FADED;
            shortageTechId = null;
            shortageWhy = null;
            if (!ShouldDisableResearch(d.Blocked, node.IsResearched, faded))
                return ApplyScienceShortageBlock(controller, node, techId, d.Blocked, faded);
            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, "R&D Research button block bypassed for " + techId + " - action replay in progress");
                return false;
            }
            controller.actionButton.Enable(false);
            ParsekLog.InfoRateLimited(Tag, "rnd-research-disabled-" + techId,
                "R&D Research button disabled for " + techId + " - committed future research ut="
                + d.UT.ToString("F0", CultureInfo.InvariantCulture) + " why=\"" + d.Why + "\"");
            return true;
        }

        /// <summary>
        /// The science-shortage half of the panel block
        /// (<see cref="ShouldDisableResearchForScience"/>): disables Research when the click
        /// gate would refuse it for science, and keeps the reason for the button's tooltip.
        /// Bypassed during an action replay, as the gate is.
        /// </summary>
        private static bool ApplyScienceShortageBlock(
            RDController controller, RDNode node, string techId, bool committedBlocked, bool faded)
        {
            if (node.IsResearched || faded || committedBlocked || node.tech == null) return false;
            if (GameStateRecorder.IsReplayingActions) return false;
            float cost = node.tech.scienceCost;
            double free;
            bool shortNow = Patches.TechResearchPatch.IsScienceShort(cost, out free);
            if (!ShouldDisableResearchForScience(committedBlocked, node.IsResearched, faded, shortNow))
                return false;
            controller.actionButton.Enable(false);
            shortageTechId = techId;
            shortageWhy = ScienceShortageReason(cost, free);
            ParsekLog.InfoRateLimited(Tag, "rnd-research-science-short-" + techId,
                "R&D Research button disabled for " + techId + " - science short cost="
                + cost.ToString("F1", CultureInfo.InvariantCulture) + " free="
                + free.ToString("F1", CultureInfo.InvariantCulture) + " why=\"" + shortageWhy + "\"");
            return true;
        }

        /// <summary>
        /// After every <c>RDController.UpdatePanel</c>: grey the side panel's action button
        /// exactly when Parsek disabled it for the node on show (Research or purchase-all),
        /// else give back the stock look Parsek saved. The button is a <c>UIStateButton</c>
        /// whose research / purchase states draw no distinct disabled look, so a
        /// Parsek-disabled button looked live without this.
        /// </summary>
        internal static void SyncActionButtonGreyed(RDController controller, bool disabledByParsek)
        {
            if (controller == null || controller.actionButton == null) return;
            StockUiGreyedButton.Sync(controller.actionButton.Button, disabledByParsek, "R&D actionButton");
        }

        /// <summary>
        /// After every <c>RDController.UpdatePanel</c>: the reason on the side panel's action
        /// button's stock tooltip while Parsek disables it (Research: the node's explanation;
        /// purchase-all: one line per blocked part, the purchase-all dialog's text), else the
        /// stock tooltip back.
        /// </summary>
        internal static void SyncActionButtonReason(RDController controller, bool disabledByParsek)
        {
            if (controller == null || controller.actionButton == null) return;
            string why = null;
            if (disabledByParsek)
            {
                RDNode node = controller.node_selected;
                if (node != null && node.IsResearched)
                {
                    var skipped = new List<KeyValuePair<string, ReservationText>>();
                    foreach (var pair in StockUiPartPurchase.UnpurchasedDecisions(node.tech))
                    {
                        if (!pair.Value.Blocked) continue;
                        skipped.Add(new KeyValuePair<string, ReservationText>(pair.Key.title ?? pair.Key.name,
                            new ReservationText { Title = pair.Value.Title, Fact = pair.Value.Why }));
                    }
                    why = StockUiPartPurchase.BuildPurchaseAllSkipReason(skipped);
                }
                else
                {
                    string techId = TechIdOf(node);
                    if (!string.IsNullOrEmpty(techId))
                    {
                        why = StockUiLiveSnapshot.Current.Tech(techId).Why;
                        if (string.IsNullOrEmpty(why) && string.Equals(techId, shortageTechId, StringComparison.Ordinal))
                            why = shortageWhy;
                    }
                }
            }
            StockUiReasonTooltip.Sync(controller.actionButton, disabledByParsek, why, controller, "R&D actionButton");
        }

        /// <summary>
        /// <c>RDController.ShowNodePanel</c> postfix: stock rewrites the side panel's
        /// description on every show, then the explanation is appended beside the disabled
        /// Research button.
        /// </summary>
        internal static void AppendPanelDescription(RDController controller, RDNode node)
        {
            if (controller == null || node == null) return;
            string techId = TechIdOf(node);
            if (string.IsNullOrEmpty(techId)) return;
            var d = StockUiLiveSnapshot.Current.Tech(techId);
            string why = d.Marked ? d.Why : NoteToShow(node, d);
            if (why == null) return;
            object description = StockUiText.LabelField(controller, typeof(RDController), "node_description");
            string text = StockUiText.Get(description);
            if (text == null) return;
            StockUiText.Set(description, StockUiText.AppendReason(text, why,
                d.Marked ? "R&D node description" : "R&D node description note"));
        }

        /// <summary>
        /// One pass log for the open tree: <c>decorate screen=RnD tab=Tree items=N marked=M
        /// blocked=B</c> plus one Verbose line per marked node. Called after
        /// <c>RDTechTree.RefreshUI</c> and once after the tree spawns, never per node.
        /// </summary>
        internal static void LogPass(RDController controller, string reason)
        {
            if (controller == null || controller.nodes == null) return;
            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < controller.nodes.Count; i++)
            {
                string id = TechIdOf(controller.nodes[i]);
                if (!string.IsNullOrEmpty(id) && seen.Add(id)) ids.Add(id);
            }
            var snapshot = StockUiLiveSnapshot.Current;
            var decorations = StockUiDecorationQuery.ForRnD(snapshot.Index, snapshot.UT, ids,
                ReservationExplanation.DefaultDateFormatter);
            ParsekLog.Verbose(Tag, "R&D decoration pass (" + (reason ?? "refresh") + ")");
            StockUiDecorationQuery.LogPass(StockUiScreen.RnD, new[] { StockUiDecorationQuery.RnDTab }, decorations);
        }
    }
}
