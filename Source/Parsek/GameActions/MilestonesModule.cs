using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// First-tier milestone module. Tracks once-ever milestone achievements, except for
    /// KSP's repeatable world-record nodes (RecordsAltitude/Depth/Speed/Distance), which
    /// pay once per reward threshold while still mapping to a single progress-tree node for
    /// patching: each threshold is credited once per career, earliest crossing first
    /// (<see cref="RecordThresholdBook"/>, design 7.8 and section 3.15 step 4).
    ///
    /// When effective=true, the milestone's MilestoneFundsAwarded and MilestoneRepAwarded
    /// flow into the Funds and Reputation modules in the second tier.
    ///
    /// Pure computation — no KSP state access.
    /// </summary>
    internal class MilestonesModule : IResourceModule
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly HashSet<string> creditedMilestones = new HashSet<string>();
        /// <summary>The row that credited each one-shot id (design 3.15 step 5's witness).</summary>
        private readonly Dictionary<string, IdentityWitness> oneShotWitness =
            new Dictionary<string, IdentityWitness>();
        private readonly Dictionary<string, int> effectiveMilestoneCounts = new Dictionary<string, int>();
        /// <summary>Per one-shot id credited by a ledger row, the most this walk has paid it
        /// in each currency so far (the first row's award, raised by every top-up).</summary>
        private readonly Dictionary<string, MilestoneTopUp.Paid> oneShotPaid =
            new Dictionary<string, MilestoneTopUp.Paid>();
        private readonly RecordThresholdBook recordBook = new RecordThresholdBook();
        /// <summary>The ledger row that credited each one-shot id in this walk (the row whose
        /// UT and stock node details the progress patch writes back, todo
        /// REPLAY-MILESTONE-DETAILS-LOST). Pre-ledger seeded ids have no row.</summary>
        private readonly Dictionary<string, GameAction> creditingRows =
            new Dictionary<string, GameAction>();
        /// <summary>Per world-record id, the UT of the latest row that credited a new threshold
        /// in this walk: the date the record band the patch rebuilds was last raised.</summary>
        private readonly Dictionary<string, double> lastRecordCreditUT =
            new Dictionary<string, double>();
        /// <summary>Per milestone id, the earliest UT of a walked
        /// <see cref="GameActionType.MilestoneKindAchieved"/> row of each kind (NaN: none).</summary>
        private readonly Dictionary<string, MilestoneNodeDetails.NodeKinds> walkKinds =
            new Dictionary<string, MilestoneNodeDetails.NodeKinds>(StringComparer.Ordinal);
        /// <summary>Per world-record id, the highest unpaid record value among the walked
        /// <see cref="GameActionType.MilestoneRecordReached"/> rows and that row's UT
        /// (todo REPLAY-RECORD-UNPAID-REACH-LOST).</summary>
        private readonly Dictionary<string, RecordReach> walkRecordReaches =
            new Dictionary<string, RecordReach>(StringComparer.Ordinal);

        /// <summary>An unpaid world record a walked row holds: its value and the row's UT.</summary>
        internal struct RecordReach
        {
            internal double Value;
            internal double UT;
        }
        private PreLedgerProgressSeed progressSeed = PreLedgerProgressSeed.NotCaptured;

        /// <summary>
        /// Installs the save's pre-ledger progress seed; the next <see cref="Reset"/> folds
        /// it in. Null is treated as not captured.
        /// </summary>
        internal void SetPreLedgerProgressSeed(PreLedgerProgressSeed seed)
        {
            progressSeed = seed ?? PreLedgerProgressSeed.NotCaptured;
        }

        /// <summary>
        /// True once the save's pre-ledger progress seed has been captured. Until then the
        /// credited set says nothing about progress that predates the ledger, so the
        /// milestone patch must not run from it.
        /// </summary>
        internal bool HasProgressSeed => progressSeed.Captured;

        /// <summary>True when the id is credited by the pre-ledger seed rather than by a ledger row.</summary>
        internal bool IsPreLedgerSeeded(string milestoneId)
        {
            return progressSeed.ContainsOneShot(milestoneId);
        }

        /// <summary>Record thresholds the pre-ledger seed adds to this id's effective count.</summary>
        internal int GetPreLedgerRecordPaidCount(string milestoneId)
        {
            return progressSeed.GetRecordPaidCount(milestoneId);
        }

        internal int PreLedgerSeedOneShotCount => progressSeed.OneShotCount;

        internal int PreLedgerSeedRecordCount => progressSeed.RecordCount;

        /// <summary>
        /// Resets all credited milestones before a recalculation walk, then folds in the
        /// pre-ledger progress seed: seeded one-shot ids start credited (they were achieved
        /// before any ledger row, so a later row for the same id is a true duplicate under
        /// the first-hit-wins rule below), and a seeded record count credits that node's
        /// first thresholds (positions 1..count, paid before any ledger row).
        /// </summary>
        public void Reset()
        {
            int previousCount = creditedMilestones.Count;
            creditedMilestones.Clear();
            oneShotWitness.Clear();
            oneShotPaid.Clear();
            creditingRows.Clear();
            lastRecordCreditUT.Clear();
            walkKinds.Clear();
            walkRecordReaches.Clear();
            effectiveMilestoneCounts.Clear();
            recordBook.Reset(progressSeed.Captured ? progressSeed.RecordPaidCounts : null);

            if (progressSeed.Captured)
            {
                foreach (string id in progressSeed.OneShotIds)
                {
                    creditedMilestones.Add(id);
                    oneShotWitness[id] = IdentityWitness.PreLedgerSeed("milestone '" + id + "'");
                }
                ParsekLog.Verbose("Milestones",
                    $"Reset: cleared {previousCount} credited milestones; pre-ledger seed credits " +
                    $"{progressSeed.OneShotCount.ToString(IC)} node(s) and " +
                    $"{progressSeed.RecordCount.ToString(IC)} record band(s)");
                return;
            }

            ParsekLog.Verbose("Milestones", $"Reset: cleared {previousCount} credited milestones");
        }

        /// <inheritdoc/>
        public bool PrePass(List<GameAction> actions, double? walkNowUT = null)
        {
            // No pre-pass needed for milestones; walkNowUT is ignored.
            return false;
        }

        /// <summary>
        /// Processes a single game action. Only handles MilestoneAchievement -
        /// all other action types are ignored.
        ///
        /// For a one-shot milestone: the first hit for a milestoneId is effective and joins
        /// the credited set; a later hit is a duplicate (effective=false,
        /// <see cref="GameActionNotCountedReason.MilestoneAlreadyAchieved"/>).
        ///
        /// For a repeatable Records* row (<see cref="ProcessRecordRow"/>): each threshold the
        /// row crossed is credited once per career, earliest crossing in walk order first, and
        /// an overlap zeroes a threshold only on rewind evidence (<see cref="RecordThresholdBook"/>),
        /// so one timeline walks what stock paid. A row with no threshold counted earns
        /// nothing (<see cref="GameActionNotCountedReason.RecordThresholdsAlreadyCredited"/>); a
        /// row with some counted earns only those.
        /// </summary>
        public void ProcessAction(GameAction action)
        {
            if (action.Type == GameActionType.MilestoneKindAchieved)
            {
                ProcessKindRow(action);
                return;
            }
            if (action.Type == GameActionType.MilestoneRecordReached)
            {
                ProcessRecordReachRow(action);
                return;
            }
            if (action.Type != GameActionType.MilestoneAchievement)
                return;

            string milestoneId = action.MilestoneId ?? "";
            if (IsRepeatableWorldRecordMilestone(milestoneId))
            {
                ProcessRecordRow(action, milestoneId);
                return;
            }

            if (!creditedMilestones.Contains(milestoneId))
            {
                action.Effective = true;
                creditedMilestones.Add(milestoneId);
                oneShotWitness[milestoneId] = IdentityWitness.Of(action, "milestone '" + milestoneId + "'");
                oneShotPaid[milestoneId] = MilestoneTopUp.Paid.Of(action);
                creditingRows[milestoneId] = action;
                effectiveMilestoneCounts[milestoneId] =
                    (effectiveMilestoneCounts.TryGetValue(milestoneId, out int seededCount)
                        ? seededCount : 0) + 1;
                ParsekLog.Verbose("Milestones",
                    $"Credited milestone '{milestoneId}' at UT={action.UT.ToString("F1", IC)}" +
                    $" (recording={action.RecordingId ?? "null"}," +
                    $" funds={action.MilestoneFundsAwarded.ToString("F0", IC)}," +
                    $" rep={action.MilestoneRepAwarded.ToString("F0", IC)}," +
                    $" sci={action.MilestoneScienceAwarded.ToString("F1", IC)}" +
                    $"), total credited={creditedMilestones.Count}");
            }
            else
            {
                IdentityWitness witness;
                if (!oneShotWitness.TryGetValue(milestoneId, out witness))
                    witness = IdentityWitness.PreLedgerSeed("milestone '" + milestoneId + "'");
                if (TryTopUpOneShot(action, milestoneId, witness))
                    return;
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.MilestoneAlreadyAchieved;
                if (StockShadowTakeBack.ShouldTakeBackWholeRow(action, witness))
                {
                    action.TakeBackFunds = action.MilestoneFundsAwarded;
                    action.TakeBackRep = action.MilestoneRepAwarded;
                    action.TakeBackScience = action.MilestoneScienceAwarded;
                }
                ParsekLog.Verbose("Milestones",
                    $"Duplicate milestone '{milestoneId}' zeroed at UT={action.UT.ToString("F1", IC)}" +
                    $" (recording={action.RecordingId ?? "null"})" +
                    (progressSeed.ContainsOneShot(milestoneId)
                        ? " - achieved before the ledger began (pre-ledger progress seed)"
                        : ""));
            }
        }

        /// <summary>
        /// The top-up (owner ruling 2026-11-04): a repeat of a world-first that a ledger row
        /// already credited pays, in each currency, its own award minus the most the walk has
        /// paid the milestone so far (never below 0), so a rewind that moved the first payment
        /// to a cheaper moment (a lower reward setting) never lowers the career total. Only a
        /// save with a timeline break can need it, so a career never rewound walks as before;
        /// an id the pre-ledger seed credited has no known amount and stays a plain repeat.
        /// The row then counts with the difference through the partial-credit channel
        /// (<see cref="GameAction.RecordPartlyCredited"/>), and the rest stock paid it again
        /// after forgetting the first row is taken back. Returns false when nothing tops up.
        /// </summary>
        private bool TryTopUpOneShot(GameAction action, string milestoneId, IdentityWitness witness)
        {
            MilestoneTopUp.Paid paid;
            if (StockShadowTakeBack.Breaks.Count == 0 || !oneShotPaid.TryGetValue(milestoneId, out paid))
                return false;
            MilestoneTopUp.Paid own = MilestoneTopUp.Paid.Of(action);
            MilestoneTopUp.Paid topUp = MilestoneTopUp.Difference(own, paid);
            if (!topUp.Any)
                return false;

            action.Effective = true;
            action.RecordPartlyCredited = true;
            action.RecordCreditedFunds = topUp.Funds;
            action.RecordCreditedRep = topUp.Rep;
            action.RecordCreditedScience = topUp.Science;
            oneShotPaid[milestoneId] = MilestoneTopUp.Paid.Max(paid, own);
            if (StockShadowTakeBack.IsEligibleRow(action)
                && StockShadowTakeBack.IsWitnessForgotten(witness, action.CaptureSequence))
            {
                action.TakeBackFunds = own.Funds - topUp.Funds;
                action.TakeBackRep = own.Rep - topUp.Rep;
                action.TakeBackScience = own.Science - topUp.Science;
                action.TakeBackWitness = witness.Describe();
            }
            ParsekLog.Info("Milestones",
                $"Milestone '{milestoneId}' topped up at UT={action.UT.ToString("F1", IC)}" +
                $" (actionId={action.ActionId ?? "(none)"}, recording={action.RecordingId ?? "null"}," +
                $" cseq={action.CaptureSequence.ToString(IC)}): already paid {paid.Describe()}," +
                $" this row's award {own.Describe()}, pays the difference {topUp.Describe()}" +
                (action.HasTakeBack ? ", the rest stock paid again is taken back" : "") +
                " (a reward setting changed across a rewind; the career total never falls)");
            return true;
        }

        /// <summary>
        /// A world-record row: the book (<see cref="RecordThresholdBook"/>) says which of its
        /// thresholds are new in this walk. All new: counted in full, exactly as before
        /// step 4. None new: not counted. Some new: counted, earning only the new thresholds'
        /// share (<see cref="GameAction.RecordPartlyCredited"/>). A row that stands for no
        /// threshold (stock's completion event) stays counted with nothing to pay. The node's
        /// effective count is the seed plus the counted first payments, so the record band
        /// patch rebuilds the band the career was paid for, never one a re-crossing doubled.
        /// </summary>
        private void ProcessRecordRow(GameAction action, string milestoneId)
        {
            RecordThresholdBook.RowCredit credit = recordBook.Credit(action);
            action.RecordThresholdsTotal = credit.Count;
            action.RecordThresholdsCredited = credit.NewCount;
            effectiveMilestoneCounts[milestoneId] = recordBook.GetCreditedCount(milestoneId);
            ApplyRecordTakeBack(action, credit);

            // Rate-limited per stable ActionId (bug #593): every recalc walk re-decides every
            // committed record row, and a steady loop must collapse to one line per row.
            string actionIdKey = !string.IsNullOrEmpty(action.ActionId)
                ? action.ActionId
                : string.Format(IC, "{0}|{1}|{2}|{3}",
                    milestoneId,
                    action.RecordingId ?? "(none)",
                    action.UT.ToString("R", IC),
                    action.MilestoneFundsAwarded.ToString("R", IC));

            if (credit.NoneNew && !credit.HasTopUp)
            {
                action.Effective = false;
                action.NotCountedReason = GameActionNotCountedReason.RecordThresholdsAlreadyCredited;
                ParsekLog.VerboseRateLimited("Milestones", "record-threshold-repeat-" + actionIdKey,
                    $"Record row '{milestoneId}' zeroed at UT={action.UT.ToString("F1", IC)}: every threshold " +
                    $"it crossed was credited earlier on timeline (actionId={action.ActionId ?? "(none)"}," +
                    $" recording={action.RecordingId ?? "null"}, cseq={action.CaptureSequence.ToString(IC)}," +
                    $" {RecordThresholdBook.Describe(credit)}," +
                    $" funds={action.MilestoneFundsAwarded.ToString("F0", IC)}," +
                    $" rep={action.MilestoneRepAwarded.ToString("F1", IC)}," +
                    $" sci={action.MilestoneScienceAwarded.ToString("F1", IC)})," +
                    $" credited thresholds={effectiveMilestoneCounts[milestoneId].ToString(IC)}");
                return;
            }

            action.Effective = true;
            if (credit.NewCount > 0
                && (!lastRecordCreditUT.TryGetValue(milestoneId, out double lastUT) || action.UT > lastUT))
            {
                lastRecordCreditUT[milestoneId] = action.UT;
            }
            if (!credit.AllNew)
            {
                action.RecordPartlyCredited = true;
                action.RecordCreditedFunds = credit.Funds;
                action.RecordCreditedRep = credit.Rep;
                action.RecordCreditedScience = credit.Science;
                ParsekLog.VerboseRateLimited("Milestones", "record-threshold-partial-" + actionIdKey,
                    $"Record row '{milestoneId}' partly credited at UT={action.UT.ToString("F1", IC)}:" +
                    $" {credit.NewCount.ToString(IC)} of {credit.Count.ToString(IC)} threshold(s) new" +
                    $" (actionId={action.ActionId ?? "(none)"}, recording={action.RecordingId ?? "null"}," +
                    $" cseq={action.CaptureSequence.ToString(IC)}, {RecordThresholdBook.Describe(credit)}," +
                    $" captured funds={action.MilestoneFundsAwarded.ToString("F0", IC)}" +
                    $" rep={action.MilestoneRepAwarded.ToString("F1", IC)}" +
                    $" sci={action.MilestoneScienceAwarded.ToString("F1", IC)};" +
                    $" credited funds={credit.Funds.ToString("F0", IC)}" +
                    $" rep={credit.Rep.ToString("F1", IC)} sci={credit.Science.ToString("F1", IC)})," +
                    $" credited thresholds={effectiveMilestoneCounts[milestoneId].ToString(IC)}");
            }

            if (creditedMilestones.Add(milestoneId))
            {
                ParsekLog.Verbose("Milestones",
                    $"Credited milestone '{milestoneId}' at UT={action.UT.ToString("F1", IC)}" +
                    $" (recording={action.RecordingId ?? "null"}," +
                    $" funds={action.MilestoneFundsAwarded.ToString("F0", IC)}," +
                    $" rep={action.MilestoneRepAwarded.ToString("F0", IC)}," +
                    $" sci={action.MilestoneScienceAwarded.ToString("F1", IC)}" +
                    $", thresholds={credit.Count.ToString(IC)}, {RecordThresholdBook.Describe(credit)}" +
                    $"), total credited={creditedMilestones.Count}");
                return;
            }

            string key = "milestone-stays-effective-action-" + actionIdKey;
            ParsekLog.VerboseRateLimited("Milestones", key,
                $"Repeatable record milestone '{milestoneId}' stays effective at UT={action.UT.ToString("F1", IC)}" +
                $" (actionId={action.ActionId ?? "(none)"}," +
                $" recording={action.RecordingId ?? "null"}," +
                $" funds={action.MilestoneFundsAwarded.ToString("F0", IC)}," +
                $" rep={action.MilestoneRepAwarded.ToString("F0", IC)}," +
                $" sci={action.MilestoneScienceAwarded.ToString("F1", IC)}," +
                $" thresholds={credit.Count.ToString(IC)}, {RecordThresholdBook.Describe(credit)})," +
                $" total credited={creditedMilestones.Count}");
        }

        /// <summary>
        /// Take-back for a world-record row (design 3.15 step 5), on step 4's own rewind
        /// evidence: only the thresholds the book zeroed as a second first payment of their
        /// interval (<see cref="RecordThresholdBook.BlockReason.SecondFirstPayment"/>: stock
        /// paid it as new after an earlier capture had, which on one timeline never happens).
        /// Never a re-payment, a derived guess, a position at or below the pre-ledger seed, or
        /// a row the walk zeroed because a later capture re-crossed earlier (that older row was
        /// paid on its own timeline). Only an eligible row (first captured by this build).
        /// </summary>
        private static void ApplyRecordTakeBack(GameAction action, RecordThresholdBook.RowCredit credit)
        {
            if (credit.SecondFirstPayments == null || credit.SecondFirstPayments.Count == 0
                || !StockShadowTakeBack.IsEligibleRow(action))
                return;
            RecordThresholdTakeBack amounts = ResolveRecordTakeBack(action, credit, out string skip);
            if (skip != null)
            {
                ParsekLog.Verbose("Milestones",
                    $"Record row '{action.MilestoneId}' (actionId={action.ActionId ?? "(none)"}) holds " +
                    $"{credit.SecondFirstPayments.Count.ToString(IC)} second first payment(s); not taken back: {skip}");
                return;
            }
            action.TakeBackFunds = amounts.Funds;
            action.TakeBackRep = amounts.Rep;
            action.TakeBackScience = amounts.Science;
            action.TakeBackWitness = amounts.Witness;
            ParsekLog.Verbose("Milestones",
                $"Record row '{action.MilestoneId}' (actionId={action.ActionId ?? "(none)"}) paid " +
                $"{credit.SecondFirstPayments.Count.ToString(IC)} threshold(s) as new a second time: take-back " +
                $"funds={amounts.Funds.ToString("R", IC)} rep={amounts.Rep.ToString("R", IC)} " +
                $"sci={amounts.Science.ToString("R", IC)} ({amounts.Witness})");
        }

        /// <summary>The take-back of one record row and the witness text.</summary>
        internal struct RecordThresholdTakeBack
        {
            internal float Funds;
            internal float Rep;
            internal float Science;
            internal string Witness;
        }

        /// <summary>
        /// Pure: one stock payment per second first payment. A capture folds every award of an
        /// interval into that interval's entry, so an entry can hold re-payments too; stock
        /// re-pays only at the interval where its award loop stops without advancing, the
        /// row's highest, and every award of one interval in one scope pays the same. The
        /// row's award count (<see cref="GameAction.MilestoneRecordThresholds"/>) less its
        /// distinct intervals is the number of folded re-payments: none, and every entry is one
        /// payment; some, and the highest entry is that many payments plus one, so one payment
        /// is its amount divided by that. A count below the entries (an inconsistent row)
        /// takes nothing back (<paramref name="skip"/>).
        /// </summary>
        internal static RecordThresholdTakeBack ResolveRecordTakeBack(
            GameAction action, RecordThresholdBook.RowCredit credit, out string skip)
        {
            skip = null;
            var result = new RecordThresholdTakeBack();
            int folded = action.MilestoneRecordThresholds - credit.Count;
            if (folded < 0)
            {
                skip = "awards=" + action.MilestoneRecordThresholds.ToString(IC)
                    + " below its " + credit.Count.ToString(IC) + " named intervals";
                return result;
            }
            int top = 0;
            for (int i = 0; i < credit.Positions.Count; i++)
                if (credit.Positions[i] > top) top = credit.Positions[i];
            var witnesses = new List<string>();
            for (int i = 0; i < credit.SecondFirstPayments.Count; i++)
            {
                RecordThresholdBook.SecondFirstPayment p = credit.SecondFirstPayments[i];
                float payments = p.Position == top ? folded + 1 : 1;
                // A top-up the walk credits for this payment is not taken back.
                result.Funds += p.Funds / payments - p.TopUp.Funds;
                result.Rep += p.Rep / payments - p.TopUp.Rep;
                result.Science += p.Science / payments - p.TopUp.Science;
                witnesses.Add("threshold " + p.Position.ToString(IC) + " first paid by cseq="
                    + p.HolderCaptureSequence.ToString(IC));
            }
            result.Witness = "milestone '" + (action.MilestoneId ?? "") + "' "
                + string.Join(", ", witnesses.ToArray());
            return result;
        }

        /// <summary>
        /// True for KSP's repeatable world-record progress nodes (RecordsAltitude/
        /// RecordsDepth/RecordsSpeed/RecordsDistance). Unlike once-ever milestones these
        /// fire on every new record set during flight (essentially every physics frame of
        /// a sustained climb). Single source of truth shared with the recorder-side
        /// coalescing in <see cref="GameStateRecorder.TryCoalesceWorldRecordReward"/>, which
        /// collapses the per-frame breaks into one accumulating action so the ledger stays
        /// bounded and the recalculation engine is not driven once per frame.
        /// </summary>
        internal static bool IsRepeatableWorldRecordMilestone(string milestoneId)
        {
            return milestoneId == "RecordsAltitude"
                || milestoneId == "RecordsDepth"
                || milestoneId == "RecordsSpeed"
                || milestoneId == "RecordsDistance";
        }

        /// <summary>
        /// How many stock reward awards a world-record row stands for
        /// (<see cref="GameAction.MilestoneRecordThresholds"/>, never below 0). A row that does
        /// not name its thresholds (<see cref="GameAction.MilestoneRecordBand"/> null) takes
        /// this many consecutive positions in the walk (<see cref="RecordThresholdBook"/>).
        /// Shared with <see cref="PreLedgerProgressSeed.Capture"/>, which subtracts what the
        /// ledger already owns from the live band; on a career never rewound that equals the
        /// count the walk credits (re-payments aside).
        /// </summary>
        internal static int GetRepresentedRecordThresholds(GameAction action)
        {
            if (action == null)
                return 0;
            return action.MilestoneRecordThresholds < 0 ? 0 : action.MilestoneRecordThresholds;
        }

        /// <summary>
        /// Returns whether the given milestoneId has been credited in the current walk.
        /// </summary>
        internal bool IsMilestoneCredited(string milestoneId)
        {
            return creditedMilestones.Contains(milestoneId);
        }

        /// <summary>
        /// The ledger row that credited the once-ever milestone in the current walk, or null
        /// (not credited, credited by the pre-ledger seed alone, or a world-record id).
        /// </summary>
        internal GameAction GetCreditingRow(string milestoneId)
        {
            if (milestoneId == null) return null;
            return creditingRows.TryGetValue(milestoneId, out GameAction row) ? row : null;
        }

        /// <summary>
        /// A <see cref="GameActionType.MilestoneKindAchieved"/> row: the walk keeps each
        /// kind's earliest UT (todo REPLAY-MANNED-UPGRADE-LOST). It earns nothing.
        /// </summary>
        private void ProcessKindRow(GameAction action)
        {
            string id = action.MilestoneId;
            if (string.IsNullOrEmpty(id))
                return;
            MilestoneNodeDetails.NodeKinds kinds;
            if (!walkKinds.TryGetValue(id, out kinds))
                kinds = MilestoneNodeDetails.NodeKinds.None;
            walkKinds[id] = MilestoneNodeDetails.AddKind(kinds, action.MilestoneKind, action.UT);
        }

        /// <summary>
        /// A <see cref="GameActionType.MilestoneRecordReached"/> row: the walk keeps each world
        /// record's highest unpaid value and the UT of the row holding it (the earliest on a
        /// tie), todo REPLAY-RECORD-UNPAID-REACH-LOST. It earns nothing; the record patch reads
        /// it only while no threshold of the record is credited.
        /// </summary>
        private void ProcessRecordReachRow(GameAction action)
        {
            string id = action.MilestoneId;
            double value = action.MilestoneRecordReach;
            if (string.IsNullOrEmpty(id) || !IsRepeatableWorldRecordMilestone(id)
                || !IsUsableRecordReach(value, action.UT))
            {
                ParsekLog.VerboseRateLimited("Milestones", "record-reach-unusable-" + (id ?? ""),
                    $"Record reach row '{id ?? ""}' ignored: not a world record with a positive finite value " +
                    $"(value={value.ToString("R", IC)}, UT={action.UT.ToString("R", IC)}, " +
                    $"recording={action.RecordingId ?? "null"})");
                return;
            }
            RecordReach current;
            if (walkRecordReaches.TryGetValue(id, out current)
                && (current.Value > value || (current.Value == value && current.UT <= action.UT)))
            {
                return;
            }
            walkRecordReaches[id] = new RecordReach { Value = value, UT = action.UT };
            ParsekLog.VerboseRateLimited("Milestones", "record-reach-" + id + "|" + (action.RecordingId ?? ""),
                $"Record reach '{id}' walked: unpaid record={value.ToString("R", IC)} " +
                $"at UT={action.UT.ToString("R", IC)} (recording={action.RecordingId ?? "null"})");
        }

        /// <summary>Pure: a reach value and UT the replay can use (positive, finite).</summary>
        internal static bool IsUsableRecordReach(double value, double ut)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0
                && !double.IsNaN(ut) && !double.IsInfinity(ut);
        }

        /// <summary>
        /// The highest unpaid record value the walked
        /// <see cref="GameActionType.MilestoneRecordReached"/> rows give the world record, and the
        /// UT of the row holding it. False when no walked row reaches it.
        /// </summary>
        internal bool TryGetRecordReach(string milestoneId, out RecordReach reach)
        {
            reach = default;
            return milestoneId != null && walkRecordReaches.TryGetValue(milestoneId, out reach);
        }

        /// <summary>
        /// The completion kinds the walked <see cref="GameActionType.MilestoneKindAchieved"/>
        /// rows give the milestone (each kind's earliest UT; NaN when no row of it).
        /// </summary>
        internal MilestoneNodeDetails.NodeKinds GetWalkKinds(string milestoneId)
        {
            if (milestoneId != null && walkKinds.TryGetValue(milestoneId, out MilestoneNodeDetails.NodeKinds kinds))
                return kinds;
            return MilestoneNodeDetails.NodeKinds.None;
        }

        /// <summary>
        /// The UT of the latest row that credited a new threshold of the world-record node in
        /// the current walk. False when no row did (seed-only band, or no band at all).
        /// </summary>
        internal bool TryGetLastRecordCreditUT(string milestoneId, out double ut)
        {
            ut = double.NaN;
            return milestoneId != null && lastRecordCreditUT.TryGetValue(milestoneId, out ut);
        }

        /// <summary>
        /// Returns the number of milestones credited in the current walk.
        /// </summary>
        internal int GetCreditedCount()
        {
            return creditedMilestones.Count;
        }

        /// <summary>
        /// Returns the effective hit count of the given milestoneId in the current walk. For a
        /// once-ever milestone that is 0 or 1. For a repeatable Records* node it is the
        /// pre-ledger seed plus the counted first payments
        /// (<see cref="RecordThresholdBook.GetCreditedCount"/>), not the number of rows and not
        /// the sum of their thresholds: a threshold two timelines crossed counts once, and a
        /// re-payment adds nothing.
        /// </summary>
        internal int GetEffectiveMilestoneCount(string milestoneId)
        {
            if (milestoneId == null) milestoneId = "";
            if (IsRepeatableWorldRecordMilestone(milestoneId))
                return recordBook.GetCreditedCount(milestoneId);
            return effectiveMilestoneCounts.TryGetValue(milestoneId, out int count) ? count : 0;
        }

        /// <summary>
        /// Returns a copy of the credited milestone IDs for patching use.
        /// The returned set can be iterated without affecting module state.
        /// </summary>
        internal HashSet<string> GetCreditedMilestoneIds()
        {
            return new HashSet<string>(creditedMilestones);
        }

        public void PostWalk() { }
    }
}
