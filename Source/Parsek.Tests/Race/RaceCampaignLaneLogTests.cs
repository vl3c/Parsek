using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The race patterns of the generated campaign lanes (multiplayer T-50, T-57) before they fly, against
    /// the lines the game's own code makes for the ten turns: Ana flies on day 3, Bob the same on day 2, Ana
    /// finds that out, and so on to the Mun. The boards, the holders that change, the exchange's answer and the ghosts are
    /// built by the game; the lines written next to files or stock are typed here and looked up in the source.
    /// </summary>
    public class RaceCampaignLaneLogTests
    {
        private const string Ana = "p_11111111111111111111111111111111", Bob = "p_22222222222222222222222222222222";
        private const string FirstOrbit = "RCA-1-first-orbit", EarlierOrbit = "RCB-1-earlier-orbit", MunFlyby = "RCA-2-mun-flyby", LaterFlyby = "RCB-2-later-mun-flyby",
            MunOrbit = "RCA-3-mun-orbit", LaterOrbit = "RCB-3-later-mun-orbit", MunScience = "RCA-4-mun-science", LaterScience = "RCB-4-mun-science",
            MunLanding = "RCA-5-mun-landing", LastLook = "RCB-5-last-look";
        private const string GateLine = "Gate: race save raceId={0} playerId={1} slot={2} scene=";
        private const string SitesLine = "Sites applied: table={0} home={1} lat=";
        private const string ExportLine = "exported seq={0} flights={1} trees=";
        private const string CopyLine = "copied out seq={0} files={1} of={2}";
        private const string StateLine = "shared folder: state=";
        private const string MirrorLine = "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}";

        private readonly List<string> log = new List<string>();

        private void Say(string tag, string text)
        {
            log.Add("[Parsek][INFO][" + tag + "] " + text);
        }

        /// <summary>One turn of the game: who flies on which day, and the rows of that flight with their seconds after its launch.</summary>
        private sealed class Turn
        {
            public string Lane, Player;
            public int Day;
            public Dictionary<string, double> Rows = new Dictionary<string, double>();
        }

        private static readonly Turn[] Turns =
        {
            new Turn { Lane = FirstOrbit, Player = Ana, Day = 3, Rows = { { "ReachedSpace", 170.25 }, { "Kerbin/Orbit", 210.5 }, { "Kerbin/ReturnFromOrbit", 1150.5 } } },
            new Turn { Lane = EarlierOrbit, Player = Bob, Day = 2, Rows = { { "ReachedSpace", 170.25 }, { "Kerbin/Orbit", 210.5 }, { "Kerbin/ReturnFromOrbit", 1150.5 } } },
            new Turn { Lane = MunFlyby, Player = Ana, Day = 5, Rows = { { "Mun/Flyby", 25000.5 } } },
            new Turn { Lane = LaterFlyby, Player = Bob, Day = 7, Rows = { { "Mun/Flyby", 25000.5 } } },
            new Turn { Lane = MunOrbit, Player = Ana, Day = 9, Rows = { { "Mun/Orbit", 25500.5 }, { "Mun/ReturnFromOrbit", 59000.5 } } },
            new Turn { Lane = LaterOrbit, Player = Bob, Day = 10, Rows = { { "Mun/Orbit", 25500.5 }, { "Mun/ReturnFromOrbit", 59000.5 } } },
            new Turn { Lane = MunScience, Player = Ana, Day = 13 },
            new Turn { Lane = LaterScience, Player = Bob, Day = 14 },
            new Turn { Lane = MunLanding, Player = Ana, Day = 17, Rows = { { "Mun/Landing", 30000.5 }, { "Mun/SurfaceEVA", 30100.5 }, { "Mun/ReturnFromSurface", 64000.5 } } },
            new Turn { Lane = LastLook, Player = Bob },
        };

        /// <summary>The board after the first <paramref name="flown"/> turns.</summary>
        private static RaceBoard Board(string local, int flown)
        {
            var world = new BoardFixture { TestGame = true };
            foreach (string player in new[] { Ana, Bob })
                world.Of(player).Look.DisplayName = player == Ana ? "Ana" : "Bob";
            foreach (Turn turn in Turns.Take(flown))
                foreach (KeyValuePair<string, double> row in turn.Rows)
                    world.Reached(turn.Player, row.Key, (turn.Day - 1) * 21600 + 360 + row.Value);
            return world.Board(local);
        }

        private void ListHandles(List<KeyValuePair<string, string>> payload, ListHandlesKind kind, IEnumerable<string> lines)
        {
            // As the applier writes it (ParsekTestCommandAddon.ListHandles.cs).
            Say("TestCommands", string.Format("listhandles kind={0} count={1} truncated={2}{3}", TestCommandListHandles.KindToken(kind),
                TestCommandListHandles.CountFromPayload(payload, kind), TestCommandListHandles.TruncatedFromPayload(payload),
                TestCommandListHandles.ChainsLogTail(payload, kind)));
            foreach (string line in lines)
                Say("TestCommands", line);
        }

        private void Rivals(string rival, int flights, bool inFlight, double altitude = 81234.5)
        {
            var reading = new RivalsReading
            {
                RaceRuns = true, LaneExists = inFlight,
                Rivals = new List<RivalRow> { new RivalRow { PlayerId = rival, SiteSlot = 0, Look = 0, AppliedSeq = 1, Recordings = flights, FilesDone = 3, FilesTotal = 3 } },
                Ghosts = new List<RivalGhostRow>(),
            };
            if (inFlight)
                reading.Ghosts.Add(new RivalGhostRow { PlayerId = rival, RecordingId = "r1", BodyName = "Kerbin", Altitude = altitude, Verdict = "play", HasMesh = true });
            List<KeyValuePair<string, string>> payload = TestCommandRivalsReadback.BuildPayload(reading);
            ListHandles(payload, ListHandlesKind.Rivals, TestCommandRivalsReadback.LogLines(payload, ListHandlesKind.Rivals));
        }

        /// <summary>One exchange with its board and its mark; returns what the player has been told since.</summary>
        private RaceTold Exchange(string mark, string me, RaceTold told, RaceBoard board, bool exports, bool rivalFlew)
        {
            Say("RaceSync", string.Format(MirrorLine, 1, 1, "ok", 0, 0, 0));
            if (exports)
            {
                Say("RaceSync", string.Format(ExportLine, 2, 2) + "2 bytes=1");
                Say("RaceSync", StateLine + "Sending left=1");
                // Three files are new, six went out with an earlier share (RaceSyncCopyOutTests).
                Say("RaceSync", string.Format(CopyLine, 2, 3, 9));
                Say("RaceSync", StateLine + "UpToDate left=0");
            }
            RaceNews news = RaceMessages.Since(told, board, me, GameCalendar.StockKerbin, false);
            foreach (string change in news.Changes)
                Say("RaceBoard", change);
            var rivals = new List<RivalStandingVerdict>();
            if (rivalFlew)
                rivals.Add(new RivalStandingVerdict { PlayerId = me == Ana ? Bob : Ana, AppliedSeq = 2, Shared = new Standing { Recordings = { new StandingRecording { Id = "r1" } } }, FilesDone = 3, FilesTotal = 3 });
            Say("TestCommands", TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload("2026-12-23T18:00:00Z", null, rivals)));
            Rivals(me == Ana ? Bob : Ana, rivalFlew ? 1 : 0, false);
            List<KeyValuePair<string, string>> payload = TestCommandBoardReadback.BuildPayload(board, new RaceManifest { TestGame = true });
            ListHandles(payload, ListHandlesKind.Board, TestCommandBoardReadback.LogLines(payload, ListHandlesKind.Board));
            Say("TestCommands", TestCommandMissionMark.FormatMarkMessage(mark, 12.5));
            return news.Told;
        }

        private string Play(string lane)
        {
            int turn = Array.FindIndex(Turns, t => t.Lane == lane);
            string me = Turns[turn].Player;
            string mark = lane.Substring(0, 5).Replace("-", "").ToLowerInvariant();
            Say("Race", string.Format(GateLine, "race_1", me, me == Ana ? 0 : 2) + "SPACECENTER mark=True");
            Say("RaceSites", string.Format(SitesLine, "kerbin-equator-1", me == Ana ? 0 : 2) + "-0.0740");
            // What a save was told is in its local.cfg, so a lane goes on from the player's last one.
            RaceTold told = turn < 2 ? null : RaceTold.Read(RaceMessages.Since(null, Board(me, turn - 1), me, GameCalendar.StockKerbin, false).Told.Write());
            told = Exchange(mark + "-synced", me, told, Board(me, turn), false, turn > 0);
            if (lane != LastLook)
                Exchange(mark + "-shared", me, told, Board(me, turn + 1), true, turn > 0);
            if (lane == EarlierOrbit)
            {
                Rivals(Ana, 1, true);
                Say("TestCommands", TestCommandMissionMark.FormatMarkMessage(mark + "-looked", 43960));
            }
            return string.Join("\n", log) + "\n";
        }

        private static string[] Patterns(string lane, string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", lane + ".toml")), key);
        }

        private static List<string> Reds(string lane, string text)
        {
            return Patterns(lane, "required").Where(IsOfTheRace).Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns(lane, "forbidden").Where(IsOfTheRace).Where(p => Regex.IsMatch(text, p))).ToList();
        }

        /// <summary>The rest is the CS lane's own, which has flown.</summary>
        private static bool IsOfTheRace(string pattern)
        {
            return pattern.Contains("\\[Race") || pattern.Contains("label=rc") || pattern.Contains("listhandles");
        }

        [Theory]
        [InlineData(FirstOrbit, 11)]
        [InlineData(EarlierOrbit, 16)]
        [InlineData(MunFlyby, 17)]
        [InlineData(LaterFlyby, 15)]
        [InlineData(MunOrbit, 18)]
        [InlineData(LaterOrbit, 20)]
        [InlineData(MunScience, 18)]
        [InlineData(LaterScience, 18)]
        [InlineData(MunLanding, 24)]
        [InlineData(LastLook, 16)]
        public void EveryRacePattern_ReadsWhatTheGameWrites(string lane, int required)
        {
            Assert.Empty(Reds(lane, Play(lane)));
            Assert.Equal(required, Patterns(lane, "required").Count(IsOfTheRace));
        }

        [Theory]
        [InlineData(EarlierOrbit, "Ana's flight is not on the board", "(kind=board )count=3 ([\\s\\S]*rcb1-synced)", "$1count=1 $2")]
        [InlineData(EarlierOrbit, "a file of hers is not here", ",2,1,3/3", ",2,1,2/3")]
        [InlineData(EarlierOrbit, "Bob is not told", ".*Holder changed: milestone=Kerbin/Orbit.*\n", "")]
        [InlineData(EarlierOrbit, "Bob is told twice", "(.*Holder changed: milestone=Kerbin/Orbit.*\n)", "$1$1")]
        [InlineData(EarlierOrbit, "he does not get the row", "(Kerbin/Orbit holders=)" + Bob + " names='Bob'", "$1" + Ana + " names='Ana'")]
        [InlineData(EarlierOrbit, "a file of his stays behind", "state=UpToDate left=0", "state=Held reason=own-files left=0")]
        [InlineData(EarlierOrbit, "no file of his is copied", "files=3 of=9", "files=0 of=9")]
        [InlineData(EarlierOrbit, "no ghost over the pad", "lane=on ghosts=1", "lane=on ghosts=0")]
        [InlineData(EarlierOrbit, "the ghost stands on the ground", "alt=8123[45]", "alt=75")]
        [InlineData(EarlierOrbit, "the ghost can be hit", "colliders=0", "colliders=2")]
        [InlineData(EarlierOrbit, "the wrong site", "home=2", "home=0")]
        [InlineData(FirstOrbit, "somebody holds a row before the first flight", "count=0 ", "count=2 ")]
        [InlineData(FirstOrbit, "the first is nobody's", "holders=" + Ana, "holders=none")]
        [InlineData(FirstOrbit, "a broken chain", "chain=ok", "chain=broken at=1")]
        [InlineData(MunFlyby, "Ana is not told what she lost", ".*Holder changed: milestone=ReachedSpace.*\n", "")]
        [InlineData(MunFlyby, "Ana still has it", "holders=" + Bob + " names='Bob'", "holders=" + Ana + " names='Ana'")]
        [InlineData(MunFlyby, "her flyby is on no board", "Mun/Flyby holders=" + Ana + " names='Ana'", "Mun/Flyby holders=none names=''")]
        [InlineData(LaterFlyby, "Bob is not told of her flyby", ".*Holder changed: milestone=Mun/Flyby.*\n", "")]
        [InlineData(LaterFlyby, "his later flyby takes the row", "Mun/Flyby holders=" + Ana + " names='Ana'", "Mun/Flyby holders=" + Bob + " names='Bob'")]
        [InlineData(MunScience, "a later flight loses a row", "held=6", "held=5")]
        [InlineData(MunLanding, "she is told of her landing twice", "(.*Holder changed: milestone=Mun/Landing.*\n)", "$1$1")]
        [InlineData(LastLook, "a row is missing at the end", "Mun/ReturnFromSurface holders=" + Ana, "Mun/ReturnFromSurface holders=none")]
        [InlineData(LastLook, "Bob is not told of the landing", ".*Holder changed: milestone=Mun/Landing.*\n", "")]
        public void ADefect_TurnsTheLaneRed(string lane, string defect, string line, string instead)
        {
            string played = Play(lane), changed = Regex.Replace(played, line, instead);
            Assert.True(changed != played, defect + ": nothing to change");
            Assert.True(Reds(lane, changed).Count > 0, defect + " passes the lane");
        }

        /// <summary>The words of the lines that are typed here, in the source of what writes them.</summary>
        [Theory]
        [InlineData("ParsekRaceBoot.cs", GateLine)]
        [InlineData("RaceSites.cs", SitesLine)]
        [InlineData("RaceSync.Export.cs", ExportLine)]
        [InlineData("RaceSync.CopyOut.cs", CopyLine)]
        [InlineData("RaceSyncDriver.cs", MirrorLine)]
        [InlineData("RaceSyncDriver.cs", StateLine)]
        [InlineData("RaceSync.cs", "RaceBoard\", lines[i]);")]
        [InlineData("ParsekTestCommandAddon.ListHandles.cs", "listhandles kind={0} count={1} truncated={2}{3}")]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }
    }
}
