using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-65-rivals-filter-buttons (multiplayer R7-18) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race65LaneLogTests : RaceLaneStage
    {
        public Race65LaneLogTests() : base("thirty-loops", "RACE-65-rivals-filter-buttons")
        {
            MostGhosts = 18;
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                Join("Dan", "fresh-career-d");
                Sync();
                Mark("race65-joined");
                Scene(flight: true);
                ListRivals(99880);
                Worked("FLIGHT", "map", 1, 0);
                // As RaceRuntimeTests has the line of a click.
                Typed("Race", "Rivals filtered: off=p_" + new string('1', 32));
                Mark("race65-map");
                Scene(flight: false);
                Worked("TRACKSTATION", "station", 2, 14);
                Mark("race65-station");
                return played = Written;
            }
        }

        /// <summary>As <c>RivalFilterButtons.Place</c>, the cell and the runner write it.</summary>
        private void Worked(string scene, string where, int total, int rows)
        {
            Typed("RivalFilter", "buttons placed rivals=3 scene=" + scene
                + " stockButtons=13 step=60.0 last=600.0 commNet=True commNetAt=660.0 from=660.0 backing=1815+180 screenX=900..1020 of 1280");
            Typed("TestRunner", "RaceRivalFilter " + where + " OK: rivals=3 ships=42 lines=30 rows=" + rows + " type=Probe");
            Typed("TestRunner", "BATCH_COMPLETE v1 total=" + total + " passed=" + total + " failed=0 skipped=0 category=RaceRivalFilter" + (scene == "FLIGHT" ? "" : scene == "TRACKSTATION" ? "TrackingStation" : "?") + " scene=" + scene);
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n"
                + string.Join("\n", Played.Split('\n').Where(l => !l.Contains("listhandles rival"))));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a button is missing", "placed rivals=3 scene=TRACK", "placed rivals=2 scene=TRACK")]
        [InlineData("no button in map view", ".*placed rivals=3 scene=FLIGHT[^\n]*\n", "")]
        [InlineData("the cell was skipped", ".*RaceRivalFilter map OK[^\n]*\n", "")]
        [InlineData("the cell failed", "failed=0 skipped=0 category=RaceRivalFilterTr", "failed=1 skipped=0 category=RaceRivalFilterTr")]
        [InlineData("the list has no rows of theirs", "rows=14", "rows=0")]
        [InlineData("a click is not kept", "filtered: off=p_1{32}", "$0 not kept, reason=rewatch")]
        [InlineData("a picture is missing", "RaceRivalFilter station OK", "RaceRivalFilter: no picture x\nRaceRivalFilter station OK")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            string broken = Regex.Replace(Played, from, to);
            Assert.NotEqual(Played, broken);
            Assert.True(Reds(broken).Count > 0, defect);
        }
    }
}
