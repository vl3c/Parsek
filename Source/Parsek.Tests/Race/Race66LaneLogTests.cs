using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The pair RACE-66a and RACE-66b (plan R9, step R9-06) before it flies: both halves over their committed
    /// careers and one shared folder, with the game's own exchange, counting and comparing. Ana's hop is made by
    /// hand with the notes that the running game takes of one.
    ///
    /// <para>What the two shared, with what each half wrote, is <c>harness/lib/testdata/racestats/</c>, over which
    /// <c>test_racestats.py</c> counts the same flights by rules of its own. It is written anew with
    /// <c>PARSEK_WRITE_RACE_STATS=1</c>; else this class fails when the numbers in it are not the ones of today.</para>
    /// </summary>
    [Collection("Sequential")]
    public class Race66LaneLogTests : RaceLaneStage
    {
        private const string HalfA = "RACE-66a-numbers-counted", HalfB = "RACE-66b-numbers-counted";
        private const string AnaSave = "cs-career-mun1", BobSave = "depot-route-recorded-career";
        private const string Ana = "p_11111111111111111111111111111111", Bob = "p_22222222222222222222222222222222";

        // Both halves by one play; the files of the shared folder by their paths.
        private static string anasLog, bobsLog;
        private static Dictionary<string, byte[]> folder;

        public Race66LaneLogTests() : base("campaign-start", null) { }

        private static Recording Hop()
        {
            Recording rec = new FlightMaker("rec_" + new string('0', 32), 60000).Stand(3).Air(40, 0, 0.05, 9000).Note(FlightNoteKind.GForce, 6.3)
                .Air(150, 0, 0.1, 80).Air(2, 0, 0.1, 72).Note(FlightNoteKind.Touchdown, 5.7).Roll(13, 0, 0.1, 70).Ends(TerminalState.Recovered).Rec;
            rec.TreeId = "tree_" + new string('0', 32);
            rec.VesselName = "Jumping Flea";
            rec.ExplicitStartUT = 60000;
            rec.ExplicitEndUT = 60208;
            rec.MergeState = MergeState.Immutable;
            rec.RecordedVesselGuid = new string('7', 32);
            rec.StartSituation = "Prelaunch";
            rec.LaunchSiteName = "LaunchPad";
            return rec;
        }

        private void Play()
        {
            if (folder != null)
                return;
            string ana = "", bob = "";
            int from = 0;
            void Said(ref string half)
            {
                half += Written.Substring(from);
                from = Written.Length;
            }

            CountsFlights();
            Overlay("cs-career/slot0", AnaSave);
            Sync();
            Mark("race66-in");
            LeaveSave();
            Said(ref ana);
            Overlay("cs-career/slot2", BobSave);
            Sync();
            Mark("race66-in");
            Step();
            SyncNow();
            Mark("race66-counted");
            Said(ref bob);

            LoadOther(AnaSave, true);
            CommitFlight(Hop());
            Scene(false);
            Sync();
            Mark("race66-flown");
            Step();
            SyncNow();
            Mark("race66-counted");
            SyncNow();
            Mark("race66-met");
            Said(ref ana);
            LoadOther(BobSave);
            SyncNow();
            Mark("race66-met");
            Said(ref bob);

            folder = Directory.GetFiles(SharedPath, "*", SearchOption.AllDirectories)
                .ToDictionary(file => file.Substring(SharedPath.Length + 1).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
            anasLog = ana;
            bobsLog = bob;
        }

        private string PlayHalf(string half)
        {
            Play();
            Spec = half;
            return half == HalfA ? anasLog : bobsLog;
        }

        [Theory]
        [InlineData(HalfA, 5)]
        [InlineData(HalfB, 4)]
        public void EveryPattern_ReadsWhatTheGameWrites(string half, int required)
        {
            string text = PlayHalf(half);
            Assert.True(Reds(text).Count == 0, string.Join("\n", Reds(text)) + "\n----\n" + text);
            Assert.Equal(required, Patterns("required").Length);
        }

        [Theory]
        [InlineData(HalfA, "another seat", "playerId=p_1{32} slot=0", "playerId=" + Ana + " slot=1")]
        [InlineData(HalfA, "the hop is not out", "exported seq=(\\d+) flights=15", "exported seq=$1 flights=14")]
        [InlineData(HalfA, "the hop is not counted", "flights counted: flights=15", "flights counted: flights=14")]
        [InlineData(HalfA, "an entry is not asked", "notAsked=none", "notAsked=1 (peak)")]
        [InlineData(HalfA, "a file of his is missing", "rival1=(p_2{32},\\d+,22),(\\d+)/\\d+", "rival1=$1,$2/99")]
        [InlineData(HalfA, "another number", "fastest-docking=(p_2{32})@16080", "fastest-docking=$1@17160")]
        [InlineData(HalfA, "another holder", "fastest-ship=p_1{32}", "fastest-ship=" + Bob)]
        [InlineData(HalfA, "a record is missing", " supply-flight=\\S+", "")]
        [InlineData(HalfB, "another seat", "playerId=p_2{32} slot=2", "playerId=" + Bob + " slot=1")]
        [InlineData(HalfB, "a flight is not counted", "flights counted: flights=22", "flights counted: flights=21")]
        [InlineData(HalfB, "an entry is not asked", "notAsked=none", "notAsked=1 (peak)")]
        [InlineData(HalfB, "a file of hers is missing", "rival1=(p_1{32},\\d+,15),(\\d+)/\\d+", "rival1=$1,$2/99")]
        [InlineData(HalfB, "another number", "splashdown/Kerbin=(p_1{32})@59958", "splashdown/Kerbin=$1@59959")]
        [InlineData(HalfB, "a record is shared that is not", "supply-flight=p_2{32}", "supply-flight=" + Ana + "," + Bob)]
        public void EveryDefect_IsRed(string half, string defect, string from, string to)
        {
            AssertRed(PlayHalf(half), defect, from, to);
        }

        [Theory]
        [InlineData(HalfA)]
        [InlineData(HalfB)]
        public void EveryForbiddenPattern_ReadsItsLine(string half)
        {
            string text = PlayHalf(half);
            AssertEveryForbiddenReads(text,
                new[] { "RaceStats", "x", "race66-met", "ERROR" },
                new[] { "RaceSync", "left the game x", "race66-met" },
                new[] { "RaceSync", "own mirror: standings=2 latest=2 chain=broken gaps=0 ignored=0 refused=0", "race66-met" },
                new[] { "RaceSync", "rival: player=" + Bob + " outcome=Refused x", "race66-met" },
                new[] { "RaceSync", "rival's standing withdrawn: player=" + Bob, "race66-met" },
                new[] { "RaceSync", "not copied out: seq=2 x", "race66-met" },
                new[] { "RaceSync", "put back into the shared folder x", "race66-met" },
                new[] { "RaceStats", "flight not read: rec=r1 reason=no-samples", "race66-counted", "VERBOSE" },
                new[] { "RaceStats", "numbers passed over: player=" + Bob + " count=1 reasons=x", "race66-met" },
                new[] { "RaceStats", "Records compared: players=2 lines=155 numbers=57 notCounting=1 olderRule=0 held none", "race66-met" });
        }

        /// <summary>Both boards name the same holders with the same values: the texts are one.</summary>
        [Fact]
        public void BothBoardsNameTheSameHolders()
        {
            Play();
            string Last(string log) => log.Split('\n').Last(l => l.Contains("Records compared: ")).Split(new[] { " held " }, StringSplitOptions.None)[1];
            Assert.Contains("hardest-landing=" + Ana + "@5.7 ", Last(anasLog) + " ");
            Assert.Equal(Last(anasLog), Last(bobsLog));
        }

        // ------------------------------------------------------------------ the folder for the harness

        /// <summary>A standing of each player, the newest, and what it names but the craft, which hold no number.</summary>
        private static Dictionary<string, byte[]> Kept()
        {
            string[] standings = folder.Keys.Where(path => path.EndsWith(".pstd", StringComparison.Ordinal)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            string[] newest = standings.GroupBy(path => path.Split('/')[1]).Select(group => group.Last()).ToArray();
            return folder.Where(file => !file.Key.EndsWith("_ghost.craft", StringComparison.Ordinal) && (!standings.Contains(file.Key) || newest.Contains(file.Key)))
                .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
        }

        private static string Numbers(string log) => string.Join("\n", log.Split('\n').Where(l => l.Contains("[RaceStats] Records compared: "))) + "\n";

        private static List<string> StatsOf(Dictionary<string, byte[]> files)
        {
            var rows = new List<string>();
            foreach (KeyValuePair<string, byte[]> file in files.Where(f => f.Key.EndsWith(".pstd", StringComparison.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                Assert.True(StandingCodec.TryRead(file.Value, out Standing standing, out string reason), file.Key + ": " + reason);
                rows.AddRange(standing.Stats.Select(s => file.Key.Split('/')[1] + " " + s.Id + " " + s.RuleNumber + " " + s.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " " + s.UT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + s.RecordingId));
            }
            return rows;
        }

        [Fact]
        public void TheFolderOfThePythonSide_HasTheNumbersOfToday()
        {
            Play();
            string to = Race1LaneLogTests.Repo("harness", "lib", "testdata", "racestats");
            Dictionary<string, byte[]> now = Kept();
            if (Environment.GetEnvironmentVariable("PARSEK_WRITE_RACE_STATS") == "1")
            {
                if (Directory.Exists(to))
                    Directory.Delete(to, true);
                foreach (KeyValuePair<string, byte[]> file in now)
                {
                    string path = Path.Combine(to, "folder", file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
                File.WriteAllText(Path.Combine(to, "ana.log"), Numbers(anasLog));
                File.WriteAllText(Path.Combine(to, "bob.log"), Numbers(bobsLog));
            }
            string from = Path.Combine(to, "folder");
            Dictionary<string, byte[]> there = Directory.GetFiles(from, "*", SearchOption.AllDirectories)
                .ToDictionary(file => file.Substring(from.Length + 1).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
            Assert.Equal(now.Keys.Where(p => p.EndsWith(".prec", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal),
                there.Keys.Where(p => p.EndsWith(".prec", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal));
            Assert.Equal(StatsOf(now), StatsOf(there));
            Assert.Equal(Numbers(anasLog).Split('\n').Reverse().Skip(1).First(), File.ReadAllText(Path.Combine(to, "ana.log")).Split('\n').Reverse().Skip(1).First());
            Assert.Equal(Numbers(bobsLog).Split('\n').Reverse().Skip(1).First(), File.ReadAllText(Path.Combine(to, "bob.log")).Split('\n').Reverse().Skip(1).First());
        }
    }
}
