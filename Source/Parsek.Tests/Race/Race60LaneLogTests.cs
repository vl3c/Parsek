using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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

        private string Played => played ?? (played = Play(Steps()));

        private static string Steps() => File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-60-rival-through-a-pause.toml"));

        /// <summary>
        /// The lane's own steps. The game ends each batch with the save from before it, so the clock is before the pause again and only a
        /// step of the lane takes it past the pause.
        /// </summary>
        private string Play(string spec)
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SANDBOX;
            double ut = 0;
            var watched = new Queue<string>(new[] { "bob-camp", "bob-tug" });
            foreach (Match line in Regex.Matches(spec, "^  \\{ cmd = \"(\\w+)\".*$", RegexOptions.Multiline))
            {
                string step = line.Value;
                switch (line.Groups[1].Value)
                {
                    case "LoadGame":
                        Overlay("plain-sandbox/slot0", "fresh-sandbox");
                        break;
                    case "RaceCommand":
                        Sync();
                        break;
                    case "LaunchFromEditor":
                        Scene(flight: true);
                        SiteRow site = SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[0];
                        OwnGround = new SurfacePosition { body = "Kerbin", latitude = site.PadLatitude, longitude = site.PadLongitude, altitude = site.GroundHeightMeters + 7.0 };
                        break;
                    case "CheatTeleport":
                        OwnGround = null;
                        OwnOrbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = Number(step, "sma"), epoch = Number(step, "axisUT"), startUT = ut, endUT = 1e9 };
                        break;
                    case "WarpToUT":
                        ut = Number(step, "ut");
                        break;
                    case "RunTests":
                        string ship = watched.Dequeue();
                        Watched(ship + "-1", ship + "-2");
                        break;
                    case "ListHandles":
                        ListRivals(ut);
                        break;
                    case "MissionMark":
                        Mark(Regex.Match(step, "label = \"([^\"]*)\"").Groups[1].Value);
                        break;
                }
            }
            Assert.Empty(watched);
            return Written;
        }

        private static double Number(string step, string key)
            => double.Parse(Regex.Match(step, "\\b" + key + " = \"([^\"]*)\"").Groups[1].Value, CultureInfo.InvariantCulture);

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

        /// <summary>A ship left behind is drawn without <see cref="RivalPauses"/>, so with such a first piece the lane proves nothing.</summary>
        [Fact]
        public void OnlyTheLastPieceOfEachFlight_IsSharedAsAShipLeftBehind()
        {
            string file = Directory.GetFiles(Path.Combine(SharedPath, "players", "p_" + new string('2', 32), "standings")).OrderBy(f => f, StringComparer.Ordinal).Last();
            Assert.True(StandingCodec.TryRead(File.ReadAllBytes(file), out Standing standing, out string reason), reason);
            Assert.Equal(new[] { "bob-camp-2", "bob-tug-2" }, standing.Leftovers.Select(l => l.RecordingId).OrderBy(id => id, StringComparer.Ordinal));
        }

        /// <summary>The second flight was red on this: the lane listed the camp's next piece with the clock before the pause again.</summary>
        [Theory]
        [InlineData("1400", "1410", "rec=bob-camp-1 away=")]
        [InlineData("2010", null, "rec=bob-tug-1 away=")]
        public void WithoutTheStepPastThePauseAfterABatch_TheLaneIsRed(string first, string second, string missing)
        {
            string spec = Steps();
            foreach (string ut in new[] { first, second }.Where(u => u != null))
            {
                string without = Regex.Replace(spec, "^  \\{ cmd = \"WarpToUT\", args = \\{ ut = \"" + ut + "\".*\n", "", RegexOptions.Multiline);
                Assert.NotEqual(spec, without);
                spec = without;
            }
            string red = Assert.Single(Reds(Play(spec)));
            Assert.Contains(missing, red);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival1=(p_2{32}),1,4,(\\d+)/\\d+", "rival1=$1,1,4,$2/99")]
        [InlineData("the camp is not drawn on", "how=stands", "how=ending")]
        [InlineData("the camp is drawn as a ship left behind", "\\[RivalLane\\] Pause before the next piece: [^\n]*rec=bob-camp-1 [^\n]*\n", "")]
        [InlineData("the camp has no model", "mesh=true", "mesh=false")]
        [InlineData("the camp stands elsewhere", "(rec=bob-camp-1 [^\n]*)fromShip=\\d+", "$1fromShip=1812")]
        [InlineData("the camp is gone in its pause", "RaceRivalBeside OK: rec=bob-camp-1 [^\n]*\n", "")]
        [InlineData("the next piece of the camp does not take over", "next=bob-camp-2", "next=none")]
        [InlineData("the next piece of the camp stands elsewhere", "(rec=bob-camp-2 [^\n]*)fromShip=\\d+", "$1fromShip=1812")]
        [InlineData("the tug is not told as a coast", "how=coasts", "how=stands")]
        [InlineData("the tug is drawn as a ship left behind", "\\[RivalLane\\] Pause before the next piece: [^\n]*rec=bob-tug-1 [^\n]*\n", "")]
        [InlineData("the tug is a warp away", "(rec=bob-tug-1 [^\n]*)fromShip=\\d+", "$1fromShip=1733")]
        [InlineData("the tug is gone in its pause, or jumps", "RaceRivalBeside OK: rec=bob-tug-1 [^\n]*\n", "")]
        [InlineData("the next piece of the tug does not take over", "next=bob-tug-2", "next=none")]
        [InlineData("the next piece of the tug is elsewhere", "(rec=bob-tug-2 [^\n]*)fromShip=\\d+", "$1fromShip=2408")]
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
