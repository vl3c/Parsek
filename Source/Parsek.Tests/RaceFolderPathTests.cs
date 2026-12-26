using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a pasted shared folder path becomes (multiplayer R7-01), in each of the three places one is typed.</summary>
    [Collection("Sequential")]
    public class RaceFolderPathTests
    {
        private const string Good = "C:\\Sync\\Our game";

        [Theory]
        [InlineData(Good, Good)]
        // Blanks and line breaks around it.
        [InlineData("  C:\\Sync\\Our game \r\n", Good)]
        [InlineData("\u00a0\tC:\\Sync\\Our game\u00a0", Good)]
        // Windows' "Copy as path", and what a chat or a document makes of its quotes.
        [InlineData("\"C:\\Sync\\Our game\"", Good)]
        [InlineData(" \" C:\\Sync\\Our game \" ", Good)]
        [InlineData("'C:\\Sync\\Our game'", Good)]
        [InlineData("\u201cC:\\Sync\\Our game\u201d", Good)]
        [InlineData("\u201eC:\\Sync\\Our game\u201c", Good)]
        [InlineData("\u201eC:\\Sync\\Our game\u201d", Good)]
        [InlineData("\u2018C:\\Sync\\Our game\u2019", Good)]
        [InlineData("\"C:\\Sync\\Our game\\\"", Good)]
        // A direction mark in front, from the properties of a file.
        [InlineData("\u202aC:\\Sync\\Our game", Good)]
        // A link.
        [InlineData("file:///C:/Sync/Our%20game", Good)]
        [InlineData("FILE:///C:/Sync/Our%20game/", Good)]
        [InlineData("\"file:///C:/Sync/Our game\"", Good)]
        [InlineData("file:///D:/Rac%C8%9Be/50%25", "D:\\Rac\u021be\\50%")]
        [InlineData("file:///home/vera/Our%20game", "/home/vera/Our game")]
        [InlineData("file://localhost/C:/Sync/Our%20game", Good)]
        [InlineData("file://C:/Sync/Our%20game", Good)]
        [InlineData("file:/C:/Sync/Our%20game", Good)]
        [InlineData("file://localhost/home/vera/race", "/home/vera/race")]
        [InlineData("file:/home/vera/race", "/home/vera/race")]
        [InlineData("file:///Users/vera/Our%20game/", "/Users/vera/Our game")]
        // A link to a folder of the network, in each way programs write it.
        [InlineData("file:///\\\\nas\\race", "\\\\nas\\race")]
        [InlineData("file://nas/race", "\\\\nas\\race")]
        [InlineData("file:////nas/race", "\\\\nas\\race")]
        [InlineData("file://///nas/race", "\\\\nas\\race")]
        [InlineData("file:\\\\nas\\race", "\\\\nas\\race")]
        [InlineData("\"FILE://nas/Our%20games/race/\"", "\\\\nas\\Our games\\race")]
        [InlineData("file://localhost//nas/race", "\\\\nas\\race")]
        [InlineData("file://192.168.1.5/race", "\\\\192.168.1.5\\race")]
        // Separators at its end, but not a root's.
        [InlineData("C:\\Sync\\Our game\\", Good)]
        [InlineData("C:\\Sync\\Our game\\\\ ", Good)]
        [InlineData("d:/Sync/Race/", "d:/Sync/Race")]
        [InlineData("\\\\nas\\race\\", "\\\\nas\\race")]
        [InlineData("/home/vera/race/", "/home/vera/race")]
        [InlineData("C:\\", "C:\\")]
        [InlineData("/", "/")]
        // Only what stands around the path: a name may hold a quote, a blank, a percent sign.
        [InlineData("/home/vera/'our' \"game", "/home/vera/'our' \"game")]
        [InlineData("C:\\Sync\\Vera's  game", "C:\\Sync\\Vera's  game")]
        [InlineData("C:\\Sync\\100%20", "C:\\Sync\\100%20")]
        public void APastedPathCorrectsItself(string typed, string expected)
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "en-US", "de-DE" })
                {
                    Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                    Assert.Equal(expected, RaceSavePlan.CleanFolderPath(typed));
                    // What the field then shows stays as it is when it is read again.
                    Assert.Equal(expected, RaceSavePlan.CleanFolderPath(expected));
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Theory]
        [InlineData(null, "", "folder-path-unsafe")]
        [InlineData(" \"\" ", "", "folder-path-unsafe")]
        [InlineData("\"", "\"", "folder-path-unsafe")]
        [InlineData("\"C:\\Sync", "\"C:\\Sync", "folder-path-unsafe")]
        [InlineData("\"C:\\Sync'", "\"C:\\Sync'", "folder-path-unsafe")]
        [InlineData("\"\"C:\\Sync\"\"", "\"C:\\Sync\"", "folder-path-unsafe")]
        [InlineData("\"Sync\\Race\"", "Sync\\Race", "folder-path-unsafe")]
        [InlineData("file:///", "", "folder-path-unsafe")]
        [InlineData("file:///Sync/..", "/Sync/..", "folder-path-unsafe")]
        [InlineData("file:///C:/Sync%0ARace", "C:\\Sync\nRace", "folder-characters")]
        [InlineData("file:///C:/%7B1%7D", "C:\\{1}", "folder-characters")]
        [InlineData("file://", "", "folder-path-unsafe")]
        [InlineData("file:", "", "folder-path-unsafe")]
        [InlineData("file:Sync/Race", "file:Sync/Race", "folder-path-unsafe")]
        [InlineData("https://example.com/race", "https://example.com/race", "folder-characters")]
        public void WhatIsStillNoPathKeepsItsReason(string typed, string kept, string reason)
        {
            string folder;
            Assert.Equal(reason, RaceSavePlan.CheckFolderPath(typed, out folder));
            Assert.Equal(kept, folder);
        }

        /// <summary>Continue has no field: it opens what one of these kept.</summary>
        [Fact]
        public void CreateJoinAndSettingsKeepTheSamePath()
        {
            const string typed = "\"C:\\Sync\\Our game\\\"\n";
            string reason;
            RaceCreateRequest create = RaceCreatePlanTests.Request();
            create.SharedFolderPath = typed;
            RaceCreatePlan created;
            Assert.True(RaceCreatePlan.TryBuild(create, RaceCreatePlanTests.Install(), out created, out reason), reason);

            RaceJoinPlan joined = RaceJoinPlanTests.Plan(new RaceJoinRequest { SharedFolderPath = typed, DisplayName = "Dan" }, RaceJoinPlanTests.Shared());

            var opened = new List<string>();
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg()).With("race.cfg", InMemoryRaceFolder.RaceCfg());
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", InMemoryRaceFolder.RaceCfg()).WithPlayer(InMemoryRaceFolder.PlayerCfg());
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), own);
            Assert.True(RacePlayerSettings.TrySetFolder(session, typed, false, own, path =>
            {
                opened.Add(path);
                return shared;
            }, out reason), reason);

            Assert.Equal(new[] { Good, Good, Good }, new[] { created.SharedFolderPath, joined.SharedFolderPath, session.Local.SharedFolderPath });
            Assert.All(new[] { created.LocalFile, joined.LocalFile, own.Files["local.cfg"] },
                file => Assert.Equal(Good, RaceCreatePlanTests.Parse(file).GetValue("sharedFolderPath")));
            Assert.All(opened, path => Assert.Equal(Good, path));
        }

        [Fact]
        public void NamesAreNotCorrected()
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.RaceName = "\"Mun\"/";
            request.DisplayName = "'Vera'";
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, RaceCreatePlanTests.Install(), out plan, out reason), reason);
            Assert.Equal("\"Mun\"/", RaceCreatePlanTests.Parse(plan.RaceFile).GetValue("name"));
            Assert.Equal("'Vera'", RaceCreatePlanTests.Parse(plan.PlayerFile).GetValue("displayName"));
        }
    }
}
