using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The text that explains one reservation: a short <see cref="Title"/> (a status in the
    /// Kerbals window's words, for a label or a tooltip header) and a <see cref="Body"/>, the
    /// one sentence both the hover and the refused-click dialog show, so they say the same
    /// thing. Since the owner's 2026-09-27 wording the whole sentence is the
    /// <see cref="Fact"/>; <see cref="Rule"/> and <see cref="WayOut"/> are kept for the
    /// composition only and are empty for every builder.
    /// </summary>
    internal struct ReservationText
    {
        internal string Title;
        internal string Fact;
        internal string Rule;
        internal string WayOut;

        /// <summary>Fact, rule and way out, space-joined; empty parts are skipped.</summary>
        internal string Body
        {
            get
            {
                var sb = new StringBuilder();
                Append(sb, Fact);
                Append(sb, Rule);
                Append(sb, WayOut);
                return sb.ToString();
            }
        }

        private static void Append(StringBuilder sb, string part)
        {
            if (string.IsNullOrEmpty(part)) return;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(part);
        }
    }

    /// <summary>
    /// What a reserved kerbal's explanation needs to know about the flight that holds him.
    /// </summary>
    internal struct KerbalHold
    {
        /// <summary>The holding flight's display name, or null.</summary>
        internal string FlightName;
        /// <summary>How the holding flight ends for this kerbal.</summary>
        internal KerbalEndState EndState;
        /// <summary>The reservation's end (<c>KerbalReservation.ReservedUntilUT</c>);
        /// +inf for an open-ended hold.</summary>
        internal double ReleaseUT;
        /// <summary>The slot owner the kerbal is reserved for, or null / his own name.</summary>
        internal string SlotOwner;
        /// <summary>The reserved kerbal.</summary>
        internal string KerbalName;
    }

    /// <summary>
    /// One pure builder per reservation kind
    /// (docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md, section 6). Owner
    /// wording of 2026-09-27: the sentence starts with the participle, then the exact date
    /// and time (the compact date with hour and minute), then "blocked by timeline until
    /// then."; a kerbal reads "Reserved by timeline for 'Flight' until DATE.". No
    /// append-only rule sentence, no way-out sentence, and never "committed", "your
    /// timeline" or "the timeline" (the committed flight's name may appear). Dates go
    /// through an injectable formatter; production passes <see cref="DefaultDateFormatter"/>
    /// (<c>KerbalsWindowUI.FormatRowDate</c>, i.e. <c>KSPUtil.PrintDateCompact</c> with the
    /// time of day). Crew wording follows the Kerbals window (one crew vocabulary).
    /// </summary>
    internal static class ReservationExplanation
    {
        /// <summary>The closing clause of every dated block (a marker the in-game cells read).</summary>
        internal const string BlockedByTimeline = "blocked by timeline";

        /// <summary>The closing clause of a dated block: the item happens on that date.</summary>
        internal const string BlockedUntilThen = ", " + BlockedByTimeline + " until then.";

        /// <summary>The closing clause of a block with no end date to name.</summary>
        internal const string BlockedEnd = ", " + BlockedByTimeline + ".";

        /// <summary>The opening of every held-kerbal sentence (a marker the in-game cells read).</summary>
        internal const string ReservedByTimeline = "Reserved by timeline";

        /// <summary>The production date formatter.</summary>
        internal static readonly Func<double, string> DefaultDateFormatter = ut => KerbalsWindowUI.FormatRowDate(ut);

        /// <summary>
        /// The production date-only formatter for a stock row too narrow for the time of day
        /// (a Mission Control row, the crew dialog's status line): stock's own compact date
        /// without the time, <c>KSPUtil.PrintDateCompact(ut, false)</c>, e.g. <c>Y1, D03</c>.
        /// </summary>
        internal static readonly Func<double, string> DateOnlyFormatter = ut =>
        {
            try { return KSPUtil.PrintDateCompact(ut, false)?.Trim(); }
            catch { return null; }
        };

        /// <summary>
        /// A reservation title without its date, for a hover whose sentence already carries
        /// the date (a stock tooltip draws the title in bold above the sentence, so a dated
        /// title said the date twice): <c>Reserved until X</c> and <c>Lost until X</c> lose
        /// the <c>until</c> part, <c>Hired on X</c> becomes <c>Hired later</c>. An undated
        /// title comes back unchanged.
        /// </summary>
        internal static string UndatedTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return title;
            int until = title.IndexOf(" until ", StringComparison.Ordinal);
            if (until > 0) return title.Substring(0, until);
            int on = title.IndexOf(" on ", StringComparison.Ordinal);
            if (on > 0) return title.Substring(0, on) + " later";
            return title;
        }

        /// <summary>A calendar date; invariant whole seconds only when no formatter is given.</summary>
        internal static string FormatDate(double ut, Func<double, string> formatDate)
        {
            string text = formatDate != null ? formatDate(ut) : null;
            if (!string.IsNullOrEmpty(text)) return text;
            return "UT " + ut.ToString("F0", CultureInfo.InvariantCulture);
        }

        /// <summary><c>&lt;Participle&gt; on &lt;date&gt;, blocked by timeline until then.</c>
        /// with the title <c>&lt;Participle&gt; on &lt;date&gt;</c>.</summary>
        private static ReservationText Dated(string participle, double ut, Func<double, string> formatDate)
        {
            string head = participle + " on " + FormatDate(ut, formatDate);
            return new ReservationText { Title = head, Fact = head + BlockedUntilThen };
        }

        /// <summary>
        /// The Timeline row hover's hold sentence for a FUTURE ledger row that holds a stock
        /// control: <c>Holds &lt;control&gt; until &lt;row date&gt;.</c>, or null when the row is
        /// not ahead of <paramref name="currentUT"/> or holds nothing. Every "holds" answer is
        /// the click-block predicate itself over the same <see cref="CommittedFutureIndex"/>
        /// the blocks read (<see cref="StockUiReservationPredicates"/>,
        /// <see cref="StrategyReservationPredicates"/>), so the Timeline never names a hold
        /// stock does not enforce. The row's own date is repeated because the first future
        /// row's time column shows a countdown, not a date. A part purchase depends on live
        /// stock state (difficulty, already purchased), so the caller passes the live
        /// decision as <paramref name="partPurchaseBlocked"/>; null reads no part hold. A
        /// strategy's Administration buttons depend on whether stock has it active now
        /// (<paramref name="strategyActiveNow"/>): an inactive strategy offers only Activate,
        /// an active one only Deactivate; null reads it as unknown, which names Activate for
        /// an activation row and Deactivate for a deactivation row. A facility repair's
        /// block depends on the building being destroyed NOW, which the row cannot know, so
        /// a repair row never claims one. A facility level change names the Rebuild, and the
        /// Upgrade too only when the row itself holds it (a Rebuild, or an upgrade with no
        /// capture number; owner ruling 2026-12-06). A research, part or part upgrade row
        /// names its control only when the row itself holds it (no capture number, whatever it
        /// costs, <c>StockUiReservationPredicates.HoldsEarlierPurchase</c>), and a row the walk does
        /// not count (<see cref="TimelineEntry.IsEffective"/> false) names nothing.
        /// </summary>
        internal static string ForTimelineRow(
            TimelineEntry entry, CommittedFutureIndex index, double currentUT,
            Func<double, string> formatDate, Func<string, bool> partPurchaseBlocked = null,
            Func<string, bool> strategyActiveNow = null, Func<string, bool> upgradePurchaseBlocked = null)
        {
            if (entry == null || entry.Action == null || index == null) return null;
            if (!CommittedFutureIndex.IsFuture(entry.UT, currentUT)) return null;
            // A row the walk does not count holds nothing it can name (owner ruling
            // 2026-12-06, "not counted, not named"); its hover says why it is not counted.
            if (!entry.IsEffective) return null;
            CommittedFutureKind kind;
            string key;
            if (!CommittedFutureIndex.TryClassify(entry.Action, out kind, out key)) return null;
            string control = TimelineHeldControl(
                kind, key, index, currentUT, partPurchaseBlocked, strategyActiveNow, upgradePurchaseBlocked,
                entry.Action);
            if (control == null) return null;
            return TimelineHoldsPrefix + control + " until " + FormatDate(entry.UT, formatDate) + ".";
        }

        /// <summary>The opening of every Timeline hold sentence.</summary>
        internal const string TimelineHoldsPrefix = "Holds ";

        /// <summary>The stock control a future row of (kind, key) holds now, or null.
        /// <paramref name="row"/> is the hovered ledger row, read where the hold depends on the
        /// row itself (a facility level change); null answers for the key.</summary>
        internal static string TimelineHeldControl(
            CommittedFutureKind kind, string key, CommittedFutureIndex index, double currentUT,
            Func<string, bool> partPurchaseBlocked, Func<string, bool> strategyActiveNow = null,
            Func<string, bool> upgradePurchaseBlocked = null, GameAction row = null)
        {
            switch (kind)
            {
                case CommittedFutureKind.TechResearch:
                    // Only a row that itself holds the research (no capture number; owner
                    // ruling 2026-12-06, a free unlock included) names it.
                    return StockUiReservationPredicates.IsTechResearchBlocked(index, key, currentUT)
                        && (row == null || StockUiReservationPredicates.HoldsEarlierPurchase(row.CaptureSequence))
                        ? "Research in R&D" : null;
                case CommittedFutureKind.ContractAccept:
                    return StockUiReservationPredicates.IsContractAcceptBlocked(index, key, currentUT)
                        ? "Accept and Decline in Mission Control" : null;
                case CommittedFutureKind.ContractComplete:
                case CommittedFutureKind.ContractFail:
                case CommittedFutureKind.ContractCancel:
                    return StockUiReservationPredicates.IsContractCancelBlocked(index, key, currentUT)
                        ? "Cancel in Mission Control" : null;
                case CommittedFutureKind.FacilityUpgrade:
                {
                    // Any later level change holds the Rebuild. The Upgrade is held only by a
                    // later Rebuild or an upgrade row with no capture number (owner ruling
                    // 2026-12-06): an ordinary upgrade row leaves an earlier upgrade to the
                    // purchase state rule, so its own hover names the Rebuild alone.
                    if (!StockUiReservationPredicates.IsFacilityRebuildBlocked(index, key, null, currentUT))
                        return null;
                    bool upgradeHeld = StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, key, currentUT)
                        && (row == null
                            || StockUiReservationPredicates.HoldsFacilityUpgrade(row.FacilityDowngrade, row.CaptureSequence));
                    return upgradeHeld ? "Upgrade and Rebuild on this facility" : "Rebuild on this facility";
                }
                case CommittedFutureKind.KerbalHire:
                    return StockUiReservationPredicates.IsKerbalHireBlocked(index, key, currentUT)
                        ? "Hire in the Astronaut Complex" : null;
                case CommittedFutureKind.KerbalDismissal:
                    return StockUiReservationPredicates.IsKerbalDismissalPending(index, key, currentUT)
                        ? "Dismiss and crew assignment for this kerbal" : null;
                case CommittedFutureKind.StrategyActivate:
                {
                    // Stock offers Activate on an inactive strategy and Deactivate on an
                    // active one, so the hold names the button the player can see: an active
                    // strategy's refused Deactivate (any future row of it raises that), else
                    // EvaluateActivation's first refusal (FutureActivation).
                    if (index == null
                        || index.FirstFuture(CommittedFutureKind.StrategyActivate, key, currentUT) == null)
                        return null;
                    bool active = strategyActiveNow != null && strategyActiveNow(key);
                    if (active)
                        return StrategyReservationPredicates.IsDeactivationBlocked(index, key, currentUT)
                            ? "Deactivate in Administration" : null;
                    return "Activate in Administration";
                }
                case CommittedFutureKind.StrategyDeactivate:
                    // Deactivate is refused only on the player path, and only an active
                    // strategy offers it; a strategy known inactive now holds nothing here.
                    if (strategyActiveNow != null && !strategyActiveNow(key)) return null;
                    return StrategyReservationPredicates.IsDeactivationBlocked(index, key, currentUT)
                        ? "Deactivate in Administration" : null;
                case CommittedFutureKind.PartPurchase:
                    return partPurchaseBlocked != null && partPurchaseBlocked(key)
                        && (row == null || StockUiReservationPredicates.HoldsEarlierPurchase(row.CaptureSequence))
                        ? "Purchase for this part" : null;
                case CommittedFutureKind.PartUpgradePurchase:
                    return upgradePurchaseBlocked != null && upgradePurchaseBlocked(key)
                        && (row == null || StockUiReservationPredicates.HoldsEarlierPurchase(row.CaptureSequence))
                        ? "Purchase for this part upgrade" : null;
                default:
                    return null;
            }
        }

        /// <summary>A part entry purchase timeline makes later (P1).</summary>
        internal static ReservationText PartPurchase(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Purchased", entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>A part upgrade purchase the timeline makes later.</summary>
        internal static ReservationText PartUpgradePurchase(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Purchased", entry != null ? entry.UT : 0.0, formatDate);
        }

        internal static ReservationText Tech(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Researched", entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>The accept explanation; the Decline refusal and the Mission Control
        /// detail panel read the same text.</summary>
        internal static ReservationText ContractAccept(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Accepted", entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>
        /// An Active contract timeline resolves later (owner ruling D7, section 7.3): the
        /// Cancel refusal, the Mission Control detail panel and the Active-row label read the
        /// same text. The participle follows the row's kind: Completed / Failed / Cancelled,
        /// Expired for a fail that is the deadline running out (the Timeline's "Expired"),
        /// and Ended for stock ending the contract because its requirements no longer hold
        /// (the Timeline's "Ended"); any other kind reads as a completion.
        /// </summary>
        internal static ReservationText ContractResolution(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            string participle;
            switch (entry != null ? entry.Kind : CommittedFutureKind.ContractComplete)
            {
                case CommittedFutureKind.ContractFail:
                    participle = entry.DeadlineExpiry ? "Expired" : "Failed";
                    break;
                case CommittedFutureKind.ContractCancel:
                    participle = entry.RequirementsLost ? "Ended" : "Cancelled";
                    break;
                default:
                    participle = "Completed";
                    break;
            }
            return Dated(participle, entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>
        /// Accepting a contract now would leave no Mission Control slot for a contract
        /// timeline accepts later (section 4 "C2"). <paramref name="starvedAccept"/> is the
        /// earliest such accept; its title and agent are named when the row carries them
        /// (several offers can share one title, and the agent is what Mission Control shows
        /// beside each). The detail panel, the Accept backstop and Contract Configurator's
        /// refusal all read this text.
        /// </summary>
        internal static ReservationText ContractSlot(CommittedFutureEntry starvedAccept, Func<double, string> formatDate)
        {
            string date = FormatDate(starvedAccept != null ? starvedAccept.UT : 0.0, formatDate);
            string what = starvedAccept != null && starvedAccept.Title != null
                ? "'" + starvedAccept.Title + "'"
                : "a contract";
            if (starvedAccept != null && starvedAccept.AgentTitle != null)
                what += " (" + starvedAccept.AgentTitle + ")";
            return new ReservationText
            {
                Title = "Slot needed from " + date,
                Fact = "Slot needed from " + date + " for " + what + BlockedEnd
            };
        }

        /// <summary>
        /// The Upgrade explanation over the rows that hold the facility's Upgrade (UT
        /// ascending): the level changes the timeline makes later that hold it (Rebuilds, and
        /// upgrade rows with no capture number; owner ruling 2026-12-06, which leaves an
        /// ordinary numbered upgrade to the purchase state rule) and the repairs that cover
        /// the current destruction. The block lifts once the clock passes the last one, so
        /// every row is listed, earliest first: <c>Upgraded to level 2 on A and to level 3 on
        /// B</c>, <c>Rebuilt to level 1 on A and upgraded to level 2 on B</c>.
        /// </summary>
        internal static ReservationText FacilityUpgrade(
            IReadOnlyList<CommittedFutureEntry> futureUpgrades, Func<double, string> formatDate)
        {
            return FacilityRows(futureUpgrades, "Upgraded", formatDate);
        }

        /// <summary>
        /// The Rebuild explanation: every committed future row that holds the facility menu's
        /// "Rebuild lvl N" (its level changes, and the repairs that cover its current
        /// destruction, which the Rebuild's free repair would rewrite), UT ascending. One kind
        /// alone reads exactly as the Upgrade block or a repair row does (<c>Repaired on ...</c>).
        /// </summary>
        internal static ReservationText FacilityRebuild(
            IReadOnlyList<CommittedFutureEntry> blockingRows, Func<double, string> formatDate)
        {
            return FacilityRows(blockingRows, "Changed", formatDate);
        }

        /// <summary>
        /// One sentence over facility rows (level changes and repairs), earliest first: the
        /// participle opens each run of rows of one kind (<c>Upgraded</c>, <c>Rebuilt</c>,
        /// <c>Repaired</c>; lower case after the first), a level change names its level, and a
        /// repair run lists its distinct dates (<c>Repaired on A and B</c>). The title is the
        /// earliest row's participle and date. <paramref name="emptyParticiple"/> words the
        /// undated fallback for an empty list.
        /// </summary>
        private static ReservationText FacilityRows(
            IReadOnlyList<CommittedFutureEntry> rows, string emptyParticiple, Func<double, string> formatDate)
        {
            if (rows == null || rows.Count == 0)
                return new ReservationText
                {
                    Title = emptyParticiple + " later",
                    Fact = emptyParticiple + " later" + BlockedEnd
                };

            return new ReservationText
            {
                Title = FacilityParticiple(rows[0]) + " on " + FormatDate(rows[0].UT, formatDate),
                Fact = FacilityRowsPhrase(rows, formatDate) + BlockedUntilThen
            };
        }

        /// <summary>The row list of <see cref="FacilityRows"/> without its closing clause
        /// (<c>Upgraded to level 2 on A and to level 3 on B</c>). Rows must be non-empty.</summary>
        private static string FacilityRowsPhrase(IReadOnlyList<CommittedFutureEntry> rows, Func<double, string> formatDate)
        {
            var parts = new List<string>();
            var repairDates = new HashSet<string>(StringComparer.Ordinal);
            string previous = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                string participle = FacilityParticiple(row);
                string date = FormatDate(row != null ? row.UT : 0.0, formatDate);
                bool repair = row != null && row.Kind == CommittedFutureKind.FacilityRepair;
                if (repair && !repairDates.Add(date)) continue;

                string tail = repair ? date : LevelPhrase(row) + "on " + date;
                if (participle == previous)
                {
                    parts.Add(tail);
                    continue;
                }
                string head = parts.Count == 0 ? participle : participle.ToLowerInvariant();
                parts.Add(head + " " + (repair ? "on " + date : tail));
                previous = participle;
            }
            return JoinAnd(parts);
        }

        // ---------------- allowed-earlier notes (owner ruling 2026-12-06) ----------------

        /// <summary>The closing of a note's first sentence: the row is on timeline, not a
        /// block (the owner's "on the timeline", in the house wording that never says
        /// "the timeline").</summary>
        internal const string OnTimeline = " on timeline.";

        /// <summary>The closing of a note's first sentence when the row it names costs
        /// nothing on timeline (a free unlock, a part bought free with a paid sibling, a
        /// repair that came free with a level change).</summary>
        internal const string OnTimelineAtNoCost = " on timeline at no cost.";

        /// <summary>The opening of every note's second sentence (a marker the in-game cells
        /// and the harness lanes read).</summary>
        internal const string EarlierNoteMarker = "You can ";

        /// <summary>
        /// The note a stock control carries when Parsek leaves it clickable because the
        /// action is allowed earlier than the timeline does it (owner ruling 2026-12-06): the
        /// row's own fact (<c>&lt;Participle&gt; on &lt;date&gt; on timeline.</c>), then what the
        /// player can do and what it costs the later row. Text only, in the slot the block
        /// reason uses; no tint, no greyed state. Two sentences by the owner's example.
        /// </summary>
        private static string EarlierNote(string fact, string verb, string laterRow)
        {
            return fact + OnTimeline + " " + EarlierNoteMarker + verb + " earlier: " + laterRow + " is then not charged.";
        }

        /// <summary>
        /// The note when the row it names is free on timeline (owner ruling 2026-12-06 23:32:
        /// a later free row does not block paying earlier, it is the player's choice):
        /// <c>&lt;fact&gt; on timeline at no cost. You can &lt;verb&gt; earlier, but you pay for
        /// it now.</c>
        /// </summary>
        private static string EarlierNoteFree(string fact, string verb)
        {
            return fact + OnTimelineAtNoCost + " " + EarlierNoteMarker + verb + " earlier, but you pay for it now.";
        }

        private static bool IsFree(CommittedFutureEntry row)
        {
            return StockUiReservationPredicates.IsFreeOnTimeline(row);
        }

        /// <summary>The R&amp;D node's note: <c>Researched on D on timeline. You can research
        /// earlier: the later research is then not charged.</c>, or for a free unlock
        /// <c>Researched on D on timeline at no cost. You can research earlier, but you pay for
        /// it now.</c> Null for a null row.</summary>
        internal static string TechEarlierNote(CommittedFutureEntry row, Func<double, string> formatDate)
        {
            if (row == null) return null;
            string fact = "Researched on " + FormatDate(row.UT, formatDate);
            return IsFree(row) ? EarlierNoteFree(fact, "research") : EarlierNote(fact, "research", "the later research");
        }

        /// <summary>A part's or a part upgrade's note: <c>Purchased on D on timeline. You can
        /// purchase earlier: the later purchase is then not charged.</c>, or for a free row
        /// <c>Purchased on D on timeline at no cost. You can purchase earlier, but you pay for
        /// it now.</c> Null for a null row.</summary>
        internal static string PurchaseEarlierNote(CommittedFutureEntry row, Func<double, string> formatDate)
        {
            if (row == null) return null;
            string fact = "Purchased on " + FormatDate(row.UT, formatDate);
            return IsFree(row) ? EarlierNoteFree(fact, "purchase") : EarlierNote(fact, "purchase", "the later purchase");
        }

        /// <summary>
        /// The launch window's note over the committed purchases its one button would come
        /// before (<paramref name="partCount"/> parts bought at once). One part reads as
        /// <see cref="PurchaseEarlierNote"/>; several give the number: <c>2 of the 3 unlocked
        /// parts are purchased later on timeline. You can purchase earlier: the later purchases
        /// are then not charged.</c> Null when no part has such a row.
        /// </summary>
        internal static string PurchasesEarlierNote(
            IReadOnlyList<CommittedFutureEntry> rows, int partCount, Func<double, string> formatDate)
        {
            if (rows == null || rows.Count == 0) return null;
            if (partCount <= 1) return PurchaseEarlierNote(rows[0], formatDate);
            int free = 0;
            for (int i = 0; i < rows.Count; i++)
                if (IsFree(rows[i])) free++;
            string all = partCount.ToString(CultureInfo.InvariantCulture) + " unlocked parts ";
            string fact = rows.Count >= partCount
                ? "The " + all + "are purchased later"
                : rows.Count.ToString(CultureInfo.InvariantCulture) + " of the " + all
                    + (rows.Count == 1 ? "is" : "are") + " purchased later";
            if (free == rows.Count) return EarlierNoteFree(fact, "purchase");
            string later = free > 0 ? "you pay for it now, and no later purchase is charged."
                : rows.Count == 1 ? "the later purchase is then not charged."
                : "the later purchases are then not charged.";
            return fact + OnTimeline + " " + EarlierNoteMarker + "purchase earlier: " + later;
        }

        /// <summary>A live button is greyed because the player's own funds do not cover it.</summary>
        internal const string NotEnoughFunds = "Not enough funds.";

        /// <summary>The launch window's button is greyed while stock refuses every part
        /// purchase (the R&amp;D building is destroyed).</summary>
        internal const string PartPurchaseRnDClosed = "Repair Research and Development to buy parts.";

        /// <summary>
        /// The Upgrade button's note over the counted upgrade rows an upgrade now is left to
        /// the purchase state rule for (walk order), or null for none: one row reads
        /// <c>Upgraded to level 2 on D on timeline. You can upgrade earlier: the later upgrade
        /// is then not charged.</c>; several rows list each level and date, and the later
        /// clause names an upgrade to a level the facility already has, the walk's rule.
        /// </summary>
        internal static string FacilityUpgradeEarlierNote(
            IReadOnlyList<CommittedFutureEntry> rows, Func<double, string> formatDate)
        {
            if (rows == null || rows.Count == 0) return null;
            return EarlierNote(FacilityRowsPhrase(rows, formatDate), "upgrade",
                rows.Count == 1 ? "the later upgrade" : "a later upgrade to a level you already have");
        }

        /// <summary>
        /// The Upgrade button's note when it also passes over free covering repairs
        /// (<c>StockUiReservationPredicates.FreeRepairsLeftToFacilityUpgrade</c>, owner ruling
        /// 2026-12-08): stock's upgrade repairs the wrecked building for free now, so the walk
        /// then finds it intact at each of them. With no free repair it is
        /// <see cref="FacilityUpgradeEarlierNote(IReadOnlyList{CommittedFutureEntry}, Func{double, string})"/>.
        /// With an upgrade row: <c>Upgraded to level 2 on D and repaired on D on timeline. You
        /// can upgrade earlier: it repairs the building now, and the later upgrade and repair
        /// are then not charged.</c> With free repairs alone: <c>Repaired on D on timeline at
        /// no cost. You can upgrade earlier: it repairs the building now, and the later repair
        /// is then not counted.</c> Null when both lists are empty.
        /// </summary>
        internal static string FacilityUpgradeEarlierNote(
            IReadOnlyList<CommittedFutureEntry> upgradeRows, IReadOnlyList<CommittedFutureEntry> freeRepairs,
            Func<double, string> formatDate)
        {
            int repairs = freeRepairs != null ? freeRepairs.Count : 0;
            if (repairs == 0) return FacilityUpgradeEarlierNote(upgradeRows, formatDate);
            int upgrades = upgradeRows != null ? upgradeRows.Count : 0;
            var rows = new List<CommittedFutureEntry>(upgrades + repairs);
            if (upgrades > 0) rows.AddRange(upgradeRows);
            rows.AddRange(freeRepairs);
            // UT ascending, a level change before a repair at one UT (the block's own order).
            var order = new Dictionary<CommittedFutureEntry, int>();
            for (int i = 0; i < rows.Count; i++) order[rows[i]] = i;
            rows.Sort((x, y) =>
            {
                int c = x.UT.CompareTo(y.UT);
                if (c != 0) return c;
                c = (x.Kind == CommittedFutureKind.FacilityRepair ? 1 : 0)
                    .CompareTo(y.Kind == CommittedFutureKind.FacilityRepair ? 1 : 0);
                return c != 0 ? c : order[x].CompareTo(order[y]);
            });
            string fact = FacilityRowsPhrase(rows, formatDate);
            string laterRepair = repairs == 1 ? "the later repair" : "each later repair";
            const string repairsNow = "upgrade earlier: it repairs the building now, and ";
            if (upgrades == 0)
                return fact + OnTimelineAtNoCost + " " + EarlierNoteMarker + repairsNow
                    + laterRepair + " is then not counted.";
            string laterUpgrade = upgrades == 1 ? "the later upgrade" : "a later upgrade to a level you already have";
            string repairTail = repairs > 1 ? "each later repair" : upgrades == 1 ? "repair" : "the later repair";
            return fact + OnTimeline + " " + EarlierNoteMarker + repairsNow
                + laterUpgrade + " and " + repairTail + " are then not charged.";
        }

        /// <summary>
        /// The Repair button's note over the counted covering repairs (UT ascending), or null
        /// for none; distinct dates are all listed. Every row paid: <c>Repaired on D on
        /// timeline. You can repair earlier: the later repair is then not charged.</c>. Every
        /// row free: <c>Repaired on D on timeline at no cost. You can repair earlier, but you
        /// pay for it now.</c>. Some free, some paid: <c>Repaired on A and B on timeline. You
        /// can repair earlier: you pay for it now, and no later repair is charged.</c>
        /// </summary>
        internal static string FacilityRepairEarlierNote(
            IReadOnlyList<CommittedFutureEntry> rows, Func<double, string> formatDate)
        {
            if (rows == null || rows.Count == 0) return null;
            int free = 0;
            for (int i = 0; i < rows.Count; i++)
                if (IsFree(rows[i])) free++;
            string fact = FacilityRowsPhrase(rows, formatDate);
            if (free == rows.Count)
                return EarlierNoteFree(fact, "repair");
            if (free > 0)
                return fact + OnTimeline + " " + EarlierNoteMarker
                    + "repair earlier: you pay for it now, and no later repair is charged.";
            return EarlierNote(fact, "repair", rows.Count == 1 ? "the later repair" : "each later repair");
        }

        /// <summary>
        /// The R&amp;D purchase-all skip line for a part the single purchase allows earlier but
        /// purchase-all still skips (<c>StockUiReservationPredicates.IsPartPurchaseSkippedInPurchaseAll</c>):
        /// <c>Purchased on D on timeline, buy it on its own to purchase it earlier.</c>
        /// </summary>
        internal static ReservationText PurchaseAllEarlierSkip(CommittedFutureEntry row, Func<double, string> formatDate)
        {
            string head = "Purchased on " + FormatDate(row != null ? row.UT : 0.0, formatDate);
            return new ReservationText
            {
                Title = head,
                Fact = head + " on timeline, buy it on its own to purchase it earlier."
            };
        }

        // ---------------- a kerbal whose next flight closes a Re-Fly (owner ruling 2026-12-29) ----------------

        /// <summary>The bold title over <see cref="ReFlyCrewNote"/> in the crew row's hover.</summary>
        internal const string ReFlyCrewNoteTitle = "Closes a Re-Fly";

        /// <summary>
        /// The crew row's trait line for a kerbal whose next flight closes a Re-Fly: his trade, then
        /// the short note. The row stays live, so the trade stays readable.
        /// </summary>
        internal static string ReFlyCrewTraitLine(string trait)
        {
            return string.IsNullOrEmpty(trait) ? ReFlyCrewNoteTitle : trait + ", closes a Re-Fly";
        }

        /// <summary>
        /// The hover sentences of that row: <c>Jebediah Kerman was aboard Kerbal X, which can still be
        /// flown again from its separation on D. Once a new flight with Jebediah Kerman is saved,
        /// that Re-Fly is closed.</c> With several such flights the latest separation is named and the others are
        /// counted.
        /// </summary>
        internal static string ReFlyCrewNote(
            string kerbalName, ReFlyClosingCrew.Closing closing, Func<double, string> formatDate)
        {
            string ship = string.IsNullOrEmpty(closing.VesselName) ? "a ship" : closing.VesselName;
            string others = closing.Flights <= 1 ? "" : closing.Flights == 2 ? " (and 1 more flight)"
                : " (and " + (closing.Flights - 1).ToString(CultureInfo.InvariantCulture) + " more flights)";
            return kerbalName + " was aboard " + ship + ", which can still be flown again from its separation on "
                + FormatDate(closing.SeparationUT, formatDate) + others + ". Once a new flight with "
                + kerbalName + " is saved, "
                + (closing.Flights <= 1 ? "that Re-Fly is closed." : "those Re-Flies are closed.");
        }

        private static string FacilityParticiple(CommittedFutureEntry row)
        {
            if (row == null) return "Changed";
            switch (row.Kind)
            {
                case CommittedFutureKind.FacilityRepair: return "Repaired";
                case CommittedFutureKind.FacilityUpgrade: return row.FacilityDowngrade ? "Rebuilt" : "Upgraded";
                default: return "Changed";
            }
        }

        private static string LevelPhrase(CommittedFutureEntry entry)
        {
            return entry != null && entry.FacilityToLevel > 0
                ? "to level " + entry.FacilityLevelNumber.ToString(CultureInfo.InvariantCulture) + " "
                : "";
        }

        private static string JoinAnd(List<string> parts)
        {
            if (parts.Count == 1) return parts[0];
            if (parts.Count == 2) return parts[0] + " and " + parts[1];
            return string.Join(", ", parts.GetRange(0, parts.Count - 1).ToArray()) + " and " + parts[parts.Count - 1];
        }

        /// <summary>
        /// Activating a strategy timeline activates later. The Administration reason field
        /// and the refused-click dialog both show this; when stock itself refuses, this
        /// sentence follows stock's reason.
        /// </summary>
        internal static ReservationText StrategyActivation(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Activated", entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>
        /// Activating a strategy now would leave no free slot for an activation timeline makes
        /// later. <paramref name="committedTitle"/> names the strategy that activation switches
        /// on, or null when it is unknown.
        /// </summary>
        internal static ReservationText StrategySlot(
            CommittedFutureEntry entry, string committedTitle, Func<double, string> formatDate)
        {
            string date = FormatDate(entry != null ? entry.UT : 0.0, formatDate);
            string what = string.IsNullOrEmpty(committedTitle) ? "a strategy" : "'" + committedTitle + "'";
            return new ReservationText
            {
                Title = "Slot needed from " + date,
                Fact = "Slot needed from " + date + " for " + what + BlockedEnd
            };
        }

        /// <summary>
        /// Activating a strategy now would make stock's conflict rule refuse an activation of
        /// another strategy timeline makes later. The end date is given only when timeline
        /// also deactivates that strategy (<paramref name="conflictEnd"/>).
        /// </summary>
        internal static ReservationText StrategyConflict(
            CommittedFutureEntry committedActivation, CommittedFutureEntry conflictEnd,
            string otherTitle, Func<double, string> formatDate)
        {
            string date = FormatDate(committedActivation != null ? committedActivation.UT : 0.0, formatDate);
            string name = !string.IsNullOrEmpty(otherTitle)
                ? otherTitle
                : (committedActivation != null ? committedActivation.Key : "another strategy");
            string span = conflictEnd != null
                ? " from " + date + " until " + FormatDate(conflictEnd.UT, formatDate)
                : " from " + date;
            return new ReservationText
            {
                Title = "Conflicts with '" + name + "'",
                Fact = "Conflicts with '" + name + "'" + span + BlockedEnd
            };
        }

        /// <summary>
        /// Activating a strategy level now would switch off the level that runs, which timeline
        /// deactivates on a later date (Strategia: the levels of one strategy replace each other).
        /// </summary>
        internal static ReservationText StrategyReplaces(
            CommittedFutureEntry replacedEnd, string replacedTitle, Func<double, string> formatDate)
        {
            string name = !string.IsNullOrEmpty(replacedTitle)
                ? replacedTitle
                : (replacedEnd != null ? replacedEnd.Key : "the active level");
            string head = "Replaces '" + name + "'";
            return new ReservationText
            {
                Title = head,
                Fact = head + ", active until " + FormatDate(replacedEnd != null ? replacedEnd.UT : 0.0, formatDate)
                    + BlockedUntilThen
            };
        }

        /// <summary>
        /// Deactivating a strategy timeline changes later. <paramref name="entry"/> is the
        /// strategy's earliest row still ahead: a deactivation (it stays active until then) or
        /// a re-activation.
        /// </summary>
        internal static ReservationText StrategyDeactivation(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            bool again = entry != null && entry.Kind == CommittedFutureKind.StrategyActivate;
            return Dated(again ? "Activated again" : "Deactivated", entry != null ? entry.UT : 0.0, formatDate);
        }

        internal static ReservationText KerbalHire(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return Dated("Hired", entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>
        /// A dismissal timeline makes later (a <c>KerbalDismissal</c> row, design section
        /// 9.12.1): <c>Dismissed on DATE</c>. Worded "Dismissed", not "Retired": the Kerbals
        /// window's <c>Retired</c> is a stand-in whose seat went back to its owner, a
        /// different state.
        /// </summary>
        internal static ReservationText KerbalDismissal(CommittedFutureEntry entry, Func<double, string> formatDate)
        {
            return KerbalDismissal(entry != null ? entry.UT : 0.0, formatDate);
        }

        /// <summary>The same words for a dismissal known by its date (the Kerbals window).</summary>
        internal static ReservationText KerbalDismissal(double dismissalUT, Func<double, string> formatDate)
        {
            return Dated("Dismissed", dismissalUT, formatDate);
        }

        /// <summary>
        /// A kerbal a flight on timeline holds: <c>Reserved by timeline for 'X' until DATE.</c>
        /// A finite hold names its end; an open-ended one (aboard / unknown) ends when the
        /// flight's vessel is recovered. A stand-in held in another kerbal's seat names that
        /// seat. A loop never changes the hold: the loop is visual only and a looped
        /// recording holds its crew like any flight (design 12.7, operator ruling 2026-09-27).
        /// </summary>
        internal static ReservationText KerbalOnFlight(KerbalHold hold, Func<double, string> formatDate)
        {
            bool forSomeoneElse = !string.IsNullOrEmpty(hold.SlotOwner)
                && !string.Equals(hold.SlotOwner, hold.KerbalName, StringComparison.Ordinal);
            bool finite = !double.IsNaN(hold.ReleaseUT) && !double.IsInfinity(hold.ReleaseUT);

            string title;
            if (forSomeoneElse) title = "Reserved for " + hold.SlotOwner;
            else if (finite) title = "Reserved until " + FormatDate(hold.ReleaseUT, formatDate);
            else title = "Reserved";

            var sb = new StringBuilder(ReservedByTimeline);
            if (!string.IsNullOrEmpty(hold.FlightName)) sb.Append(" for '").Append(hold.FlightName).Append('\'');
            if (forSomeoneElse) sb.Append(" in ").Append(hold.SlotOwner).Append("'s seat");
            if (finite)
                sb.Append(" until ").Append(FormatDate(hold.ReleaseUT, formatDate)).Append('.');
            else
                sb.Append(string.IsNullOrEmpty(hold.FlightName)
                    ? " until that flight is recovered."
                    : " until it is recovered.");

            return new ReservationText { Title = title, Fact = sb.ToString() };
        }

        /// <summary>
        /// An active stand-in covering the seat of a kerbal timeline holds (the Kerbals
        /// window's <c>Stand-in for &lt;owner&gt;</c>): <c>Standing in for OWNER, reserved by
        /// timeline for 'X' until DATE.</c> <paramref name="ownerFlightName"/> is the flight
        /// that holds the owner and <paramref name="ownerReleaseUT"/> the owner's hold end
        /// (NaN or +inf: open-ended, no date).
        /// </summary>
        internal static string StandingIn(
            string owner, string ownerFlightName,
            double ownerReleaseUT = double.NaN, Func<double, string> formatDate = null)
        {
            return "Standing in for " + owner + OwnerHoldClause(ownerFlightName, ownerReleaseUT, formatDate);
        }

        /// <summary>
        /// A chain member who covers no seat now (a deeper stand-in an earlier one displaced):
        /// <c>Kept as a stand-in for OWNER, reserved by timeline for 'X' until DATE.</c>, the
        /// owner's hold read like <see cref="StandingIn"/>. Without an owner:
        /// <c>Kept as a stand-in for a reserved kerbal, blocked by timeline.</c>
        /// </summary>
        internal static string KeptAsStandIn(
            string owner, string ownerFlightName, double ownerReleaseUT, Func<double, string> formatDate)
        {
            if (string.IsNullOrEmpty(owner))
                return "Kept as a stand-in for a reserved kerbal" + BlockedEnd;
            return "Kept as a stand-in for " + owner + OwnerHoldClause(ownerFlightName, ownerReleaseUT, formatDate);
        }

        /// <summary>
        /// <c>, reserved by timeline for 'X' until DATE.</c>: the hold of the owner a stand-in
        /// covers. The flight and the date are each dropped when unknown (open-ended: no date).
        /// </summary>
        private static string OwnerHoldClause(string ownerFlightName, double ownerReleaseUT, Func<double, string> formatDate)
        {
            var sb = new StringBuilder(", reserved by timeline");
            if (!string.IsNullOrEmpty(ownerFlightName)) sb.Append(" for '").Append(ownerFlightName).Append('\'');
            if (IsFinite(ownerReleaseUT)) sb.Append(" until ").Append(FormatDate(ownerReleaseUT, formatDate));
            sb.Append('.');
            return sb.ToString();
        }

        /// <summary>
        /// A real vessel a later flight on timeline docks with or otherwise takes over (the
        /// Ghost Chain Rule), shown on the greyed stock Recover button outside flight:
        /// <c>Used by a later flight until DATE, blocked by timeline until then.</c>, DATE the
        /// chain tip's spawn. Without a date: <c>Used by a later flight, blocked by timeline.</c>
        /// </summary>
        internal static string ClaimedVesselHold(double spawnUT, Func<double, string> formatDate)
        {
            if (!IsFinite(spawnUT))
                return "Used by a later flight" + BlockedEnd;
            return "Used by a later flight until " + FormatDate(spawnUT, formatDate) + BlockedUntilThen;
        }

        /// <summary>
        /// The dismissal refusal of a kerbal no flight holds now who is aboard a ship: his seat
        /// would lose its kerbal. <c>Aboard a ship, blocked by timeline.</c>
        /// </summary>
        internal const string AboardShipDismissal = "Aboard a ship" + BlockedEnd;

        /// <summary>
        /// The dismissal refusal of a retired stand-in: <c>Retired after standing in for
        /// OWNER in 'X' until DATE, blocked by timeline.</c>, with his own flight that ends
        /// last; each part is dropped when unknown.
        /// </summary>
        internal static string RetiredStandInDismissal(
            string owner, string flightName, double flightEndUT, Func<double, string> formatDate)
        {
            var sb = new StringBuilder("Retired after standing in for ");
            sb.Append(string.IsNullOrEmpty(owner) ? "a reserved kerbal" : owner);
            if (!string.IsNullOrEmpty(flightName)) sb.Append(" in '").Append(flightName).Append('\'');
            if (IsFinite(flightEndUT)) sb.Append(" until ").Append(FormatDate(flightEndUT, formatDate));
            sb.Append(BlockedEnd);
            return sb.ToString();
        }

        /// <summary>
        /// The science-shortage refusal of Research: the free science (the ledger's
        /// reservation-aware pool) is below the node's cost because research later on the
        /// timeline needs the rest. No date: the whole projection holds the pool, not one
        /// row. <see cref="ScienceShortageDetail"/> gives the numbers.
        /// </summary>
        internal static ReservationText ScienceShortage()
        {
            return new ReservationText
            {
                Title = "Reserved for later research",
                Fact = "Reserved for later research" + BlockedEnd
            };
        }

        /// <summary>The science-shortage detail line: <c>Needs 45.0 science, 12.0 free.</c></summary>
        internal static string ScienceShortageDetail(double cost, double free)
        {
            var ic = CultureInfo.InvariantCulture;
            if (double.IsNaN(free) || free < 0.0) free = 0.0;
            return "Needs " + cost.ToString("F1", ic) + " science, " + free.ToString("F1", ic) + " free.";
        }

        /// <summary>
        /// The click-reservation refusal (committed-value rule, design 3.13 rule 3): the
        /// click would spend what a later cost on the timeline needs. Open contracts' fail
        /// penalties are not held (owner ruling 2026-12-09). One sentence for every purchase
        /// it greys, shown by the greyed control and by the refused-click dialog alike;
        /// Mission Control's Decline names its own penalty instead
        /// (<see cref="ContractDeclineReserve"/>). No
        /// date: the whole timeline holds the pool, not one row.
        /// </summary>
        internal static ReservationText ClickReserve()
        {
            return new ReservationText
            {
                Title = "Reserved for later costs",
                Fact = "Reserved for later costs" + BlockedEnd
            };
        }

        /// <summary>A refused purchase's numbers: <c>Needs 100,000 funds, 70,000 free.</c></summary>
        internal static string ClickReservePurchaseDetail(StockPool pool, double cost, double free)
        {
            if (double.IsNaN(free) || free < 0.0) free = 0.0;
            return "Needs " + ClickReservation.FormatAmount(pool, cost) + " " + ClickReservation.UnitOf(pool) + ", "
                + ClickReservation.FormatAmount(pool, free) + " free.";
        }

        /// <summary>A refused Mission Control click's numbers: <c>Short by 12,000 funds.</c></summary>
        internal static string ClickReserveShortDetail(StockPool pool, double shortfall)
        {
            return "Short by " + ClickReservation.FormatAmount(pool, shortfall) + " " + ClickReservation.UnitOf(pool) + ".";
        }

        /// <summary>A refused Decline: its reputation penalty would spend what is reserved.</summary>
        internal static string ContractDeclineReserve(StockPool pool)
        {
            return "Decline penalty would spend " + ClickReservation.UnitOf(pool)
                + " reserved for later costs" + BlockedEnd;
        }

        private static bool IsFinite(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut);
        }

        /// <summary>
        /// A retired stand-in (the Kerbals window's <c>Retired</c>): he stood in for a
        /// reserved owner on a flight on timeline, and that owner is free again
        /// (<c>KerbalsModule.ComputeRetiredSet</c>). <c>KerbalsModule.ShouldFilterFromCrewDialog</c>
        /// keeps him off new crews.
        /// </summary>
        internal static ReservationText KerbalRetiredStandIn(string slotOwner)
        {
            bool hasOwner = !string.IsNullOrEmpty(slotOwner);
            return new ReservationText
            {
                Title = "Retired",
                Fact = "Retired after standing in for " + (hasOwner ? slotOwner : "a reserved kerbal")
                       + ", kept off new crews by timeline."
            };
        }

        /// <summary>
        /// A kerbal a flight on timeline killed: <c>Lost on 'X' on DATE.</c> When the death's
        /// stock crew respawn is pending (owner ruling S8), the sentence names the day he is
        /// back (<paramref name="respawnUT"/>, NaN for a permanent death). NaN
        /// <paramref name="deathUT"/> or a null flight name drops that part.
        /// </summary>
        internal static ReservationText KerbalLost(
            string flightName, double deathUT = double.NaN, double respawnUT = double.NaN,
            Func<double, string> formatDate = null)
        {
            bool respawns = !double.IsNaN(respawnUT) && !double.IsInfinity(respawnUT);
            bool dated = !double.IsNaN(deathUT) && !double.IsInfinity(deathUT);
            string respawnDate = respawns ? FormatDate(respawnUT, formatDate) : null;
            var sb = new StringBuilder("Lost");
            if (!string.IsNullOrEmpty(flightName)) sb.Append(" on '").Append(flightName).Append('\'');
            if (dated) sb.Append(" on ").Append(FormatDate(deathUT, formatDate));
            if (respawns) sb.Append(", back on ").Append(respawnDate);
            sb.Append('.');
            return new ReservationText
            {
                Title = respawns ? "Lost until " + respawnDate : "Lost",
                Fact = sb.ToString()
            };
        }
    }
}
