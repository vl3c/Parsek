using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The generated integration lanes (multiplayer T-55) before they fly: each lane's own steps, read out of its
    /// spec, played over the career fixture it stages and the committed folder with Bob's flights. The exchange,
    /// the board and the ghosts are the game's own code (<see cref="RaceLaneStage"/>). The flights are short hops,
    /// so only the race patterns are read; the others are the single-player lane's, which has flown.
    /// </summary>
    [Collection("Sequential")]
    public class RaceIntegrationLaneLogTests : RaceLaneStage
    {
        private const string Merge = "RCI-4-refly-merge", Switch = "RCI-8-save-switch";
        private static readonly Dictionary<string, string> played = new Dictionary<string, string>();

        public RaceIntegrationLaneLogTests() : base("campaign-rival", null)
        {
        }

        public static IEnumerable<object[]> Lanes()
        {
            return Directory.GetFiles(Race1LaneLogTests.Repo("harness", "scenarios"), "RCI-*.toml").OrderBy(f => f)
                .Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });
        }

        private static string Arg(string step, string key)
        {
            Match m = Regex.Match(step, key + " = \"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private string Play(string lane)
        {
            Spec = lane;
            string text;
            if (played.TryGetValue(lane, out text))
                return text;
            string spec = File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", lane + ".toml"));
            string overlay = Regex.Match(spec, "from = \"fixtures/race-overlay/([^\"]*)\"").Groups[1].Value;
            string fixture = Regex.Match(spec, "saveTemplate = \"fixtures/saves/([^\"]*)\"").Groups[1].Value;
            string craft = null;
            bool flying = false, loaded = false;
            double ut = 185740;
            foreach (Match line in Regex.Matches(spec, "^  \\{ cmd = \"(\\w+)\".*$", RegexOptions.Multiline))
            {
                string step = line.Value;
                switch (line.Groups[1].Value)
                {
                    case "LoadGame":
                        if (loaded)
                            Scene(false, true);
                        else
                            Overlay(overlay + "/slot0", fixture);
                        // The one lane that loads into its flight.
                        flying = !loaded && Arg(step, "scene") == null;
                        if (flying)
                            Scene(true);
                        loaded = true;
                        break;
                    case "GoToEditor":
                        craft = Arg(step, "craft");
                        break;
                    case "LaunchFromEditor":
                        Scene(flying = true);
                        break;
                    case "CommitTree":
                    // A Re-Fly kept as the flight that stands.
                    case "AnswerMergeDialog":
                        CommitHop(ut, craft == "CS Flea Probe");
                        break;
                    case "KscAction":
                        break;
                    case "WarpToUT":
                    case "TimeJump":
                        ut = double.Parse(Arg(step, "ut"), System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    case "NewGame":
                        OtherSave(Arg(step, "as"));
                        break;
                    case "RaceCommand":
                        // The step before has left the flight: a recovery, a rewind, a merge, the exit.
                        if (flying)
                            Scene(flying = false);
                        Sync();
                        break;
                    case "ListHandles":
                        if (Arg(step, "kind") == "rivals")
                            ListRivals(ut);
                        else if (Arg(step, "kind") == "board")
                            ListBoard();
                        break;
                    case "MissionMark":
                        Mark(Arg(step, "label"));
                        break;
                }
            }
            return played[lane] = Written;
        }

        private bool IsOfTheRace(string pattern)
        {
            return pattern.Contains("\\[Race") || pattern.Contains("label=rci") || pattern.Contains("rivalGhost") || pattern.Contains("kind=rivals");
        }

        // Asked one by one: a pattern that finds nothing can take seconds, and a broken lane is red at its first.
        private IEnumerable<string> RaceReds(string text)
        {
            return Patterns("required").Where(IsOfTheRace).Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns("forbidden").Where(IsOfTheRace).Where(p => Regex.IsMatch(text, p)));
        }

        [Theory]
        [MemberData(nameof(Lanes))]
        public void EveryRacePattern_ReadsWhatTheGameWrites(string lane)
        {
            string text = Play(lane);
            List<string> reds = RaceReds(text).ToList();
            Assert.True(reds.Count == 0, string.Join("\n", reds) + "\n----\n" + text);
        }

        [Theory]
        [InlineData(Merge, "a file of his is missing", "rival1=(p_2{32}),3,3,9/9", "rival1=$1,3,3,8/9")]
        [InlineData(Merge, "he takes the orbit", "(id=Kerbin/Orbit holders=)p_1{32} names='Ana'", "$1p_22222222222222222222222222222222 names='Bob'")]
        [InlineData(Merge, "his landing is not counted", ".*board row index=\\d+ id=Mun/Landing .*\n", "")]
        [InlineData(Merge, "the flight after the first load stays here", "(rci4-h-committed)", "x$1")]
        [InlineData(Merge, "a share while the first Re-Fly runs", "(.*label=rw6-refly1-started .*\n)", "$1[Parsek][INFO][RaceSync] exported seq=9 flights=1 x\n")]
        [InlineData(Merge, "a share while the second Re-Fly runs", "(.*label=rw6-refly2-started .*\n)", "$1[Parsek][INFO][RaceSync] exported seq=9 flights=1 x\n")]
        [InlineData(Merge, "a shared flight is taken back", "(.*label=rci4-merged .*\n)", "$1[Parsek][INFO][RaceSync] Message posted: 1 shared flight left the game\n")]
        [InlineData(Merge, "his hop is not in the air", "rec=bob-hop ", "rec=bob-station ")]
        [InlineData(Merge, "his hop is a vessel", "vessel=false", "vessel=true")]
        [InlineData(Merge, "a broken chain", "chain=ok", "chain=broken at=1")]
        [InlineData(Switch, "the other save counts as the race", "Gate: not a race save reason=no-mark", "Gate: race save raceId=x")]
        [InlineData(Switch, "the race does not come back", "(sws1-b-started[\\s\\S]*)Gate: race save ", "$1Gate: held ")]
        [InlineData(Switch, "the other save shares", "(.*label=sws1-b-started .*\n)", "$1[Parsek][INFO][RaceSync] exported seq=9 flights=1 x\n")]
        public void ADefect_TurnsTheLaneRed(string lane, string defect, string from, string to)
        {
            string text = Play(lane), broken = Regex.Replace(text, from, to);
            Assert.True(text != broken, defect + ": '" + from + "' is not in what the lane writes");
            Assert.True(RaceReds(broken).Any(), defect + " would pass");
        }
    }
}
