using System;
using System.Collections.Generic;
using System.Globalization;
using Contracts;

namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        /// <summary>
        /// Live ContractSystem read the install-time contract adoption consults: presence,
        /// whether stock has loaded the save's contracts, and every current contract.
        /// </summary>
        internal struct ContractAdoptionProbe
        {
            public bool ContractSystemPresent;
            public bool ContractsLoaded;
            public List<PreLedgerContractAdoption.LiveContract> Contracts;
        }

        /// <summary>Test seam replacing <see cref="ReadContractAdoptionProbe"/>. Cleared by ResetForTesting.</summary>
        internal static Func<ContractAdoptionProbe> ContractAdoptionProbeForTesting;

        internal static ContractAdoptionProbe ReadContractAdoptionProbe()
        {
            var provider = ContractAdoptionProbeForTesting;
            if (provider != null)
                return provider();
            try
            {
                return ReadContractAdoptionProbeLive();
            }
            catch (Exception ex)
            {
                // Headless (no Unity) or a stock ContractSystem in a bad state: the adoption
                // reads it as absent and defers.
                ParsekLog.VerboseOnChange(PreLedgerContractAdoption.Tag, "contract-adoption-probe-failed",
                    ex.GetType().Name,
                    "Contract adoption: could not read the live ContractSystem (" + ex.GetType().Name + ")");
                return new ContractAdoptionProbe();
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static ContractAdoptionProbe ReadContractAdoptionProbeLive()
        {
            var probe = new ContractAdoptionProbe();
            var system = ContractSystem.Instance;
            if (system == null)
                return probe;
            probe.ContractSystemPresent = true;
            probe.ContractsLoaded = ContractSystem.loaded;
            probe.Contracts = new List<PreLedgerContractAdoption.LiveContract>();
            List<Contract> current = system.Contracts;
            if (current == null)
                return probe;
            for (int i = 0; i < current.Count; i++)
            {
                Contract c = current[i];
                if (c == null)
                    continue;
                bool active = c.ContractState == Contract.State.Active;
                var live = new PreLedgerContractAdoption.LiveContract
                {
                    Guid = c.ContractGuid.ToString(),
                    IsActive = active,
                    Title = c.Title ?? ""
                };
                if (active)
                {
                    try
                    {
                        GameStateRecorder.ContractAcceptFacts facts = GameStateRecorder.ReadContractAcceptFacts(c);
                        live.Detail = facts.Detail;
                        live.Snapshot = facts.ContractNode;
                        if (facts.SnapshotFailure != null)
                            ParsekLog.Warn(PreLedgerContractAdoption.Tag,
                                $"Reading contract '{live.Title}' ({live.Guid}) for adoption: its snapshot failed " +
                                $"({facts.SnapshotFailure.Message}); it is adopted without a restore snapshot");
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(PreLedgerContractAdoption.Tag,
                            $"Reading contract '{live.Title}' ({live.Guid}) for adoption threw ({ex.Message}); " +
                            "adopted with its title only");
                    }
                }
                probe.Contracts.Add(live);
            }
            return probe;
        }

        /// <summary>
        /// Adopts, once per save, every contract that was Active in stock when Parsek first ran
        /// on it (<see cref="PreLedgerContractAdoption"/>): one untagged ContractAccept row per
        /// contract, dated at the install moment, no advance. Runs at the top of every
        /// recalculation and again inside the contract patch before it decides removals, and
        /// returns immediately once the marker is captured. Defers while stock's contract list
        /// is not loaded, the ledger is held, or no clock can date the rows; the contract
        /// patch then removes no Active contract (<see cref="KspStatePatcher"/>), so nothing is
        /// dropped before it can be adopted.
        /// </summary>
        /// <param name="stockContractsLoaded">True when the caller knows stock has loaded the
        /// save's contracts even though <c>ContractSystem.loaded</c> is not set yet (the
        /// patch deferred to stock's onContractsLoaded, which fires first).</param>
        /// <param name="adoptedContractIds">The guids adopted by this call (empty when none).</param>
        /// <returns>True once the adoption has run for this save.</returns>
        internal static bool EnsurePreLedgerContractAdoption(
            bool stockContractsLoaded, out List<string> adoptedContractIds)
        {
            adoptedContractIds = new List<string>();
            if (Ledger.ContractAdoption.Captured)
                return true;

            ContractAdoptionProbe probe = ReadContractAdoptionProbe();
            // [ERS-exempt] the whole ledger, any state: a row anywhere on the timeline owns its contract.
            IReadOnlyList<GameAction> ledgerActions = Ledger.Actions;
            bool contractsLoaded =
                probe.ContractsLoaded || (probe.ContractSystemPresent && stockContractsLoaded);
            // The clock is read only once stock's contracts are ready, so a scene without a
            // ContractSystem (sandbox, science, headless) never touches it.
            double adoptionUT = !Ledger.IsHeldUnreadable && probe.ContractSystemPresent && contractsLoaded
                ? PreLedgerContractAdoption.ResolveAdoptionUT(ledgerActions, ReadParsekStartClockUT())
                : double.NaN;
            string deferral = PreLedgerContractAdoption.DescribeDeferral(
                Ledger.IsHeldUnreadable, probe.ContractSystemPresent, contractsLoaded, adoptionUT);
            if (deferral != null)
            {
                ParsekLog.VerboseOnChange(PreLedgerContractAdoption.Tag, "contract-adoption-defer", deferral,
                    "Contract adoption: deferring - " + deferral +
                    " (the contract patch removes no Active contract until it runs)");
                return false;
            }

            PreLedgerContractAdoption.AdoptionStats stats;
            List<PreLedgerContractAdoption.Adoption> adoptions = PreLedgerContractAdoption.SelectAdoptions(
                probe.Contracts, ledgerActions, CollectCapturedGameStateEvents(), adoptionUT, out stats);

            var rows = new List<GameAction>(adoptions.Count);
            var titles = new List<string>(adoptions.Count);
            for (int i = 0; i < adoptions.Count; i++)
            {
                GameAction row = adoptions[i].Row;
                rows.Add(row);
                adoptedContractIds.Add(row.ContractId);
                titles.Add(string.IsNullOrEmpty(row.ContractTitle) ? row.ContractId : row.ContractTitle);
                if (adoptions[i].Snapshot != null)
                    GameStateStore.AddContractSnapshot(row.ContractId, adoptions[i].Snapshot, adoptionUT);
            }
            if (rows.Count > 0)
                Ledger.AddActions(rows, LedgerRowWriter.StockApplied);

            Ledger.TrySetContractAdoption(
                PreLedgerContractAdoption.CreateCaptured(adoptionUT, rows.Count));

            ParsekLog.Info(PreLedgerContractAdoption.Tag,
                "Contract adoption: took over the contracts Active at install as Space Center accepts at ut=" +
                adoptionUT.ToString("R", CultureInfo.InvariantCulture) + " (no advance): " +
                PreLedgerContractAdoption.FormatStats(stats) +
                (titles.Count > 0
                    ? " titles=[" + KspStatePatcher.ComposeBoundedIdentitySample(titles, 10) + "]"
                    : ""));
            if (rows.Count > 0)
                LedgerTimelineSignal.OnTimelineDataChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Every captured game-state event: the live store and the events flushed into
        /// milestones (an F5 can move a pending flight's events there before its commit).
        /// </summary>
        private static List<GameStateEvent> CollectCapturedGameStateEvents()
        {
            var all = new List<GameStateEvent>(GameStateStore.Events);
            var milestones = MilestoneStore.Milestones;
            if (milestones != null)
            {
                for (int i = 0; i < milestones.Count; i++)
                {
                    var events = milestones[i]?.Events;
                    if (events != null)
                        all.AddRange(events);
                }
            }
            return all;
        }
    }
}
