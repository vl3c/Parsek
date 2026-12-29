using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The committed shared folders of <see cref="RaceFixtureFolders"/> (multiplayer T-17) are what the
    /// production writers make today, and read as their README says.
    /// </summary>
    public partial class RaceFolderBuilderTests
    {
        private const string WriteEnv = "PARSEK_WRITE_RACE_FIXTURES";
        private const string Regenerate = "; run this test with " + WriteEnv + "=1, then the RegenerateManifest fact of "
            + "TrajectoryCodecFixtureIdentityTests with PARSEK_WRITE_CODEC_MANIFEST=1";

        private static string CommittedRoot => Path.Combine(FixtureCorpus.RepoRoot(), "harness", "fixtures", "race");

        public static IEnumerable<object[]> CommittedFolders()
        {
            return RaceFixtureFolders.All.Keys.Select(name => new object[] { name });
        }

        private static string[] FilesUnder(string root)
        {
            return !Directory.Exists(root) ? new string[0] : Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        [Theory]
        [MemberData(nameof(CommittedFolders))]
        public void ACommittedFolder_IsWhatTheWritersMakeToday(string name)
        {
            SortedDictionary<string, byte[]> now = RaceFixtureFolders.All[name]().Files();
            string root = Path.Combine(CommittedRoot, name);
            if (Environment.GetEnvironmentVariable(WriteEnv) == "1")
            {
                foreach (string gone in FilesUnder(root).Where(f => !now.ContainsKey(f)))
                    File.Delete(Path.Combine(root, gone));
                foreach (KeyValuePair<string, byte[]> file in now)
                {
                    string path = Path.Combine(root, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
            }
            string[] there = FilesUnder(root);
            string[] other = now.Keys.Except(there).Select(f => "missing " + f)
                .Concat(there.Except(now.Keys).Select(f => "not built " + f))
                .Concat(there.Where(f => now.ContainsKey(f) && !File.ReadAllBytes(Path.Combine(root, f)).SequenceEqual(now[f])).Select(f => "other bytes " + f))
                .ToArray();
            Assert.True(other.Length == 0, name + ": " + string.Join(", ", other) + Regenerate);
        }

        /// <summary>
        /// Per player: the newest standing that reads / the newest whose files are all there, then what the
        /// readers refuse. Every flight of the newest standing is loaded as a rival's game loads it.
        /// </summary>
        [Theory]
        [InlineData("enddate-between", "Ada 1/1|Bela 2/2")]
        [InlineData("friend-loops", "Ada 2/2")]
        [InlineData("holder-gen1", "Ada 1/1|Bela 1/1")]
        [InlineData("holder-gen2", "Ada 1/1|Bela 2/2")]
        [InlineData("holder-gen3", "Ada 1/1|Bela 3/3")]
        [InlineData("noretakes-seen-first", "Ada 1/1|Bela 2/2")]
        [InlineData("rival-station", "Ada 3/3")]
        [InlineData("scoring-marks", "Ada 2/2|Bela 3/3|Cora 2/2 gaps:1")]
        [InlineData("three-rivals", "Ada 2/2|Bela 2/2|Cora 3/3")]
        [InlineData("three-rivals-faults", "Ada 2/2 000002 (1).pstd:conflict-copy 000002 (Ana's conflicted copy 2026-12-22).pstd:conflict-copy"
            + " 000002-conflict-20261222-200000.pstd:conflict-copy|Bela 1/1 000002.pstd:still-arriving|Cora 3/3 chain-broken:3 format-newer")]
        public void ACommittedFolder_ReadsAsItsNoteSays(string name, string expected)
        {
            var folder = new InMemoryRaceFolder();
            string root = Path.Combine(CommittedRoot, name);
            foreach (string file in FilesUnder(root))
                folder.Files[file] = File.ReadAllBytes(Path.Combine(root, file));
            RaceJoinView view;
            string refused;
            Assert.True(RaceJoinView.TryRead(folder, out view, out refused), refused);
            RaceFolderBuilder race = RaceFixtureFolders.All[name]();
            Assert.Equal(expected, string.Join("|", race.Players.Select(p => p.Look.DisplayName + " " + Verdict(folder, p))));

            // A lane's own player gets a seat, and nobody has to move for it.
            RaceJoinRequest request = RaceJoinPlanTests.Request();
            request.JoinAnyway = false;
            RaceJoinPlan plan;
            Assert.True(RaceJoinPlan.TryBuild(request, view, RaceJoinPlanTests.Install(), taken => false, out plan, out refused), refused);
            Assert.Equal(race.Players.Count, plan.Link.SiteSlot);
            Assert.Equal(race.Players.Select((p, i) => i + " " + i), race.Players.Select(p => p.Look.SiteSlot + " " + p.Look.Look));
        }

        /// <summary>What the scoreboard and the lanes count on: who reached what, and when.</summary>
        [Fact]
        public void TheCommittedDates_AreTheOnesFlown()
        {
            Func<string, int, string> dates = (name, player) => string.Join(" ", RaceFixtureFolders.All[name]().Players[player].Newest.Milestones
                .Select(m => m.MilestoneId + "@" + m.UT + ":" + m.RecordingId + "/" + m.Since));
            Assert.Equal("Kerbin/Orbit@43760:ana-orbit/1 ReachedSpace@43720:ana-orbit/1", dates("campaign-noretakes", 0));
            Assert.Equal("Kerbin/Orbit@1200:bob-station/1 Mun/FlagPlant@70300:bob-lander/2 Mun/Landing@70200:bob-lander/2", dates("campaign-rival", 1));
            Assert.Equal("Kerbin/Orbit@1200:bob-station/1", dates("campaign-rival-goes-on", 1));
            Assert.Equal("Kerbin/Orbit@1200:ada-orbit/1 Mun/Flyby@38513:ada-mun/2 ReachedSpace@1160:ada-orbit/1", dates("three-rivals", 0));
            Assert.Equal("Kerbin/Orbit@3200:bela-orbit/2 ReachedSpace@220:bela-hop/1", dates("three-rivals", 1));
            Assert.Equal("Kerbin/Orbit@20200:cora-orbit/3 ReachedSpace@220:cora-hop/1", dates("three-rivals", 2));
            Assert.Equal("ReachedSpace@220:bela-hop/1", dates("holder-gen1", 1));
            Assert.Equal("Kerbin/Orbit@1200:bela-orbit/2 ReachedSpace@220:bela-hop/1", dates("holder-gen2", 1));
            Assert.Equal("Kerbin/Orbit@1200:bela-orbit/2 Mun/Landing@70200:bela-lander/3 ReachedSpace@220:bela-hop/1", dates("holder-gen3", 1));
            Assert.Equal("Kerbin/Orbit@1200:ada-station/1 Mun/FlagPlant@70300:ada-lander/3 Mun/Flyby@38513:ada-mun/2 Mun/Landing@70200:ada-lander/3", dates("rival-station", 0));
            Assert.Equal("Kerbin/Orbit@1200:bob-station/1 Mun/FlagPlant@24300:bob-lander/2 Mun/Landing@24200:bob-lander/2", dates("friend-nearby", 1));
            Assert.Equal("Kerbin/Orbit@1200:bob-tug-1/1", dates("rival-pauses", 1));
            Assert.Equal("Kerbin/Orbit@114200:cora-1/2 ReachedSpace@27760:cora-0/1", dates("weeks-away", 2));
            Assert.Equal("Kerbin/Orbit@117200:dan-1/2 Mun/FlagPlant@808500:dan-9/10 Mun/Landing@808400:dan-9/10 ReachedSpace@30760:dan-0/1", dates("weeks-away", 3));
        }
    }
}
