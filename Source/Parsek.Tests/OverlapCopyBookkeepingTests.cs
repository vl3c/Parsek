using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end of one launch's map vessel on a mission that overlaps itself: a removed recording takes
    /// its copies with it, and a copy hands the map camera on before it goes (todo MAP-COPY-BOOKKEEPING).
    /// The clock and the orbit of a copy are <c>OverlapCopySampleClockTests</c>.
    /// </summary>
    [Collection("Sequential")]
    public class OverlapCopyBookkeepingTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private readonly Harmony harmony = new Harmony("parsek.overlap-copy-books." + Guid.NewGuid().ToString("N"));
        private static readonly List<uint> CameraAskedFor = new List<uint>();

        public OverlapCopyBookkeepingTests() => Reset();

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostMapPresence.ResetForTesting();
            CameraAskedFor.Clear();
        }

        public static bool NoteCamera(Vessel dying) { CameraAskedFor.Add(dying.persistentId); return false; }

        private static T Store<T>(string name) => (T)typeof(GhostMapPresence).GetField(name, S).GetValue(null);

        private static Dictionary<(int recIdx, long cycle), Vessel> Copies =>
            Store<Dictionary<(int recIdx, long cycle), Vessel>>("overlapInstanceVessels");

        // Booked as CreateOverlapInstanceVessel books it (SvGhost books the vessel as the recording's
        // one primary, which a copy is not).
        private static Vessel Copy(int recIdx, long cycle, uint pid)
        {
            Vessel copy = StateVectorOrbitUpdateCharacterizationTests.SvGhost(recIdx, pid);
            Store<Dictionary<int, Vessel>>("vesselsByRecordingIndex").Remove(recIdx);
            GhostMapPresence.StoreOverlapCopy(recIdx, cycle, copy);
            Store<Dictionary<uint, int>>("vesselPidToRecordingIndex")[pid] = recIdx;
            return copy;
        }

        [UnityEntryFact]
        public void RemovedRecording_TakesItsCopiesWithIt()
        {
            Copy(2, 7L, 5151u);
            Vessel other = Copy(3, 7L, 5152u);

            GhostMapPresence.HandleCommittedRecordingRemoving(2);
            GhostMapPresence.ReindexPresenceAfterDelete(2);

            Assert.False(GhostMapPresence.IsGhostMapVessel(5151u),
                "the copy left the store without being removed: nothing can remove it any more");
            Assert.True(GhostMapPresence.IsGhostMapVessel(5152u));
            var kept = Assert.Single(Copies);
            Assert.Equal((2, 7L), kept.Key);
            Assert.Same(other, kept.Value);
        }

        [UnityEntryFact]
        public void EndingCopy_HandsTheMapCameraOnFirst()
        {
            MethodInfo target = typeof(GhostMapPresence).GetMethod("RetargetPlanetariumCameraOffDyingGhost", S);
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(
                typeof(OverlapCopyBookkeepingTests).GetMethod(nameof(NoteCamera), S)));
            Copy(2, 7L, 5152u);

            GhostMapPresence.RemoveOverlapInstance(2, 7L, "cycle-ended");

            Assert.Empty(Copies);
            Assert.Equal(new[] { 5152u }, CameraAskedFor);
        }

        [UnityEntryFact]
        public void TheMapVesselsOfARecording_AreItsCopiesAndItsOwn_ByCycle()
        {
            var ids = Store<Dictionary<uint, string>>("vesselPidToRecordingId");
            Vessel older = Copy(2, 0L, 5151u);
            Vessel newer = Copy(2, 1L, 5152u);
            Copy(3, 1L, 5153u);
            ids[5151u] = "rec-a";
            ids[5152u] = "rec-a";
            ids[5153u] = "rec-b";
            Vessel own = StateVectorOrbitUpdateCharacterizationTests.SvGhost(4, 5154u);
            ids[5154u] = "rec-c";
            Store<Dictionary<uint, int>>("vesselPidToRecordingIndex")[5154u] = 4;

            Dictionary<long, Vessel> live = GhostMapPresence.CollectMapVesselsForRecordingId("rec-a", -1L);
            Assert.Equal(2, live.Count);
            Assert.Same(older, live[0L]);
            Assert.Same(newer, live[1L]);
            Assert.Same(own, Assert.Single(GhostMapPresence.CollectMapVesselsForRecordingId("rec-c", -1L)).Value);
            Assert.Empty(GhostMapPresence.CollectMapVesselsForRecordingId("rec-x", -1L));
            Assert.Empty(GhostMapPresence.CollectMapVesselsForRecordingId(null, -1L));
        }
    }
}
