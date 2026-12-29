using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-60-rival-through-a-pause before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race60LaneLogTests : RaceLaneStage
    {
        public Race60LaneLogTests() : base("rival-pauses", "RACE-60-rival-through-a-pause")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SANDBOX;
                Overlay("plain-sandbox/slot0", "fresh-sandbox");
                Sync();
                Mark("race60-synced");
                Scene(flight: true);
                SiteRow site = SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[0];
                OwnGround = new SurfacePosition { body = "Kerbin", latitude = site.PadLatitude, longitude = site.PadLongitude, altitude = site.GroundHeightMeters + 7.0 };
                ListRivals(890);
                Mark("race60-stands");
                Watched("bob-camp-1", "bob-camp-2");
                Mark("race60-camp-goes-on");
                OwnGround = null;
                // As the teleport of the lane puts her there.
                OwnOrbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 850000, epoch = 2206.3717, startUT = 1500, endUT = 1e9 };
                // The first piece is opened before it ends.
                ListRivals(1965);
                Watched("bob-tug-1", "none");
                Mark("race60-tug-flies-on");
                ListRivals(2300);
                Mark("race60-coasts");
                Watched("bob-tug-1", "bob-tug-2");
                ListRivals(2610);
                Mark("race60-end");
                return played = Written;
            }
        }

        /// <summary>As the cell of <c>RaceRivalBeside.cs</c> and the runner end a batch.</summary>
        private void Watched(string rec, string next)
        {
            string rest = "rec=" + rec + " away=296 frames=1480 blank=0 jump=0.02 swing=0.31 drift=0.71 overEnd=true next=" + next;
            Typed("TestRunner", "RaceRivalBeside measured: " + rest);
            Typed("TestRunner", "RaceRivalBeside OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalBeside scene=FLIGHT");
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival1=(p_2{32}),1,4,(\\d+)/\\d+", "rival1=$1,1,4,$2/99")]
        [InlineData("the camp is gone in its pause", "(race60-synced[\\s\\S]*?)listhandles rivalGhost [^\n]*rec=bob-camp-1 [^\n]*\n", "$1")]
        [InlineData("the camp has no model", "mesh=true", "mesh=false")]
        [InlineData("the camp stands elsewhere", "(rec=bob-camp-1 [^\n]*)fromShip=\\d+", "$1fromShip=1812")]
        [InlineData("the camp is gone where the next piece begins", "RaceRivalBeside OK: rec=bob-camp-1 [^\n]*\n", "")]
        [InlineData("the next piece of the camp is another ship", "next=bob-camp-2", "next=none")]
        [InlineData("the tug is gone where its first piece ends", "RaceRivalBeside OK: rec=bob-tug-1 [^\n]*next=none\n", "")]
        [InlineData("the tug is not told as a coast", "how=coasts", "how=stands")]
        [InlineData("the tug is gone in its pause", "(race60-tug-flies-on[\\s\\S]*?)listhandles rivalGhost [^\n]*rec=bob-tug-1 [^\n]*\n", "$1")]
        [InlineData("the tug is a warp away", "(rec=bob-tug-1 [^\n]*)fromShip=\\d+", "$1fromShip=1733")]
        [InlineData("the tug jumps to its next piece", "RaceRivalBeside OK: rec=bob-tug-1 [^\n]*next=bob-tug-2\n", "")]
        [InlineData("the next piece stands elsewhere", "(rec=bob-tug-2 [^\n]*)fromShip=\\d+", "$1fromShip=2408")]
        [InlineData("nothing was near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
