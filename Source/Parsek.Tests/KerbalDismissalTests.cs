using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for KerbalsModule.IsManaged — the decision function backing
    /// the KerbalDismissalPatch Harmony prefix.
    /// </summary>
    [Collection("Sequential")] // touches KerbalsModule + RecordingStore static state
    public class KerbalDismissalTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KerbalDismissalTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            KerbalsModule.LiveClockUTProviderForTesting = null;
        }

        /// <summary>
        /// Creates a recording with crew in its VesselSnapshot and pre-populated
        /// CrewEndStates for the given terminal state.
        /// </summary>
        private Recording MakeRecording(string vesselName, string[] crew,
            TerminalState terminal, double endUT)
        {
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

            var endCrewSet = new HashSet<string>(crew);
            rec.CrewEndStates = new Dictionary<string, KerbalEndState>();
            for (int i = 0; i < crew.Length; i++)
            {
                rec.CrewEndStates[crew[i]] = KerbalsModule.InferCrewEndState(
                    crew[i], terminal, endCrewSet);
            }

            return rec;
        }

        [Fact]
        public void IsManaged_ReservedKerbal_ReturnsTrue()
        {
            // Arrange: commit a recording with Jeb — makes Jeb reserved
            var rec = MakeRecording("Test Ship", new[] { "Jeb" },
                TerminalState.Landed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Act + Assert
            Assert.True(kerbals.IsManaged("Jeb"),
                "Reserved kerbal should be managed by Parsek");

            // Verify logging
            Assert.Contains(logLines, l =>
                l.Contains("[KerbalsModule]") && l.Contains("Reservation") && l.Contains("Jeb"));
        }

        // RENAMED 2026-09-16 (test-quality audit). This cell was called
        // IsManaged_RetiredKerbal_ReturnsTrue, but its own comment already said both kerbals
        // are RESERVED: neither is retired, the retiredKerbals term in IsManaged is never
        // reached, and making that term return false left the cell green. Retirement needs a
        // chain entry that is used in a recording AND displaced AND not reserved
        // (KerbalsModule.ComputeRetiredSet), which this fixture never builds. What the cell
        // does prove is the reservation term, for two crew in two separate recordings - and
        // GetReservationKind is asserted alongside so it is the reservation branch, not the
        // retired one or the chain-membership one, that has to answer.
        [Fact]
        public void IsManaged_TwoReservedCrew_BothManagedAsReservedActive()
        {
            // rec1 reserves Jeb, rec2 reserves StandIn1; both vessels end intact, so both
            // reservations are open-ended.
            var rec1 = MakeRecording("Ship1", new[] { "Jeb" },
                TerminalState.Landed, 1000);
            var rec2 = MakeRecording("Ship2", new[] { "StandIn1" },
                TerminalState.Landed, 2000);
            RecordingStore.AddRecordingWithTreeForTesting(rec1);
            RecordingStore.AddRecordingWithTreeForTesting(rec2);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsManaged("Jeb"));
            Assert.True(kerbals.IsManaged("StandIn1"));
            Assert.Equal(KerbalReservationKind.ReservedActive,
                kerbals.GetReservationKind("Jeb"));
            Assert.Equal(KerbalReservationKind.ReservedActive,
                kerbals.GetReservationKind("StandIn1"));
        }

        [Fact]
        public void IsManaged_UnmanagedKerbal_ReturnsFalse()
        {
            // Arrange: commit a recording with Jeb only
            var rec = MakeRecording("Test Ship", new[] { "Jeb" },
                TerminalState.Landed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Act + Assert: Bill is not in any recording
            Assert.False(kerbals.IsManaged("Bill"),
                "Unmanaged kerbal should not be blocked from dismissal");
            Assert.False(kerbals.IsManaged("Bob"),
                "Unmanaged kerbal should not be blocked from dismissal");
        }

        [Fact]
        public void IsManaged_StandInInChain_ReturnsTrue()
        {
            // Arrange: commit a recording with Jeb, then manually inject a
            // stand-in into the slot chain to test IsManaged chain lookup
            var rec = MakeRecording("Ship", new[] { "Jeb" },
                TerminalState.Landed, 1000);
            rec.ExplicitStartUT = 500;
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            // Before the launch: at home and booked, the only time a stand-in is given.
            KerbalsModule.LiveClockUTProviderForTesting = () => 100;

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            // Verify Jeb has a slot
            Assert.True(kerbals.Slots.ContainsKey("Jeb"));
            var slot = kerbals.Slots["Jeb"];

            // The chain should have a null entry (pending generation from ApplyToRoster).
            // Replace it with a named stand-in for testing IsManaged.
            if (slot.Chain.Count > 0 && slot.Chain[0] == null)
                slot.Chain[0] = "StandIn_Jeb";
            else
                slot.Chain.Add("StandIn_Jeb");

            // Act + Assert
            Assert.True(kerbals.IsManaged("StandIn_Jeb"),
                "Stand-in in a chain should be managed by Parsek");
        }

        [Fact]
        public void IsManaged_NullOrEmptyName_ReturnsFalse()
        {
            // Edge case: null/empty names should not crash
            var kerbals = new KerbalsModule();
            Assert.False(kerbals.IsManaged(null));
            Assert.False(kerbals.IsManaged(""));
        }

        [Fact]
        public void IsManaged_LoopRecording_IsReservedLikeAnyFlight()
        {
            // LOOP-RECORDING-CREW-NEVER-RESERVED: the Loop toggle is visual only (design
            // 12.7); a looped recording's first run is real and holds its crew.
            var rec = MakeRecording("Loop Ship", new[] { "Jeb" },
                TerminalState.Landed, 1000);
            rec.LoopPlayback = true;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsManaged("Jeb"),
                "Crew in loop recordings must be reserved like any flight's");
        }

        [Fact]
        public void IsManaged_DeadKerbal_IsPermanent()
        {
            // Arrange: dead crew should have permanent reservation
            var rec = MakeRecording("Doomed Ship", new[] { "Jeb" },
                TerminalState.Destroyed, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsManaged("Jeb"),
                "Dead kerbal should be managed");
            Assert.True(kerbals.Reservations["Jeb"].IsPermanent,
                "Dead kerbal reservation should be permanent");
        }

        [Fact]
        public void IsManaged_RecoveredKerbal_IsTemporary()
        {
            // Arrange: recovered crew has temporary reservation (ends at rec.EndUT)
            var rec = MakeRecording("Recovered Ship", new[] { "Jeb" },
                TerminalState.Recovered, 1000);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var kerbals = KerbalsTestHelper.RecalculateFromStore();

            Assert.True(kerbals.IsManaged("Jeb"),
                "Recovered kerbal should be managed");
            Assert.False(kerbals.Reservations["Jeb"].IsPermanent,
                "Recovered kerbal reservation should not be permanent");
            Assert.Equal(1000, kerbals.Reservations["Jeb"].ReservedUntilUT);
        }
    }
}
