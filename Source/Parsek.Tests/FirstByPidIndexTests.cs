using System;
using System.Collections.Generic;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="FirstByPidIndex{T}"/> (the pid index behind
    /// <see cref="VesselPidLookupScope"/>) answers exactly what the list scan answers, across
    /// every way stock changes <c>FlightGlobals.Vessels</c> mid-pass; and
    /// <see cref="ShadowRenderDriver.CopyFramePids"/> keeps the scene's pid order.
    /// </summary>
    public class FirstByPidIndexTests
    {
        private sealed class FakeVessel
        {
            internal uint Pid;
            internal bool Destroyed;
            internal string Name;
        }

        private static readonly Func<FakeVessel, uint> PidOf = v => v.Pid;
        private static readonly Func<FakeVessel, bool> IsLive = v => v != null && !v.Destroyed;

        private static FakeVessel V(uint pid, string name) => new FakeVessel { Pid = pid, Name = name };

        private static void AssertSameAsScan(FirstByPidIndex<FakeVessel> index, List<FakeVessel> list,
            params uint[] pids)
        {
            foreach (uint pid in pids)
            {
                Assert.Same(FirstByPidIndex<FakeVessel>.Scan(list, pid, PidOf, IsLive),
                    index.Find(list, pid, PidOf, IsLive));
            }
        }

        [Fact]
        public void Find_ManyLookups_OneBuild_SameAnswersAsScan()
        {
            var list = new List<FakeVessel> { V(10, "a"), V(20, "b"), V(30, "c"), null };
            var index = new FirstByPidIndex<FakeVessel>();
            AssertSameAsScan(index, list, 10, 20, 30, 40, 0);
            AssertSameAsScan(index, list, 30, 20, 10);
            Assert.Equal(1, index.Builds);
            Assert.Equal(8, index.Lookups);
            Assert.Equal(0, index.Fallbacks);
        }

        [Fact]
        public void Find_DuplicatePid_FirstLiveInListOrderWins()
        {
            var first = V(7, "first");
            var second = V(7, "second");
            var list = new List<FakeVessel> { V(1, "x"), first, second };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Same(first, index.Find(list, 7, PidOf, IsLive));

            // The first one is destroyed but still listed (Unity's null test): the scan skips it.
            first.Destroyed = true;
            Assert.Same(second, index.Find(list, 7, PidOf, IsLive));
            Assert.Equal(1, index.Fallbacks);
            AssertSameAsScan(index, list, 1, 7);
        }

        [Fact]
        public void Find_VesselAddedMidPass_IsFound()
        {
            // The proof the todo asked for: a non-ghost vessel created after the index was built
            // (stock appends it, FlightGlobals.AddVessel) is found by the next lookup.
            var list = new List<FakeVessel> { V(10, "a"), V(20, "b") };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Null(index.Find(list, 99, PidOf, IsLive));
            var spawned = V(99, "spawned mid-drive");
            list.Add(spawned);
            Assert.Same(spawned, index.Find(list, 99, PidOf, IsLive));
            Assert.Equal(2, index.Builds);
            AssertSameAsScan(index, list, 10, 20, 99);
        }

        [Fact]
        public void Find_VesselAddedWithAnExistingPid_AfterTheFirst_DoesNotWin()
        {
            var original = V(5, "original");
            var list = new List<FakeVessel> { original };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Same(original, index.Find(list, 5, PidOf, IsLive));
            list.Add(V(5, "relaunch with the baked pid"));
            Assert.Same(original, index.Find(list, 5, PidOf, IsLive));
        }

        [Fact]
        public void Find_VesselRemovedMidPass_IsNotReturned()
        {
            var a = V(10, "a");
            var b = V(20, "b");
            var c = V(30, "c");
            var list = new List<FakeVessel> { a, b, c };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Same(b, index.Find(list, 20, PidOf, IsLive));
            list.Remove(b); // FlightGlobals.RemoveVessel
            Assert.Null(index.Find(list, 20, PidOf, IsLive));
            AssertSameAsScan(index, list, 10, 20, 30);
        }

        [Fact]
        public void Find_RemoveThenAdd_SameCount_Rebuilds()
        {
            var a = V(10, "a");
            var b = V(20, "b");
            var list = new List<FakeVessel> { a, b };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Same(a, index.Find(list, 10, PidOf, IsLive));
            list.Remove(a);
            var d = V(40, "d");
            list.Add(d); // same count, new last item
            Assert.Null(index.Find(list, 10, PidOf, IsLive));
            Assert.Same(d, index.Find(list, 40, PidOf, IsLive));
            AssertSameAsScan(index, list, 10, 20, 40);
        }

        [Fact]
        public void Find_ClearedOrReplacedList_Rebuilds()
        {
            var list = new List<FakeVessel> { V(10, "a") };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.NotNull(index.Find(list, 10, PidOf, IsLive));
            list.Clear();
            Assert.Null(index.Find(list, 10, PidOf, IsLive));

            var other = new List<FakeVessel> { V(10, "other list") };
            Assert.Same(other[0], index.Find(other, 10, PidOf, IsLive));
            Assert.Null(index.Find(null, 10, PidOf, IsLive));
        }

        [Fact]
        public void Find_HitRepiddedAfterBuild_FallsBackToTheScan()
        {
            var a = V(10, "a");
            var list = new List<FakeVessel> { a, V(20, "b") };
            var index = new FirstByPidIndex<FakeVessel>();
            Assert.Same(a, index.Find(list, 10, PidOf, IsLive));
            a.Pid = 11; // the one change the fingerprint cannot see; the re-check catches the hit
            Assert.Null(index.Find(list, 10, PidOf, IsLive));
            Assert.Equal(1, index.Fallbacks);
        }

        [Fact]
        public void Reset_DropsTheIndexAndTheCounters()
        {
            var list = new List<FakeVessel> { V(10, "a") };
            var index = new FirstByPidIndex<FakeVessel>();
            index.Find(list, 10, PidOf, IsLive);
            index.Reset();
            Assert.Equal(0, index.Builds);
            Assert.Equal(0, index.Lookups);
            Assert.Equal(0, index.Fallbacks);
            index.Find(list, 10, PidOf, IsLive);
            Assert.Equal(1, index.Builds);
        }

        [Fact]
        public void Find_RandomEdits_AlwaysAgreesWithTheScan()
        {
            var rng = new Random(1234);
            var list = new List<FakeVessel>();
            var index = new FirstByPidIndex<FakeVessel>();
            for (int step = 0; step < 2000; step++)
            {
                int op = rng.Next(5);
                if (op == 0 || list.Count == 0)
                    list.Add(V((uint)rng.Next(1, 30), "v" + step));          // AddVessel
                else if (op == 1)
                    list.RemoveAt(rng.Next(list.Count));                      // RemoveVessel
                else if (op == 2)
                    list[rng.Next(list.Count)].Destroyed = true;             // destroyed, still listed
                AssertSameAsScan(index, list, (uint)rng.Next(0, 31), (uint)rng.Next(0, 31));
            }
            Assert.True(index.Builds < index.Lookups);
        }

        // ----- the Director's per-frame pid copy -----

        [Fact]
        public void CopyFramePids_KeepsTheSetsOrder_AndReusesTheBuffer()
        {
            var set = new HashSet<uint> { 5, 3, 9, 1 };
            var buffer = new List<uint> { 77 };
            List<uint> copy = ShadowRenderDriver.CopyFramePids(set, buffer);
            Assert.Same(buffer, copy);
            Assert.Equal(new List<uint>(set), copy);

            var list = new List<uint> { 4, 2 };
            Assert.Equal(new[] { 4u, 2u }, ShadowRenderDriver.CopyFramePids(list, buffer));

            IReadOnlyCollection<uint> other = new uint[] { 8, 6 };
            Assert.Equal(new[] { 8u, 6u }, ShadowRenderDriver.CopyFramePids(other, buffer));

            Assert.Empty(ShadowRenderDriver.CopyFramePids(null, buffer));
        }
    }
}
