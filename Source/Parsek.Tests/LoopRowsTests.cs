using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which loop rows a player's next standing has (multiplayer R7-12; design 7.7), over days of play, stops, changes and rewinds.</summary>
    public class LoopRowsTests
    {
        private const double Day = 21549.425;
        private readonly Dictionary<string, string> treeOf = new Dictionary<string, string> { { "a", "t1" }, { "a2", "t1" }, { "b", "t2" } };
        private readonly HashSet<string> waiting = new HashSet<string>();
        private List<StandingLoop> rows = new List<StandingLoop>();

        internal static StandingLoop Plan(string rec = "a", string tree = "t1", double first = 50000, double every = Day)
        {
            var loop = new StandingLoop { TreeId = tree, FirstUT = first, EverySeconds = every, StartUT = 100 };
            loop.Ships.Add(new StandingLoopShip { RecordingId = rec, StartUT = 100, EndUT = 900, DrawnUntilUT = 1000 });
            return loop;
        }

        private string Share(double now, params StandingLoop[] plans)
        {
            rows = LoopRows.Next(rows, new PublicLoops(now, plans), treeOf, waiting);
            return Text();
        }

        private string Text()
        {
            return string.Join("; ", rows.Select(r => FormattableString.Invariant($"{r.TreeId} {r.FromUT}..{r.UntilUT} x{r.EverySeconds / Day:0.#}")));
        }

        [Fact]
        public void ALoopFlies_FromItsFirstLaunchOn_AndTheClockChangesNothing()
        {
            Assert.Equal("t1 50000.. x1", Share(40000, Plan()));
            string text = StandingCodec.LoopsText(rows);
            for (int launch = 0; launch < 1000; launch++)
                Share(50000 + launch * Day + 77, Plan());
            Assert.Equal(text, StandingCodec.LoopsText(rows));
        }

        [Fact]
        public void TurnedOff_ItKeepsItsRow_WithTheDate()
        {
            Share(60000, Plan());
            Assert.Equal("t1 50000..90000 x1", Share(90000));
            Assert.Equal("t1 50000..90000 x1", Share(99000));
            // On again: from its new first launch.
            Assert.Equal("t1 50000..90000 x1; t1 120000.. x1", Share(110000, Plan(first: 120000)));
        }

        /// <summary>A loop can stop being one that is shared, for a trim say, and be one again with its old first launch.</summary>
        [Fact]
        public void SharedAgainWithItsOldLaunch_ItFliesFromThen()
        {
            Share(60000, Plan());
            Share(90000);
            Assert.Equal("t1 50000..90000 x1; t1 500000.. x1", Share(500000, Plan()));
            Assert.Equal("t1 50000..90000 x1; t1 500000.. x1", Share(510000, Plan()));
        }

        [Fact]
        public void TurnedOffBeforeItsFirstLaunch_NothingFlew()
        {
            Share(40000, Plan());
            Assert.Equal("", Share(45000));
        }

        [Fact]
        public void Changed_TheNewOneTakesOverAtThatDate()
        {
            Share(60000, Plan());
            Assert.Equal("t1 50000..90000 x1; t1 90000.. x3", Share(90000, Plan(every: 3 * Day)));
            var other = Plan(every: 3 * Day);
            other.Ships.Add(new StandingLoopShip { RecordingId = "a2", StartUT = 200, EndUT = 300, DrawnUntilUT = 300 });
            Assert.Equal("t1 50000..90000 x1; t1 90000..95000 x3; t1 95000.. x3", Share(95000, other));
        }

        /// <summary>Two scenes work the plan out each for itself.</summary>
        [Fact]
        public void ARounding_IsNoChange()
        {
            Share(60000, Plan());
            string text = StandingCodec.LoopsText(rows);
            Share(90000, Plan(first: 50000 + 1e-6, every: Day + 1e-9));
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            Share(90000, Plan(every: Day + 0.01));
            Assert.Equal(2, rows.Count);
        }

        [Fact]
        public void WithNoPlanKnown_EveryRowStays()
        {
            Share(60000, Plan());
            string text = StandingCodec.LoopsText(rows);
            foreach (PublicLoops now in new[] { null, new PublicLoops(90000, null) })
            {
                rows = LoopRows.Next(rows, now, treeOf, waiting);
                Assert.Equal(text, StandingCodec.LoopsText(rows));
            }
        }

        [Fact]
        public void AMissionThatWaits_KeepsItsRow_AndAnotherDoesNotWaitForIt()
        {
            Share(60000, Plan());
            waiting.Add("t1");
            Assert.Equal("t1 50000.. x1; t2 70000.. x1", Share(90000, Plan(every: 5 * Day), Plan("b", "t2", 70000)));
            waiting.Clear();
            Assert.Equal("t1 50000..95000 x1; t2 70000.. x1", Share(95000, Plan("b", "t2", 70000)));
        }

        [Fact]
        public void AFlightThatIsGone_TakesItsRowsAlong_AlsoTheEndedOnes()
        {
            Share(60000, Plan());
            Share(90000);
            Share(100000, Plan(first: 110000), Plan("b", "t2", 70000));
            treeOf.Remove("a");
            Assert.Equal("t2 70000.. x1", Share(120000, Plan(first: 110000), Plan("b", "t2", 70000)));
        }

        // ------------------------------------------------------------------ rewinds

        [Fact]
        public void AfterARewind_AnEndAheadOfTheClock_IsCut_AndWhatBeganLaterIsGone()
        {
            Share(60000, Plan());
            Share(90000);
            Share(100000, Plan(first: 110000));
            Share(200000);
            Assert.Equal("t1 50000..90000 x1; t1 110000..200000 x1", Text());
            Assert.Equal("t1 50000..70000 x1", Share(70000));
            Assert.Equal("", Share(40000));
        }

        [Fact]
        public void ALoopThatARewindBringsBack_FliesOnFromThatDate()
        {
            Share(60000, Plan());
            Share(90000);
            Assert.Equal("t1 50000..70000 x1; t1 70000.. x1", Share(70000, Plan()));
        }

        [Fact]
        public void ALoopWhoseStartTheRewindMoved_BeginsAnew()
        {
            Share(200000, Plan(first: 150000));
            // The game takes a loop's start back to the clock (MissionStore.RestampLoopsAheadOfClock).
            Assert.Equal("t1 80000.. x1", Share(70000, Plan(first: 80000)));
            // One that flew at that date keeps its launches up to it.
            Assert.Equal("t1 80000..160000 x1; t1 170000.. x1", Share(160000, Plan(first: 170000)));
        }

        [Fact]
        public void MoreRowsThanAStandingTakes_LoseTheOldestEndedOnes()
        {
            double now = 50000;
            for (int i = 0; i < StandingCodec.MaxLoopRows / 2 + 20; i++)
            {
                now += Day;
                Share(now, Plan(first: 50000, every: Day * (1 + i % 2)));
            }
            Assert.True(rows.Sum(StandingCodec.LoopRows) <= StandingCodec.MaxLoopRows);
            Assert.True(rows[0].FromUT > 50000);
            Assert.Null(rows.Last().UntilUT);
        }
    }
}
