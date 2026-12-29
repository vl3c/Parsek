using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a race's creator may choose, and what is made of it (multiplayer R1-10).</summary>
    public class RaceCreatePlanTests
    {
        internal static readonly DateTime Now = new DateTime(2026, 12, 22, 18, 30, 5, DateTimeKind.Utc);

        internal static RaceCreateRequest Request()
        {
            return new RaceCreateRequest
            {
                RaceName = " Mun or Bust ",
                DisplayName = "Vera",
                Look = 2,
                SharedFolderPath = "C:\\Sync\\Race",
            };
        }

        internal static RaceInstall Install()
        {
            var difficulty = new ConfigNode("DIFFICULTY");
            difficulty.AddValue("CanQuickLoad", "True");
            difficulty.AddValue("ReentryHeatScale", "0.5");
            var mods = new ConfigNode("MOD_LIST");
            ConfigNode mod = mods.AddNode("MOD");
            mod.AddValue("id", "Parsek");
            mod.AddValue("version", "1.0.3.0");
            return new RaceInstall
            {
                UtcNow = Now,
                GameMode = "CAREER",
                Difficulty = difficulty,
                PartSets = new[] { "making-history", "restock-plus" },
                Calendar = GameCalendar.StockKerbin,
                ParsekVersion = "1.0.3",
                ModList = mods,
                SavesRootLength = 40,
            };
        }

        internal static RaceCreatePlan Plan()
        {
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(Request(), Install(), out plan, out reason), reason);
            return plan;
        }

        private static string Refused(Action<RaceCreateRequest> change, Action<RaceInstall> install = null)
        {
            RaceCreateRequest request = Request();
            change(request);
            RaceInstall facts = Install();
            install?.Invoke(facts);
            RaceCreatePlan plan;
            string reason;
            bool ok = RaceCreatePlan.TryBuild(request, facts, out plan, out reason);
            Assert.Equal(ok, plan != null);
            Assert.Equal(ok, reason == null);
            if (!ok)
                Assert.Contains(reason.Split(' ')[0], RaceSetupReasons.All);
            return reason;
        }

        internal static ConfigNode Parse(byte[] bytes)
        {
            ConfigNode node;
            string reason;
            Assert.True(RaceCfgText.TryParse(bytes, out node, out reason), reason);
            return node;
        }

        [Fact]
        public void TheFilesAndTheMarkSayOneThing()
        {
            RaceCreatePlan plan = Plan();
            RaceManifest race;
            PlayerManifest player;
            RaceLocal local;
            string reason;
            Assert.True(RaceManifestCodec.TryReadRace(Parse(plan.RaceFile), out race, out reason), reason);
            Assert.True(RaceManifestCodec.TryReadPlayer(Parse(plan.PlayerFile), out player, out reason), reason);
            Assert.True(RaceManifestCodec.TryReadLocal(Parse(plan.LocalFile), out local, out reason), reason);

            Assert.True(RaceIds.IsRaceId(plan.Link.RaceId));
            Assert.True(RaceIds.IsPlayerId(plan.Link.PlayerId));
            Assert.Equal(plan.Link.RaceId, race.RaceId);
            Assert.Equal("Mun or Bust", race.Name);
            Assert.Equal(Now, race.CreatedRealTime);
            Assert.Equal("KERBIN", race.Calendar);
            Assert.Equal("CAREER", plan.Link.GameMode);
            Assert.Equal(RaceDifficulty.Digest(race.Difficulty), race.DifficultyDigest);
            Assert.Equal(race.DifficultyDigest, plan.Link.DifficultyDigest);
            // Nothing chosen: the sets the creator has.
            Assert.Equal(new[] { "making-history", "restock-plus" }, race.PartSets);
            Assert.Equal(race.PartSets, plan.Link.PartSets);
            // The newest table this build ships. With none, no key: a frozen id is never named early.
            Assert.Equal(RaceContentTables.CurrentId, race.ContentTableId);
            Assert.Equal(RaceContentTables.CurrentId != null, Parse(plan.RaceFile).HasValue("contentTableId"));
            Assert.Equal(race.ContentTableId, plan.Link.ContentTableId);
            Assert.True(race.AllowUnscoredPlay && plan.Link.AllowUnscoredPlay && race.AllowTeleportTest && plan.Link.AllowTeleportTest);
            Assert.Null(race.EndRealTime);
            // Only the automation seam asks for one.
            Assert.False(race.TestGame);

            Assert.Equal(plan.Link.RaceId, player.RaceId);
            Assert.Equal(plan.Link.PlayerId, player.PlayerId);
            Assert.Equal("Vera", player.DisplayName);
            Assert.Equal(2, player.Look);
            Assert.Equal(0, player.SiteSlot);
            Assert.Equal(0, plan.Link.SiteSlot);
            Assert.Equal("C:\\Sync\\Race", local.SharedFolderPath);
            Assert.Null(local.FirstImportDone);
            Assert.Equal("players/" + player.PlayerId + "/player.cfg", plan.SharedPlayerPath);
            Assert.Equal("Mun or Bust - Vera", plan.SaveName);
            Assert.NotEqual(plan.Link.RaceId, Plan().Link.RaceId);
        }

        [Fact]
        public void ChoicesAreKept()
        {
            RaceCreateRequest request = Request();
            request.AlternateSites = true;
            request.NoRetakes = true;
            request.AllowUnscoredPlay = false;
            request.AllowTeleportTest = false;

            request.TestGame = true;
            request.EndRealTime = Now.AddDays(3);
            request.PartSets = new[] { "restock-plus", "breaking-ground" };
            request.SaveName = "camp-b";
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, Install(), out plan, out reason), reason);
            RaceManifest race;
            Assert.True(RaceManifestCodec.TryReadRace(Parse(plan.RaceFile), out race, out reason), reason);
            Assert.True(race.AlternateSites && race.NoRetakes && plan.Link.AlternateSites);
            Assert.False(race.AllowUnscoredPlay || plan.Link.AllowUnscoredPlay || race.AllowTeleportTest || plan.Link.AllowTeleportTest);

            Assert.True(race.AlternateSites && race.NoRetakes && race.TestGame && plan.Link.AlternateSites);
            Assert.Equal(" testGame=true mods=none", plan.LogTail);
            Assert.Equal(Now.AddDays(3), race.EndRealTime);
            Assert.Equal(new[] { "breaking-ground", "restock-plus" }, race.PartSets);
            Assert.Equal("camp-b", plan.SaveName);
        }

        [Fact]
        public void Refusals()
        {
            Assert.Null(Refused(r => { }));
            Assert.Equal("race-name-empty", Refused(r => r.RaceName = " "));
            Assert.Equal("display-name-empty", Refused(r => r.DisplayName = null));
            Assert.Equal("race-name-too-long", Refused(r => r.RaceName = new string('a', 65)));
            Assert.Null(Refused(r => r.RaceName = new string('a', 64)));
            Assert.Equal("display-name-too-long", Refused(r => r.DisplayName = "Anastasia"));
            Assert.Equal("display-name-too-long", Refused(r => r.DisplayName = "Raketen\ud83d\ude80"));
            Assert.Null(Refused(r => r.DisplayName = " Anastasi "));
            Assert.Null(Refused(r => r.DisplayName = "Rakete\ud83d\ude80"));
            Assert.Null(Refused(r => r.RaceName = "a=b / c <3"));
            // The player's own replays read "Ghost: ship".
            foreach (string own in new[] { "Ghost", " ghOST ", "<Ghost>", "Gho\\st" })
                Assert.Equal("display-name-reserved", Refused(r => r.DisplayName = own));
            Assert.Null(Refused(r => r.DisplayName = "Ghosty"));
            Assert.Null(Refused(r => r.RaceName = "Ghost"));
            foreach (string bad in new[] { "a{b", "a}b", "http://x", "a\tb", "a\nb", "a\0b", "a\ud83d" })
            {
                Assert.Equal("race-name-characters", Refused(r => r.RaceName = bad));
                Assert.Equal("display-name-characters", Refused(r => r.DisplayName = bad));
            }
            // Zero-width, joiner, direction, byte order mark, line and paragraph separator, tag.
            foreach (string bad in new[] { "a\u200bb", "a\u200db", "a\u202eb", "\ufeffa", "a\u2028b", "a\u2029b", "a\udb40\udc41", "\u200b" })
            {
                Assert.Equal("race-name-invisible", Refused(r => r.RaceName = bad));
                Assert.Equal("display-name-invisible", Refused(r => r.DisplayName = bad));
            }
            Assert.Equal("look-invalid", Refused(r => r.Look = -1));
            Assert.Equal("look-invalid", Refused(r => r.Look = RaceSlots.LookCount));
            Assert.Equal("end-date-past", Refused(r => r.EndRealTime = Now));
            Assert.Equal("part-set-unknown", Refused(r => r.PartSets = new[] { "near-future" }));
            Assert.Equal("folder-path-unsafe", Refused(r => r.SharedFolderPath = "Sync\\Race"));
            Assert.Equal("folder-path-unsafe", Refused(r => r.SharedFolderPath = null));
            Assert.Equal("folder-characters", Refused(r => r.SharedFolderPath = "//server/race"));
            Assert.Equal("folder-characters", Refused(r => r.SharedFolderPath = "C:\\Sync {1}\\Race"));
            Assert.Null(Refused(r => r.SharedFolderPath = "\\\\server\\share\\race"));
            Assert.Null(Refused(r => r.AlternateSites = true));
            Assert.Equal("making-history-missing",
                Refused(r => r.AlternateSites = true, i => i.PartSets = new[] { "breaking-ground" }));
            Assert.Equal("kerbin-changed mod:KSCSwitcher", Refused(r => { }, i => i.KerbinDifference = "mod:KSCSwitcher"));
            Assert.Equal("save-path-too-long", Refused(r => { }, i => i.SavesRootLength = 120));
            Assert.Equal("save-path-too-long",
                Refused(r => r.SaveName = new string('a', 31), i => i.SavesRootLength = 101));
            Assert.StartsWith("file-not-readable race.cfg:", Refused(r => { }, i => i.ParsekVersion = "1//2"));
        }

        // No accepted name is known to change; the comparison is for one nobody thought of.
        [Fact]
        public void ANameThatReadsBackDifferent_IsRefusedByName()
        {
            string reason;
            Assert.True(RaceCreatePlan.IsSame("name", "a b", "a b", out reason));
            Assert.Null(reason);
            Assert.False(RaceCreatePlan.IsSame("name", "a\u00a0b", "a b", out reason));
            Assert.Equal("differs:name", reason);
        }

        [Fact]
        public void EveryAcceptedName_ReadsBackAsTyped()
        {
            foreach (string name in new[] { "V\u00e9ra \ud83d\ude80", "= a = b", "a=", "#autoLOC_1", "\\n", "a / b", "a  b", "a\u00a0b", "\u2764\ufe0f" })
            {
                RaceCreateRequest request = Request();
                request.RaceName = request.DisplayName = "\u00a0" + name + " ";
                if (name.Length > RaceText.MaxPlayerNameLength)
                    request.DisplayName = "Vera";
                request.SharedFolderPath = "C:\\" + name.Replace("/", "_").Replace("\\", "_");
                RaceCreatePlan plan;
                string reason;
                Assert.True(RaceCreatePlan.TryBuild(request, Install(), out plan, out reason), reason);
                Assert.Equal(name, Parse(plan.RaceFile).GetValue("name"));
                string player = name.Length > RaceText.MaxPlayerNameLength ? "Vera" : name;
                Assert.Equal(player, Parse(plan.PlayerFile).GetValue("displayName"));
                Assert.Equal(player, Parse(plan.LocalFile).GetValue("displayName"));
                Assert.Equal(request.SharedFolderPath, Parse(plan.LocalFile).GetValue("sharedFolderPath"));
            }
        }

        [Fact]
        public void SaveName_IsASafeFolderNameWithinItsBudget()
        {
            Assert.Equal("a_b_ - #".Replace('#', '_'), RaceNames.BuildSaveName("a/b.", "#", 80));
            string both = RaceNames.BuildSaveName(new string('r', 64), new string('p', 64), 30);
            Assert.Equal(30, both.Length);
            Assert.Equal(new string('r', 14) + " - " + new string('p', 13), both);
            // A short name leaves its room to the other, and the player stays whole.
            Assert.Equal(new string('r', 23) + " - Vera", RaceNames.BuildSaveName(new string('r', 64), "Vera", 30));
            foreach (char bad in System.IO.Path.GetInvalidFileNameChars())
                Assert.DoesNotContain(bad, RaceNames.BuildSaveName("a" + bad, "b", 80));
        }

        [Fact]
        public void Reasons_AreDistinct_AndSomeAreOnlyEverAdded()
        {
            Assert.Equal(RaceSetupReasons.All.Length, RaceSetupReasons.All.Distinct().Count());
            string[] added = { RaceSetupReasons.LeftBehind, RaceSetupReasons.NothingShared };
            Assert.Empty(RaceSetupReasons.All.Intersect(added));
            foreach (System.Reflection.FieldInfo field in typeof(RaceSetupReasons).GetFields(
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic))
            {
                if (field.IsLiteral && !field.Name.EndsWith("Prefix"))
                    Assert.Contains((string)field.GetRawConstantValue(), RaceSetupReasons.All.Concat(added));
            }
        }
    }

    /// <summary>The order of the writes, and that a create which fails leaves nothing (<see cref="ParsekRaceSetup.Run"/>).</summary>
    [Collection("Sequential")]
    public class RaceSetupRunTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public RaceSetupRunTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        internal sealed class FakeSave : IRaceNewSave
        {
            internal readonly List<string> Steps = new List<string>();
            internal readonly InMemoryRaceFolder Folder = new InMemoryRaceFolder();
            internal string FailAt;
            internal bool Throws, DiscardSucceeds = true;
            internal Action BeforeStart;

            public bool Exists { get; set; }
            public IRaceFolder RaceFolder => Folder;
            public bool Create(out string detail) => Step("create", out detail);
            public bool Mark(RaceLink link, out string detail) => Step("mark", out detail);

            internal bool? UnscoredAccepted;

            public bool Start(bool unscoredAccepted)
            {
                UnscoredAccepted = unscoredAccepted;
                BeforeStart?.Invoke();
                Steps.Add("start");
                if (FailAt == "start" && Throws)
                    throw new InvalidOperationException();
                return FailAt != "start";
            }

            public bool Discard()
            {
                Steps.Add("discard");
                return DiscardSucceeds;
            }

            private bool Step(string name, out string detail)
            {
                Steps.Add(name);
                bool fails = FailAt == name;
                detail = fails ? "why" : null;
                if (fails && Throws)
                    throw new InvalidOperationException();
                return !fails;
            }
        }

        private static string Run(FakeSave save, InMemoryRaceFolder shared)
        {
            string reason;
            bool ok = ParsekRaceSetup.Run(RaceCreatePlanTests.Plan(), save, shared, out reason);
            Assert.Equal(ok, reason == null);
            return reason;
        }

        [Fact]
        public void TheSaveIsWholeBeforeTheSharedFolder_AndTheRaceFileIsLast()
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave();
            save.BeforeStart = () =>
            {
                Assert.Equal(new[] { "local.cfg", "race.cfg", "own/player.cfg" }, save.Folder.Writes);
                Assert.Equal(2, shared.Writes.Count);
                Assert.Matches("^players/p_[0-9a-f]{32}/player.cfg$", shared.Writes[0]);
                Assert.Equal("race.cfg", shared.Writes[1]);
            };
            Assert.Null(Run(save, shared));
            Assert.Equal(new[] { "create", "mark", "start" }, save.Steps);
            Assert.Equal(save.Folder.Files["race.cfg"], shared.Files["race.cfg"]);
            Assert.Equal(save.Folder.Files["own/player.cfg"], shared.Files[shared.Writes[0]]);
            Assert.False(shared.Files.ContainsKey("local.cfg"));
            Assert.Contains(log, l => l.Contains("[Race]") && l.Contains("Create: raceId=race_") && l.Contains(" slot=0 look=2")
                && l.EndsWith(" wrote=save," + shared.Writes[0] + ",race.cfg testGame=false mods=none"));
            // The folder's path can hold the player's PC user name.
            Assert.DoesNotContain(log, l => l.Contains("Sync"));
        }

        [Fact]
        public void AnExistingSave_IsNeverTouched()
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave { Exists = true };
            Assert.Equal("save-exists", Run(save, shared));
            Assert.Empty(save.Steps);
            Assert.Empty(save.Folder.Writes);
            Assert.Empty(shared.Writes);
        }

        [Theory]
        [InlineData("create", false, "save-not-created why")]
        [InlineData("create", true, "save-not-created InvalidOperationException")]
        [InlineData("mark", false, "save-not-written why")]
        [InlineData("mark", true, "save-not-written InvalidOperationException")]
        public void AFailedSaveStep_LeavesNothing(string step, bool throws, string expected)
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave { FailAt = step, Throws = throws };
            Assert.Equal(expected, Run(save, shared));
            Assert.Equal("discard", save.Steps.Last());
            Assert.DoesNotContain("start", save.Steps);
            Assert.Empty(shared.Writes);
            Assert.Contains(log, l => l.Contains("[Race]") && l.Contains("Create undone: reason=" + expected));
        }

        [Theory]
        [InlineData("local.cfg")]
        [InlineData("race.cfg")]
        [InlineData("own/player.cfg")]
        public void AFailedLocalFile_LeavesNothing(string file)
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave();
            save.Folder.FailWriteTo = file;
            Assert.Equal("save-not-written io:IOException", Run(save, shared));
            Assert.Equal(new[] { "create", "discard" }, save.Steps);
            Assert.Empty(shared.Writes);
        }

        [Fact]
        public void AFailedSharedWrite_TakesTheSaveAndThePlayerFileBack()
        {
            var shared = new InMemoryRaceFolder { FailWriteTo = "race.cfg" }.With("notes.txt", "mine");
            var save = new FakeSave();
            Assert.Equal("folder-not-written io:IOException", Run(save, shared));
            Assert.Equal(new[] { "create", "mark", "discard" }, save.Steps);
            Assert.Equal(new[] { "notes.txt" }, shared.Files.Keys);
        }

        [Fact]
        public void ARaceThatArrivedMeanwhile_IsKeptAndNamed()
        {
            var shared = new InMemoryRaceFolder().With("race.cfg", "theirs");
            var save = new FakeSave();
            Assert.Equal("folder-has-race already-exists", Run(save, shared));
            Assert.Equal("discard", save.Steps.Last());
            Assert.Equal("theirs", System.Text.Encoding.UTF8.GetString(shared.Files["race.cfg"]));
            Assert.Single(shared.Files);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void WhatCannotBeRemoved_IsSaid(bool folderClean, bool saveClean)
        {
            var shared = new InMemoryRaceFolder { FailWriteTo = "race.cfg", UndoSucceeds = folderClean };
            var save = new FakeSave { DiscardSucceeds = saveClean };
            Assert.Equal("folder-not-written io:IOException left-behind", Run(save, shared));
            Assert.True(shared.Undone);
            Assert.Equal("discard", save.Steps.Last());
        }

        // The game stops dead after the race mark (no shared file yet) or after the shared player.cfg.
        [Theory]
        [InlineData(0, null)]
        [InlineData(1, "folder-has-players")]
        public void WhatACrashLeaves_IsARaceSaveWithNoRaceInTheFolder(int sharedFiles, string createAgain)
        {
            var whole = new InMemoryRaceFolder();
            var save = new FakeSave();
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, save, whole, out reason), reason);
            var crashed = new InMemoryRaceFolder();
            foreach (string path in whole.Writes.Take(sharedFiles))
                crashed.Files[path] = whole.Files[path];

            Assert.Equal("no-race:not-found",
                RaceSession.Open(plan.Link, save.Folder).Runtime.ReadStatus(crashed).FolderName);
            Assert.Equal(createAgain, RaceFolderCheck.CheckForCreate(crashed, 20));
            crashed.Files.Clear();
            Assert.Null(RaceFolderCheck.CheckForCreate(crashed, 20));
        }

        [Fact]
        public void AGameThatDoesNotStart_KeepsTheRaceAndItsSave()
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave { FailAt = "start", Throws = true };
            Assert.Equal("start-failed InvalidOperationException", Run(save, shared));
            Assert.DoesNotContain("discard", save.Steps);
            Assert.False(shared.Undone);
            Assert.True(shared.Files.ContainsKey("race.cfg"));
        }

        [Fact]
        public void AStartThatIsTurnedBack_KeepsTheRaceAndItsSaveToo()
        {
            var shared = new InMemoryRaceFolder();
            var save = new FakeSave { FailAt = "start" };
            Assert.Equal("start-failed", Run(save, shared));
            Assert.DoesNotContain("discard", save.Steps);
            Assert.False(shared.Undone);
        }
    }

    /// <summary>The shared folder's checks before a create.</summary>
    public class RaceFolderCheckTests
    {
        private static string Check(InMemoryRaceFolder folder, int rootLength = 20)
        {
            return RaceFolderCheck.CheckForCreate(folder, rootLength);
        }

        [Fact]
        public void AnEmptyFolder_AndOneWithOtherFiles_WillDo()
        {
            Assert.Null(Check(new InMemoryRaceFolder()));
            Assert.Null(Check(new InMemoryRaceFolder().With("notes.txt", "x").With("players/readme.txt", "x")));
        }

        [Fact]
        public void Refusals()
        {
            Assert.Equal("folder-missing", Check(new InMemoryRaceFolder { CannotWrite = "not-found" }));
            Assert.Equal("folder-not-writable io:UnauthorizedAccessException",
                Check(new InMemoryRaceFolder { CannotWrite = "io:UnauthorizedAccessException" }));
            Assert.Equal("folder-unreadable io:IOException", Check(new InMemoryRaceFolder { FailWith = "io:IOException" }));
            Assert.Equal("folder-has-race", Check(new InMemoryRaceFolder().With("race.cfg", InMemoryRaceFolder.RaceCfg())));
            // Half arrived, damaged or huge: still somebody's race.
            Assert.Equal("folder-has-race", Check(new InMemoryRaceFolder().With("race.cfg", "{")));
            Assert.Equal("folder-has-race",
                Check(new InMemoryRaceFolder().With("race.cfg", new string(' ', RaceCfgText.MaxBytes + 1))));
            Assert.Equal("folder-has-players",
                Check(new InMemoryRaceFolder().WithPlayer(InMemoryRaceFolder.PlayerCfg())));
        }

        [Fact]
        public void PathLengths()
        {
            int longest = RaceFolderCheck.MaxPathLength - RacePaths.LongestSharedPath;
            Assert.Null(Check(new InMemoryRaceFolder(), longest));
            Assert.Equal("folder-path-too-long", Check(new InMemoryRaceFolder(), longest + 1));
            Assert.Equal(RaceFolderCheck.MaxSaveNameLength, RaceFolderCheck.SaveNameBudget(20));
            Assert.Equal(30, RaceFolderCheck.SaveNameBudget(95));
        }
    }

    /// <summary>The rules a race has to meet on an install.</summary>
    public class RaceInstallCheckTests
    {
        [Fact]
        public void DateRuleAndMakingHistory()
        {
            var race = new RaceManifest
            {
                DateUnit = "SECOND", Calendar = "KERBIN", LadderId = "standard-1", SiteTableId = "kerbin-equator-1",
                PartSets = new[] { "restock-plus" },
            };
            var stock = new RaceInstall { PartSets = new string[0] };
            var makingHistory = new RaceInstall { PartSets = new[] { "making-history" } };
            Assert.Null(RaceInstallCheck.Check(race, stock));
            race.AlternateSites = true;
            Assert.Equal("making-history-missing", RaceInstallCheck.Check(race, stock));
            Assert.Null(RaceInstallCheck.Check(race, makingHistory));
            makingHistory.KerbinDifference = "mod:KSCSwitcher";
            Assert.Equal("kerbin-changed mod:KSCSwitcher", RaceInstallCheck.Check(race, makingHistory));
            race.PartSets = new[] { "restock-plus", "near-future" };
            Assert.Equal("part-set-unknown", RaceInstallCheck.Check(race, makingHistory));
            // A race of a newer Parsek names a table this build does not ship.
            race.ContentTableId = "race-content-0";
            Assert.Equal("content-table-unknown", RaceInstallCheck.Check(race, makingHistory));
            race.SiteTableId = "kerbin-equator-2";
            Assert.Equal("site-table-unknown", RaceInstallCheck.Check(race, makingHistory));
            race.LadderId = "standard-2";
            Assert.Equal("ladder-unknown", RaceInstallCheck.Check(race, makingHistory));
            race.DateUnit = "DAY";
            Assert.Equal("date-unit-not-second", RaceInstallCheck.Check(race, makingHistory));
            race.DateUnit = "SECOND";
            race.Calendar = "MARS";
            Assert.Equal("calendar-unknown", RaceInstallCheck.Check(race, makingHistory));
        }
    }
}
