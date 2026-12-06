using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A stock screen the reservation overlay decorates.</summary>
    internal enum StockUiScreen
    {
        RnD,
        AstronautComplex,
        MissionControl,
        /// <summary>The VAB/SPH crew assignment dialog (<c>BaseCrewAssignmentDialog</c>).</summary>
        CrewAssignment,
        /// <summary>The KSC facility context menu (the building right-click menu).</summary>
        FacilityMenu,
        /// <summary>The flight scene's crew controls: the crew hatch dialog's EVA / Transfer
        /// rows and the crew portrait's EVA button (block audit row K2).</summary>
        FlightCrew
    }

    /// <summary>Why a stock item is decorated. <see cref="None"/> is an undecorated item.</summary>
    internal enum StockUiDecorationKind
    {
        None,
        TechResearch,
        ContractAccept,
        /// <summary>An Active contract a committed row completes, fails or cancels later:
        /// the Active-row label and the Cancel block.</summary>
        ContractResolution,
        /// <summary>An Offered contract the committed timeline does not accept, when
        /// accepting it now would leave no Mission Control slot for a committed accept
        /// (C2). Blocked, never marked: it applies to every such row at once, so the
        /// detail-panel reason is the annotation.</summary>
        ContractSlot,
        KerbalHire,
        KerbalDismissal,
        KerbalOnFlight,
        KerbalLost,
        KerbalRetiredStandIn,
        /// <summary>A facility a committed row changes level later (an upgrade or a Rebuild),
        /// or whose current destruction a committed row repairs later: the facility menu's
        /// greyed Upgrade button and the upgrade refusal.</summary>
        FacilityUpgrade,
        /// <summary>An active stand-in (the active occupant of another kerbal's slot chain):
        /// the informational row label <c>Stand-in for &lt;owner&gt;</c> and the dismissal
        /// block, whose refusal text is the record's why.</summary>
        KerbalStandIn,
        /// <summary>A facility whose current destruction a committed row already repairs
        /// later: the facility menu's greyed Repair button and the repair refusal.</summary>
        FacilityRepair,
        /// <summary>A facility a committed row changes level later, or whose current
        /// destruction a committed row repairs later: the facility menu's greyed
        /// "Rebuild lvl N" button and the rebuild refusal (owner ruling 2026-10-07).</summary>
        FacilityRebuild,
        /// <summary>A click that would spend what a committed cost after now, or an open
        /// contract's fail penalty while such a cost lies ahead, needs (committed-value rule,
        /// design 3.13 rule 3; <see cref="ClickReservation"/>): Mission Control's Accept,
        /// Decline or Cancel (blocked, never marked: the detail-panel reason is the
        /// annotation), and the purchase controls (the facility menu, the Astronaut
        /// Complex hire), where the greyed control's reason is the mark.</summary>
        ContractReserve
    }

    /// <summary>One stock item as the screen lists it: a stable id and the tab it sits in.</summary>
    internal struct StockUiItem
    {
        internal string Id;
        internal string Tab;

        internal StockUiItem(string id, string tab)
        {
            Id = id;
            Tab = tab;
        }
    }

    /// <summary>
    /// The decoration decision for one stock item: whether it is marked, whether the
    /// click on it is refused, and the exact explanation text shown (the badge tooltip
    /// today, the stock reason field after the migration). One record per item the
    /// screen lists, decorated or not.
    /// </summary>
    internal struct StockUiDecoration
    {
        internal StockUiScreen Screen;
        internal string Tab;
        internal StockUiDecorationKind Kind;
        internal string Id;
        internal bool Marked;
        internal bool Blocked;
        /// <summary>The explanation shown for the item (<see cref="ReservationText.Body"/>),
        /// or null for an undecorated item.</summary>
        internal string Why;
        /// <summary>The short status (<see cref="ReservationText.Title"/>), or null.</summary>
        internal string Title;
        /// <summary>The committed row's UT the mark comes from, or NaN.</summary>
        internal double UT;
        /// <summary>Mission Control buttons the click reservation refuses
        /// (<see cref="StockUiDecorationKind.ContractReserve"/>, also merged into a
        /// <see cref="StockUiDecorationKind.ContractSlot"/> decision's Decline).</summary>
        internal StockUiReserveButtons ReserveButtons;
        /// <summary>The allowed-earlier note (owner ruling 2026-12-06), or null: set only on
        /// an item Parsek leaves clickable because the action is allowed earlier than the
        /// timeline does it. Shown as text in the slot <see cref="Why"/> uses; never a mark
        /// (<see cref="Marked"/>, <see cref="Blocked"/> and <see cref="Kind"/> stay unset, so
        /// the GUI mirror's pairing rule never reads it). A refusal (the funds or science
        /// click check) clears it: the refusal text wins.</summary>
        internal string Note;
    }

    /// <summary>The Mission Control buttons the click reservation refuses.</summary>
    [Flags]
    internal enum StockUiReserveButtons
    {
        None = 0,
        Accept = 1,
        Decline = 2,
        Cancel = 4,
    }

    /// <summary>
    /// The live lookups the Astronaut Complex pass needs, as delegates so the query stays
    /// pure. Any null delegate answers "nothing known".
    /// </summary>
    internal sealed class AstronautComplexContext
    {
        internal Func<string, KerbalReservationKind> ReservationKind;
        internal Func<string, KerbalsModule.KerbalReservation> Reservation;
        internal Func<string, string> SlotOwner;
        /// <summary>The dismissal block's refusal text, or null when dismissal is allowed:
        /// the SAME predicate the dismiss button, <c>KerbalRoster.Remove</c> and
        /// <c>SackAvailable</c> refuse with (<c>KerbalDismissalPatch.DescribeDismissalRefusal</c>),
        /// so the record's blocked flag and why cannot disagree with the drawn row.</summary>
        internal Func<string, string> DismissalRefusal;
        /// <summary>The owner whose seat this kerbal is the ACTIVE stand-in for, or null
        /// (<c>KerbalsModule.FindActiveStandInOwner</c>).</summary>
        internal Func<string, string> ActiveStandInOwner;
        /// <summary>The owner whose seat this active stand-in shares under the active-crew
        /// count's own subtraction rule, or null (<c>StandInSeatCount.SeatSharedOwner</c>):
        /// only then does the stand-in's tooltip say it does not count against the limit.</summary>
        internal Func<string, string> SeatSharedOwner;
        /// <summary>Names already in the live Crew or Tourist lists: a committed future
        /// hire of one of them is moot, so it is not marked.</summary>
        internal ISet<string> LiveCrewOrTourist;
    }

    /// <summary>
    /// The click-block predicates of the clickable reservation kinds. The Harmony
    /// click-blocks and the screen decoration read these, over the SAME
    /// <see cref="CommittedFutureIndex"/>, so a mark and its block cannot disagree
    /// (the pairing rule).
    /// </summary>
    internal static class StockUiReservationPredicates
    {
        /// <summary>
        /// True when a committed future purchase row (tech research, part purchase, part
        /// upgrade purchase) holds its control while it is ahead (owner ruling 2026-12-06,
        /// "free money only", the facility upgrade rule extended): a row with no capture
        /// number (<see cref="CommittedFutureEntry.CaptureSequence"/> at or below 0, an older
        /// save), because the purchase state rule never judges such a row and the walk would
        /// charge it again; or a row of cost 0 (a free tech unlock, a part stock bought free
        /// with a paid sibling, any row under bypass-entry-purchase), because the later free
        /// row would not charge anything and buying now would pay for what the timeline gets
        /// free. A numbered paid row holds nothing: buying the item earlier is a purchase the
        /// walk then owns, and the later row is not counted (design 3.15 step 6,
        /// <c>PurchaseStateRule</c>; <c>ScienceModule.ProcessSpending</c> and
        /// <c>FundsModule.SkipOwnedPurchase</c> mark it <c>PurchaseAlreadyOwned</c>).
        /// </summary>
        internal static bool HoldsEarlierPurchase(CommittedFutureEntry entry)
        {
            return entry != null && HoldsEarlierPurchase(entry.CaptureSequence, entry.Amount);
        }

        /// <summary><see cref="HoldsEarlierPurchase(CommittedFutureEntry)"/> over a row's
        /// capture number and cost (the Timeline row hover reads its ledger row).</summary>
        internal static bool HoldsEarlierPurchase(long captureSequence, float amount)
        {
            return captureSequence <= 0 || !(amount > 0f);
        }

        /// <summary>The committed future rows of (kind, key) still ahead that hold the
        /// purchase control (<see cref="HoldsEarlierPurchase(CommittedFutureEntry)"/>), in
        /// walk order.</summary>
        internal static List<CommittedFutureEntry> EarlierPurchaseHolders(
            CommittedFutureIndex index, CommittedFutureKind kind, string key, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || string.IsNullOrEmpty(key)) return result;
            var rows = index.FutureEntries(kind, key, currentUT);
            for (int i = 0; i < rows.Count; i++)
                if (HoldsEarlierPurchase(rows[i])) result.Add(rows[i]);
            return result;
        }

        /// <summary>The committed future rows of (kind, key) still ahead that hold nothing
        /// (numbered and paid): a purchase now is left to the purchase state rule for each of
        /// them. In walk order; the allowed-earlier note names the first.</summary>
        internal static List<CommittedFutureEntry> PurchasesLeftToPurchaseRule(
            CommittedFutureIndex index, CommittedFutureKind kind, string key, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || string.IsNullOrEmpty(key)) return result;
            var rows = index.FutureEntries(kind, key, currentUT);
            for (int i = 0; i < rows.Count; i++)
                if (!HoldsEarlierPurchase(rows[i])) result.Add(rows[i]);
            return result;
        }

        /// <summary>
        /// The tech research block: true while a committed future research row of the node
        /// that holds it is ahead (<see cref="HoldsEarlierPurchase(CommittedFutureEntry)"/>: no
        /// capture number, or cost 0, a free unlock). A numbered paid row leaves an earlier
        /// research to the purchase state rule (owner ruling 2026-12-06). The tinted node,
        /// the greyed Research button and the <c>ResearchTech</c> / <c>UnlockTech</c>
        /// refusals read this one predicate.
        /// </summary>
        internal static bool IsTechResearchBlocked(CommittedFutureIndex index, string techId, double currentUT)
        {
            return EarlierPurchaseHolders(index, CommittedFutureKind.TechResearch, techId, currentUT).Count > 0;
        }

        /// <summary>The Accept block; the Decline block (<c>ContractDeclinePatch</c>), the
        /// Mission Control row label and the greyed Accept / Decline buttons read it too.</summary>
        internal static bool IsContractAcceptBlocked(CommittedFutureIndex index, string contractKey, double currentUT)
        {
            return index != null && index.HasFuture(CommittedFutureKind.ContractAccept, contractKey, currentUT);
        }

        /// <summary>
        /// The committed resolution of a contract still ahead of <paramref name="currentUT"/>:
        /// the earliest explicit <c>ContractComplete</c> / <c>ContractFail</c> /
        /// <c>ContractCancel</c> row (type, UT and recording), or null. Derived deadline
        /// expiry is not a committed row, so it never appears here (owner ruling D7, case
        /// X4). The Cancel block, the Cancel backstop, the Active-row label and the detail
        /// panel all read this one helper (the pairing rule). A UT tie between kinds
        /// resolves Complete, then Fail, then Cancel, so the answer is deterministic.
        /// </summary>
        internal static CommittedFutureEntry CommittedContractResolutionAfter(
            CommittedFutureIndex index, string contractKey, double currentUT)
        {
            if (index == null || string.IsNullOrEmpty(contractKey)) return null;
            CommittedFutureEntry best = null;
            foreach (var kind in ContractResolutionKinds)
            {
                var entry = index.FirstFuture(kind, contractKey, currentUT);
                if (entry != null && (best == null || entry.UT < best.UT))
                    best = entry;
            }
            return best;
        }

        /// <summary>
        /// The committed resolution of a contract at any UT, past or ahead of the clock: the
        /// earliest explicit <c>ContractComplete</c> / <c>ContractFail</c> /
        /// <c>ContractCancel</c> row, or null (the same tie order as
        /// <see cref="CommittedContractResolutionAfter"/>). The in-flight fail block reads it:
        /// a row the clock already reached is not in stock's live state until the next
        /// recalculation applies it, so stock still shows the contract Active.
        /// </summary>
        internal static CommittedFutureEntry CommittedContractResolution(
            CommittedFutureIndex index, string contractKey)
        {
            return CommittedContractResolutionAfter(index, contractKey, double.NegativeInfinity);
        }

        private static readonly CommittedFutureKind[] ContractResolutionKinds =
        {
            CommittedFutureKind.ContractComplete,
            CommittedFutureKind.ContractFail,
            CommittedFutureKind.ContractCancel
        };

        /// <summary>The Cancel block: the committed timeline completes, fails or cancels
        /// this contract after <paramref name="currentUT"/> (cases X1-X3).</summary>
        internal static bool IsContractCancelBlocked(CommittedFutureIndex index, string contractKey, double currentUT)
        {
            return CommittedContractResolutionAfter(index, contractKey, currentUT) != null;
        }

        internal static ReservationText ExplainContractCancel(
            CommittedFutureIndex index, string contractKey, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.ContractResolution(
                CommittedContractResolutionAfter(index, contractKey, currentUT), formatDate);
        }

        /// <summary>
        /// True when a committed facility level change holds the facility's Upgrade while it
        /// is ahead (owner ruling 2026-12-06, amending 2026-10-07 for ordinary upgrades): a
        /// stock Rebuild (<see cref="CommittedFutureEntry.FacilityDowngrade"/>), because an
        /// upgrade now could take the facility past the level that Rebuild starts its run
        /// from and turn the row into a different jump; or an upgrade row with no capture
        /// number (<see cref="CommittedFutureEntry.CaptureSequence"/> at or below 0, an older
        /// save), because the purchase state rule never judges such a row and the walk would
        /// charge it again. An ordinary numbered upgrade row holds nothing on Upgrade: buying
        /// that level (or any level) earlier is a purchase the walk then owns, and the later
        /// row is not counted and not applied (design 3.15 step 6, <c>PurchaseStateRule</c>).
        /// Every level change still holds the Rebuild
        /// (<see cref="FacilityLevelChangeBlockers"/>).
        /// </summary>
        internal static bool HoldsFacilityUpgrade(CommittedFutureEntry entry)
        {
            return entry != null && entry.Kind == CommittedFutureKind.FacilityUpgrade
                && HoldsFacilityUpgrade(entry.FacilityDowngrade, entry.CaptureSequence);
        }

        /// <summary><see cref="HoldsFacilityUpgrade(CommittedFutureEntry)"/> over a level
        /// change's direction and capture number (the Timeline row hover reads its ledger row).</summary>
        internal static bool HoldsFacilityUpgrade(bool facilityDowngrade, long captureSequence)
        {
            return facilityDowngrade || captureSequence <= 0;
        }

        /// <summary>The committed level changes of the facility still ahead that hold its
        /// Upgrade (<see cref="HoldsFacilityUpgrade"/>), UT ascending in walk order. Empty for
        /// a null index or a null or empty id.</summary>
        internal static List<CommittedFutureEntry> FacilityUpgradeLevelChangeHolders(
            CommittedFutureIndex index, string facilityId, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || string.IsNullOrEmpty(facilityId)) return result;
            var rows = index.FutureEntries(CommittedFutureKind.FacilityUpgrade, facilityId, currentUT);
            for (int i = 0; i < rows.Count; i++)
                if (HoldsFacilityUpgrade(rows[i])) result.Add(rows[i]);
            return result;
        }

        /// <summary>How many committed upgrade rows of the facility still ahead hold nothing
        /// on Upgrade (numbered ordinary upgrades, <see cref="HoldsFacilityUpgrade"/> false)
        /// and are still counted by the walk: an upgrade now is left to the purchase state
        /// rule for each of them. A row the walk already owns is not counted here.</summary>
        internal static int FacilityUpgradesLeftToPurchaseRule(
            CommittedFutureIndex index, string facilityId, double currentUT)
        {
            if (index == null || string.IsNullOrEmpty(facilityId)) return 0;
            var rows = index.FutureEntries(CommittedFutureKind.FacilityUpgrade, facilityId, currentUT);
            int n = 0;
            for (int i = 0; i < rows.Count; i++)
                if (!HoldsFacilityUpgrade(rows[i]) && !rows[i].OwnedNotCounted) n++;
            return n;
        }

        /// <summary>The committed upgrade rows of the facility still ahead that an upgrade now
        /// is left to the purchase state rule for and that the walk still counts (numbered,
        /// not a Rebuild, <see cref="CommittedFutureEntry.OwnedNotCounted"/> false), in walk
        /// order. The Upgrade button's allowed-earlier note names them; a row the walk does not
        /// count is never named (owner ruling 2026-12-06).</summary>
        internal static List<CommittedFutureEntry> FacilityUpgradesLeftToPurchaseRuleRows(
            CommittedFutureIndex index, string facilityId, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || string.IsNullOrEmpty(facilityId)) return result;
            var rows = index.FutureEntries(CommittedFutureKind.FacilityUpgrade, facilityId, currentUT);
            for (int i = 0; i < rows.Count; i++)
                if (!HoldsFacilityUpgrade(rows[i]) && !rows[i].OwnedNotCounted) result.Add(rows[i]);
            return result;
        }

        /// <summary>The Upgrade button's allowed-earlier note, or null when no counted row is
        /// left to the purchase state rule.</summary>
        internal static string NoteFacilityUpgrade(
            CommittedFutureIndex index, string facilityId, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityUpgradeEarlierNote(
                FacilityUpgradesLeftToPurchaseRuleRows(index, facilityId, currentUT), formatDate);
        }

        /// <summary>
        /// The level-change half of the Upgrade block, with no buildings read: true while a
        /// committed level change of this facility that holds the Upgrade is still ahead
        /// (<see cref="HoldsFacilityUpgrade"/>: a Rebuild, or an upgrade row with no capture
        /// number). An ordinary numbered upgrade ahead does not hold it (owner ruling
        /// 2026-12-06): an upgrade bought earlier than the timeline's is charged now, and the
        /// later row stays on the timeline not counted. The <c>SetLevel</c> backstop and the
        /// Timeline row hover read this alone; the facility menu and the
        /// <c>UpgradeFacility</c> refusal read the full block over the buildings too.
        /// </summary>
        internal static bool IsFacilityUpgradeBlocked(CommittedFutureIndex index, string facilityId, double currentUT)
        {
            return FacilityUpgradeLevelChangeHolders(index, facilityId, currentUT).Count > 0;
        }

        /// <summary>
        /// The Upgrade block: true while a committed level change of the facility that holds
        /// the Upgrade is still ahead
        /// (<see cref="IsFacilityUpgradeBlocked(CommittedFutureIndex, string, double)"/>), or
        /// a committed repair covers the current destruction of one of its buildings
        /// (<see cref="CommittedRepairsCoveringFacility"/>): stock's <c>UpgradeFacility</c>
        /// runs the free <c>ResetStructures</c> repair first, and leaves Upgrade clickable on
        /// an out-of-service facility, so an upgrade now would repair the building ahead of
        /// the recorded repair and rewrite it (owner principle 2026-10-07,
        /// FACILITY-UPGRADE-FREE-REPAIR-REWRITES-COMMITTED-REPAIR). The greyed Upgrade button,
        /// the <c>UpgradeFacility</c> refusal and its text read this one predicate. A null or
        /// empty id (a building with no upgradeable facility) is never blocked.
        /// </summary>
        internal static bool IsFacilityUpgradeBlocked(CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT)
        {
            return FacilityUpgradeBlockers(index, facilityId, buildings, currentUT).Count > 0;
        }

        /// <summary>The rows behind the buildings-aware Upgrade block, UT ascending: the level
        /// changes that hold the Upgrade (<see cref="FacilityUpgradeLevelChangeHolders"/>) and
        /// the covering repairs (<see cref="CommittedRepairsCoveringFacility"/>), or none for
        /// a null or empty id.</summary>
        internal static List<CommittedFutureEntry> FacilityUpgradeBlockers(CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || string.IsNullOrEmpty(facilityId)) return result;
            result.AddRange(FacilityUpgradeLevelChangeHolders(index, facilityId, currentUT));
            result.AddRange(CommittedRepairsCoveringFacility(index, buildings, currentUT));
            SortLevelChangesBeforeRepairs(result);
            return result;
        }

        /// <summary>The blockers' order: UT ascending; at one UT a level change before a
        /// repair, then by key, so the order is fixed.</summary>
        private static void SortLevelChangesBeforeRepairs(List<CommittedFutureEntry> rows)
        {
            rows.Sort((x, y) =>
            {
                int c = x.UT.CompareTo(y.UT);
                if (c != 0) return c;
                // A level change before a repair at one UT; then by key, so the order is fixed.
                c = (x.Kind == CommittedFutureKind.FacilityRepair ? 1 : 0)
                    .CompareTo(y.Kind == CommittedFutureKind.FacilityRepair ? 1 : 0);
                return c != 0 ? c : string.CompareOrdinal(x.Key, y.Key);
            });
        }

        /// <summary>
        /// The committed future repair that already covers one building's CURRENT
        /// destruction: the earliest committed <c>FacilityRepair</c> row of the building
        /// after <paramref name="currentUT"/>, when no committed <c>FacilityDestruction</c>
        /// of it comes first (or at the same UT). A committed destruction first means the
        /// committed timeline had the building intact until then, so the building's present
        /// destruction is not the one the committed repair repairs, and repairing it now is
        /// not a second charge. Null otherwise. Key: the destructible building id.
        /// </summary>
        internal static CommittedFutureEntry CommittedRepairCoveringDestruction(
            CommittedFutureIndex index, string buildingId, double currentUT)
        {
            if (index == null || string.IsNullOrEmpty(buildingId)) return null;
            var repair = index.FirstFuture(CommittedFutureKind.FacilityRepair, buildingId, currentUT);
            if (repair == null) return null;
            var destruction = index.FirstFuture(CommittedFutureKind.FacilityDestruction, buildingId, currentUT);
            if (destruction != null && destruction.UT <= repair.UT) return null;
            return repair;
        }

        /// <summary>
        /// The covering committed repairs of every DESTROYED building of one facility
        /// (<see cref="CommittedRepairCoveringDestruction"/>), UT ascending. Only destroyed
        /// buildings count: stock's <c>RepairFacility</c> charges and repairs exactly those.
        /// </summary>
        internal static List<CommittedFutureEntry> CommittedRepairsCoveringFacility(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null || buildings == null) return result;
            foreach (var b in buildings)
            {
                if (!b.IsDestroyed) continue;
                var entry = CommittedRepairCoveringDestruction(index, b.BuildingId, currentUT);
                if (entry != null && !result.Contains(entry)) result.Add(entry);
            }
            result.Sort((x, y) =>
            {
                int c = x.UT.CompareTo(y.UT);
                return c != 0 ? c : string.CompareOrdinal(x.Key, y.Key);
            });
            return result;
        }

        /// <summary>
        /// The repair block (KSC-REPAIR-AFTER-REWIND-DOUBLE-CHARGE, narrowed by the owner
        /// ruling of 2026-12-06): repairing a facility now is refused while any of its
        /// destroyed buildings has a committed future repair of cost 0 that already covers
        /// that destruction (<see cref="HoldsFacilityRepair"/>). A paid covering repair is
        /// left to the walk: a repair now is charged now and the later row finds the building
        /// intact and charges nothing. It lifts once the clock passes the holding repair. The
        /// greyed Repair button and the <c>SpaceCenterBuilding.RepairFacility</c> refusal read
        /// this one predicate.
        /// </summary>
        internal static bool IsFacilityRepairBlocked(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT)
        {
            return FacilityRepairHolders(index, buildings, currentUT).Count > 0;
        }

        /// <summary>
        /// True when a covering committed repair holds the Repair button (owner ruling
        /// 2026-12-06, extended to repairs): only a repair of cost 0, because the later row
        /// charges nothing and a repair now would pay for what the timeline gets free. A paid
        /// covering repair holds nothing: a repair now is charged now, and the walk then finds
        /// the building intact at the later row and charges nothing there
        /// (<c>FundsModule.ProcessFacilityRepair</c>, <c>FacilityAlreadyIntact</c>). The walk
        /// reads the building state, not capture numbers, so an unnumbered repair does not
        /// hold either. Upgrade and Rebuild still read every covering repair, any cost
        /// (<see cref="FacilityUpgradeBlockers"/>, <see cref="FacilityLevelChangeBlockers"/>):
        /// their free repair would rewrite the recorded one.
        /// </summary>
        internal static bool HoldsFacilityRepair(CommittedFutureEntry entry)
        {
            return entry != null && !(entry.Amount > 0f);
        }

        /// <summary>The covering repairs that hold the Repair button
        /// (<see cref="HoldsFacilityRepair"/>), UT ascending.</summary>
        internal static List<CommittedFutureEntry> FacilityRepairHolders(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT)
        {
            var covering = CommittedRepairsCoveringFacility(index, buildings, currentUT);
            covering.RemoveAll(e => !HoldsFacilityRepair(e));
            return covering;
        }

        /// <summary>The covering repairs a repair now is left to the walk's intact rule for:
        /// paid and counted (<see cref="CommittedFutureEntry.OwnedNotCounted"/> false), UT
        /// ascending. The Repair button's allowed-earlier note names them.</summary>
        internal static List<CommittedFutureEntry> FacilityRepairsLeftToIntactRule(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT)
        {
            var covering = CommittedRepairsCoveringFacility(index, buildings, currentUT);
            covering.RemoveAll(e => HoldsFacilityRepair(e) || e.OwnedNotCounted);
            return covering;
        }

        internal static ReservationText ExplainFacilityRepair(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityRepair(
                FacilityRepairHolders(index, buildings, currentUT), formatDate);
        }

        /// <summary>The Repair button's allowed-earlier note, or null when nothing is left to
        /// the intact rule.</summary>
        internal static string NoteFacilityRepair(
            CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityRepairEarlierNote(
                FacilityRepairsLeftToIntactRule(index, buildings, currentUT), formatDate);
        }

        /// <summary>
        /// Every committed future row that holds the menu's "Rebuild lvl N"
        /// (<c>DowngradeFacility</c>) now, UT ascending: each level change of the facility
        /// still ahead, an upgrade or a Rebuild, numbered or not (a Rebuild now would end the
        /// run that owns a later upgrade, or turn a later row into a different jump), and
        /// each committed repair that covers the current destruction of one of its destroyed
        /// buildings (<see cref="CommittedRepairsCoveringFacility"/>): stock resets every
        /// building for free (<c>ResetStructures</c>) before <c>SetLevel</c>, so it would
        /// repair now what the committed row repairs later. The Upgrade reads a narrower set
        /// (<see cref="FacilityUpgradeBlockers"/>, owner ruling 2026-12-06). Empty when
        /// nothing holds it.
        /// </summary>
        internal static List<CommittedFutureEntry> FacilityLevelChangeBlockers(
            CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT)
        {
            var result = new List<CommittedFutureEntry>();
            if (index == null) return result;
            result.AddRange(index.FutureEntries(CommittedFutureKind.FacilityUpgrade, facilityId, currentUT));
            result.AddRange(CommittedRepairsCoveringFacility(index, buildings, currentUT));
            SortLevelChangesBeforeRepairs(result);
            return result;
        }

        /// <summary>
        /// The Rebuild block (owner ruling 2026-10-07, unchanged by the 2026-12-06 ruling that
        /// frees the Upgrade): a Rebuild now is refused while any level change of the facility
        /// is committed later (it would turn that row into a different jump, or undo it, or
        /// end the run that owns an upgrade bought early), and while a committed repair covers
        /// the facility's current destruction (the Rebuild's free repair would rewrite it). The
        /// greyed Rebuild button and the <c>DowngradeFacility</c> refusal read this one
        /// predicate.
        /// </summary>
        internal static bool IsFacilityRebuildBlocked(CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT)
        {
            return FacilityLevelChangeBlockers(index, facilityId, buildings, currentUT).Count > 0;
        }

        internal static ReservationText ExplainFacilityRebuild(CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityRebuild(
                FacilityLevelChangeBlockers(index, facilityId, buildings, currentUT), formatDate);
        }

        internal static bool IsKerbalHireBlocked(CommittedFutureIndex index, string kerbalName, double currentUT)
        {
            return index != null && index.HasFuture(CommittedFutureKind.KerbalHire, kerbalName, currentUT);
        }

        /// <summary>
        /// True when the committed timeline dismisses <paramref name="kerbalName"/> after
        /// <paramref name="currentUT"/> (design section 9.12.1): his Dismiss button and his
        /// crew assignment are held until then.
        /// </summary>
        internal static bool IsKerbalDismissalPending(CommittedFutureIndex index, string kerbalName, double currentUT)
        {
            return index != null && !string.IsNullOrEmpty(kerbalName)
                && index.HasFuture(CommittedFutureKind.KerbalDismissal, kerbalName, currentUT);
        }

        /// <summary>The explanation of a pending dismissal (<c>Dismissed on DATE</c>), the
        /// text the Astronaut Complex row, the crew dialog row and both refusals show.</summary>
        internal static ReservationText ExplainKerbalDismissal(
            CommittedFutureIndex index, string kerbalName, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.KerbalDismissal(
                index?.FirstFuture(CommittedFutureKind.KerbalDismissal, kerbalName, currentUT), formatDate);
        }

        /// <summary>
        /// <see cref="IsKerbalDismissalPending"/> against the live index and clock. Reads the
        /// clock only when the index holds a dismissal of the kerbal at all, so the crew
        /// dialog's per-row predicate costs a dictionary lookup for everyone else.
        /// </summary>
        internal static bool IsKerbalDismissalPendingNow(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName)) return false;
            var index = CommittedFutureIndexCache.Current;
            if (index == null || index.AllEntries(CommittedFutureKind.KerbalDismissal, kerbalName).Count == 0) return false;
            return IsKerbalDismissalPending(index, kerbalName, CommittedFutureIndexCache.CurrentUT());
        }

        /// <summary>
        /// The committed part purchase still ahead of <paramref name="currentUT"/>: the
        /// earliest <c>FundsSpending</c> / <c>Other</c> row for this part (key =
        /// <c>AvailablePart.name</c>, the runtime dot-form the capture stores), or null.
        /// A zero-cost row reserves the part too: it is an identical part stock bought
        /// free with a paid sibling, and <c>KspStatePatcher.PatchPurchasedParts</c> marks
        /// it purchased at its UT, so buying it now would pay for what the timeline gets
        /// free. Under bypass-entry-purchase every row is zero-cost and
        /// <see cref="IsPartPurchaseBlocked"/> is inert.
        /// </summary>
        internal static CommittedFutureEntry CommittedPartPurchaseAfter(
            CommittedFutureIndex index, string partName, double currentUT)
        {
            if (index == null || string.IsNullOrEmpty(partName)) return null;
            return index.FirstFuture(CommittedFutureKind.PartPurchase, partName, currentUT);
        }

        /// <summary>
        /// The part-purchase block (P1): buying <paramref name="partName"/> now is refused
        /// when the committed timeline buys it later in a row that holds the purchase
        /// (<see cref="HoldsEarlierPurchase(CommittedFutureEntry)"/>: no capture number, or
        /// cost 0) and stock still shows it unpurchased. A numbered paid row leaves an earlier
        /// purchase to the purchase state rule (owner ruling 2026-12-06): it is charged now
        /// and the later row is not counted. Inert with stock's bypass-entry-purchase
        /// difficulty option on (purchases are free and every researched part is
        /// rehydrated). It lifts at the holding row's UT, when
        /// <c>KspStatePatcher.PatchPurchasedParts</c> marks the part purchased. The greyed
        /// tooltip button and the editor / R&amp;D purchase refusals read this one predicate
        /// (the pairing rule); the R&amp;D purchase-all reads the wider
        /// <see cref="IsPartPurchaseSkippedInPurchaseAll"/>.
        /// </summary>
        internal static bool IsPartPurchaseBlocked(
            CommittedFutureIndex index, string partName, double currentUT,
            bool bypassEntryPurchase, bool purchasedInStock)
        {
            if (bypassEntryPurchase || purchasedInStock) return false;
            return EarlierPurchaseHolders(index, CommittedFutureKind.PartPurchase, partName, currentUT).Count > 0;
        }

        /// <summary>
        /// The R&amp;D purchase-all skip: every part with ANY committed purchase ahead, held or
        /// not. Stock's purchase-all buys the node's parts one by one, each through the
        /// per-part funds check, and nothing checks the whole click against the free funds,
        /// so it stays conservative (owner ruling 2026-12-06 frees the single purchase only).
        /// Inert under bypass-entry-purchase or for a part stock shows purchased.
        /// </summary>
        internal static bool IsPartPurchaseSkippedInPurchaseAll(
            CommittedFutureIndex index, string partName, double currentUT,
            bool bypassEntryPurchase, bool purchasedInStock)
        {
            if (bypassEntryPurchase || purchasedInStock) return false;
            return CommittedPartPurchaseAfter(index, partName, currentUT) != null;
        }

        internal static ReservationText ExplainPartPurchase(
            CommittedFutureIndex index, string partName, double currentUT, Func<double, string> formatDate)
        {
            var holders = EarlierPurchaseHolders(index, CommittedFutureKind.PartPurchase, partName, currentUT);
            return ReservationExplanation.PartPurchase(
                holders.Count > 0 ? holders[0] : CommittedPartPurchaseAfter(index, partName, currentUT), formatDate);
        }

        /// <summary>The part's allowed-earlier note, or null when no row is left to the
        /// purchase state rule.</summary>
        internal static string NotePartPurchase(
            CommittedFutureIndex index, string partName, double currentUT, Func<double, string> formatDate)
        {
            var rows = PurchasesLeftToPurchaseRule(index, CommittedFutureKind.PartPurchase, partName, currentUT);
            return rows.Count > 0 ? ReservationExplanation.PurchaseEarlierNote(rows[0], formatDate) : null;
        }

        /// <summary>
        /// The committed part upgrade purchase still ahead of <paramref name="currentUT"/>:
        /// the earliest <c>FundsSpending</c> / <c>PartUpgrade</c> row for this upgrade (key =
        /// the stock <c>PARTUPGRADE</c> name), or null. A zero-cost row reserves it too, as
        /// for a part.
        /// </summary>
        internal static CommittedFutureEntry CommittedPartUpgradePurchaseAfter(
            CommittedFutureIndex index, string upgradeName, double currentUT)
        {
            if (index == null || string.IsNullOrEmpty(upgradeName)) return null;
            return index.FirstFuture(CommittedFutureKind.PartUpgradePurchase, upgradeName, currentUT);
        }

        /// <summary>
        /// The part-upgrade block (todo PART-UPGRADE-PURCHASE-UNRESERVED): buying
        /// <paramref name="upgradeName"/> now is refused when the committed timeline buys it
        /// later in a row that holds the purchase (no capture number, or cost 0,
        /// <see cref="HoldsEarlierPurchase(CommittedFutureEntry)"/>) and stock still shows it
        /// locked, because the walk would charge it twice. A numbered paid row leaves an
        /// earlier purchase to the purchase state rule (owner ruling 2026-12-06).
        /// Inert under bypass-entry-purchase (stock unlocks every researched upgrade free). It
        /// lifts at the committed row's UT, when <c>KspStatePatcher.PatchUnlockedUpgrades</c>
        /// unlocks it. The greyed upgrade tooltip button and its backstop read this one
        /// predicate.
        /// </summary>
        internal static bool IsPartUpgradePurchaseBlocked(
            CommittedFutureIndex index, string upgradeName, double currentUT,
            bool bypassEntryPurchase, bool unlockedInStock)
        {
            if (bypassEntryPurchase || unlockedInStock) return false;
            return EarlierPurchaseHolders(index, CommittedFutureKind.PartUpgradePurchase, upgradeName, currentUT).Count > 0;
        }

        /// <summary>The part upgrade's block text over its first holding row.</summary>
        internal static ReservationText ExplainPartUpgradePurchase(
            CommittedFutureIndex index, string upgradeName, double currentUT, Func<double, string> formatDate)
        {
            var holders = EarlierPurchaseHolders(index, CommittedFutureKind.PartUpgradePurchase, upgradeName, currentUT);
            return ReservationExplanation.PartUpgradePurchase(
                holders.Count > 0 ? holders[0] : CommittedPartUpgradePurchaseAfter(index, upgradeName, currentUT),
                formatDate);
        }

        /// <summary>The part upgrade's allowed-earlier note, or null.</summary>
        internal static string NotePartUpgradePurchase(
            CommittedFutureIndex index, string upgradeName, double currentUT, Func<double, string> formatDate)
        {
            var rows = PurchasesLeftToPurchaseRule(index, CommittedFutureKind.PartUpgradePurchase, upgradeName, currentUT);
            return rows.Count > 0 ? ReservationExplanation.PurchaseEarlierNote(rows[0], formatDate) : null;
        }

        internal static ReservationText ExplainTech(
            CommittedFutureIndex index, string techId, double currentUT, Func<double, string> formatDate)
        {
            var holders = EarlierPurchaseHolders(index, CommittedFutureKind.TechResearch, techId, currentUT);
            return ReservationExplanation.Tech(
                holders.Count > 0 ? holders[0] : index?.FirstFuture(CommittedFutureKind.TechResearch, techId, currentUT),
                formatDate);
        }

        /// <summary>The tech node's allowed-earlier note, or null.</summary>
        internal static string NoteTech(
            CommittedFutureIndex index, string techId, double currentUT, Func<double, string> formatDate)
        {
            var rows = PurchasesLeftToPurchaseRule(index, CommittedFutureKind.TechResearch, techId, currentUT);
            return rows.Count > 0 ? ReservationExplanation.TechEarlierNote(rows[0], formatDate) : null;
        }

        internal static ReservationText ExplainContractAccept(
            CommittedFutureIndex index, string contractKey, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.ContractAccept(
                index?.FirstFuture(CommittedFutureKind.ContractAccept, contractKey, currentUT), formatDate);
        }

        internal static ReservationText ExplainFacilityUpgrade(
            CommittedFutureIndex index, string facilityId, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityUpgrade(
                FacilityUpgradeLevelChangeHolders(index, facilityId, currentUT), formatDate);
        }

        /// <summary>The Upgrade block's text over its rows: a level change alone reads as
        /// before (<c>Upgraded to level 2 on ...</c>), a covering repair alone as the Repair
        /// button does (<c>Repaired on ...</c>), and mixed rows each with their own participle,
        /// earliest first.</summary>
        internal static ReservationText ExplainFacilityUpgrade(CommittedFutureIndex index, string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.FacilityUpgrade(
                FacilityUpgradeBlockers(index, facilityId, buildings, currentUT), formatDate);
        }

        internal static ReservationText ExplainKerbalHire(
            CommittedFutureIndex index, string kerbalName, double currentUT, Func<double, string> formatDate)
        {
            return ReservationExplanation.KerbalHire(
                index?.FirstFuture(CommittedFutureKind.KerbalHire, kerbalName, currentUT), formatDate);
        }

        /// <summary>
        /// The explanation for a kerbal a flight on timeline holds: <c>Lost</c> for a death
        /// hold (permanent, or waiting for its stock respawn - then with the respawn date),
        /// naming the flight and the death date, else the on-flight text naming the holding
        /// flight.
        /// </summary>
        internal static ReservationText ExplainKerbalReservation(
            CommittedFutureIndex index,
            string kerbalName,
            KerbalsModule.KerbalReservation reservation,
            string slotOwner,
            Func<double, string> formatDate)
        {
            if (KerbalsModule.IsLossHold(reservation))
            {
                CommittedKerbalAssignment death = null;
                if (index != null)
                {
                    var list = index.AssignmentsOf(kerbalName);
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i].EndState != KerbalEndState.Dead) continue;
                        if (death == null || EndKey(list[i]) > EndKey(death)) death = list[i];
                    }
                }
                return ReservationExplanation.KerbalLost(
                    death?.RecordingName,
                    death != null ? death.EndUT : double.NaN,
                    KerbalsModule.LossRespawnUT(reservation),
                    formatDate);
            }

            double release = reservation != null ? reservation.ReservedUntilUT : double.PositiveInfinity;
            bool openEnded = double.IsPositiveInfinity(release) || double.IsNaN(release);
            CommittedKerbalAssignment holdRow = index?.ResolveHoldAssignment(kerbalName, openEnded);
            var hold = new KerbalHold
            {
                KerbalName = kerbalName,
                SlotOwner = slotOwner,
                FlightName = holdRow?.RecordingName,
                EndState = holdRow != null ? holdRow.EndState : KerbalEndState.Unknown,
                ReleaseUT = release
            };
            return ReservationExplanation.KerbalOnFlight(hold, formatDate);
        }

        private static double EndKey(CommittedKerbalAssignment a)
        {
            return double.IsNaN(a.EndUT) ? double.NegativeInfinity : a.EndUT;
        }
    }

    /// <summary>
    /// Per-screen decoration queries over the committed-future index. Pure: the caller
    /// passes the index, the current UT and the stock items the screen lists, so the
    /// same decision is testable without Unity and loggable for the GUI mirror.
    /// </summary>
    internal static class StockUiDecorationQuery
    {
        private const string Tag = "StockUiOverlay";

        internal const string RnDTab = "Tree";
        internal const string MissionControlAvailableTab = "Available";
        internal const string MissionControlActiveTab = "Active";
        internal const string MissionControlArchiveTab = "Archive";
        internal const string AstronautApplicantsTab = "Applicants";
        internal const string AstronautAvailableTab = "Available";
        internal const string AstronautAssignedTab = "Assigned";
        internal const string AstronautKiaTab = "Kia";
        /// <summary>The crew assignment dialog's available-crew list (<c>scrollListAvail</c>).</summary>
        internal const string CrewAssignmentAvailableTab = "Available";
        /// <summary>The facility menu has no tabs; the tab names the decorated control
        /// (Upgrade, <see cref="FacilityMenuRepairTab"/> or <see cref="FacilityMenuRebuildTab"/>).</summary>
        internal const string FacilityMenuTab = "Upgrade";
        /// <summary>The facility menu's Repair control.</summary>
        internal const string FacilityMenuRepairTab = "Repair";
        /// <summary>The facility menu's "Rebuild lvl N" control (stock's <c>DowngradeButton</c>).</summary>
        internal const string FacilityMenuRebuildTab = "Rebuild";

        /// <summary>The retired stand-in's text: the Kerbals window's <c>Retired</c>
        /// status, qualified because the stock list does not say he is a stand-in.</summary>
        internal const string RetiredStandInText = "Retired stand-in";

        /// <summary>The active stand-in's row status, the Kerbals window's Stand-in wording.</summary>
        internal static string StandInTitle(string ownerName)
        {
            return "Stand-in for " + ownerName;
        }

        /// <summary>R&amp;D tech tree: a node a committed future research row holds is marked
        /// and its Research is refused; a node whose committed research is left to the
        /// purchase state rule carries the allowed-earlier note instead.</summary>
        internal static List<StockUiDecoration> ForRnD(
            CommittedFutureIndex index,
            double currentUT,
            IEnumerable<string> techIds,
            Func<double, string> formatDate)
        {
            var result = new List<StockUiDecoration>();
            if (techIds == null) return result;
            foreach (string techId in techIds)
            {
                if (string.IsNullOrEmpty(techId)) continue;
                var d = Undecorated(StockUiScreen.RnD, RnDTab, techId);
                if (StockUiReservationPredicates.IsTechResearchBlocked(index, techId, currentUT))
                {
                    var text = StockUiReservationPredicates.ExplainTech(index, techId, currentUT, formatDate);
                    d.Kind = StockUiDecorationKind.TechResearch;
                    d.Marked = true;
                    d.Blocked = true;
                    d.Why = text.Body;
                    d.Title = text.Title;
                    d.UT = StockUiReservationPredicates.EarlierPurchaseHolders(
                        index, CommittedFutureKind.TechResearch, techId, currentUT)[0].UT;
                }
                else
                {
                    d.Note = StockUiReservationPredicates.NoteTech(index, techId, currentUT, formatDate);
                }
                result.Add(d);
            }
            return result;
        }

        /// <summary>
        /// Mission Control: an Offered contract (the Available tab) a committed future
        /// accepts is marked and its Accept and Decline are refused; any other Offered
        /// contract has its Accept (only) refused, unmarked, when <paramref name="slots"/>
        /// says a new accept now would leave no slot for a committed accept (C2); an Active
        /// contract (the Active tab) a committed row later completes, fails or cancels is
        /// marked and its Cancel is refused. Archive rows are listed undecorated. A null
        /// <paramref name="slots"/> reserves no slot. <paramref name="newAcceptReleaseUT"/> gives
        /// the UT an Offered row's contract would release its slot by deadline if accepted now
        /// (<see cref="ContractSlotReservation.NewAcceptReleaseUT(Contracts.Contract, double)"/>);
        /// null means no deadline.
        /// </summary>
        internal static List<StockUiDecoration> ForMissionControl(
            CommittedFutureIndex index,
            double currentUT,
            IEnumerable<StockUiItem> rows,
            Func<double, string> formatDate,
            ContractSlotForecast slots = null,
            Func<string, double> newAcceptReleaseUT = null)
        {
            ReservationText slotText = default(ReservationText);
            bool slotTextBuilt = false;
            var result = new List<StockUiDecoration>();
            if (rows == null) return result;
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.Id)) continue;
                string tab = string.IsNullOrEmpty(row.Tab) ? MissionControlAvailableTab : row.Tab;
                var d = Undecorated(StockUiScreen.MissionControl, tab, row.Id);
                if (tab == MissionControlAvailableTab
                    && StockUiReservationPredicates.IsContractAcceptBlocked(index, row.Id, currentUT))
                {
                    var text = StockUiReservationPredicates.ExplainContractAccept(index, row.Id, currentUT, formatDate);
                    d.Kind = StockUiDecorationKind.ContractAccept;
                    d.Marked = true;
                    d.Blocked = true;
                    d.Why = text.Body;
                    d.Title = text.Title;
                    d.UT = index.FirstFuture(CommittedFutureKind.ContractAccept, row.Id, currentUT).UT;
                }
                else if (tab == MissionControlAvailableTab
                    && ContractSlotReservation.IsAcceptSlotBlocked(
                        slots, index, row.Id, Contracts.Contract.State.Offered, false, currentUT,
                        newAcceptReleaseUT != null ? newAcceptReleaseUT(row.Id) : double.PositiveInfinity))
                {
                    if (!slotTextBuilt)
                    {
                        slotText = ContractSlotReservation.Explain(slots, formatDate);
                        slotTextBuilt = true;
                    }
                    d.Kind = StockUiDecorationKind.ContractSlot;
                    d.Marked = false;
                    d.Blocked = true;
                    d.Why = slotText.Body;
                    d.Title = slotText.Title;
                    d.UT = slots.FirstStarvedAccept != null ? slots.FirstStarvedAccept.UT : double.NaN;
                }
                else if (tab == MissionControlActiveTab)
                {
                    var resolution = StockUiReservationPredicates.CommittedContractResolutionAfter(index, row.Id, currentUT);
                    if (resolution != null)
                    {
                        var text = ReservationExplanation.ContractResolution(resolution, formatDate);
                        d.Kind = StockUiDecorationKind.ContractResolution;
                        d.Marked = true;
                        d.Blocked = true;
                        d.Why = text.Body;
                        d.Title = text.Title;
                        d.UT = resolution.UT;
                    }
                }
                result.Add(d);
            }
            return result;
        }

        /// <summary>
        /// Astronaut Complex, in resolution order: a committed future hire (unless the
        /// kerbal is already live crew), a committed future dismissal, a reservation held
        /// by a committed flight (Lost when permanent), a retired stand-in, an active stand-in
        /// (<c>Stand-in for &lt;owner&gt;</c>). Blocked is the hire block for a future hire and
        /// the dismissal block otherwise; a dismissal-blocked row no kind marks carries the
        /// refusal text as its why.
        /// </summary>
        internal static List<StockUiDecoration> ForAstronautComplex(
            CommittedFutureIndex index,
            double currentUT,
            IEnumerable<StockUiItem> rows,
            AstronautComplexContext context,
            Func<double, string> formatDate)
        {
            var result = new List<StockUiDecoration>();
            if (rows == null) return result;
            context = context ?? new AstronautComplexContext();
            foreach (var row in rows)
            {
                string name = row.Id;
                if (string.IsNullOrEmpty(name)) continue;
                string tab = string.IsNullOrEmpty(row.Tab) ? AstronautApplicantsTab : row.Tab;
                var d = Undecorated(StockUiScreen.AstronautComplex, tab, name);
                string dismissalRefusal = context.DismissalRefusal != null ? context.DismissalRefusal(name) : null;
                bool dismissalBlocked = dismissalRefusal != null;
                d.Blocked = dismissalBlocked;

                bool alreadyLive = context.LiveCrewOrTourist != null && context.LiveCrewOrTourist.Contains(name);
                if (!alreadyLive && StockUiReservationPredicates.IsKerbalHireBlocked(index, name, currentUT))
                {
                    var text = StockUiReservationPredicates.ExplainKerbalHire(index, name, currentUT, formatDate);
                    Mark(ref d, StockUiDecorationKind.KerbalHire, text,
                        index.FirstFuture(CommittedFutureKind.KerbalHire, name, currentUT).UT);
                    d.Blocked = true;
                    result.Add(d);
                    continue;
                }

                // A firing on the timeline (design 9.12.1): marked on the row's status and
                // the Dismiss button held until its UT (KerbalDismissalPatch reads the same
                // entry, so the mark and the block pair). An applicant row is not one he can
                // be fired from (a rewind to before his hire), so it carries no such mark.
                var dismissal = tab == AstronautApplicantsTab
                    ? null
                    : index?.FirstFuture(CommittedFutureKind.KerbalDismissal, name, currentUT);
                if (dismissal != null)
                {
                    Mark(ref d, StockUiDecorationKind.KerbalDismissal,
                        ReservationExplanation.KerbalDismissal(dismissal, formatDate), dismissal.UT);
                    d.Blocked = true;
                    result.Add(d);
                    continue;
                }

                var kind = context.ReservationKind != null
                    ? context.ReservationKind(name)
                    : KerbalReservationKind.NotManaged;
                if (kind == KerbalReservationKind.ReservedActive)
                {
                    var reservation = context.Reservation != null ? context.Reservation(name) : null;
                    string owner = context.SlotOwner != null ? context.SlotOwner(name) : null;
                    var text = StockUiReservationPredicates.ExplainKerbalReservation(
                        index, name, reservation, owner, formatDate);
                    Mark(ref d,
                        KerbalsModule.IsLossHold(reservation)
                            ? StockUiDecorationKind.KerbalLost
                            : StockUiDecorationKind.KerbalOnFlight,
                        text, double.NaN);
                }
                else if (kind == KerbalReservationKind.ReservedRetired)
                {
                    d.Kind = StockUiDecorationKind.KerbalRetiredStandIn;
                    d.Marked = true;
                    d.Why = RetiredStandInText;
                    d.Title = "Retired";
                }
                else if (dismissalBlocked)
                {
                    // Not reserved or retired but refused dismissal: an active stand-in (a
                    // per-member fact, Kerbals window ruling 10), a displaced chain member, or
                    // a returned owner a committed flight names. The why is the refusal the
                    // dismiss button's tooltip draws; only the active stand-in gets a label.
                    string owner = context.ActiveStandInOwner != null ? context.ActiveStandInOwner(name) : null;
                    if (!string.IsNullOrEmpty(owner))
                    {
                        d.Kind = StockUiDecorationKind.KerbalStandIn;
                        d.Marked = true;
                        d.Title = StandInTitle(owner);
                    }
                    d.Why = dismissalRefusal;
                    if (d.Kind == StockUiDecorationKind.KerbalStandIn)
                    {
                        string seatOwner = context.SeatSharedOwner != null ? context.SeatSharedOwner(name) : null;
                        if (!string.IsNullOrEmpty(seatOwner))
                            d.Why = StandInSeatCount.AppendSeatSharedSentence(dismissalRefusal, seatOwner);
                    }
                }
                result.Add(d);
            }
            return result;
        }

        /// <summary>
        /// KSC facility context menu: a facility a committed Rebuild or an unnumbered
        /// committed upgrade changes level later, or whose current destruction a committed row
        /// repairs later (the upgrade's free <c>ResetStructures</c> would repair it now), is
        /// marked and its Upgrade button refused; an ordinary numbered committed upgrade ahead
        /// leaves it to stock (owner ruling 2026-12-06), over the buildings-aware
        /// <c>StockUiReservationPredicates.IsFacilityUpgradeBlocked</c>, the same predicate and
        /// text the <c>FacilityUpgradeSpendPatch</c> refusal reads
        /// (<c>FacilityUpgradePatch.TryBlockFacilityUpgradeFor</c>). While
        /// <paramref name="replaying"/> the refusal is bypassed, so the menu is left stock
        /// too (the pairing rule holds in both states). A null or empty id (a building with
        /// no upgradeable facility) is undecorated. <see cref="StockUiDecoration.UT"/> is the
        /// earliest blocking row.
        /// </summary>
        internal static StockUiDecoration ForFacilityMenu(
            CommittedFutureIndex index,
            double currentUT,
            string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            bool replaying,
            Func<double, string> formatDate)
        {
            var d = Undecorated(StockUiScreen.FacilityMenu, FacilityMenuTab, facilityId);
            if (string.IsNullOrEmpty(facilityId) || replaying)
                return d;
            var blockers = StockUiReservationPredicates.FacilityUpgradeBlockers(index, facilityId, buildings, currentUT);
            if (blockers.Count == 0)
            {
                d.Note = StockUiReservationPredicates.NoteFacilityUpgrade(index, facilityId, currentUT, formatDate);
                return d;
            }
            Mark(ref d, StockUiDecorationKind.FacilityUpgrade,
                ReservationExplanation.FacilityUpgrade(blockers, formatDate), blockers[0].UT);
            d.Blocked = true;
            return d;
        }

        /// <summary>
        /// KSC facility context menu, the Repair control: a facility whose destroyed
        /// building's destruction a committed row already repairs later is marked and its
        /// Repair refused, over <see cref="StockUiReservationPredicates.IsFacilityRepairBlocked"/>,
        /// the same predicate and text the <c>RepairFacility</c> refusal reads. Bypassed while
        /// <paramref name="replaying"/>, as the refusal is. <paramref name="facilityId"/> only
        /// names the item; the decision reads <paramref name="buildings"/>.
        /// </summary>
        internal static StockUiDecoration ForFacilityMenuRepair(
            CommittedFutureIndex index,
            double currentUT,
            string facilityId,
            IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings,
            bool replaying,
            Func<double, string> formatDate)
        {
            var d = Undecorated(StockUiScreen.FacilityMenu, FacilityMenuRepairTab, facilityId);
            if (replaying) return d;
            var holders = StockUiReservationPredicates.FacilityRepairHolders(index, buildings, currentUT);
            if (holders.Count == 0)
            {
                d.Note = StockUiReservationPredicates.NoteFacilityRepair(index, buildings, currentUT, formatDate);
                return d;
            }
            Mark(ref d, StockUiDecorationKind.FacilityRepair,
                ReservationExplanation.FacilityRepair(holders, formatDate), holders[0].UT);
            d.Blocked = true;
            return d;
        }

        /// <summary>
        /// Logs one facility menu Repair decoration. A marked one is the per-item line of the
        /// menu's pass (<see cref="FormatItemLine"/>, Verbose, after the Upgrade line), so the
        /// GUI mirror lists it as the menu's second row; an unmarked one is a plain Verbose
        /// sentence saying why Repair is left to stock.
        /// </summary>
        internal static void LogFacilityMenuRepair(StockUiDecoration d, bool replaying, bool anyDestroyed, string reason)
        {
            if (d.Marked || d.Blocked)
            {
                ParsekLog.Verbose(Tag, FormatItemLine(d));
                return;
            }
            if (d.Note != null)
                ParsekLog.Verbose(Tag, FormatNoteLine(d));
            string why;
            if (replaying)
                why = "action replay in progress (the repair refusal is bypassed too)";
            else if (!anyDestroyed)
                why = "no destroyed building";
            else if (d.Note != null)
                why = "every covering committed future repair is paid, left to the walk's intact rule (allowed earlier)";
            else
                why = "no committed future repair covers the destruction";
            ParsekLog.Verbose(Tag, "FacilityMenu " + (string.IsNullOrEmpty(d.Id) ? "<none>" : d.Id)
                + " Repair left to stock (" + (reason ?? "refresh") + "): " + why);
        }

        /// <summary>
        /// KSC facility context menu, the "Rebuild lvl N" control (owner ruling 2026-10-07): a
        /// facility a committed row changes level later, or whose current destruction a
        /// committed row repairs later, is marked and its Rebuild refused, over
        /// <see cref="StockUiReservationPredicates.IsFacilityRebuildBlocked"/>, the same
        /// predicate and text the <c>DowngradeFacility</c> refusal reads. Bypassed while
        /// <paramref name="replaying"/>, as the refusal is. <see cref="StockUiDecoration.UT"/>
        /// is the earliest blocking row.
        /// </summary>
        internal static StockUiDecoration ForFacilityMenuRebuild(CommittedFutureIndex index, double currentUT,
            string facilityId, IEnumerable<FacilityRepairCapture.BuildingRepairInput> buildings, bool replaying,
            Func<double, string> formatDate)
        {
            var d = Undecorated(StockUiScreen.FacilityMenu, FacilityMenuRebuildTab, facilityId);
            if (replaying) return d;
            var blockers = StockUiReservationPredicates.FacilityLevelChangeBlockers(index, facilityId, buildings, currentUT);
            if (blockers.Count == 0) return d;
            Mark(ref d, StockUiDecorationKind.FacilityRebuild,
                ReservationExplanation.FacilityRebuild(blockers, formatDate), blockers[0].UT);
            d.Blocked = true;
            return d;
        }

        /// <summary>
        /// Logs one facility menu Rebuild decoration, as <see cref="LogFacilityMenuRepair"/>
        /// does for Repair: a marked one is the pass's per-item line, an unmarked one a plain
        /// Verbose sentence saying why Rebuild is left to stock.
        /// </summary>
        internal static void LogFacilityMenuRebuild(StockUiDecoration d, bool replaying, string reason)
        {
            if (d.Marked || d.Blocked)
            {
                ParsekLog.Verbose(Tag, FormatItemLine(d));
                return;
            }
            string why = replaying
                ? "action replay in progress (the rebuild refusal is bypassed too)"
                : "no committed future level change, and no committed future repair covers the destruction";
            ParsekLog.Verbose(Tag, "FacilityMenu " + (string.IsNullOrEmpty(d.Id) ? "<none>" : d.Id)
                + " Rebuild left to stock (" + (reason ?? "refresh") + "): " + why);
        }

        /// <summary>The facility menu's one Info line per decoration:
        /// <c>decorate screen=FacilityMenu facility=&lt;id&gt; marked=&lt;b&gt; blocked=&lt;b&gt;</c>.</summary>
        internal static string FormatFacilityMenuLine(StockUiDecoration d)
        {
            return "decorate screen=" + StockUiScreen.FacilityMenu
                   + " facility=" + (string.IsNullOrEmpty(d.Id) ? "<none>" : d.Id)
                   + " marked=" + (d.Marked ? "true" : "false")
                   + " blocked=" + (d.Blocked ? "true" : "false");
        }

        /// <summary>
        /// Logs one facility menu decoration: the Info line, then one Verbose line with the
        /// why (the explanation for a marked facility, else the reason it is left stock).
        /// </summary>
        internal static void LogFacilityMenu(StockUiDecoration d, bool replaying, string reason)
        {
            ParsekLog.Info(Tag, FormatFacilityMenuLine(d));
            if (d.Note != null)
                ParsekLog.Verbose(Tag, FormatNoteLine(d));
            string why;
            if (d.Marked)
                why = "why=\"" + (d.Why ?? "") + "\"";
            else if (string.IsNullOrEmpty(d.Id))
                why = "unmarked: the building has no upgradeable facility";
            else if (replaying)
                why = "unmarked: action replay in progress (the upgrade refusal is bypassed too)";
            else
                why = "unmarked: no committed future level change of this facility holds the upgrade "
                    + "(a Rebuild or an unnumbered upgrade; an ordinary committed upgrade is left to the "
                    + "purchase state rule), and no committed future repair covers its destruction";
            ParsekLog.Verbose(Tag, "decorate screen=" + StockUiScreen.FacilityMenu
                + " facility=" + (string.IsNullOrEmpty(d.Id) ? "<none>" : d.Id)
                + " (" + (reason ?? "refresh") + ") " + why);
        }

        private static void Mark(ref StockUiDecoration d, StockUiDecorationKind kind, ReservationText text, double ut)
        {
            d.Kind = kind;
            d.Marked = true;
            d.Why = text.Body;
            d.Title = text.Title;
            d.UT = ut;
        }

        private static StockUiDecoration Undecorated(StockUiScreen screen, string tab, string id)
        {
            return new StockUiDecoration
            {
                Screen = screen,
                Tab = tab,
                Kind = StockUiDecorationKind.None,
                Id = id,
                Marked = false,
                Blocked = false,
                Why = null,
                Title = null,
                UT = double.NaN
            };
        }

        /// <summary>
        /// Logs one decoration pass: one Info line per listed tab
        /// (<c>decorate screen=&lt;S&gt; tab=&lt;T&gt; items=N marked=M blocked=B</c>), then one
        /// Verbose line per MARKED or BLOCKED item (bounded by the committed set, unlike the
        /// full item list: a tech tree lists a hundred nodes).
        /// </summary>
        internal static void LogPass(
            StockUiScreen screen,
            IList<string> tabs,
            IReadOnlyList<StockUiDecoration> decorations)
        {
            var ic = CultureInfo.InvariantCulture;
            var order = new List<string>();
            if (tabs != null)
                for (int i = 0; i < tabs.Count; i++)
                    if (!string.IsNullOrEmpty(tabs[i]) && !order.Contains(tabs[i])) order.Add(tabs[i]);
            if (decorations != null)
                for (int i = 0; i < decorations.Count; i++)
                    if (!order.Contains(decorations[i].Tab)) order.Add(decorations[i].Tab);

            for (int t = 0; t < order.Count; t++)
            {
                string tab = order[t];
                int items = 0, marked = 0, blocked = 0;
                if (decorations != null)
                {
                    for (int i = 0; i < decorations.Count; i++)
                    {
                        if (decorations[i].Tab != tab) continue;
                        items++;
                        if (decorations[i].Marked) marked++;
                        if (decorations[i].Blocked) blocked++;
                    }
                }
                ParsekLog.Info(Tag, string.Format(ic,
                    "decorate screen={0} tab={1} items={2} marked={3} blocked={4}",
                    screen, tab, items, marked, blocked));
            }

            if (decorations == null) return;
            // Slot-refused Accepts (C2) share one reason and can cover every Offered row,
            // so they get one summary line instead of one line each.
            int slotBlocked = 0;
            string slotWhy = null;
            for (int i = 0; i < decorations.Count; i++)
            {
                var d = decorations[i];
                if (!d.Marked && !d.Blocked) continue;
                if (!d.Marked && d.Kind == StockUiDecorationKind.ContractSlot)
                {
                    slotBlocked++;
                    if (slotWhy == null) slotWhy = d.Why;
                    continue;
                }
                ParsekLog.Verbose(Tag, FormatItemLine(d));
            }
            // Allowed-earlier notes: one line each, bounded by the committed set like the marks.
            for (int i = 0; i < decorations.Count; i++)
                if (decorations[i].Note != null && !decorations[i].Marked && !decorations[i].Blocked)
                    ParsekLog.Verbose(Tag, FormatNoteLine(decorations[i]));
            if (slotBlocked > 0)
                ParsekLog.Verbose(Tag, "decorate screen=" + screen + " kind=" + StockUiDecorationKind.ContractSlot
                    + " blocked=" + slotBlocked.ToString(ic) + " marked=0 why=\"" + (slotWhy ?? "") + "\"");
        }

        /// <summary>
        /// The allowed-earlier note's Verbose line: <c>note screen=S tab=T item=I
        /// note="..."</c>. Its own verb, not <c>decorate</c>, so the GUI mirror (which parses
        /// decorate / record / control) never reads a note as a mark without a block.
        /// </summary>
        internal static string FormatNoteLine(StockUiDecoration d)
        {
            return "note screen=" + d.Screen + " tab=" + d.Tab
                   + " item=" + (string.IsNullOrEmpty(d.Id) ? "<none>" : d.Id)
                   + " note=\"" + (d.Note ?? "") + "\"";
        }

        /// <summary>The per-item Verbose line.</summary>
        internal static string FormatItemLine(StockUiDecoration d)
        {
            return "decorate screen=" + d.Screen + " tab=" + d.Tab
                   + " item=" + d.Id
                   + " kind=" + d.Kind
                   + " marked=" + (d.Marked ? "true" : "false")
                   + " blocked=" + (d.Blocked ? "true" : "false")
                   + " why=\"" + (d.Why ?? "") + "\"";
        }
    }
}
