using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The install-time contract adoption (owner ruling A, 2026-12-18): every contract Active
    /// in stock when Parsek first runs on a career is taken over as an untagged Space Center
    /// accept at the install moment, with no advance, once per save; a contract the ledger
    /// already names (any row, any state) or a captured accept event names is never adopted,
    /// and the contract patch no longer removes an adopted contract.
    /// </summary>
    [Collection("Sequential")]
    public class PreLedgerContractAdoptionTests : IDisposable
    {
        private const string GuidA = "0f6b1a3e-1111-4c1e-9a55-000000000001";
        private const string GuidB = "0f6b1a3e-2222-4c1e-9a55-000000000002";
        private const string GuidC = "0f6b1a3e-3333-4c1e-9a55-000000000003";

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public PreLedgerContractAdoptionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;

            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();

            tempDir = Path.Combine(Path.GetTempPath(),
                "parsek_contract_adoption_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;

            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        // ================================================================
        // Helpers
        // ================================================================

        private static PreLedgerContractAdoption.LiveContract Live(
            string guid, bool active = true, string title = "Rescue Bill", float advance = 12000f)
        {
            var snapshot = new ConfigNode("CONTRACT");
            snapshot.AddValue("guid", guid ?? "");
            snapshot.AddValue("type", "RecoverAsset");
            snapshot.AddValue("state", active ? "Active" : "Offered");
            return new PreLedgerContractAdoption.LiveContract
            {
                Guid = guid,
                IsActive = active,
                Title = title,
                Detail = "title=" + title + ";deadlineAbsUT=9000000;type=RecoverAsset" +
                         ";funds=" + advance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                         ";failFunds=4000;failRep=15;cid=77",
                Snapshot = snapshot
            };
        }

        private static GameAction FundsSeed(float amount, double parsekStartUT)
        {
            return new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = amount,
                ParsekStartUT = parsekStartUT
            };
        }

        private static GameStateEvent AcceptEvent(string guid, string recordingId = "rec-pending")
        {
            return new GameStateEvent
            {
                ut = 500.0,
                eventType = GameStateEventType.ContractAccepted,
                key = guid,
                detail = "title=Pending;deadlineAbsUT=NaN;funds=100;failFunds=0;failRep=0",
                recordingId = recordingId
            };
        }

        private void InstallProbe(params PreLedgerContractAdoption.LiveContract[] contracts)
        {
            LedgerOrchestrator.ContractAdoptionProbeForTesting = () => new LedgerOrchestrator.ContractAdoptionProbe
            {
                ContractSystemPresent = true,
                ContractsLoaded = true,
                Contracts = new List<PreLedgerContractAdoption.LiveContract>(contracts)
            };
        }

        // ================================================================
        // SelectAdoptions (pure)
        // ================================================================

        [Fact]
        public void SelectAdoptions_ActiveContract_IsAnUntaggedAcceptAtTheInstallMomentWithNoAdvance()
        {
            var adoptions = LedgerOrchestrator.SelectContractAdoptions(
                new[] { Live(GuidA) }, new List<GameAction>(), new List<GameStateEvent>(),
                2_000_000.5, out var stats);

            var adoption = Assert.Single(adoptions);
            GameAction row = adoption.Row;
            Assert.Equal(GameActionType.ContractAccept, row.Type);
            Assert.Equal(GuidA, row.ContractId);
            Assert.Equal(2_000_000.5, row.UT);
            Assert.Null(row.RecordingId);
            Assert.Equal(0f, row.AdvanceFunds);
            Assert.Equal(0, row.CaptureSequence);
            // The rest of an ordinary accept row is filled from the same capture.
            Assert.Equal("Rescue Bill", row.ContractTitle);
            Assert.Equal("RecoverAsset", row.ContractType);
            Assert.Equal(9000000.0, row.DeadlineUT);
            Assert.Equal(4000f, row.FundsPenalty);
            Assert.Equal(15f, row.RepPenalty);
            Assert.Equal(77L, row.ContractStockId);
            Assert.NotNull(adoption.Snapshot);
            Assert.Equal(1, stats.Observed);
            Assert.Equal(1, stats.Adopted);
        }

        [Fact]
        public void SelectAdoptions_SkipsEveryOwnedOrUnusableContract_AndCountsWhy()
        {
            var ledger = new List<GameAction>
            {
                // A completed contract's outcome row owns it even with no accept row.
                new GameAction { UT = 10, Type = GameActionType.ContractComplete, ContractId = GuidB.ToUpperInvariant() },
            };
            var events = new List<GameStateEvent> { AcceptEvent(GuidC) };
            var live = new[]
            {
                Live(GuidA, active: false),
                Live(null),
                Live(GuidB),
                Live(GuidC),
                Live("0f6b1a3e-4444-4c1e-9a55-000000000004"),
                Live("0f6b1a3e-4444-4c1e-9a55-000000000004"),
            };

            var adoptions = LedgerOrchestrator.SelectContractAdoptions(live, ledger, events, 3000.0, out var stats);

            var adoption = Assert.Single(adoptions);
            Assert.Equal("0f6b1a3e-4444-4c1e-9a55-000000000004", adoption.Row.ContractId);
            Assert.Equal(6, stats.Observed);
            Assert.Equal(1, stats.NotActive);
            Assert.Equal(1, stats.NoGuid);
            Assert.Equal(1, stats.OwnedByLedgerRow);
            Assert.Equal(1, stats.OwnedByEvent);
            Assert.Equal(1, stats.Duplicate);
            Assert.Equal(1, stats.Adopted);
            Assert.Equal(
                "observed=6 adopted=1 notActive=1 ownedByLedgerRow=1 ownedByEvent=1 noGuid=1 duplicate=1 convertFailed=0",
                PreLedgerContractAdoption.FormatStats(stats));
        }

        [Fact]
        public void SelectAdoptions_NoDetail_FallsBackToTheTitle()
        {
            var c = Live(GuidA);
            c.Detail = null;
            var adoptions = LedgerOrchestrator.SelectContractAdoptions(
                new[] { c }, null, null, 100.0, out _);

            var row = Assert.Single(adoptions).Row;
            Assert.Equal("Rescue Bill", row.ContractTitle);
            Assert.Equal(0f, row.AdvanceFunds);
        }

        // ================================================================
        // Timing (pure)
        // ================================================================

        [Theory]
        [InlineData(true, true, true, null, "ledger held unreadable")]
        [InlineData(false, false, false, null, "ContractSystem.Instance is null")]
        [InlineData(false, true, false, null, "ContractSystem has not loaded the save's contracts")]
        [InlineData(false, true, true, "the install moment is not known yet (no seed row)",
            "the install moment is not known yet (no seed row)")]
        [InlineData(false, true, true, null, null)]
        public void DescribeDeferral_WaitsForTheLoadedContractSystemAndTheInstallMoment(
            bool held, bool present, bool loaded, string adoptionDeferral, string expected)
        {
            Assert.Equal(expected, PreLedgerContractAdoption.DescribeDeferral(held, present, loaded, adoptionDeferral));
        }

        // catches: the adopted accepts dated at a clock of their own while the Timeline shows
        // the seed rows at the install moment (or at Y1 D1 for an unstamped seed), so the two
        // could sit apart.
        [Fact]
        public void ResolveAdoptionUT_IsTheTimelinesInstallMoment_NeverAClockOfItsOwn()
        {
            string deferral;
            var seeded = new List<GameAction> { FundsSeed(1_520_000f, 4_000_000.0) };
            Assert.Equal(4_000_000.0, PreLedgerContractAdoption.ResolveAdoptionUT(seeded, 4_000_100.0, out deferral));
            Assert.Null(deferral);
            Assert.Equal(4_000_000.0, PreLedgerContractAdoption.ResolveAdoptionUT(seeded, double.NaN, out deferral));
            Assert.Null(deferral);
            double timelineUT;
            Assert.True(ParsekStartMoment.TryResolveInstallMoment(seeded, out timelineUT));
            Assert.Equal(timelineUT, PreLedgerContractAdoption.ResolveAdoptionUT(seeded, 4_000_100.0, out deferral));

            // A clock behind the install moment (a load behind it in session) waits.
            Assert.True(double.IsNaN(PreLedgerContractAdoption.ResolveAdoptionUT(seeded, 3_999_000.0, out deferral)));
            Assert.Equal("the clock ut=3999000 is before the install moment ut=4000000", deferral);

            // An unstamped seed (an install before the stamp existed) is the career start, Y1 D1,
            // where the Timeline shows it; no stamp is made up from the clock.
            var unstamped = new List<GameAction> { FundsSeed(25000f, double.NaN) };
            Assert.Equal(0.0, PreLedgerContractAdoption.ResolveAdoptionUT(unstamped, 777.0, out deferral));
            Assert.Null(deferral);

            // A new career's stamp inside the first day reads as the career start too.
            Assert.Equal(0.0, PreLedgerContractAdoption.ResolveAdoptionUT(
                new List<GameAction> { FundsSeed(25000f, 120.0) }, 500.0, out deferral));

            // No seed row yet: the moment is unknown, so the adoption waits.
            Assert.True(double.IsNaN(PreLedgerContractAdoption.ResolveAdoptionUT(
                new List<GameAction>(), 777.0, out deferral)));
            Assert.Equal("the install moment is not known yet (no seed row)", deferral);
        }

        // ================================================================
        // The orchestrator: once per save, rows, marker, log
        // ================================================================

        [Fact]
        public void Ensure_MidCareerInstall_AdoptsOnce_FilesRowsAndSnapshots_AndLogsOneSummary()
        {
            LedgerOrchestrator.NowUtProviderForTesting = () => 5_000_000.0;
            Ledger.AddAction(FundsSeed(1_520_000f, 4_900_000.0));
            InstallProbe(Live(GuidA), Live(GuidB, title: "Orbit the Mun"), Live(GuidC, active: false));

            Assert.True(LedgerOrchestrator.EnsurePreLedgerContractAdoption(false, out var adopted));

            Assert.Equal(new[] { GuidA, GuidB }, adopted.ToArray());
            var accepts = Ledger.Actions.Where(a => a.Type == GameActionType.ContractAccept).ToList();
            Assert.Equal(2, accepts.Count);
            Assert.All(accepts, a =>
            {
                Assert.Equal(4_900_000.0, a.UT);
                Assert.Null(a.RecordingId);
                Assert.Equal(0f, a.AdvanceFunds);
            });
            Assert.NotNull(GameStateStore.GetContractSnapshot(GuidA));
            Assert.True(Ledger.ContractAdoption.Captured);
            Assert.Equal(2, Ledger.ContractAdoption.AdoptedCount);
            Assert.Equal(4_900_000.0, Ledger.ContractAdoption.AdoptionUT);

            var summary = Assert.Single(logLines, l =>
                l.Contains("[ContractAdoption]") && l.Contains("Contract adoption: took over"));
            Assert.Contains("ut=4900000", summary);
            Assert.Contains("observed=3 adopted=2 notActive=1", summary);
            Assert.Contains("Orbit the Mun", summary);

            // Idempotent: a second call (another walk, a later scene) adopts nothing.
            int rowsBefore = Ledger.Actions.Count;
            InstallProbe(Live(GuidA), Live(GuidB), Live("0f6b1a3e-5555-4c1e-9a55-000000000005"));
            Assert.True(LedgerOrchestrator.EnsurePreLedgerContractAdoption(false, out var again));
            Assert.Empty(again);
            Assert.Equal(rowsBefore, Ledger.Actions.Count);
        }

        [Fact]
        public void Ensure_DefersUntilStockLoadedTheContracts_ThenTheDeferredPatchCanRunIt()
        {
            LedgerOrchestrator.NowUtProviderForTesting = () => 800_000.0;
            LedgerOrchestrator.ContractAdoptionProbeForTesting = () => new LedgerOrchestrator.ContractAdoptionProbe
            {
                ContractSystemPresent = true,
                ContractsLoaded = false,
                Contracts = new List<PreLedgerContractAdoption.LiveContract> { Live(GuidA) }
            };

            Assert.False(LedgerOrchestrator.EnsurePreLedgerContractAdoption(false, out var none));
            Assert.Empty(none);
            Assert.False(Ledger.ContractAdoption.Captured);
            Assert.Empty(Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[ContractAdoption]")
                && l.Contains("deferring - ContractSystem has not loaded the save's contracts"));

            // The patch deferred to stock's onContractsLoaded passes stockContractsLoaded; with
            // no seed row the install moment is not known yet, so it still waits.
            Assert.False(LedgerOrchestrator.EnsurePreLedgerContractAdoption(true, out var early));
            Assert.Empty(early);
            Assert.Contains(logLines, l => l.Contains("[ContractAdoption]")
                && l.Contains("deferring - the install moment is not known yet (no seed row)"));

            // Once the seeds say when Parsek started, it runs and dates the accept there.
            Ledger.AddAction(FundsSeed(1_520_000f, 790_000.0));
            Assert.True(LedgerOrchestrator.EnsurePreLedgerContractAdoption(true, out var adopted));
            Assert.Equal(GuidA, Assert.Single(adopted));
            Assert.True(Ledger.ContractAdoption.Captured);
            Assert.Equal(790_000.0, Ledger.ContractAdoption.AdoptionUT);
        }

        [Fact]
        public void Ensure_NoContractSystem_DefersWithoutReadingAnything()
        {
            LedgerOrchestrator.ContractAdoptionProbeForTesting = () => new LedgerOrchestrator.ContractAdoptionProbe();

            Assert.False(LedgerOrchestrator.EnsurePreLedgerContractAdoption(false, out _));
            Assert.False(Ledger.ContractAdoption.Captured);
            Assert.Contains(logLines, l => l.Contains("deferring - ContractSystem.Instance is null"));
        }

        [Fact]
        public void Ensure_OlderParsekSave_AdoptsNothing_EveryActiveContractIsAlreadyOwned()
        {
            // A save written before the adoption existed: no marker. Its Active contracts were
            // accepted with Parsek running, at the Space Center (a ledger row), in a committed
            // flight (a tagged row), in a flight not committed yet (a live event) or in one an
            // F5 flushed into a milestone (a milestone event).
            const string guidD = "0f6b1a3e-6666-4c1e-9a55-000000000006";
            LedgerOrchestrator.NowUtProviderForTesting = () => 9_000_000.0;
            Ledger.AddAction(FundsSeed(400_000f, 3_000_000.0));
            Ledger.AddAction(new GameAction { UT = 3_100_000.0, Type = GameActionType.ContractAccept, ContractId = GuidA });
            Ledger.AddAction(new GameAction
            {
                UT = 3_200_000.0, Type = GameActionType.ContractAccept, ContractId = GuidB, RecordingId = "rec-1"
            });
            var pending = AcceptEvent(GuidC, "rec-live");
            GameStateStore.AddEvent(ref pending);
            var milestone = new Milestone { MilestoneId = "m1", StartUT = 0, EndUT = 9_000_000.0 };
            milestone.Events.Add(AcceptEvent(guidD, "rec-flushed"));
            MilestoneStore.AddMilestoneForTesting(milestone);
            InstallProbe(Live(GuidA), Live(GuidB), Live(GuidC), Live(guidD));
            int rowsBefore = Ledger.Actions.Count;

            Assert.True(LedgerOrchestrator.EnsurePreLedgerContractAdoption(false, out var adopted));

            Assert.Empty(adopted);
            Assert.Equal(rowsBefore, Ledger.Actions.Count);
            Assert.True(Ledger.ContractAdoption.Captured);
            Assert.Equal(0, Ledger.ContractAdoption.AdoptedCount);
            Assert.Contains(logLines, l => l.Contains("[ContractAdoption]")
                && l.Contains("adopted=0") && l.Contains("ownedByLedgerRow=2") && l.Contains("ownedByEvent=2"));
        }

        [Fact]
        public void PrepareRecalculationWalk_RunsTheAdoption_AndTheWalkKeepsTheContractActive()
        {
            LedgerOrchestrator.NowUtProviderForTesting = () => 6_000_000.0;
            Ledger.AddAction(FundsSeed(1_000_000f, 6_000_000.0));
            InstallProbe(Live(GuidA));

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.True(Ledger.ContractAdoption.Captured);
            Assert.Contains(GuidA, LedgerOrchestrator.Contracts.GetActiveContractIds());
        }

        // ================================================================
        // The contract patch keeps adopted contracts
        // ================================================================

        private static List<KspStatePatcher.ContractFilterEntry> Entries(params (string id, bool active)[] rows)
        {
            return rows.Select(r => new KspStatePatcher.ContractFilterEntry
            {
                Id = new Guid(r.id),
                IsActive = r.active,
                State = r.active ? Contracts.Contract.State.Active : Contracts.Contract.State.Offered
            }).ToList();
        }

        [Fact]
        public void Patch_AContractAdoptedByThePatchItself_IsNotRemoved()
        {
            var entries = Entries((GuidA, true), (GuidB, true));
            var activeSet = new HashSet<Guid>(); // the walk ran before the adoption

            int kept = KspStatePatcher.AddInstallAdoptionKeeps(
                activeSet, new[] { GuidA }, true, entries, out int keptUnadopted);
            KspStatePatcher.PartitionContractsForPatch(entries, activeSet, out var toRemove, out _);

            Assert.Equal(1, kept);
            Assert.Equal(0, keptUnadopted);
            Assert.DoesNotContain(new Guid(GuidA), toRemove);
            // Adoption ran and B was not adopted (the ledger owns it and the walk ended it): removed.
            Assert.Contains(new Guid(GuidB), toRemove);
        }

        [Fact]
        public void Patch_BeforeTheAdoptionRuns_RemovesNoActiveContract()
        {
            var entries = Entries((GuidA, true), (GuidB, true), (GuidC, false));
            var activeSet = new HashSet<Guid>();

            KspStatePatcher.AddInstallAdoptionKeeps(activeSet, null, false, entries, out int keptUnadopted);
            KspStatePatcher.PartitionContractsForPatch(entries, activeSet, out var toRemove, out var surviving);

            Assert.Equal(2, keptUnadopted);
            Assert.DoesNotContain(new Guid(GuidA), toRemove);
            Assert.DoesNotContain(new Guid(GuidB), toRemove);
            Assert.Contains(new Guid(GuidA), surviving);
        }

        [Fact]
        public void Patch_AfterAnEarlierAdoption_TheWalksActiveSetDecidesAsBefore()
        {
            LedgerOrchestrator.NowUtProviderForTesting = () => 6_000_000.0;
            Ledger.AddAction(FundsSeed(1_000_000f, 6_000_000.0));
            InstallProbe(Live(GuidA));
            LedgerOrchestrator.RecalculateAndPatch();

            var activeSet = new HashSet<Guid>(
                LedgerOrchestrator.Contracts.GetActiveContractIds().Select(id => new Guid(id)));
            var entries = Entries((GuidA, true), (GuidB, true));
            Assert.True(LedgerOrchestrator.EnsurePreLedgerContractAdoption(true, out var adoptedNow));
            KspStatePatcher.AddInstallAdoptionKeeps(activeSet, adoptedNow, true, entries, out _);
            KspStatePatcher.PartitionContractsForPatch(entries, activeSet, out var toRemove, out _);

            Assert.DoesNotContain(new Guid(GuidA), toRemove);
            Assert.Contains(new Guid(GuidB), toRemove);
        }

        // ================================================================
        // The marker persists with the ledger
        // ================================================================

        private string LedgerPath => Path.Combine(tempDir, "ledger.pgld");

        [Fact]
        public void Marker_RoundTripsThroughTheLedgerFile_AndAnOlderFileLoadsNotCaptured()
        {
            Assert.True(Ledger.SaveToFile(LedgerPath));
            Ledger.ResetForTesting();
            Assert.True(Ledger.LoadFromFile(LedgerPath));
            Assert.False(Ledger.ContractAdoption.Captured);

            Assert.True(Ledger.TrySetContractAdoption(PreLedgerContractAdoption.CreateCaptured(1234.5, 3)));
            Assert.False(Ledger.TrySetContractAdoption(PreLedgerContractAdoption.CreateCaptured(99.0, 1)));
            Assert.True(Ledger.SaveToFile(LedgerPath));
            Ledger.ResetForTesting();
            Assert.False(Ledger.ContractAdoption.Captured);
            Assert.True(Ledger.LoadFromFile(LedgerPath));

            Assert.True(Ledger.ContractAdoption.Captured);
            Assert.Equal(1234.5, Ledger.ContractAdoption.AdoptionUT);
            Assert.Equal(3, Ledger.ContractAdoption.AdoptedCount);
        }

        [Fact]
        public void LoadFrom_ReadsEveryShape()
        {
            Assert.False(PreLedgerContractAdoption.LoadFrom(new ConfigNode("ROOT"), out int m0).Captured);
            Assert.Equal(0, m0);

            var bad = new ConfigNode("ROOT");
            bad.AddNode(PreLedgerContractAdoption.NodeName).AddValue("captured", "maybe");
            Assert.False(PreLedgerContractAdoption.LoadFrom(bad, out int m1).Captured);
            Assert.Equal(1, m1);

            var partial = new ConfigNode("ROOT");
            var node = partial.AddNode(PreLedgerContractAdoption.NodeName);
            node.AddValue("captured", "True");
            node.AddValue("ut", "x");
            node.AddValue("adopted", "-4");
            var loaded = PreLedgerContractAdoption.LoadFrom(partial, out int m2);
            Assert.True(loaded.Captured);
            Assert.True(double.IsNaN(loaded.AdoptionUT));
            Assert.Equal(0, loaded.AdoptedCount);
            Assert.Equal(2, m2);

            var written = new ConfigNode("ROOT");
            PreLedgerContractAdoption.CreateCaptured(5_000_000.25, 2).SerializeInto(written);
            ConfigNode child = written.GetNode(PreLedgerContractAdoption.NodeName);
            Assert.Equal("True", child.GetValue("captured"));
            Assert.Equal("5000000.25", child.GetValue("ut"));
            Assert.Equal("2", child.GetValue("adopted"));

            var none = new ConfigNode("ROOT");
            PreLedgerContractAdoption.NotCaptured.SerializeInto(none);
            Assert.Null(none.GetNode(PreLedgerContractAdoption.NodeName));
        }
    }
}
