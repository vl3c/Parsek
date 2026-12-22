using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo RESERVED-EVA-REMOVAL-DELETES-LIVE-EVA: a kerbal left floating on EVA when the
    /// flight was committed (scene exit with the kerbal alive) is held by the committed EVA
    /// leaf, so his name sits in the crew replacements. The flight-entry cleanup of stale
    /// reserved EVA vessels (bug #26) then deleted his real vessel on every later flight, and
    /// stock marked him Missing, then Dead. These cells pin the pure decision that keeps an
    /// EVA vessel that is the live continuation of a committed recording that has ended, and
    /// still removes the stale one a revert or rewind back into the flight leaves behind.
    /// </summary>
    [Collection("Sequential")]
    public class ReservedEvaLiveContinuationTests
    {
        private const uint EvaPid = 1754158190;
        private const string EvaGuid = "c24ca287a88c479494e78f75b6c92d31";

        private static Recording Rec(string id, uint pid, string guid, double endUT)
        {
            return new Recording
            {
                RecordingId = id,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitEndUT = endUT,
            };
        }

        private static HashSet<string> Outside(double now, bool loaded = false, HashSet<uint> spawned = null,
            string crew = "Jebediah Kerman")
        {
            return CrewReservationManager.SelectKerbalsKeptOutside(
                new List<CrewReservationManager.EvaVesselFacts>
                {
                    new CrewReservationManager.EvaVesselFacts
                        { Pid = EvaPid, Guid = EvaGuid, CrewName = crew, Loaded = loaded },
                },
                JebReserved(), new List<Recording> { Rec("leaf", EvaPid, EvaGuid, 500.0) }, spawned, now);
        }

        [Fact]
        public void SeatOfAKerbalStillOutside_IsNotGivenToHisStandIn()
        {
            // The ship he left, entered from the Space Center: his EVA vessel is kept, whichever
            // of the three reasons keeps it.
            Assert.Contains("Jebediah Kerman", Outside(now: 600.0));
            Assert.Contains("Jebediah Kerman", Outside(now: 420.0, loaded: true));
            Assert.Contains("Jebediah Kerman", Outside(now: 420.0, spawned: new HashSet<uint> { EvaPid }));
        }

        [Fact]
        public void SeatOfAKerbalWhoseStaleEvaIsRemoved_IsGivenToHisStandIn()
        {
            // Bug #277: the reverted EVA vessel goes, so nobody comes back to the seat.
            Assert.Empty(Outside(now: 420.0));
            // A kerbal nobody reserved has no stand-in.
            Assert.Empty(Outside(now: 600.0, crew: "Bill Kerman"));
        }

        [Fact]
        public void OrphanPlacement_ReadsWhoIsOutside()
        {
            string src = SourceTextCache.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Crew", "CrewReservationManager.cs")));
            Assert.Contains("SelectKerbalsKeptOutside(ReadLiveEvaVessels(playerShip)", src);
        }

        private static Dictionary<string, string> JebReserved()
        {
            return new Dictionary<string, string> { { "Jebediah Kerman", "Orton Kerman" } };
        }

        [Fact]
        public void EndedLeafOfTheSameLaunch_IsLiveContinuation()
        {
            // The 2026-12-08 Steam session: Jeb's EVA leaf ended at 3207570.1 (scene-exit
            // commit), the next flight entry ran at 3207610.0.
            var ers = new List<Recording> { Rec("c6998dcb", EvaPid, EvaGuid, 3207570.1) };

            bool kept = CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 3207610.0, out string id, out double end);

            Assert.True(kept);
            Assert.Equal("c6998dcb", id);
            Assert.Equal(3207570.1, end, 3);
        }

        [Fact]
        public void LeafStillRunningPastNow_IsNotLiveContinuation()
        {
            // Bug #26's shape: a revert back into the flight leaves the EVA vessel in the
            // save before the leaf's end; the leaf will spawn the kerbal at its end.
            var ers = new List<Recording> { Rec("leaf", EvaPid, EvaGuid, 500.0) };

            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 420.0, out string id, out _));
            Assert.Equal("leaf", id);
        }

        [Fact]
        public void OneMatchStillRunning_WinsOverAnEndedMatch()
        {
            // A chain of the same launch: the head ended, a later piece runs past now.
            var ers = new List<Recording>
            {
                Rec("head", EvaPid, EvaGuid, 300.0),
                Rec("tip", EvaPid, EvaGuid, 900.0),
            };

            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out _, out _));
        }

        [Fact]
        public void SeveralEndedMatches_ReportTheLatestEnd()
        {
            var ers = new List<Recording>
            {
                Rec("early", EvaPid, EvaGuid, 300.0),
                Rec("late", EvaPid, EvaGuid, 450.0),
            };

            Assert.True(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out string id, out double end));
            Assert.Equal("late", id);
            Assert.Equal(450.0, end, 3);
        }

        [Fact]
        public void EndWithinTheSameFrameTolerance_CountsAsEnded()
        {
            var ers = new List<Recording> { Rec("leaf", EvaPid, EvaGuid, 500.05) };

            Assert.True(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out _, out _));
        }

        [Fact]
        public void ConclusivelyDifferentGuid_IsNotTheSameKerbal()
        {
            var ers = new List<Recording> { Rec("leaf", EvaPid, "0000000000000000000000000000beef", 100.0) };

            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out string id, out _));
            Assert.Null(id);
        }

        [Fact]
        public void UnknownGuid_FallsBackToPid()
        {
            var ers = new List<Recording> { Rec("leaf", EvaPid, null, 100.0) };

            Assert.True(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out _, out _));
        }

        [Fact]
        public void NoMatchingRecording_IsNotLiveContinuation()
        {
            var ers = new List<Recording> { Rec("other", 42, EvaGuid, 100.0) };

            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, EvaPid, EvaGuid, 500.0, out _, out _));
            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                null, EvaPid, EvaGuid, 500.0, out _, out _));
            Assert.False(CrewReservationManager.IsLiveContinuationOfEndedRecording(
                ers, 0, EvaGuid, 500.0, out _, out _));
        }

        [Fact]
        public void ShouldRemoveEvaVessel_LiveContinuation_IsKept()
        {
            Assert.False(CrewReservationManager.ShouldRemoveEvaVessel(
                true, "Jebediah Kerman", JebReserved(), EvaPid, new HashSet<uint>(),
                liveContinuationOfEndedRecording: true));
        }

        [Fact]
        public void ShouldRemoveEvaVessel_StaleReservedEva_IsStillRemoved()
        {
            Assert.True(CrewReservationManager.ShouldRemoveEvaVessel(
                true, "Jebediah Kerman", JebReserved(), EvaPid, new HashSet<uint>(),
                liveContinuationOfEndedRecording: false));
        }
    }
}
