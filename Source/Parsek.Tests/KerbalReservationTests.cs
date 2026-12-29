using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for KerbalsModule reservation computation, chain building,
    /// slot serialization, and backward compatibility migration.
    /// </summary>
    [Collection("Sequential")] // touches KerbalsModule + RecordingStore static state
    public class KerbalReservationTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        // One cell installs a KerbalsModule on LedgerOrchestrator. Without this save/restore
        // pair the module outlives the class and every later test in the Sequential collection
        // runs against it.
        private readonly KerbalsModule priorKerbalsModule;

        public KerbalReservationTests()
        {
            priorKerbalsModule = LedgerOrchestrator.Kerbals;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            KerbalsModule.LiveClockUTProviderForTesting = null;
            LedgerOrchestrator.SetKerbalsForTesting(priorKerbalsModule);
        }

        /// <summary>
        /// Creates a recording with crew in its VesselSnapshot and pre-populated
        /// CrewEndStates based on the given terminal state.
        /// </summary>
        private Recording MakeRecording(string vesselName, string[] crew,
            TerminalState terminal, double endUT)
        {
            // Build a vessel snapshot with crew entries
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            foreach (var c in crew)
                part.AddValue("crew", c);

            var rec = new Recording
            {
                VesselName = vesselName,
                VesselSnapshot = snapshot,
                TerminalStateValue = terminal,
                ExplicitStartUT = 0,
                ExplicitEndUT = endUT,
            };

            // Build end-of-recording crew set (for inference, all crew still aboard)
            var endCrewSet = new HashSet<string>(crew);

            // Populate CrewEndStates using InferCrewEndState directly
            rec.CrewEndStates = new Dictionary<string, KerbalEndState>();
            for (int i = 0; i < crew.Length; i++)
            {
                rec.CrewEndStates[crew[i]] = KerbalsModule.InferCrewEndState(
                    crew[i], terminal, endCrewSet);
            }

            return rec;
        }

        /// <summary>The walk's clock before the flights: their crew is at home and booked, the
        /// only time a stand-in is given (design 9.4.1).</summary>
        private static void BeforeTheLaunch(params Recording[] flights)
        {
            foreach (Recording rec in flights)
                rec.ExplicitStartUT = 1000;
            KerbalsModule.LiveClockUTProviderForTesting = () => 500;
        }

        // ── Reservation basics ──

        [Fact]
        public void Recalculate_SingleRecording_ReservesAllCrew()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb", "Bill" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"));
            Assert.False(kerbals.IsKerbalAvailableForTesting("Bill"));
            Assert.True(kerbals.IsKerbalAvailableForTesting("Val")); // not in recording
        }

        [Fact]
        public void Recalculate_RecoveredCrew_TemporaryReservation()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Equal(2000.0, kerbals.Reservations["Jeb"].ReservedUntilUT);
            Assert.False(kerbals.Reservations["Jeb"].IsPermanent);
        }

        [Fact]
        public void Recalculate_DeadCrew_PermanentReservation()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);
            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Jeb"].ReservedUntilUT);
        }

        [Fact]
        public void Recalculate_MultipleRecordings_MaxEndUT()
        {
            var recA = MakeRecording("Ship A", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            var recB = MakeRecording("Ship B", new[] { "Jeb" },
                TerminalState.Recovered, 3000);
            RecordingStore.AddRecordingWithTreeForTesting(recA);
            RecordingStore.AddRecordingWithTreeForTesting(recB);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Equal(3000.0, kerbals.Reservations["Jeb"].ReservedUntilUT);
        }

        [Fact]
        public void Recalculate_AboardCrew_OpenEndedReservation()
        {
            // Aboard = crew still on vessel (e.g. landed on remote body)
            // Should be open-ended (infinity) but NOT permanent
            var rec = MakeRecording("Lander", new[] { "Jeb" },
                TerminalState.Landed, 5000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Jeb"].ReservedUntilUT);
            Assert.False(kerbals.Reservations["Jeb"].IsPermanent); // temporary, not dead
        }

        [Fact]
        public void Recalculate_OrbitingCrew_OpenEndedReservation()
        {
            // Orbiting = crew still aboard, intact terminal state
            var rec = MakeRecording("Orbiter", new[] { "Jeb" },
                TerminalState.Orbiting, 8000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Jeb"].ReservedUntilUT);
            Assert.False(kerbals.Reservations["Jeb"].IsPermanent);
        }

        [Fact]
        public void Recalculate_NoCrewRecording_NoReservations()
        {
            // Probe with no crew should not create any reservations
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("name", "probeCoreCube");
            var rec = new Recording
            {
                VesselName = "Probe",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = 0,
                ExplicitEndUT = 1000
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Empty(kerbals.Reservations);
        }

        [Fact]
        public void Recalculate_LoopRecording_ReservesCrewLikeANonLoopedOne()
        {
            // LOOP-RECORDING-CREW-NEVER-RESERVED: the Loop toggle is visual only (design
            // 12.7), so a looped recording's crew are held for its real first run.
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            rec.LoopPlayback = true;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"));
            Assert.Equal(2000.0, kerbals.Reservations["Jeb"].ReservedUntilUT);
        }

        [Fact]
        public void Recalculate_DisabledChain_StillReservesCrew()
        {
            // Bug #433: disabling a chain's playback visual must not release its crew
            // back to the roster. Reservations follow the committed ledger, not the
            // visibility toggle.
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            rec.ChainId = "test-chain";
            rec.ChainIndex = 0;
            rec.PlaybackEnabled = false;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"));
        }

        [Fact]
        public void Recalculate_NullCrewEndStates_DefaultsToAboard()
        {
            // If CrewEndStates is not populated (legacy recording), default to Aboard
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            part.AddValue("crew", "Jeb");
            var rec = new Recording
            {
                VesselName = "Legacy Ship",
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                ExplicitStartUT = 0,
                ExplicitEndUT = 5000,
                CrewEndStates = null // no end states populated
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Should default to Aboard -> open-ended
            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Jeb"].ReservedUntilUT);
            Assert.False(kerbals.Reservations["Jeb"].IsPermanent);
        }

        [Fact]
        public void Recalculate_StandInDiesBeforeOwnersCommittedFlight_OwnerStaysAlive()
        {
            // R1 (2026-11-01 lane run): a rewind to before Jeb's committed flight seats his
            // stand-in; the stand-in crashes. Design section 9.11: the stand-in is the one
            // who died, the owner keeps his committed flight and his slot.
            CrewReservationManager.SetReplacement("Jeb", "Leia");
            try
            {
                var owners = MakeRecording("Ship A", new[] { "Jeb" }, TerminalState.Recovered, 300);
                owners.RecordingId = "rec-owner-flight";
                owners.ExplicitStartUT = 200;
                var crash = MakeRecording("Ship B", new[] { "Leia" }, TerminalState.Destroyed, 50);
                crash.RecordingId = "rec-standin-crash";
                // As PopulateCrewEndStates keys them: the stand-in reverse-mapped to the owner.
                crash.CrewEndStates = new Dictionary<string, KerbalEndState>
                {
                    { "Jeb", KerbalEndState.Dead },
                };

                RecordingStore.AddRecordingWithTreeForTesting(owners);
                RecordingStore.AddRecordingWithTreeForTesting(crash);

                var actions = new List<GameAction>();
                actions.AddRange(LedgerOrchestrator.BuildKerbalAssignmentActions(
                    crash, crash.RecordingId, 0, 50));
                actions.AddRange(LedgerOrchestrator.BuildKerbalAssignmentActions(
                    owners, owners.RecordingId, 200, 300));

                Assert.Equal("Leia", actions[0].KerbalName);
                Assert.Equal(KerbalEndState.Dead, actions[0].KerbalEndStateField);
                Assert.Equal("Jeb", actions[1].KerbalName);

                var module = new KerbalsModule();
                module.PrePass(actions);
                for (int i = 0; i < actions.Count; i++)
                    module.ProcessAction(actions[i]);
                module.PostWalk();

                Assert.False(module.Reservations["Jeb"].IsPermanent);
                Assert.Equal(300, module.Reservations["Jeb"].ReservedUntilUT);
                Assert.True(module.Reservations["Leia"].IsPermanent);
            }
            finally
            {
                CrewReservationManager.ResetReplacementsForTesting();
            }
        }

        // ── Merge behavior: permanent wins over temporary ──

        [Fact]
        public void Recalculate_MixedDeadAndRecovered_PermanentWins()
        {
            // Recording A: recovered at UT 2000
            var recA = MakeRecording("Ship A", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            // Recording B: destroyed
            var recB = MakeRecording("Ship B", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(recA);
            RecordingStore.AddRecordingWithTreeForTesting(recB);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);
            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Jeb"].ReservedUntilUT);
        }

        // ── Chain building ──

        [Fact]
        public void Recalculate_TemporaryReservation_CreatesSlot()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            BeforeTheLaunch(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            Assert.Equal("Jeb", kerbals.Slots["Jeb"].OwnerName);
        }

        [Fact]
        public void Recalculate_TemporaryReservation_ChainHasNullPlaceholder()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            BeforeTheLaunch(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Chain should have a null placeholder at depth 0 (pending generation)
            Assert.Single(kerbals.Slots["Jeb"].Chain);
            Assert.Null(kerbals.Slots["Jeb"].Chain[0]);
        }

        [Fact]
        public void Recalculate_PermanentReservation_NoNewSlotChain()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);
            // No chain generated for permanently gone owner
            // Slot may exist from prior state, but no new chain entries
            if (kerbals.Slots.ContainsKey("Jeb"))
                Assert.True(kerbals.Slots["Jeb"].OwnerPermanentlyGone);
        }

        [Fact]
        public void Recalculate_PermanentReservation_WithExistingChain_HasNoActiveStandIn()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.True(kerbals.Slots["Jeb"].OwnerPermanentlyGone);
            Assert.Null(kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void Recalculate_RemovedPermanentReservation_ClearsOwnerPermanentlyGone()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            slotNode.AddValue("permanentlyGone", "True");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.False(kerbals.Slots["Jeb"].OwnerPermanentlyGone);
            Assert.Equal("Jeb", kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void Recalculate_ExistingChainEntry_Reused()
        {
            // Pre-populate a slot with an existing stand-in name
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // Now recalculate with Jeb reserved
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // Existing chain entry "Hanley" should be preserved
            Assert.Equal("Hanley", kerbals.Slots["Jeb"].Chain[0]);
        }

        [Fact]
        public void Recalculate_ChainStandInAlsoReserved_ExtendsChain()
        {
            // Pre-populate: Jeb -> Hanley at depth 0
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // Both Jeb and Hanley are reserved in different recordings
            var recA = MakeRecording("Ship A", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            var recB = MakeRecording("Ship B", new[] { "Hanley" },
                TerminalState.Recovered, 3000);
            RecordingStore.AddRecordingWithTreeForTesting(recA);
            RecordingStore.AddRecordingWithTreeForTesting(recB);
            BeforeTheLaunch(recA, recB);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // Chain should extend: Hanley at depth 0, null placeholder at depth 1
            Assert.True(kerbals.Slots["Jeb"].Chain.Count >= 2);
            Assert.Equal("Hanley", kerbals.Slots["Jeb"].Chain[0]);
            Assert.Null(kerbals.Slots["Jeb"].Chain[1]); // pending generation
        }

        // ── Query methods ──

        [Fact]
        public void FindActiveStandInOwner_OnlyTheActiveOccupantOfAnotherKerbalsSlot()
        {
            // Jeb -> Hanley (active, Jeb is reserved) -> Kirrim (displaced).
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotNode = parent.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            slotNode.AddNode("CHAIN_ENTRY").AddValue("name", "Hanley");
            slotNode.AddNode("CHAIN_ENTRY").AddValue("name", "Kirrim");
            module.LoadSlots(parent);
            RecordingStore.AddRecordingWithTreeForTesting(MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000));

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Equal("Jeb", kerbals.FindActiveStandInOwner("Hanley"));
            Assert.Null(kerbals.FindActiveStandInOwner("Kirrim"));
            Assert.Null(kerbals.FindActiveStandInOwner("Jeb"));
            Assert.Null(kerbals.FindActiveStandInOwner("Bob"));
            Assert.Null(kerbals.FindActiveStandInOwner(null));
        }

        // catches: the dismissal refusal not passing the live stand-in owner through, and a
        // displaced chain member being told he stands in for someone.
        [Fact]
        public void DismissalRefusal_ActiveStandInNamesTheOwner_DisplacedMemberDoesNot()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotNode = parent.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            slotNode.AddNode("CHAIN_ENTRY").AddValue("name", "Hanley");
            slotNode.AddNode("CHAIN_ENTRY").AddValue("name", "Kirrim");
            module.LoadSlots(parent);
            RecordingStore.AddRecordingWithTreeForTesting(MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000));

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // The owner's hold end is named in the date form every refusal uses.
            string until = " until " + ReservationExplanation.DefaultDateFormatter(
                kerbals.Reservations["Jeb"].ReservedUntilUT) + ".";
            Assert.Equal("Standing in for Jeb, reserved by timeline" + until,
                Parsek.Patches.KerbalDismissalPatch.DescribeDismissalRefusal(kerbals, "Hanley"));
            Assert.True(kerbals.ShouldBlockDismissal("Kirrim"));
            // A displaced chain member names the owner whose chain lists him.
            Assert.Equal("Kept as a stand-in for Jeb, reserved by timeline" + until,
                Parsek.Patches.KerbalDismissalPatch.DescribeDismissalRefusal(kerbals, "Kirrim"));
            Assert.Null(Parsek.Patches.KerbalDismissalPatch.DescribeDismissalRefusal(kerbals, "Bob"));
        }

        [Fact]
        public void FindActiveStandInOwner_OwnerFreeAgain_NoOneStandsIn()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotNode = parent.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            slotNode.AddNode("CHAIN_ENTRY").AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Equal("Jeb", kerbals.GetActiveOccupant("Jeb"));
            Assert.Null(kerbals.FindActiveStandInOwner("Hanley"));
        }

        [Fact]
        public void GetActiveOccupant_OwnerFree_ReturnsOwner()
        {
            var kerbals = new KerbalsModule();
            Assert.Equal("Jeb", kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void GetActiveOccupant_OwnerReserved_ReturnsChainStandIn()
        {
            // Pre-populate slot with stand-in
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // Reserve Jeb but not Hanley
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Equal("Hanley", kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void GetActiveOccupant_FirstFreeStandInReclaimsFromDeeperFreeStandIn()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Equal("Hanley", kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void GetActiveOccupant_AllReserved_ReturnsNull()
        {
            // Pre-populate slot with stand-in
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // Reserve both Jeb and Hanley
            var recA = MakeRecording("Ship A", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            var recB = MakeRecording("Ship B", new[] { "Hanley" },
                TerminalState.Recovered, 3000);
            RecordingStore.AddRecordingWithTreeForTesting(recA);
            RecordingStore.AddRecordingWithTreeForTesting(recB);
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // Both owner and stand-in reserved -> returns null (pending generation)
            Assert.Null(kerbals.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void GetReservationKind_UnmanagedKerbal_ReturnsNotManaged()
        {
            var kerbals = new KerbalsModule();

            Assert.Equal(KerbalReservationKind.NotManaged, kerbals.GetReservationKind("Val"));
            Assert.Equal(KerbalReservationKind.NotManaged, kerbals.GetReservationKind(null));
            Assert.Equal(KerbalReservationKind.NotManaged, kerbals.GetReservationKind(""));
        }

        [Fact]
        public void GetReservationKind_ReservedOwner_ReturnsReservedActive()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.Equal(KerbalReservationKind.ReservedActive, kerbals.GetReservationKind("Jeb"));
        }

        [Fact]
        public void GetReservationKind_ActiveStandIn_ReturnsNotManaged()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Equal("Hanley", kerbals.GetActiveOccupant("Jeb"));
            Assert.True(kerbals.IsManaged("Hanley"));
            Assert.Equal(KerbalReservationKind.NotManaged, kerbals.GetReservationKind("Hanley"));
        }

        [Fact]
        public void GetReservationKind_AllReservedPrefix_ReturnsReservedActive()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var recA = MakeRecording("Ship A", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            var recB = MakeRecording("Ship B", new[] { "Hanley" },
                TerminalState.Recovered, 3000);
            RecordingStore.AddRecordingWithTreeForTesting(recA);
            RecordingStore.AddRecordingWithTreeForTesting(recB);
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Null(kerbals.GetActiveOccupant("Jeb"));
            Assert.Equal(KerbalReservationKind.ReservedActive, kerbals.GetReservationKind("Jeb"));
            Assert.Equal(KerbalReservationKind.ReservedActive, kerbals.GetReservationKind("Hanley"));
        }

        [Fact]
        public void GetReservationKind_PermanentReservationNoActiveStandIn_ReturnsReservedActiveForOwner()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.Null(kerbals.GetActiveOccupant("Jeb"));
            Assert.Equal(KerbalReservationKind.ReservedActive, kerbals.GetReservationKind("Jeb"));
            Assert.Equal(KerbalReservationKind.NotManaged, kerbals.GetReservationKind("Hanley"));
        }

        [Fact]
        public void GetReservationKind_DisplacedUsedStandIn_ReturnsReservedRetired()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            rec.RecordingId = "rec-jeb";
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var action = new GameAction
            {
                UT = 0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = "rec-jeb",
                KerbalName = "Jeb",
                KerbalEndStateField = KerbalEndState.Recovered,
                StartUT = 0,
                EndUT = 1000,
                Sequence = 1
            };

            module.PrePass(new List<GameAction> { action });
            module.ProcessAction(action);

            var allRecordingCrewField = typeof(KerbalsModule).GetField(
                "allRecordingCrew", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(allRecordingCrewField);
            allRecordingCrewField.SetValue(module, new HashSet<string> { "Kirrim" });

            module.PostWalk();

            Assert.Contains("Kirrim", module.RetiredKerbals);
            Assert.Equal(KerbalReservationKind.ReservedRetired, module.GetReservationKind("Kirrim"));
            Assert.Equal(KerbalReservationKind.NotManaged, module.GetReservationKind("Hanley"));
        }

        [Fact]
        public void IsManaged_ReservedKerbal_ReturnsTrue()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsManaged("Jeb"));
        }

        [Fact]
        public void IsManaged_UnmanagedKerbal_ReturnsFalse()
        {
            var kerbals = new KerbalsModule();
            Assert.False(kerbals.IsManaged("Val"));
        }

        [Fact]
        public void IsManaged_StandInKerbal_ReturnsTrue()
        {
            // Pre-populate slot with stand-in
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            kerbals.LoadSlots(parent);

            Assert.True(kerbals.IsManaged("Hanley"));
        }

        [Fact]
        public void IsKerbalInAnyRecording_Present_ReturnsTrue()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore(); // builds the allRecordingCrew HashSet

            Assert.True(kerbals.IsKerbalInAnyRecording("Jeb"));
        }

        [Fact]
        public void IsKerbalInAnyRecording_Absent_ReturnsFalse()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.False(kerbals.IsKerbalInAnyRecording("Val"));
        }

        [Fact]
        public void IsKerbalInAnyRecording_IncludesLoopRecordings()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            rec.LoopPlayback = true;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsKerbalInAnyRecording("Jeb"));
        }

        [Fact]
        public void FindTraitForKerbal_NoRoster_ReturnsPilot()
        {
            // In test environment, HighLogic is not available — should fall back to "Pilot"
            Assert.Equal("Pilot", KerbalsModule.FindTraitForKerbal("Jeb"));
        }

        [Fact]
        public void FindTraitForKerbal_FallsBackToLatestBaselineTrait()
        {
            var baseline = new GameStateBaseline();
            baseline.crewEntries.Add(new GameStateBaseline.CrewEntry
            {
                name = "Tourist Kerman",
                trait = "Tourist"
            });
            GameStateStore.AddBaseline(baseline);

            Assert.Equal("Tourist", KerbalsModule.FindTraitForKerbal("Tourist Kerman"));
        }

        // catches GC-12: a tourist row dropped by the walk (a tourist after a rewind can ride
        // two vessels), or held with a slot (the stand-in is a free hired kerbal).
        [Fact]
        public void ProcessAction_TouristKerbalAssignment_HeldWithoutSlotOrStandIn()
        {
            var module = new KerbalsModule();
            var rec = MakeRecording("Tour Bus", new[] { "Tourist Kerman" },
                TerminalState.Recovered, 1000);
            rec.RecordingId = "rec-tourist-action";
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var action = new GameAction
            {
                UT = 0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = "rec-tourist-action",
                KerbalName = "Tourist Kerman",
                KerbalRole = "Tourist",
                KerbalEndStateField = KerbalEndState.Recovered,
                StartUT = 0,
                EndUT = 1000,
                Sequence = 1
            };

            module.PrePass(new List<GameAction> { action });
            module.ProcessAction(action);
            module.PostWalk();

            Assert.True(module.Reservations.ContainsKey("Tourist Kerman"));
            Assert.True(module.Reservations["Tourist Kerman"].IsTouristPassenger);
            Assert.Equal(1000.0, module.Reservations["Tourist Kerman"].ReservedUntilUT);
            Assert.True(module.IsReservedNow("Tourist Kerman"));
            Assert.True(module.IsTouristPassenger("Tourist Kerman"));
            Assert.Empty(module.Slots);
            Assert.Null(module.GetActiveOccupant("Tourist Kerman"));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Tourist hold: 'Tourist Kerman'")
                && l.Contains("no slot or stand-in"));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("PostWalk summary:") && l.Contains("touristHolds=1"));
        }

        // catches GC-12 end to end on the production shape: the baseline the capture writes
        // for a Tourist-type roster kerbal makes his row Tourist, and the walk holds him
        // with no slot while his crewmate gets the ordinary slot.
        [Fact]
        public void Recalculate_TouristFromCapturedBaseline_HeldNoSlot_CrewmateGetsSlot()
        {
            var baseline = new GameStateBaseline();
            GameStateBaseline.CrewEntry entry;
            Assert.True(GameStateBaseline.TryBuildCrewEntry(
                "Tourist Kerman", "Assigned", "", ProtoCrewMember.KerbalType.Tourist, out entry));
            baseline.crewEntries.Add(entry);
            GameStateStore.AddBaseline(baseline);

            var rec = MakeRecording("Tour Bus", new[] { "Jeb", "Tourist Kerman" },
                TerminalState.Orbiting, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            BeforeTheLaunch(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsReservedNow("Jeb"));
            Assert.True(kerbals.IsReservedNow("Tourist Kerman"));
            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            Assert.False(kerbals.Slots.ContainsKey("Tourist Kerman"));
            Assert.True(kerbals.IsTouristPassenger("Tourist Kerman"));
            Assert.False(kerbals.IsTouristPassenger("Jeb"));
        }

        [Theory]
        [InlineData("Tourist", true, true)]
        [InlineData("Tourist", false, false)]
        [InlineData("tourist", false, false)]
        [InlineData("Pilot", true, true)]
        [InlineData("Pilot", false, true)]
        [InlineData(null, false, true)]
        public void RoleHoldsKerbal_BothTouristPolicies(string role, bool touristsHeld, bool expected)
        {
            Assert.Equal(expected, KerbalsModule.RoleHoldsKerbal(role, touristsHeld));
        }

        [Fact]
        public void TouristHoldPolicy_ShipsHeld()
        {
            Assert.True(KerbalsModule.TouristsHeldByCommittedFlights);
            Assert.True(KerbalsModule.RoleHoldsKerbal("Tourist"));
        }

        // ── Retired stand-ins ──

        [Fact]
        public void ComputeRetiredSet_DisplacedUsedStandIn_IsRetired()
        {
            // Scenario: Jeb was reserved, Hanley was hired as stand-in and used in a recording.
            // Now Jeb is free (no longer in any recording). Hanley is displaced -> retired.

            // 1. Pre-populate slot: Jeb -> [Hanley]
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // 2. Only Hanley appears in a recording (the recording where Hanley was the stand-in)
            var rec = MakeRecording("Hanley's Ship", new[] { "Hanley" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            // 3. Recalculate: Jeb is NOT reserved (not in any recording), Hanley IS reserved
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // Hanley is reserved (in a recording), not displaced
            Assert.DoesNotContain("Hanley", kerbals.RetiredKerbals);
        }

        [Fact]
        public void ComputeRetiredSet_StandInNotUsed_NotRetired()
        {
            // Stand-in exists in chain but never appeared in a recording -> not retired
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var entry = slotNode.AddNode("CHAIN_ENTRY");
            entry.AddValue("name", "Hanley");
            module.LoadSlots(parent);

            // No recordings at all -> neither Jeb nor Hanley are reserved
            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            Assert.DoesNotContain("Hanley", kerbals.RetiredKerbals);
        }

        [Fact]
        public void ComputeRetiredSet_FreeIntermediateDisplacesUsedDeeperStandIn()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            rec.RecordingId = "rec-jeb";
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = 0,
                    Type = GameActionType.KerbalAssignment,
                    RecordingId = "rec-jeb",
                    KerbalName = "Jeb",
                    KerbalEndStateField = KerbalEndState.Recovered,
                    StartUT = 0,
                    EndUT = 1000,
                    Sequence = 1
                }
            };

            module.PrePass(actions);
            module.ProcessAction(actions[0]);

            var allRecordingCrewField = typeof(KerbalsModule).GetField(
                "allRecordingCrew", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(allRecordingCrewField);
            allRecordingCrewField.SetValue(module, new HashSet<string> { "Kirrim" });

            module.PostWalk();

            Assert.Contains("Kirrim", module.RetiredKerbals);
            Assert.DoesNotContain("Hanley", module.RetiredKerbals);
            Assert.Equal("Hanley", module.GetActiveOccupant("Jeb"));
        }

        [Fact]
        public void ApplyToRoster_DisplacedUnusedStandIn_IsNotRecreated()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            rec.RecordingId = "rec-jeb";
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            // Neither stand-in is on the roster, so every chain entry ApplyToRoster
            // decides to ensure reaches TryRecreateStandIn: the active occupant Hanley
            // must be asked for, the displaced never-flown Kirrim must not.
            var roster = new TombstoneCleanupFakeRoster();
            kerbals.ApplyToRoster(roster);

            Assert.Contains("Hanley", roster.RecreateRequests);
            Assert.DoesNotContain("Kirrim", roster.RecreateRequests);
        }

        [Fact]
        public void ApplyToRoster_DisplacedRetiredStandIn_AlreadyGone_IsNotRecreated()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);

            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            rec.RecordingId = "rec-jeb";
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateModule(module);

            var allRecordingCrewField = typeof(KerbalsModule).GetField(
                "allRecordingCrew", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(allRecordingCrewField);
            allRecordingCrewField.SetValue(kerbals, new HashSet<string> { "Kirrim" });

            // Kirrim is displaced and flew in a recording (retired), but the roster no longer
            // has him: already gone stays gone (owner ruling 2026-12-22, which replaces the
            // recreate this test pinned before).
            var roster = new TombstoneCleanupFakeRoster();
            kerbals.ApplyToRoster(roster);

            Assert.DoesNotContain("Kirrim", roster.RecreateRequests);
            Assert.Contains("Hanley", roster.RecreateRequests);
        }

        [Fact]
        public void Recalculate_RepairedStandInRecording_StillRetiresHistoricalStandIn()
        {
            var module = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            var first = slotNode.AddNode("CHAIN_ENTRY");
            first.AddValue("name", "Hanley");
            var second = slotNode.AddNode("CHAIN_ENTRY");
            second.AddValue("name", "Kirrim");
            module.LoadSlots(parent);
            LedgerOrchestrator.SetKerbalsForTesting(module);

            var ownerRec = MakeRecording("Owner Flight", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            ownerRec.RecordingId = "rec-owner";
            RecordingStore.AddRecordingWithTreeForTesting(ownerRec);

            var standInSnapshot = new ConfigNode("VESSEL");
            var standInPart = standInSnapshot.AddNode("PART");
            standInPart.AddValue("crew", "Kirrim");
            var standInRec = new Recording
            {
                RecordingId = "rec-standin",
                VesselName = "Stand-In Flight",
                GhostVisualSnapshot = standInSnapshot,
                ExplicitStartUT = 0,
                ExplicitEndUT = 500,
                CrewEndStates = new Dictionary<string, KerbalEndState>
                {
                    { "Jeb", KerbalEndState.Recovered }
                }
            };
            RecordingStore.AddRecordingWithTreeForTesting(standInRec);

            var actions = new List<GameAction>();
            actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions("rec-owner", 0.0, 1000.0));
            actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions("rec-standin", 0.0, 500.0));

            module.Reset();
            // Past the stand-in's own flight, which holds him (design 9.3), inside the owner's.
            module.PrePass(actions, 600.0);
            for (int i = 0; i < actions.Count; i++)
                module.ProcessAction(actions[i]);
            module.PostWalk();

            Assert.Contains("Kirrim", module.RetiredKerbals);
            Assert.DoesNotContain("Hanley", module.RetiredKerbals);
            Assert.Equal("Hanley", module.GetActiveOccupant("Jeb"));
        }

        // ── Serialization ──

        [Fact]
        public void SaveSlots_LoadSlots_RoundTrip()
        {
            // Load initial data
            var kerbals = new KerbalsModule();
            var loadParent = new ConfigNode("TEST");
            var slotsNode = loadParent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            slotNode.AddValue("permanentlyGone", "True");
            var e1 = slotNode.AddNode("CHAIN_ENTRY");
            e1.AddValue("name", "Hanley");
            var e2 = slotNode.AddNode("CHAIN_ENTRY");
            e2.AddValue("name", "Kirrim");

            kerbals.LoadSlots(loadParent);

            // Verify loaded
            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            Assert.Equal("Pilot", kerbals.Slots["Jeb"].OwnerTrait);
            Assert.True(kerbals.Slots["Jeb"].OwnerPermanentlyGone);
            Assert.Equal(2, kerbals.Slots["Jeb"].Chain.Count);
            Assert.Equal("Hanley", kerbals.Slots["Jeb"].Chain[0]);
            Assert.Equal("Kirrim", kerbals.Slots["Jeb"].Chain[1]);

            // Save to new parent
            var saveParent = new ConfigNode("TEST2");
            kerbals.SaveSlots(saveParent);

            // Reset and reload
            kerbals.ResetForTesting();
            kerbals.LoadSlots(saveParent);

            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            Assert.Equal("Pilot", kerbals.Slots["Jeb"].OwnerTrait);
            Assert.True(kerbals.Slots["Jeb"].OwnerPermanentlyGone);
            Assert.Equal(2, kerbals.Slots["Jeb"].Chain.Count);
            Assert.Equal("Hanley", kerbals.Slots["Jeb"].Chain[0]);
            Assert.Equal("Kirrim", kerbals.Slots["Jeb"].Chain[1]);
        }

        [Fact]
        public void LoadSlots_EmptyParent_ClearsSlots()
        {
            // Pre-populate some slots
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            kerbals.LoadSlots(parent);
            Assert.True(kerbals.Slots.ContainsKey("Jeb"));

            // Load from empty parent -> should clear
            var emptyParent = new ConfigNode("EMPTY");
            kerbals.LoadSlots(emptyParent);
            Assert.Empty(kerbals.Slots);
        }

        [Fact]
        public void Migration_OldCrewReplacements_LoadsAsChainDepth0()
        {
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var crNode = parent.AddNode("CREW_REPLACEMENTS");
            var entry = crNode.AddNode("ENTRY");
            entry.AddValue("original", "Jeb");
            entry.AddValue("replacement", "Hanley");

            kerbals.LoadSlots(parent);

            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            Assert.Single(kerbals.Slots["Jeb"].Chain);
            Assert.Equal("Hanley", kerbals.Slots["Jeb"].Chain[0]);
            Assert.Equal("Pilot", kerbals.Slots["Jeb"].OwnerTrait); // default
        }

        [Fact]
        public void Migration_PreferNewFormat_OverLegacy()
        {
            // Both KERBAL_SLOTS and CREW_REPLACEMENTS exist -> new format wins
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");

            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Engineer");
            var chainEntry = slotNode.AddNode("CHAIN_ENTRY");
            chainEntry.AddValue("name", "NewStandIn");

            var crNode = parent.AddNode("CREW_REPLACEMENTS");
            var legacyEntry = crNode.AddNode("ENTRY");
            legacyEntry.AddValue("original", "Jeb");
            legacyEntry.AddValue("replacement", "OldStandIn");

            kerbals.LoadSlots(parent);

            // New format should be used
            Assert.Equal("Engineer", kerbals.Slots["Jeb"].OwnerTrait);
            Assert.Single(kerbals.Slots["Jeb"].Chain);
            Assert.Equal("NewStandIn", kerbals.Slots["Jeb"].Chain[0]);
        }

        [Fact]
        public void SaveSlots_NoSlots_DoesNotCreateNode()
        {
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            kerbals.SaveSlots(parent);

            Assert.Null(parent.GetNode("KERBAL_SLOTS"));
        }

        // ── Log assertions ──

        [Fact]
        public void Recalculate_LogsReservationCount()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb", "Bill" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            KerbalsTestHelper.RecalculateFromStore();

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("reservations=2"));
        }

        [Fact]
        public void Recalculate_LogsSlotCount()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            BeforeTheLaunch(rec);

            KerbalsTestHelper.RecalculateFromStore();

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("slots=1"));
        }

        [Fact]
        public void IsKerbalAvailable_LogsReservedStatus()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            kerbals.IsKerbalAvailableForTesting("Jeb");

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("'Jeb'") && l.Contains("RESERVED"));
        }

        [Fact]
        public void IsKerbalAvailable_LogsAvailableStatus()
        {
            var kerbals = new KerbalsModule();
            kerbals.IsKerbalAvailableForTesting("Val");

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("'Val'") && l.Contains("available"));
        }

        [Fact]
        public void LoadSlots_LogsMigrationCount()
        {
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var crNode = parent.AddNode("CREW_REPLACEMENTS");
            var entry = crNode.AddNode("ENTRY");
            entry.AddValue("original", "Jeb");
            entry.AddValue("replacement", "Hanley");

            kerbals.LoadSlots(parent);

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("Migrated") && l.Contains("1 slot"));
        }

        [Fact]
        public void SaveSlots_LogsSaveCount()
        {
            // Load a slot first
            var kerbals = new KerbalsModule();
            var parent = new ConfigNode("TEST");
            var slotsNode = parent.AddNode("KERBAL_SLOTS");
            var slotNode = slotsNode.AddNode("SLOT");
            slotNode.AddValue("owner", "Jeb");
            slotNode.AddValue("trait", "Pilot");
            kerbals.LoadSlots(parent);

            logLines.Clear();
            var saveParent = new ConfigNode("SAVE");
            kerbals.SaveSlots(saveParent);

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("Saved 1 kerbal slot"));
        }

        // ── MIA Respawn Override ──
        // KSP has a built-in MIA respawn mechanic that transitions Dead kerbals
        // to Available after a delay. Parsek overrides this: ApplyToRoster sets
        // every reserved kerbal to Assigned, so even if KSP respawns a Dead
        // kerbal, the next RecalculateAndApply resets them to reserved state.
        // The tests below verify the reservation logic that underpins this override.

        [Fact]
        public void MiaRespawnOverride_DeadKerbal_StaysReservedAcrossRecalculations()
        {
            // A kerbal who died in a recording must remain permanently reserved.
            // Even if KSP's MIA respawn changes their rosterStatus to Available
            // between recalculation calls, Recalculate() re-derives the reservation
            // as permanent (Dead -> IsPermanent=true), and ApplyToRoster would
            // set them back to Assigned on the KSP roster.
            var rec = MakeRecording("Doomed Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            // First recalculation
            var kerbals = KerbalsTestHelper.RecalculateFromStore();
            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);
            Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"));

            // Simulate passage of time / KSP MIA respawn by recalculating again.
            // The reservation should still be permanent and active.
            kerbals = KerbalsTestHelper.RecalculateModule(kerbals);
            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);
            Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"));

            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("'Jeb'") && l.Contains("RESERVED"));
        }

        [Fact]
        public void MiaRespawnOverride_RecoveredKerbal_StaysReservedUntilEndUT()
        {
            // A recovered kerbal stays reserved until their recording's EndUT.
            // KSP cannot override this because ApplyToRoster sets Assigned status.
            var rec = MakeRecording("Safe Ship", new[] { "Val" },
                TerminalState.Recovered, 5000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.False(kerbals.Reservations["Val"].IsPermanent);
            Assert.Equal(5000.0, kerbals.Reservations["Val"].ReservedUntilUT);
            Assert.False(kerbals.IsKerbalAvailableForTesting("Val"));
        }

        [Fact]
        public void MiaRespawnOverride_NonReservedKerbal_NotAffected()
        {
            // Kerbals not in any recording must NOT be affected by the MIA override.
            // ApplyToRoster only iterates reservations dict — non-reserved kerbals
            // are never touched.
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Jeb is reserved (dead), but Val/Bill/Bob are not in any recording
            Assert.True(kerbals.IsKerbalAvailableForTesting("Val"));
            Assert.True(kerbals.IsKerbalAvailableForTesting("Bill"));
            Assert.True(kerbals.IsKerbalAvailableForTesting("Bob"));

            // Second recalculation should not introduce spurious reservations
            kerbals = KerbalsTestHelper.RecalculateModule(kerbals);
            Assert.True(kerbals.IsKerbalAvailableForTesting("Val"));
            Assert.True(kerbals.IsKerbalAvailableForTesting("Bill"));
            Assert.True(kerbals.IsKerbalAvailableForTesting("Bob"));
        }

        [Fact]
        public void MiaRespawnOverride_DeadKerbal_SurvivesMultipleRecalculations()
        {
            // Simulate KSP repeatedly respawning a dead kerbal by running
            // Recalculate many times. The reservation must remain permanent
            // every time — ApplyToRoster would reset rosterStatus to Assigned
            // on each cycle, preventing KSP's MIA respawn from taking effect.
            var rec = MakeRecording("Doomed", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = new KerbalsModule();
            for (int i = 0; i < 5; i++)
            {
                kerbals = KerbalsTestHelper.RecalculateModule(kerbals);
                Assert.True(kerbals.Reservations.ContainsKey("Jeb"),
                    $"Jeb should be reserved on recalculation {i}");
                Assert.True(kerbals.Reservations["Jeb"].IsPermanent,
                    $"Jeb should be permanently reserved on recalculation {i}");
                Assert.False(kerbals.IsKerbalAvailableForTesting("Jeb"),
                    $"Jeb should not be available on recalculation {i}");
            }
        }

        [Fact]
        public void MiaRespawnOverride_MixedCrew_OnlyReservedAffected()
        {
            // When a recording has multiple crew and some die while others are
            // recovered, only the dead ones get permanent reservation. All crew
            // in the recording are reserved, but non-recording kerbals are free.
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            part.AddValue("crew", "Jeb");
            part.AddValue("crew", "Val");

            // End snapshot only has Val (Jeb EVA'd and is presumed dead for Landed)
            var endSnapshot = new ConfigNode("VESSEL");
            var endPart = endSnapshot.AddNode("PART");
            endPart.AddValue("crew", "Val");

            var rec = new Recording
            {
                VesselName = "Mixed",
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                ExplicitStartUT = 0,
                ExplicitEndUT = 2000,
            };

            // Manually set end states: Jeb=Dead (not in end snapshot), Val=Aboard
            rec.CrewEndStates = new Dictionary<string, KerbalEndState>
            {
                { "Jeb", KerbalEndState.Dead },
                { "Val", KerbalEndState.Aboard }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Jeb: permanent reservation (dead)
            Assert.True(kerbals.Reservations["Jeb"].IsPermanent);

            // Val: open-ended but not permanent (aboard)
            Assert.False(kerbals.Reservations["Val"].IsPermanent);
            Assert.Equal(double.PositiveInfinity, kerbals.Reservations["Val"].ReservedUntilUT);

            // Bill: not in any recording, completely free
            Assert.True(kerbals.IsKerbalAvailableForTesting("Bill"));
            Assert.False(kerbals.Reservations.ContainsKey("Bill"));
        }

        // ── Tombstoned roster cleanup ──

        [Fact]
        public void ApplyToRoster_TombstonedAvailableRosterKerbal_Removed()
        {
            var module = new KerbalsModule();
            var roster = new TombstoneCleanupFakeRoster();
            roster.Add("Rescuee Kerman", ProtoCrewMember.RosterStatus.Available);

            module.QueueTombstonedRosterKerbal("Rescuee Kerman");
            module.ApplyToRoster(roster);

            Assert.False(roster.Contains("Rescuee Kerman"));
            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]")
                && l.Contains("Tombstoned roster cleanup:")
                && l.Contains("removed=1"));
        }

        [Fact]
        public void ApplyToRoster_TombstonedRosterKerbalStillCreatedByELS_Preserved()
        {
            var module = new KerbalsModule();
            var roster = new TombstoneCleanupFakeRoster();
            roster.Add("Rescuee Kerman", ProtoCrewMember.RosterStatus.Available);

            module.QueueTombstonedRosterKerbal("Rescuee Kerman");
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.KerbalRescue,
                KerbalName = "Rescuee Kerman",
                RecordingId = "rec_surviving",
            });
            module.ApplyToRoster(roster);

            Assert.True(roster.Contains("Rescuee Kerman"));
            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]")
                && l.Contains("Tombstoned roster cleanup:")
                && l.Contains("preserved=1"));
        }

        [Fact]
        public void ApplyToRoster_TombstonedAvailableKerbalOnLiveVessel_SkippedLive()
        {
            // Available status alone is not enough to delete a roster entry: a kerbal
            // seated on a loaded non-ghost vessel is a live seat name, and removing them
            // would strip crew out from under the running scene. The status arm at the
            // line above does not catch this - the fake reports Available, exactly as a
            // stock roster can while the kerbal sits in a pod.
            var module = new KerbalsModule();
            var roster = new TombstoneCleanupFakeRoster();
            roster.Add("Rescuee Kerman", ProtoCrewMember.RosterStatus.Available);
            roster.LiveVesselCrew.Add("Rescuee Kerman");

            module.QueueTombstonedRosterKerbal("Rescuee Kerman");
            module.ApplyToRoster(roster);

            Assert.True(roster.Contains("Rescuee Kerman"));
            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]")
                && l.Contains("Tombstoned roster cleanup:")
                && l.Contains("skippedLive=1")
                && l.Contains("removed=0"));
        }

        [Fact]
        public void ApplyToRoster_TombstonedNonAvailableRosterKerbal_Skipped()
        {
            var module = new KerbalsModule();
            var roster = new TombstoneCleanupFakeRoster();
            roster.Add("Rescuee Kerman", ProtoCrewMember.RosterStatus.Assigned);

            module.QueueTombstonedRosterKerbal("Rescuee Kerman");
            module.ApplyToRoster(roster);

            Assert.True(roster.Contains("Rescuee Kerman"));
            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]")
                && l.Contains("Tombstoned roster cleanup:")
                && l.Contains("skippedStatus=1"));
        }

        // ── Reset ──

        [Fact]
        public void ResetForTesting_ClearsAllState()
        {
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Recovered, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            BeforeTheLaunch(rec);
            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Verify state exists
            Assert.NotEmpty(kerbals.Reservations);
            Assert.NotEmpty(kerbals.Slots);

            kerbals.ResetForTesting();

            Assert.Empty(kerbals.Reservations);
            Assert.Empty(kerbals.Slots);
            Assert.Empty(kerbals.RetiredKerbals);
        }

        private sealed class TombstoneCleanupFakeRoster : KerbalsModule.IKerbalRosterFacade
        {
            private readonly Dictionary<string, ProtoCrewMember.RosterStatus> statuses =
                new Dictionary<string, ProtoCrewMember.RosterStatus>();

            public void Add(string name, ProtoCrewMember.RosterStatus status)
            {
                statuses[name] = status;
            }

            public bool Contains(string name)
            {
                return statuses.ContainsKey(name);
            }

            public bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status)
            {
                return statuses.TryGetValue(name, out status);
            }

            public bool TryCreateGeneratedStandIn(string trait, out string generatedName)
            {
                generatedName = null;
                return false;
            }

            /// <summary>Every name ApplyToRoster asked this roster to recreate.</summary>
            internal readonly List<string> RecreateRequests = new List<string>();

            public bool TryRecreateStandIn(string desiredName, string trait)
            {
                RecreateRequests.Add(desiredName);
                return false;
            }

            public bool TryRemove(string name)
            {
                return statuses.Remove(name);
            }

            /// <summary>
            /// Names this fake reports as currently seated on a loaded non-ghost
            /// vessel. Empty by default, so every pre-existing cell keeps the
            /// old hard-coded false answer.
            /// </summary>
            internal readonly System.Collections.Generic.HashSet<string> LiveVesselCrew =
                new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

            public bool IsKerbalOnLiveVessel(string kerbalName)
            {
                return LiveVesselCrew.Contains(kerbalName);
            }

            public bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId)
            {
                return false;
            }
            // P9a: the XP re-assert reads and appends career-log entries. This fake models a
            // roster with no career logs at all, which exercises the "kerbal absent from the
            // career-log surface" skip path rather than the append path (covered by
            // KerbalExperienceFacetTests' own fake).
            public System.Collections.Generic.List<KerbalCareerLogEntry> GetCareerLogEntries(
                string kerbalName)
            {
                return null;
            }

            public int AppendCareerLogEntries(
                string kerbalName,
                System.Collections.Generic.IReadOnlyList<KerbalCareerLogEntry> entries)
            {
                return -1;
            }

            public KerbalsModule.FlightCounterAdvance AdvanceFlightCounters(
                string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore)
            {
                careerFlightBefore = 0;
                flightLogFlightBefore = 0;
                return KerbalsModule.FlightCounterAdvance.Unchanged;
            }

        }
    }
}
