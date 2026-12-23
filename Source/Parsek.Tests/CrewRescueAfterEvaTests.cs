using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for bug #137: crew status corruption — reserved kerbals set to Missing
    /// after EVA vessel removal. ShouldRescueFromMissing is the pure decision method;
    /// RescueReservedCrewAfterEvaRemoval is the runtime rescue path.
    /// </summary>
    [Collection("Sequential")]
    public class CrewRescueAfterEvaTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CrewRescueAfterEvaTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
        }

        [Fact]
        public void ShouldRescueFromMissing_MissingAndReserved_ReturnsTrue()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Valentina", replacements);

            Assert.True(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_MissingButNotReserved_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Bob", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_AssignedAndReserved_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Assigned, "Valentina", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_AvailableAndReserved_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Available, "Valentina", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_DeadAndReserved_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Dead, "Valentina", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_NullName_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, null, replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_EmptyName_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string> { { "Valentina", "Agasel" } };

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_EmptyReplacements_ReturnsFalse()
        {
            var replacements = new Dictionary<string, string>();

            bool result = CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Valentina", replacements);

            Assert.False(result);
        }

        [Fact]
        public void ShouldRescueFromMissing_MultipleReserved_OnlyMatchingReturnsTrue()
        {
            var replacements = new Dictionary<string, string>
            {
                { "Valentina", "Agasel" },
                { "Jebediah", "Kirrim" }
            };

            Assert.True(CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Valentina", replacements));
            Assert.True(CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Jebediah", replacements));
            Assert.False(CrewReservationManager.ShouldRescueFromMissing(
                ProtoCrewMember.RosterStatus.Missing, "Bob", replacements));
        }

        private static ProtoCrewMember Kerbal(string name, ProtoCrewMember.RosterStatus status)
        {
            var pcm = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            typeof(ProtoCrewMember).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pcm, name);
            typeof(ProtoCrewMember).GetField("_rosterStatus", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pcm, status);
            return pcm;
        }

        // Stock leaves a removed EVA's kerbal Assigned; its next save sets him Missing for
        // 2000 s, and with crew respawn off he then dies before his recording ends.
        [Fact]
        public void KerbalOfARemovedEva_StillAssigned_GoesAvailable()
        {
            CrewReservationManager.SetReplacement("Jebediah", "Kirrim");
            ProtoCrewMember jeb = Kerbal("Jebediah", ProtoCrewMember.RosterStatus.Assigned);

            int freed = CrewReservationManager.FreeKerbalsLeftByEvaRemoval(
                new[] { jeb }, CrewReservationManager.CrewReplacements,
                new HashSet<string> { "Jebediah" }, new HashSet<string>());

            Assert.Equal(1, freed);
            Assert.Equal(ProtoCrewMember.RosterStatus.Available, jeb.rosterStatus);
            Assert.Contains(logLines, l => l.Contains("[CrewReservation]")
                && l.Contains("Rescued Assigned crew 'Jebediah'"));
        }

        [Fact]
        public void AHeldStandInAlreadyMissing_IsFreedLikeTheOwner()
        {
            // The caller passes the held stand-ins beside the owners (KerbalsModule.WithHeldStandIns).
            var reserved = new Dictionary<string, string> { { "Jebediah", "Kirrim" }, { "Hanley", "Kirrim" } };
            ProtoCrewMember hanley = Kerbal("Hanley", ProtoCrewMember.RosterStatus.Missing);
            ProtoCrewMember other = Kerbal("Bob", ProtoCrewMember.RosterStatus.Missing);

            Assert.Equal(1, CrewReservationManager.FreeKerbalsLeftByEvaRemoval(
                new[] { hanley, other }, reserved, new HashSet<string>(), new HashSet<string>()));
            Assert.Equal(ProtoCrewMember.RosterStatus.Available, hanley.rosterStatus);
            Assert.Equal(ProtoCrewMember.RosterStatus.Missing, other.rosterStatus);
        }

        [Fact]
        public void KerbalNotRemovedOrStillAboardSomething_KeepsHisStatus()
        {
            CrewReservationManager.SetReplacement("Jebediah", "Kirrim");
            CrewReservationManager.SetReplacement("Valentina", "Agasel");
            ProtoCrewMember aboardAnother = Kerbal("Jebediah", ProtoCrewMember.RosterStatus.Assigned);
            ProtoCrewMember notRemoved = Kerbal("Valentina", ProtoCrewMember.RosterStatus.Assigned);
            ProtoCrewMember dead = Kerbal("Bob", ProtoCrewMember.RosterStatus.Dead);

            int freed = CrewReservationManager.FreeKerbalsLeftByEvaRemoval(
                new[] { aboardAnother, notRemoved, dead }, CrewReservationManager.CrewReplacements,
                new HashSet<string> { "Jebediah", "Bob" }, new HashSet<string> { "Jebediah" });

            Assert.Equal(0, freed);
            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, aboardAnother.rosterStatus);
            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, notRemoved.rosterStatus);
            Assert.Equal(ProtoCrewMember.RosterStatus.Dead, dead.rosterStatus);
        }
    }
}
