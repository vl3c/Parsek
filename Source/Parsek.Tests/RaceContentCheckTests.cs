using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What counts as a difference from the race's tree and parts, and how a player reads it (multiplayer R1-20).</summary>
    public class RaceContentCheckTests
    {
        private static readonly string[] AllSets = RacePartSets.All;

        private static RaceContentDiff Compare(Action<RaceContentSeen> change = null, string mode = "CAREER", bool bypass = false,
            string[] sets = null, string source = "stock")
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen(source);
            change?.Invoke(seen);
            return RaceContentCheck.Compare(SyntheticRaceContent.Table(), seen, mode, bypass, sets ?? AllSets);
        }

        private static string Kinds(RaceContentDiff diff) => string.Join(" ", diff.Differences);

        private static RaceSeenPart Part(RaceContentSeen seen, string name) => seen.Parts.Single(p => p.Name == name);

        private static void ChangeNode(RaceContentSeen seen, string id, Action<RaceTechNode> change)
        {
            RaceTechNode old = seen.Nodes.Single(n => n.Id == id);
            var node = new RaceTechNode { Id = old.Id, Cost = old.Cost, AnyToUnlock = old.AnyToUnlock, HideEmpty = old.HideEmpty, Parents = old.Parents };
            change(node);
            seen.Nodes[seen.Nodes.IndexOf(old)] = node;
        }

        private static void ChangeConfig(RaceContentSeen seen, string part, Action<ConfigNode> change)
        {
            SyntheticRaceContent.Part made = SyntheticRaceContent.Parts("stock").Single(p => p.Name == part);
            change(made.Config);
            Part(seen, part).Values = GameplayFingerprint.Read(made.Config, made.Cost);
        }

        [Theory]
        [InlineData("stock", "CAREER")]
        [InlineData("restock", "CAREER")]
        [InlineData("restock-plus", "SCIENCE_SANDBOX")]
        [InlineData("restock-plus", "SANDBOX")]
        public void EveryKnownInstallPasses(string source, string mode)
        {
            RaceContentDiff diff = Compare(null, mode, source: source);
            Assert.Equal("", Kinds(diff));
            Assert.False(diff.TreeDiffers);
            Assert.Empty(diff.Changed);
        }

        [Fact]
        public void WhatOnlyThisInstallHas_IsNoDifference()
        {
            Assert.Empty(Compare(seen =>
            {
                seen.Nodes.Add(new RaceTechNode { Id = "modNode", Cost = "5", Parents = new[] { "start" } });
                seen.Upgrades.Add("modUpgrade", "modNode|5");
                seen.Experiments.Add("modScience", "1|1|1");
                seen.Bodies.Add("Rock", "1|1|1|1|1|1|1");
                seen.Resources.Add("Karbonite", "1|1|1|a|b");
            }).Differences);
        }

        [Fact]
        public void WhatOfAnExpansionIsNotInstalled_IsNoDifference()
        {
            Assert.Empty(Compare(seen =>
            {
                seen.Parts.Remove(Part(seen, "rotor"));
                seen.Parts.Remove(Part(seen, "probeCore"));
                seen.Experiments.Clear();
                seen.Upgrades.Clear();
            }).Differences);
        }

        public static IEnumerable<object[]> TreeChanges()
        {
            Func<Action<RaceTechNode>, Action<RaceContentSeen>> general = change => seen => ChangeNode(seen, "general", change);
            yield return new object[] { "NodeMissing:heavy", (Action<RaceContentSeen>)(s => s.Nodes.RemoveAll(n => n.Id == "heavy")) };
            yield return new object[] { "NodeCost:general", general(n => n.Cost = "10") };
            yield return new object[] { "NodeRules:general", general(n => n.Parents = new[] { "modNode" }) };
            yield return new object[] { "NodeRules:general", general(n => n.AnyToUnlock = true) };
            yield return new object[] { "NodeRules:general", general(n => n.HideEmpty = true) };
            // Two trees in the game's files are one to stock, the later node on top.
            yield return new object[] { "NodeCost:general", (Action<RaceContentSeen>)(s => s.Nodes.Add(
                new RaceTechNode { Id = "general", Cost = "1", Parents = new[] { "start" } })) };
            yield return new object[] { "Upgrade:moreThrust", (Action<RaceContentSeen>)(s => s.Upgrades["moreThrust"] = "general|500") };
            yield return new object[] { "Experiment:look", (Action<RaceContentSeen>)(s => s.Experiments["look"] = "30|6|1") };
            yield return new object[] { "BodyScience:Mun", (Action<RaceContentSeen>)(s => s.Bodies["Mun"] = "40|1|1|1|3|2|2") };
        }

        [Theory]
        [MemberData(nameof(TreeChanges))]
        public void AChangeOfTheTree_IsOneDifference_ExceptInSandbox(string expected, object change)
        {
            RaceContentDiff diff = Compare((Action<RaceContentSeen>)change);
            Assert.Equal(expected, Kinds(diff));
            Assert.True(diff.TreeDiffers);
            Assert.Empty(diff.Changed);
            Assert.Empty(Compare((Action<RaceContentSeen>)change, "SANDBOX").Differences);
        }

        [Theory]
        [InlineData("CAREER", false, "PartEntryCost:probeCore")]
        [InlineData("CAREER", true, "")]
        [InlineData("SCIENCE_SANDBOX", false, "")]
        [InlineData("SANDBOX", false, "")]
        public void WhatAPartCostsToUnlock_CountsWhereItIsPaid(string mode, bool bypass, string expected)
        {
            RaceContentDiff diff = Compare(seen => Part(seen, "probeCore").EntryCost = 1, mode, bypass);
            Assert.Equal(expected, Kinds(diff));
            Assert.Equal(expected.Length > 0, diff.Changed.Contains("probeCore"));
            Assert.False(diff.TreeDiffers);
            Assert.Equal(expected.Length > 0, Compare(seen => seen.Upgrades["moreThrust"] = "heavy|1", mode, bypass).Any);
        }

        [Fact]
        public void APartInAnotherNode_IsChanged_ExceptInSandbox()
        {
            Action<RaceContentSeen> move = seen => Part(seen, "rtg").Node = "general";
            RaceContentDiff diff = Compare(move);
            Assert.Equal("PartNode:rtg", Kinds(diff));
            Assert.Equal(new[] { "rtg" }, diff.Changed);
            Assert.False(diff.TreeDiffers);
            Assert.Empty(Compare(move, "SANDBOX").Differences);
        }

        [Fact]
        public void APartOutsideTheCountedSets_IsNotCompared()
        {
            Action<RaceContentSeen> change = seen =>
            {
                ChangeConfig(seen, "rotor", c => c.SetValue("mass", "0.1"));
                ChangeConfig(seen, "mumech.box", c => c.SetValue("mass", "9"));
            };
            Assert.Equal("PartValues:rotor", Kinds(Compare(change, "SANDBOX")));
            Assert.Empty(Compare(change, "SANDBOX", sets: new[] { RacePartSets.MakingHistory }).Differences);
            Assert.Empty(Compare(change, "SANDBOX", sets: new string[0]).Differences);
        }

        /// <summary>Owner, 2026-12-30: every part counts, and one with edited values stays guarded, of whatever set it is.</summary>
        [Fact]
        public void WhereAllPartsCount_EveryPartOfTheTableIsCompared()
        {
            Action<RaceContentSeen> change = seen =>
            {
                ChangeConfig(seen, "rotor", c => c.SetValue("mass", "0.1"));
                ChangeConfig(seen, "miniFuelTank", c => c.SetValue("mass", "0.001"));
            };
            RaceContentDiff diff = Compare(change, sets: RacePartSets.OfNewRace);
            Assert.Equal("PartValues:miniFuelTank PartValues:rotor", string.Join(" ", diff.Differences.Select(d => d.ToString()).OrderBy(d => d)));
            Assert.Equal("", Kinds(Compare(sets: RacePartSets.OfNewRace, source: "restock-plus")));
        }

        /// <summary>
        /// A part no table knows has no values to be held to: it counts where the mod it comes from is anybody's to have, and
        /// else its flights get no points. The game is not another one for it, so nobody is refused.
        /// </summary>
        [Theory]
        [InlineData("KerbalEngineer", true)]
        [InlineData("ReStockPlus", true)]
        [InlineData("B9PartSwitch", true)]
        // A patch's copy of a stock part, with whatever values it gave it.
        [InlineData("Squad", false)]
        [InlineData("SquadExpansion", false)]
        // A mod's part that is not in the game: a gameplay mod it does not have, or another version of one it has.
        [InlineData("SomePartPack", false)]
        [InlineData("MechJeb2", false)]
        [InlineData(null, false)]
        public void WhereAllPartsCount_APartTheTableDoesNotHave(string folder, bool counts)
        {
            Action<RaceContentSeen> add = seen =>
            {
                seen.Parts.RemoveAll(p => p.Name == "mumech.box");
                seen.Parts.Add(new RaceSeenPart
                {
                    Name = "new.part", Title = "New", Node = "general", FolderName = folder, Values = Part(seen, "rtg").Values,
                });
            };
            RaceContentDiff diff = Compare(add, sets: RacePartSets.OfNewRace);
            Assert.False(diff.Any);
            Assert.Equal(counts ? new string[0] : new[] { "new.part" }, diff.Changed);
            // Where sets are ticked it is outside them, and needs no word here.
            Assert.Empty(Compare(add).Changed);
        }

        [Fact]
        public void APartChangedInManyWays_IsOneDifference()
        {
            RaceContentDiff diff = Compare(seen =>
            {
                ChangeConfig(seen, "probeCore", c => c.SetValue("mass", "0.01"));
                Part(seen, "probeCore").EntryCost = 7;
                Part(seen, "probeCore").Node = "heavy";
                Part(seen, "rtg").EntryCost = 7;
            });
            Assert.Equal("PartNode:probeCore PartEntryCost:rtg", Kinds(diff));
            Assert.Equal(new[] { "probeCore", "rtg" }, diff.Changed.OrderBy(c => c));
        }

        [Fact]
        public void AChangedVariant_IsNamedBehindItsPart()
        {
            RaceContentDiff diff = Compare(seen => ChangeConfig(seen, "adapter",
                c => c.GetNode("MODULE").GetNodes("VARIANT")[2].SetValue("mass", "-0.05")));
            Assert.Equal("PartVariant:adapter", Kinds(diff));
            Assert.Equal(new[] { "adapter:Solid" }, diff.Changed);
        }

        [Fact]
        public void AChangedResource_IsNamedOnce_AndChangesThePartsThatUseIt()
        {
            RaceContentDiff diff = Compare(seen => seen.Resources["LiquidFuel"] = "0.001|1|1|a|b");
            Assert.Equal("Resource:LiquidFuel", Kinds(diff));
            Assert.Contains("miniFuelTank", diff.Changed);
            Assert.Contains("LaunchEscapeSystem", diff.Changed);
            Assert.DoesNotContain("probeCore", diff.Changed);
            Assert.False(diff.TreeDiffers);
        }

        // ---- the physics settings and the planets ----

        private static RaceContentDiff WithWorld(Action<RaceWorldReading> change, RaceContentDiff content = null)
        {
            RaceWorldReading here = SyntheticRaceContent.World();
            change?.Invoke(here);
            return RaceContentCheck.WithWorld(content ?? RaceContentDiff.None, SyntheticRaceContent.Table(), here);
        }

        private static void Set(RaceWorldReading here, string setting, double value, int point = 0) => here.Physics[setting][point] = value;

        [Fact]
        public void TheSameWorld_LeavesTheAnswerAsItIs()
        {
            var content = new RaceContentDiff { TreeDiffers = true };
            Assert.Same(content, WithWorld(null, content));
            // Half of what is allowed.
            Assert.False(WithWorld(here =>
            {
                Set(here, "DragMultiplier", 8.004);
                Set(here, "DragCurveTip", 1.0005 * here.Physics["DragCurveTip"][13], 13);
                here.Planets["Kerbin"][7] = 0.0000005;
            }).Any);
        }

        [Theory]
        [InlineData("DragMultiplier", 0, 8.02, "KSP's physics settings (DragMultiplier 8.02, stock 8).")]
        [InlineData("DragMultiplier", 0, 4, "KSP's physics settings (DragMultiplier 4, stock 8).")]
        [InlineData("ThermalConvectionEnabled", 0, 0, "KSP's physics settings (ThermalConvectionEnabled 0, stock 1).")]
        [InlineData("DragCurveTip", 7, 0.25, "KSP's physics settings (DragCurveTip(1.5) 0.25, stock 1.375).")]
        [InlineData("SpeedBrake.dragMachCurve", 13, 2, "KSP's physics settings (SpeedBrake.dragMachCurve(1000) 2, stock 2.125).")]
        public void AChangedSetting_IsNamedWithBothValues(string setting, int point, double value, string expected)
        {
            RaceContentDiff diff = WithWorld(here => Set(here, setting, value, point));
            Assert.Equal("Physics:" + setting, Kinds(diff));
            Assert.True(diff.PhysicsDiffers);
            Assert.False(diff.PlanetsDiffer || diff.TreeDiffers);
            Assert.Equal(expected, RaceSetupText.Describe(diff));
        }

        [Fact]
        public void ManyChangedSettings_AreOneDifference_AndAPlanetIsOne()
        {
            RaceContentDiff diff = WithWorld(here =>
            {
                Set(here, "DragMultiplier", 4);
                Set(here, "KerbalCrewMass", 0);
                Set(here, "DragCurveCd", 9, 2);
                Set(here, "DragCurveCd", 9, 3);
                here.Planets["Kerbin"][6] = 2 * 13500000000;
                here.Planets["Mun"][1] = 0.1;
                here.Planets["Mun"][0] = 210000;
            }, Compare(seen => ChangeNode(seen, "general", n => n.Cost = "10")));
            Assert.Equal("Physics:DragMultiplier Planet:Kerbin Planet:Mun NodeCost:general", Kinds(diff));
            Assert.True(diff.PhysicsDiffers && diff.PlanetsDiffer && diff.TreeDiffers);
            Assert.Equal("KSP's physics settings (DragMultiplier 4, stock 8, and 2 more). Kerbin's orbit (27000000000, stock 13500000000). "
                + "Mun's radius (210000, stock 200000, and 1 more). And 1 more.", RaceSetupText.Describe(diff));
        }

        [Fact]
        public void AMissingPlanet_IsADifference()
        {
            RaceContentDiff diff = WithWorld(here => here.Planets.Remove("Mun"));
            Assert.Equal("PlanetMissing:Mun", Kinds(diff));
            Assert.True(diff.PlanetsDiffer);
            Assert.False(diff.PhysicsDiffers);
            Assert.Equal("Mun is missing.", RaceSetupText.Describe(diff));
        }

        /// <summary>A mod's planet that the game has is in the game's own table; any other makes this another system.</summary>
        [Fact]
        public void APlanetTheGameDoesNotHave_IsADifference()
        {
            RaceContentDiff diff = WithWorld(here =>
            {
                here.Planets.Add("Sarnus", new double[9]);
                here.Planets.Add("Hale", new double[9]);
            });
            Assert.Equal("PlanetNotInGame:Hale PlanetNotInGame:Sarnus", Kinds(diff));
            Assert.True(diff.PlanetsDiffer && diff.HasOtherPlanets);
            Assert.Equal("Hale is not in this game. Sarnus is not in this game. All players need the same planets.", RaceSetupText.DescribePlanets(diff));
        }

        [Fact]
        public void OnlyPlanetsThatWereReadRefuseAGameThatOthersMayPlay()
        {
            Assert.Equal(RaceContentVerdict.Refuse, RaceContentCheck.Decide(WithWorld(here => here.Planets.Remove("Mun")), true));
            Assert.Equal(RaceContentVerdict.Refuse, RaceContentCheck.Decide(WithWorld(here => here.Planets["Mun"][1] = 0.1), true));
            Assert.Equal(RaceContentVerdict.Refuse, RaceContentCheck.Decide(WithWorld(here => here.Planets.Add("Sarnus", new double[9])), true));
            Assert.Equal(RaceContentVerdict.Warn, RaceContentCheck.Decide(WithWorld(here => Set(here, "DragMultiplier", 4)), true));
            // Not read, with another difference beside it.
            RaceContentDiff unread = RaceContentCheck.WithWorld(Compare(seen => ChangeNode(seen, "general", n => n.Cost = "10")), SyntheticRaceContent.Table(), null);
            Assert.True(unread.PlanetsDiffer);
            Assert.Equal(RaceContentVerdict.Warn, RaceContentCheck.Decide(unread, true));
        }

        [Fact]
        public void ChangedPartsStayNamed_BehindAChangedPlanet()
        {
            RaceContentDiff diff = WithWorld(here => here.Planets["Mun"][1] = 0.1,
                Compare(seen => ChangeConfig(seen, "rotor", c => c.SetValue("mass", "0.1")), "SANDBOX"));
            Assert.Equal("Planet:Mun PartValues:rotor", Kinds(diff));
            Assert.Equal(new[] { "rotor" }, diff.Changed);
            Assert.StartsWith("Mun's gravity (0.1, stock 0.166).", RaceSetupText.Describe(diff));
        }

        [Fact]
        public void AWorldThatCannotBeRead_DiffersInBoth_AndLeavesTheTreeAlone()
        {
            RaceContentDiff diff = RaceContentCheck.WithWorld(RaceContentDiff.None, SyntheticRaceContent.Table(), null);
            Assert.Equal("WorldUnreadable:world", Kinds(diff));
            Assert.True(diff.PhysicsDiffers && diff.PlanetsDiffer);
            Assert.False(diff.TreeDiffers);
        }

        // ---- what the player reads ----

        [Fact]
        public void TheTextNamesTheFirstThree_AndCountsTheRest()
        {
            RaceContentDiff diff = Compare(seen =>
            {
                ChangeNode(seen, "general", n => n.Cost = "10");
                ChangeNode(seen, "heavy", n => n.Parents = new[] { "start" });
                Part(seen, "rtg").Node = "general";
                Part(seen, "probeCore").EntryCost = 1234;
                ChangeConfig(seen, "flapWing", c => c.SetValue("mass", "0.01"));
            });
            Assert.Equal("General Rocketry costs 10 science here, 20 in stock KSP. The way to Heavy Rocketry in the tech tree is not the one in stock KSP. "
                + "The probeCore costs 1234 funds to unlock here, 0 in stock KSP. And 2 more.",
                RaceSetupText.Describe(diff));
        }

        [Theory]
        [InlineData("NodeMissing", "Rockets", null, null, "The tech tree has no Rockets.")]
        [InlineData("Upgrade", "More Thrust", null, null, "The upgrade More Thrust is not the one in stock KSP.")]
        [InlineData("Experiment", "Look", null, null, "Look gives other science than in stock KSP.")]
        [InlineData("BodyScience", "Mun", null, null, "Science from Mun is worth something else than in stock KSP.")]
        [InlineData("Resource", "Fuel", null, null, "Fuel has other values than in stock KSP.")]
        [InlineData("PartNode", "Stayputnik", "Survivability", "Basic Science", "Stayputnik unlocks in Survivability here, in Basic Science in stock KSP.")]
        [InlineData("PartNode", "Stayputnik", "", "Basic Science", "Stayputnik is not in the tech tree here.")]
        [InlineData("PartValues", "<b>Wing</b>", null, null, "bWing/b has other values than in stock KSP.")]
        [InlineData("PartVariant", "Wing", null, null, "A variant of Wing has other values than in stock KSP.")]
        [InlineData("WorldUnreadable", null, null, null, "Parsek could not read the physics settings and the planets of this KSP. KSP.log says why.")]
        [InlineData("ModsMissing", "Big Tanks, kOS", null, null, "This game has gameplay mods that you do not have: Big Tanks, kOS.")]
        [InlineData("ModsNotInGame", "Strategia", null, null, "You have gameplay mods that are not in this game: Strategia.")]
        [InlineData("ModsUnreadable", null, null, null, "Parsek could not read the mods of this KSP. KSP.log says why.")]
        [InlineData("Unreadable", null, null, null, "Parsek could not read the tech tree and the parts of this KSP. KSP.log says why.")]
        public void ALineForEachKind(string kind, string title, string here, string there, string expected)
        {
            var diff = new RaceContentDiff();
            diff.Differences.Add(new RaceContentDifference(
                (RaceContentDifferenceKind)Enum.Parse(typeof(RaceContentDifferenceKind), kind), "id", title, here, there));
            Assert.Equal(expected, RaceSetupText.Describe(diff));
        }

        [Fact]
        public void TheWarningSaysWhatStopsScoring()
        {
            string tree = RaceSetupText.UnscoredWarning(Compare(seen => ChangeNode(seen, "general", n => n.Cost = "10")));
            Assert.Contains("\n\nGeneral Rocketry costs 10 science here, 20 in stock KSP.\n\n", tree);
            Assert.Contains("none of your flights score", tree);
            Assert.Contains("If you unlock a tech node meanwhile, nothing you fly in this save after that ever scores.", tree);
            string part = RaceSetupText.UnscoredWarning(Compare(seen => Part(seen, "rtg").Node = "general"));
            Assert.EndsWith("a flight with one of these parts does not score.", part);
            Assert.DoesNotContain("tech node", part);
            Assert.Equal("This KSP is not the one this game was made for:\n\nKSP's physics settings (DragMultiplier 4, stock 8).\n\n"
                + "Flights do not score while this is so. Your save is not changed.",
                RaceSetupText.UnscoredWarning(WithWorld(here => Set(here, "DragMultiplier", 4))));
        }
    }

    /// <summary>The check before a save is made and before one starts, over a fake install.</summary>
    [Collection("Sequential")]
    public class RaceContentGateTests : IDisposable
    {
        private readonly List<string> log = new List<string>();
        private readonly RaceContentSeen install = SyntheticRaceContent.Seen();
        private readonly RaceWorldReading world = SyntheticRaceContent.World();
        private readonly Game game = NewGame();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder(), shared = new InMemoryRaceFolder();
        private readonly List<RaceInstalledMod> mods = new List<RaceInstalledMod>();
        private int read, started;
        private string shown;
        private Action clickContinue, clickCancel;

        public RaceContentGateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceGate.Clear(out _);
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
            ContentProbe.ResetForTesting();
            ContentProbe.ReadForTesting = () =>
            {
                read++;
                return install;
            };
            ContentProbe.ReadWorldForTesting = () => world;
            RaceModProbe.ReadForTesting = () => mods;
            ParsekRaceContentGate.ResetForTesting();
            ParsekRaceContentGate.ShowForTesting = (text, goOn, cancel) =>
            {
                shown = text;
                clickContinue = goOn;
                clickCancel = cancel;
            };
        }

        public void Dispose()
        {
            RaceGate.Clear(out _);
            RaceContentTables.ExtraForTesting = null;
            ContentProbe.ResetForTesting();
            RaceModProbe.ResetForTesting();
            RaceContentTables.ResetGamesForTesting();
            ParsekRaceContentGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Game NewGame() => (Game)FormatterServices.GetUninitializedObject(typeof(Game));

        private static RaceLink Link(bool allow = true, string table = SyntheticRaceContent.TableId, string player = "p_a")
        {
            return new RaceLink(RaceFormat.LinkCurrent, "race_a", player, 1, RaceFormat.SiteTableKerbinEquator1, "standard-1", "s", "kerbin",
                false, "CAREER", "digest", new string[0], table, allow);
        }

        private void MoveTree() => install.Nodes.RemoveAll(n => n.Id == "heavy");

        private string Judge(RaceLink link, out bool waits, bool atMainMenu = true)
        {
            return ParsekRaceContentGate.Judge(game, link, false, atMainMenu, () => started++, folder, path => shared, out waits);
        }

        private int Lines(string text) => log.Count(l => l.Contains("[Race] " + text));

        [Fact]
        public void ARaceThatNamesNoTable_IsNotCompared_AndNothingIsRead()
        {
            MoveTree();
            bool waits;
            Assert.Null(Judge(Link(false, null), out waits));
            Assert.False(waits);
            Assert.Equal(0, read);
            Assert.Empty(log);
        }

        [Fact]
        public void AStrictGame_RefusesOtherGameplayMods_ByTheirNames()
        {
            MoveTree();
            mods.AddRange(RaceModsTests.Installed());
            bool waits;
            string reason = Judge(Link(false), out waits);
            Assert.Equal("mods-not-allowed Community Tech Tree, MechJeb 2", reason);
            Assert.Equal("This KSP has gameplay mods that are not in this game: Community Tech Tree, MechJeb 2. "
                + "Remove them from GameData and restart KSP.", RaceSetupText.ForReason(reason));
            Assert.False(waits);
            Assert.Null(shown);
            Assert.Equal(1, Lines("Content check: result=refuse table=race-content-999 differences=2 first=ModsNotInGame:2,NodeMissing:heavy tree=differs"));

            mods.RemoveAll(m => m.IsGameplay);
            Assert.NotEmpty(mods);
            Assert.Equal("content-differs The tech tree has no Heavy Rocketry.", Judge(Link(false), out _));
        }

        [Fact]
        public void ARelaxedGame_AsksBeforeEachLoad_AndSaysThatNothingScores()
        {
            mods.AddRange(RaceModsTests.Installed());
            bool waits;
            Assert.Equal("content-not-confirmed", Judge(Link(), out waits));
            Assert.True(waits);
            Assert.Equal("This KSP is not the one this game was made for:\n\nYou have gameplay mods that are not in this game: Community Tech Tree, MechJeb 2.\n\n"
                + "You can play, but none of your flights score until this KSP has exactly the gameplay mods of the game. Your save is not changed.", shown);
            clickContinue();
            Assert.Equal(1, started);
            Assert.Equal(1, Lines("Content check: result=warn table=race-content-999 differences=1 first=ModsNotInGame:2 tree=same changedParts=0 physics=same planets=same mods=differ"));

            mods.RemoveAll(m => m.IsGameplay);
            Assert.Null(Judge(Link(), out waits));
            Assert.False(waits);
        }

        [Fact]
        public void ModsThatCannotBeRead_KeepNobodyOutOfHisSave()
        {
            RaceModProbe.ReadForTesting = () => throw new System.IO.IOException("a disk");
            bool waits;
            Assert.Equal("content-not-confirmed", Judge(Link(false), out waits));
            Assert.True(waits);
            Assert.StartsWith("Parsek could not compare this KSP with the one this game was made for:\n\nParsek could not read the mods of this KSP.", shown);
            Assert.Contains("Flights do not score while this is so.", shown);
            Assert.Contains(log, l => l.Contains("[ERROR][Race] Reading the mods of this install:"));
        }

        [Fact]
        public void AStrictGameWithMods_NeedsThem_AndFindsItsTableBesideTheSave()
        {
            byte[] table = RaceGameTableTests.Bytes(install, "MechJeb2");
            string id = RaceGameTable.IdOf(table);
            Assert.Equal("content-table-missing not-found", Judge(Link(true, id), out _));

            // Another player's file is only as good as its bytes.
            folder.Files[RaceGameTable.FileName] = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(table).Replace("mumech.box", "mumech.bax"));
            Assert.Equal("content-table-missing other-bytes", Judge(Link(true, id), out _));

            folder.With("local.cfg", RaceManifestCodec.WriteLocal(new RaceLocal { SharedFolderPath = "C:\\Sync\\Race", DisplayName = "Dan", Look = 0 }));
            shared.Files[RaceGameTable.FileName] = table;
            Assert.Equal("mods-missing MechJeb 2", Judge(Link(false, id), out _));
            Assert.Equal(table, folder.Files[RaceGameTable.FileName]);
            Assert.Equal(1, Lines("Content table: taken from the shared folder, own=other-bytes putBack=true"));

            // The same KSP as the creator's: nothing differs, the part of the mod counts.
            mods.Add(new RaceInstalledMod { FolderName = "mechjeb2", Title = "MechJeb 2", Version = "0", IsGameplay = true, Parts = 1 });
            Assert.Null(Judge(Link(false, id), out _));
            Assert.Null(shown);
            Assert.Equal(1, Lines("Content check: result=pass table=" + id));
        }

        [Fact]
        public void TheRacesOwnTree_Starts_AndTheInstallIsReadOnce()
        {
            bool waits;
            Assert.Null(Judge(Link(), out waits));
            Assert.Null(Judge(Link(false), out waits));
            Assert.Equal(1, read);
            Assert.Null(shown);
            Assert.Equal(2, Lines("Content check: result=pass table=race-content-999 differences=0 first=none tree=same changedParts=0 physics=same planets=same mods=same"));
        }

        [Fact]
        public void ARaceWithoutUnscoredPlay_RefusesAndAsksNothing()
        {
            MoveTree();
            bool waits;
            Assert.Equal("content-differs The tech tree has no Heavy Rocketry.", Judge(Link(false), out waits));
            Assert.False(waits);
            Assert.Null(shown);
            Assert.Equal(1, Lines("Content check: result=refuse table=race-content-999 differences=1 first=NodeMissing:heavy tree=differs"));
        }

        /// <summary>A slider of the debug menu stays moved until KSP is closed, whatever was asked before.</summary>
        [Fact]
        public void PhysicsAreReadAtEveryQuestion()
        {
            bool waits;
            Assert.Null(Judge(Link(false), out waits));
            world.Physics["DragMultiplier"][0] = 4;
            string reason = Judge(Link(false), out waits);
            Assert.Equal("content-differs KSP's physics settings (DragMultiplier 4, stock 8).", reason);
            Assert.Equal("This KSP is not the one this game was made for: KSP's physics settings (DragMultiplier 4, stock 8).",
                RaceSetupText.ForReason(reason));
            Assert.Equal(1, Lines("Content check: result=refuse table=race-content-999 differences=1 first=Physics:DragMultiplier"
                + " tree=same changedParts=0 physics=differs planets=same mods=same"));
            world.Physics["DragMultiplier"][0] = 8;
            Assert.Null(Judge(Link(false), out waits));
            Assert.Equal(1, read);
        }

        /// <summary>
        /// Owner, 2026-12-29: another system is refused whoever may play without scoring. The refusal names the planets and
        /// not the rest, and in a strict game the mods come first, because taking the mod out is what helps.
        /// </summary>
        [Fact]
        public void OtherPlanets_AreRefusedInEveryGame()
        {
            const string gravity = "content-differs Mun's gravity (0.1, stock 0.166). All players need the same planets.";
            world.Planets["Mun"][1] = 0.1;
            world.Physics["DragMultiplier"][0] = 4;
            bool waits;
            Assert.Equal(gravity, Judge(Link(), out waits));
            Assert.False(waits);
            Assert.Null(shown);
            Assert.Equal(gravity, Judge(Link(false), out waits));
            mods.Add(new RaceInstalledMod { FolderName = "OPM", Title = "Outer Planets Mod", Version = "0", IsGameplay = true });
            Assert.Equal(gravity, Judge(Link(), out waits));
            Assert.Equal("mods-not-allowed Outer Planets Mod", Judge(Link(false), out waits));
            Assert.Equal("This multiplayer save was not loaded, and nothing in it was changed. This KSP is not the one this game was made for: "
                + "Mun's gravity (0.1, stock 0.166). All players need the same planets.", RaceLoadRefusal.MessageFor(gravity));
        }

        [Fact]
        public void PhysicsThatCannotBeRead_KeepTheGameFromScoring()
        {
            ContentProbe.ReadWorldForTesting = () => throw new FormatException("no such setting");
            RaceContentDiff diff = ContentProbe.DiffFor(Link(), false);
            Assert.True(diff.PhysicsDiffers && diff.PlanetsDiffer);
            Assert.False(diff.TreeDiffers);
            Assert.Contains(log, l => l.Contains("[ERROR][Race]") && l.Contains("no such setting"));
        }

        [Fact]
        public void ATableOfANewerBuild_IsRefused()
        {
            Assert.Equal("content-table-unknown", Judge(Link(true, "race-content-1000"), out _));
            Assert.Equal(0, read);
        }

        [Fact]
        public void AtTheMainMenu_ThePlayerIsAsked_AndContinueStartsIt()
        {
            MoveTree();
            bool waits;
            Assert.NotNull(Judge(Link(), out waits));
            Assert.True(waits);
            Assert.Contains("The tech tree has no Heavy Rocketry.", shown);
            Assert.Equal(0, started);
            clickContinue();
            Assert.Equal(1, started);
            Assert.Equal(1, Lines("Content warning: choice=continue source=dialog"));
        }

        [Fact]
        public void Cancel_StartsNothing()
        {
            MoveTree();
            Judge(Link(), out _);
            clickCancel();
            Assert.Equal(0, started);
            Assert.Equal(1, Lines("Content warning: choice=cancel source=dialog"));
        }

        [Fact]
        public void InsideAGame_ThereIsNoQuestion()
        {
            MoveTree();
            bool waits;
            Assert.Equal("content-not-confirmed", Judge(Link(), out waits, atMainMenu: false));
            Assert.False(waits);
            Assert.Null(shown);
        }

        [Fact]
        public void WithoutAWindow_TheGameStarts()
        {
            MoveTree();
            ParsekRaceContentGate.ShowForTesting = (text, goOn, cancel) => throw new InvalidOperationException("no window");
            bool waits;
            Assert.Null(Judge(Link(), out waits));
            Assert.False(waits);
            Assert.Contains(log, l => l.Contains("[ERROR][Race] Content warning: no window"));
        }

        /// <summary>The pass is one game's and one start's.</summary>
        [Fact]
        public void AnAcceptedStart_IsNotAskedAgain_AndNoOtherGameIsLetThrough()
        {
            MoveTree();
            string other = null;
            ParsekRaceContentGate.StartAccepted(game, () =>
            {
                Assert.Null(Judge(Link(), out _));
                other = ParsekRaceContentGate.Judge(NewGame(), Link(), false, false, null, folder, null, out _);
            });
            Assert.Equal("content-not-confirmed", other);
            Assert.NotNull(Judge(Link(), out _));

            Assert.Throws<InvalidOperationException>(() =>
                ParsekRaceContentGate.StartAccepted(game, () => throw new InvalidOperationException()));
            Assert.NotNull(Judge(Link(), out _));
        }

        [Fact]
        public void TheRunningRace_IsNotAskedAgain_AndAnotherSeatIs()
        {
            MoveTree();
            RaceGate.Apply(new RaceGateDecision(Link(), false, RaceGate.ReasonRace), out _);
            Assert.Null(Judge(Link(), out _));
            Assert.Equal(0, read);
            Assert.NotNull(Judge(Link(player: "p_b"), out _));
            RaceGate.Clear(out _);
            Assert.NotNull(Judge(Link(), out _));
        }

        [Fact]
        public void TheSeamAnswersOnlyWhileItIsArmed()
        {
            MoveTree();
            ParsekRaceContentGate.StartForSeam(true, () => Judge(Link(), out _));
            Assert.NotNull(shown);
            Assert.Equal(0, Lines("Content warning:"));

            shown = null;
            ParsekRaceContentGate.ArmForSeam();
            ParsekRaceContentGate.StartForSeam(true, () => Assert.Null(Judge(Link(), out _)));
            Assert.Equal(1, Lines("Content warning: choice=continue source=seam"));
            // The answer is spent, and whoever gives none cancels.
            bool waits;
            Assert.Equal("content-not-confirmed", Judge(Link(), out waits));
            Assert.False(waits);
            Assert.Equal(1, Lines("Content warning: choice=cancel source=seam"));
            Assert.Null(shown);
        }

        [Fact]
        public void AnInstallThatCannotBeRead_DiffersFromEveryRace_UntilItReads()
        {
            bool fails = true;
            ContentProbe.ReadForTesting = () =>
            {
                read++;
                return fails ? throw new FormatException("a mod") : install;
            };
            RaceContentDiff unread = ContentProbe.DiffFor(Link(), false);
            Assert.True(unread.TreeDiffers && unread.OnlyUnread);
            Assert.Contains(log, l => l.Contains("[ERROR][Race]") && l.Contains("a mod"));
            fails = false;
            Assert.False(ContentProbe.DiffFor(Link(), false).Any);
            Assert.False(ContentProbe.DiffFor(Link(), false).Any);
            Assert.Equal(2, read);
        }

        /// <summary>The setting keeps a changed KSP out, not a player from the save he has.</summary>
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void ALoad_IsNeverRefusedForWhatCannotBeRead(bool allow, bool worldOnly)
        {
            if (worldOnly)
                ContentProbe.ReadWorldForTesting = () => throw new FormatException("a mod");
            else
                ContentProbe.ReadForTesting = () => throw new FormatException("a mod");
            bool waits;
            Assert.NotNull(Judge(Link(allow), out waits));
            Assert.True(waits);
            Assert.StartsWith("Parsek could not compare this KSP with the one this game was made for:\n\nParsek could not read the "
                + (worldOnly ? "physics settings" : "tech tree"), shown);
            Assert.Equal(1, Lines("Content check: result=warn"));
            clickContinue();
            Assert.Equal(1, started);

            // Where no window can be it starts with the text as a message.
            var said = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => said.Add(text);
            shown = null;
            Assert.Null(Judge(Link(allow), out waits, atMainMenu: false));
            Assert.False(waits);
            Assert.Null(shown);
            Assert.StartsWith("Parsek could not compare", Assert.Single(said));
        }

        [Fact]
        public void ADifferenceThatWasFound_StillRefusesALoad_WhateverElseCannotBeRead()
        {
            MoveTree();
            ContentProbe.ReadWorldForTesting = () => throw new FormatException("a mod");
            bool waits;
            Assert.StartsWith("content-differs ", Judge(Link(false), out waits));
            Assert.False(waits);
            Assert.Null(shown);
        }

        /// <summary>The question comes before the sites are touched, and only on stock's own Kerbin.</summary>
        [Fact]
        public void ARefusedStart_SetsUpNoSites()
        {
            var mark = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(mark, RaceCreatePlanTests.Plan().Link);
            var facts = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true };
            // Reads the live Kerbin, which this host has not: a changed Kerbin is said first.
            bool asked = false;
            string reason = ParsekRaceBoot.RefuseStart(facts, "SPACECENTER", link =>
            {
                asked = true;
                return "content-differs x";
            });
            Assert.StartsWith("kerbin-changed", reason);
            Assert.False(asked);
        }
    }

    /// <summary>A create or a join whose install differs: refused or cancelled, it writes nothing.</summary>
    [Collection("Sequential")]
    public class RaceContentSetupTests : IDisposable
    {
        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder();
        private readonly RaceSetupRunTests.FakeSave save = new RaceSetupRunTests.FakeSave();

        public RaceContentSetupTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static RaceContentDiff Differs()
        {
            var diff = new RaceContentDiff();
            diff.Differences.Add(new RaceContentDifference(RaceContentDifferenceKind.PartValues, "wing", "Wing"));
            return diff;
        }

        private string Run(bool allow, Func<string, bool> confirm, RaceContentDiff diff = null)
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.AllowUnscoredPlay = allow;
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, RaceCreatePlanTests.Install(), out plan, out reason), reason);
            ParsekRaceSetup.Run(plan, save, shared, out reason, diff ?? Differs(), confirm);
            return reason;
        }

        private void AssertNothingWritten()
        {
            Assert.Empty(save.Steps);
            Assert.Empty(save.Folder.Writes);
            Assert.Empty(shared.Writes);
        }

        [Fact]
        public void Refused()
        {
            Assert.Equal("content-differs Wing has other values than in stock KSP.", Run(false, text => throw new InvalidOperationException()));
            AssertNothingWritten();
            Assert.Equal("This KSP is not the one this game was made for: Wing has other values than in stock KSP.",
                RaceSetupText.ForReason("content-differs Wing has other values than in stock KSP."));
        }

        /// <summary>A new save is another matter than one the player has: the setting decides.</summary>
        [Fact]
        public void AnInstallThatCannotBeRead_IsRefusedOrAskedAbout()
        {
            RaceContentDiff unread = RaceContentCheck.Unreadable("FormatException");
            Assert.StartsWith("content-differs Parsek could not read", Run(false, text => throw new InvalidOperationException(), unread));
            AssertNothingWritten();
            string asked = null;
            Assert.Equal("content-not-confirmed", Run(true, text =>
            {
                asked = text;
                return false;
            }, unread));
            Assert.StartsWith("Parsek could not compare this KSP", asked);
        }

        [Fact]
        public void Cancelled()
        {
            Assert.Equal("content-not-confirmed", Run(true, text => false));
            AssertNothingWritten();
        }

        [Fact]
        public void Accepted_StartsWithoutBeingAskedAgain()
        {
            string asked = null;
            Assert.Null(Run(true, text =>
            {
                AssertNothingWritten();
                asked = text;
                return true;
            }));
            Assert.Contains("Wing has other values than in stock KSP.", asked);
            Assert.Equal(new[] { "create", "mark", "start" }, save.Steps);
            Assert.True(save.UnscoredAccepted);
        }
    }
}
