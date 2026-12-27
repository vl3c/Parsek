using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The loops a standing tells of (multiplayer R7-12).</summary>
    public partial class RaceSyncExportTests
    {
        private void Loop(double nowUT, params StandingLoop[] loops)
        {
            source.NowUT = nowUT;
            source.Loops = loops.ToList();
        }

        [Fact]
        public void ALoop_IsSharedOnce_AndAThousandLaunchesChangeNothing()
        {
            Loop(60000, LoopRowsTests.Plan("a", "t1"));
            Standing first = SessionAt(At(18, 0));
            Assert.Equal(new[] { "a" }, first.Loops.Single().Ships.Select(s => s.RecordingId));
            Assert.Equal(50000, first.Loops[0].FromUT);
            Assert.Contains(logLines, l => l.Contains("exported seq=") && l.EndsWith(" loops=1"));
            for (int launch = 1; launch <= 1000; launch += 111)
            {
                Loop(60000 + launch * 21549.425, LoopRowsTests.Plan("a", "t1"));
                Session();
                AssertNothingWritten("nothing new: digest=");
            }
        }

        /// <summary>One that lists its launches is shared again when they run low: every eighth launch.</summary>
        [Fact]
        public void AListedLoop_IsSharedAgain_AtEveryEighthLaunch()
        {
            int written = 0;
            for (int launch = 0; launch < 40; launch++)
            {
                double now = 50001 + launch * 25503.765;
                Loop(now, LoopLaunchesTests.Plan(now));
                int before = folder.Writes.Count;
                Session();
                if (folder.Writes.Count > before)
                    written++;
                Assert.InRange(LoopLaunches.Ahead(Newest().Loops.Single(), now), 5, 12);
                Session();
                AssertNothingWritten("nothing new: digest=");
            }
            Assert.Equal(5, written);
            Assert.Equal(33 + 12, Newest().Loops.Single().Launches.Count);
        }

        [Fact]
        public void ALoopTurnedOff_IsAStandingOfItsOwn_AndAnEditorChangesNothing()
        {
            Loop(60000, LoopRowsTests.Plan("a", "t1"));
            SessionAt(At(18, 0));
            source.NowUT = null;
            Session();
            AssertNothingWritten("nothing new: digest=");
            source.NowUT = 70000;
            source.Loops = null;
            Session();
            AssertNothingWritten("nothing new: digest=");

            Loop(80000);
            Standing off = SessionAt(At(20, 0));
            Assert.Equal(At(20, 0), off.ExportedRealTime);
            Assert.Equal(80000, off.Loops.Single().UntilUT);
            Session();
            AssertNothingWritten("nothing new: digest=");
            // The next time KSP runs, the rows come from the last standing.
            StartGame();
            Loop(90000);
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Fact]
        public void ALoopTurnedOnInAScene_IsSharedInThatScene()
        {
            Loop(60000);
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            Assert.Empty(Newest().Loops);
            Loop(61000, LoopRowsTests.Plan("a", "t1", first: 70000));
            clock.AdvanceReal(TimeSpan.FromSeconds(3600));
            for (int i = 0; i < 2000 && Newest().Loops.Count == 0; i++)
            {
                driver.Step();
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
            }
            Assert.Equal(70000, Newest().Loops.Single().FromUT);
            int written = folder.Writes.Count;
            for (int i = 0; i < 500; i++)
            {
                source.NowUT += 21549;
                driver.Step();
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
            }
            Assert.Equal(written, folder.Writes.Count);
        }

        [Fact]
        public void ALoopOfAFlightThatIsNotShared_WaitsForIt()
        {
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            Loop(60000, LoopRowsTests.Plan("b", "t2"));
            Session();
            Assert.Empty(Newest().Loops);
            source.Held.Clear();
            Session();
            Assert.Equal("t2", Newest().Loops.Single().TreeId);
        }
    }
}
