using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Contracts that were Active when Parsek first ran on a career already under way, taken
    /// over by the ledger as if they had been accepted at that moment (owner ruling A,
    /// 2026-12-18, "take them over at install"). The contract analogue of the
    /// <see cref="PreLedgerProgressSeed"/>.
    ///
    /// <para>
    /// Why it exists: the contracts module builds its active set only from
    /// <see cref="GameActionType.ContractAccept"/> rows, and the contract patch
    /// (<c>KspStatePatcher.BuildCurrentContractRemovalKeys</c>) removes every live Active
    /// contract outside that set. A contract the player accepted before Parsek was installed
    /// has no row, so without adoption the first patch silently removed it.
    /// </para>
    ///
    /// <para>
    /// Each adopted contract becomes one ordinary, untagged (Space Center) accept row dated at
    /// the install moment (<see cref="ParsekStartMoment"/>), built from the same capture the
    /// accept handler uses (<see cref="GameStateRecorder.ReadContractAcceptFacts"/>), with NO
    /// advance: stock paid it before the install and the funds seed read off the live pool
    /// already holds it. A contract any ledger row (any type, any state) or any captured
    /// <see cref="GameStateEventType.ContractAccepted"/> event names is never adopted, so the
    /// adoption cannot double a contract the ledger owns or is about to own.
    /// </para>
    ///
    /// <para>
    /// Runs once per save; the marker is persisted as a child of the ledger file
    /// (<see cref="NodeName"/>, additive) and records the adoption moment and count.
    /// <see cref="NotCaptured"/> is the state of a save that has not run it yet.
    /// </para>
    /// </summary>
    internal sealed class PreLedgerContractAdoption
    {
        internal const string Tag = "ContractAdoption";
        internal const string NodeName = "CONTRACT_ADOPTION";
        internal const string CapturedKey = "captured";
        internal const string UTKey = "ut";
        internal const string AdoptedKey = "adopted";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The marker of a save whose adoption has not run yet.</summary>
        internal static readonly PreLedgerContractAdoption NotCaptured =
            new PreLedgerContractAdoption(false, double.NaN, 0);

        private readonly bool captured;
        private readonly double adoptionUT;
        private readonly int adoptedCount;

        private PreLedgerContractAdoption(bool captured, double adoptionUT, int adoptedCount)
        {
            this.captured = captured;
            this.adoptionUT = adoptionUT;
            this.adoptedCount = adoptedCount < 0 ? 0 : adoptedCount;
        }

        /// <summary>True once the adoption has run for this save (it may have adopted nothing).</summary>
        internal bool Captured => captured;

        /// <summary>The UT the adopted accept rows carry; NaN when not captured.</summary>
        internal double AdoptionUT => adoptionUT;

        /// <summary>How many contracts the adoption took over.</summary>
        internal int AdoptedCount => adoptedCount;

        internal static PreLedgerContractAdoption CreateCaptured(double adoptionUT, int adoptedCount)
        {
            return new PreLedgerContractAdoption(true, adoptionUT, adoptedCount);
        }

        internal string FormatSummary()
        {
            if (!captured)
                return "not-captured";
            return string.Format(IC, "captured ut={0} adopted={1}",
                AdoptionUT.ToString("R", IC), AdoptedCount);
        }

        // ================================================================
        // Decision (pure)
        // ================================================================

        /// <summary>One live stock contract as the adoption sees it.</summary>
        internal struct LiveContract
        {
            /// <summary>The contract guid string (the ledger's ContractId).</summary>
            public string Guid;
            public bool IsActive;
            /// <summary>The ContractAccepted event detail the accept handler would write.</summary>
            public string Detail;
            public string Title;
            /// <summary>The saved contract node (the patch's restore snapshot); null when Save threw.</summary>
            public ConfigNode Snapshot;
        }

        /// <summary>Batch counters of one adoption, for the single summary log line.</summary>
        internal struct AdoptionStats
        {
            public int Observed;
            public int NotActive;
            public int Adopted;
            public int OwnedByLedgerRow;
            public int OwnedByEvent;
            public int NoGuid;
            public int Duplicate;
            public int ConvertFailed;
        }

        /// <summary>One adopted contract: the row to file and its restore snapshot.</summary>
        internal struct Adoption
        {
            public GameAction Row;
            public ConfigNode Snapshot;
        }

        /// <summary>
        /// Pure: why the adoption must wait, or null when it may run now. Stock's contract
        /// list is only trustworthy once ContractSystem has loaded the save's contracts
        /// (the same signal the contract patch waits for); a held unreadable ledger takes no
        /// new rows; and the adopted rows need a real UT to be dated at.
        /// </summary>
        internal static string DescribeDeferral(
            bool ledgerHeld, bool contractSystemPresent, bool contractsLoaded, double adoptionUT)
        {
            if (ledgerHeld)
                return "ledger held unreadable";
            if (!contractSystemPresent)
                return "ContractSystem.Instance is null";
            if (!contractsLoaded)
                return "ContractSystem has not loaded the save's contracts";
            if (double.IsNaN(adoptionUT) || double.IsInfinity(adoptionUT) || adoptionUT < 0.0)
                return "no usable clock to date the adopted contracts at";
            return null;
        }

        /// <summary>
        /// Pure: the UT the adopted accept rows carry. The install moment the seed rows
        /// recorded (<see cref="ParsekStartMoment.ResolveStartUT"/>) when there is one, so the
        /// Timeline's start rows and the adopted accepts share one moment; else the clock now.
        /// The seed moment is used only when it is not ahead of the clock, so an adopted
        /// accept is never in the committed future.
        /// </summary>
        internal static double ResolveAdoptionUT(IReadOnlyList<GameAction> ledgerActions, double clockUT)
        {
            double start = ParsekStartMoment.ResolveStartUT(ledgerActions);
            if (!double.IsNaN(start)
                && (double.IsNaN(clockUT) || double.IsInfinity(clockUT) || start <= clockUT))
                return start;
            return clockUT;
        }

        /// <summary>
        /// Pure: the contracts to adopt, each as an ordinary untagged ContractAccept row at
        /// <paramref name="adoptionUT"/> with no advance. Skipped: a contract that is not
        /// Active, has no guid, repeats a guid already seen, or is named by any ledger row
        /// (any contract row type, any state) or by any captured ContractAccepted event (a
        /// pending flight's accept, which the ledger is about to own). An event or row with
        /// no matching live contract is ignored.
        /// </summary>
        internal static List<Adoption> SelectAdoptions(
            IReadOnlyList<LiveContract> live,
            IReadOnlyList<GameAction> ledgerActions,
            IEnumerable<GameStateEvent> events,
            double adoptionUT,
            out AdoptionStats stats)
        {
            stats = default(AdoptionStats);
            var result = new List<Adoption>();
            if (live == null || live.Count == 0)
                return result;

            var rowIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ledgerActions != null)
            {
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a != null && !string.IsNullOrEmpty(a.ContractId))
                        rowIds.Add(a.ContractId);
                }
            }

            var eventIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (events != null)
            {
                foreach (GameStateEvent e in events)
                {
                    if (e.eventType == GameStateEventType.ContractAccepted && !string.IsNullOrEmpty(e.key))
                        eventIds.Add(e.key);
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < live.Count; i++)
            {
                LiveContract c = live[i];
                stats.Observed++;
                if (!c.IsActive)
                {
                    stats.NotActive++;
                    continue;
                }
                if (string.IsNullOrEmpty(c.Guid))
                {
                    stats.NoGuid++;
                    continue;
                }
                if (!seen.Add(c.Guid))
                {
                    stats.Duplicate++;
                    continue;
                }
                if (rowIds.Contains(c.Guid))
                {
                    stats.OwnedByLedgerRow++;
                    continue;
                }
                if (eventIds.Contains(c.Guid))
                {
                    stats.OwnedByEvent++;
                    continue;
                }

                GameAction row = BuildAdoptedAcceptRow(c, adoptionUT);
                if (row == null)
                {
                    stats.ConvertFailed++;
                    continue;
                }
                result.Add(new Adoption { Row = row, Snapshot = c.Snapshot });
                stats.Adopted++;
            }
            return result;
        }

        /// <summary>
        /// Pure: the accept row of one adopted contract, converted from the same event the
        /// accept handler would have captured (so every field an ordinary accept row carries
        /// is filled the same way), then untagged, dated at <paramref name="adoptionUT"/> and
        /// stripped of its advance. The capture number is cleared so the ledger stamps it as
        /// a row written now.
        /// </summary>
        internal static GameAction BuildAdoptedAcceptRow(LiveContract c, double adoptionUT)
        {
            var evt = new GameStateEvent
            {
                ut = adoptionUT,
                eventType = GameStateEventType.ContractAccepted,
                key = c.Guid,
                detail = c.Detail ?? ("title=" + (c.Title ?? ""))
            };
            GameAction row = GameStateEventConverter.ConvertEvent(evt, null);
            if (row == null || row.Type != GameActionType.ContractAccept)
                return null;
            row.UT = adoptionUT;
            row.RecordingId = null;
            row.AdvanceFunds = 0f;
            row.CaptureSequence = 0;
            if (string.IsNullOrEmpty(row.ContractTitle) && !string.IsNullOrEmpty(c.Title))
                row.ContractTitle = c.Title;
            return row;
        }

        /// <summary>Invariant summary of one adoption's counters.</summary>
        internal static string FormatStats(AdoptionStats s)
        {
            return string.Format(IC,
                "observed={0} adopted={1} notActive={2} ownedByLedgerRow={3} ownedByEvent={4} " +
                "noGuid={5} duplicate={6} convertFailed={7}",
                s.Observed, s.Adopted, s.NotActive, s.OwnedByLedgerRow, s.OwnedByEvent,
                s.NoGuid, s.Duplicate, s.ConvertFailed);
        }

        // ================================================================
        // Persistence (a child node of the ledger file root)
        // ================================================================

        /// <summary>
        /// Writes the marker as a <c>CONTRACT_ADOPTION</c> child of
        /// <paramref name="ledgerRoot"/>. A not-captured marker writes nothing, so its
        /// absence on load means "run the adoption".
        /// </summary>
        internal void SerializeInto(ConfigNode ledgerRoot)
        {
            if (ledgerRoot == null || !captured)
                return;
            ConfigNode node = ledgerRoot.AddNode(NodeName);
            node.AddValue(CapturedKey, bool.TrueString);
            if (!double.IsNaN(adoptionUT) && !double.IsInfinity(adoptionUT))
                node.AddValue(UTKey, adoptionUT.ToString("R", IC));
            node.AddValue(AdoptedKey, adoptedCount.ToString(IC));
        }

        /// <summary>
        /// Reads the marker back. No child (a new save, or a ledger written before the
        /// adoption existed) is <see cref="NotCaptured"/>; a child without
        /// <c>captured = True</c> is NotCaptured and counts as malformed. A captured marker
        /// with an unreadable ut or count keeps captured (the adoption never re-runs) and
        /// counts each bad value as malformed.
        /// </summary>
        internal static PreLedgerContractAdoption LoadFrom(ConfigNode ledgerRoot, out int malformedEntries)
        {
            malformedEntries = 0;
            ConfigNode node = ledgerRoot?.GetNode(NodeName);
            if (node == null)
                return NotCaptured;

            string capturedStr = node.GetValue(CapturedKey);
            if (capturedStr == null || !bool.TryParse(capturedStr, out bool isCaptured) || !isCaptured)
            {
                malformedEntries++;
                return NotCaptured;
            }

            double ut = double.NaN;
            string utStr = node.GetValue(UTKey);
            if (utStr != null)
            {
                if (!double.TryParse(utStr, NumberStyles.Float, IC, out ut)
                    || double.IsNaN(ut) || double.IsInfinity(ut))
                {
                    ut = double.NaN;
                    malformedEntries++;
                }
            }

            int count = 0;
            string countStr = node.GetValue(AdoptedKey);
            if (countStr != null
                && (!int.TryParse(countStr, NumberStyles.Integer, IC, out count) || count < 0))
            {
                count = 0;
                malformedEntries++;
            }

            return CreateCaptured(ut, count);
        }
    }
}
