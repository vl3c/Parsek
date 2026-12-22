using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Parsek.InGameTests.Spikes;
using Parsek.InGameTests.Spikes.S6;
using UnityEngine;
using Xunit;
using Act = Parsek.InGameTests.Spikes.S6.SpikeS6Act;
using P = Parsek.InGameTests.Spikes.S6.SpikeS6Page;

namespace Parsek.Tests.Spikes
{
    // Spike branch only (mp/spike-s6). The parts of S6 that need no running game.
    public class SpikeS6FlowTests
    {
        [Fact]
        public void EveryPage_HasAWayOut_ThatReleasesTheLock()
        {
            foreach (P page in Enum.GetValues(typeof(P)).Cast<P>().Where(SpikeS6Flow.HoldsLock))
            {
                foreach (Act way in new[] { Act.Cancel, Act.Escape, Act.Leave })
                {
                    P after = SpikeS6Flow.Next(page, way);
                    // The panel is stock's: its own buttons lead back to the page first.
                    if (page == P.Difficulty) after = SpikeS6Flow.Next(SpikeS6Flow.Next(page, Act.PanelClosed), way);
                    Assert.Equal(P.Closed, after);
                    Assert.False(SpikeS6Flow.HoldsLock(after));
                }
            }
        }

        [Fact]
        public void Back_StepsToTheFirstPage()
        {
            Assert.Equal(P.CreateOne, SpikeS6Flow.Next(P.CreateTwo, Act.Back));
            Assert.Equal(P.Multiplayer, SpikeS6Flow.Next(P.CreateOne, Act.Back));
            Assert.Equal(P.Multiplayer, SpikeS6Flow.Next(P.Join, Act.Back));
            Assert.Equal(P.Multiplayer, SpikeS6Flow.Next(P.Continue, Act.Back));
            Assert.Equal(P.StartNew, SpikeS6Flow.Next(P.Multiplayer, Act.Back));
            Assert.Equal(P.StartNew, SpikeS6Flow.Next(P.StartNew, Act.Back));
        }

        [Fact]
        public void Singleplayer_LeavesTheLockToStock_AndStartNewOpensAgain()
        {
            P stock = SpikeS6Flow.Next(P.StartNew, Act.Singleplayer);
            Assert.Equal(P.Stock, stock);
            Assert.False(SpikeS6Flow.HoldsLock(stock));
            Assert.Equal(P.StartNew, SpikeS6Flow.Next(stock, Act.Open));
            Assert.Equal(P.StartNew, SpikeS6Flow.Next(P.Closed, Act.Open));
        }

        [Fact]
        public void AButtonThatIsNotOnThePage_DoesNothing()
        {
            Assert.Equal(P.Multiplayer, SpikeS6Flow.Next(P.Multiplayer, Act.Singleplayer));
            Assert.Equal(P.Closed, SpikeS6Flow.Next(P.Closed, Act.PanelClosed));
            Assert.Equal(P.StartNew, SpikeS6Flow.Next(P.StartNew, Act.Difficulty));
        }
    }

    public class SpikeS6KeysTests
    {
        [Fact]
        public void Swap_TakesTheKeyReads_AndLeavesTheRest()
        {
            MethodInfo down = typeof(Input).GetMethod("GetKeyDown", new[] { typeof(KeyCode) });
            MethodInfo up = typeof(Input).GetMethod("GetKeyUp", new[] { typeof(KeyCode) });
            MethodInfo byName = typeof(Input).GetMethod("GetKeyDown", new[] { typeof(string) });
            var code = new[]
            {
                new CodeInstruction(OpCodes.Call, down), new CodeInstruction(OpCodes.Call, up),
                new CodeInstruction(OpCodes.Call, byName), new CodeInstruction(OpCodes.Ret),
            };
            var after = SpikeS6Keys.Swap(code).ToList();
            Assert.Equal(typeof(SpikeS6Keys), ((MethodInfo)after[0].operand).DeclaringType);
            Assert.Equal("GetKeyUp", ((MethodInfo)after[1].operand).Name);
            Assert.Equal(typeof(SpikeS6Keys), ((MethodInfo)after[1].operand).DeclaringType);
            Assert.Same(byName, after[2].operand);
        }

        [Fact]
        public void TheTwoStockMethods_AreThere()
        {
            Assert.NotNull(AccessTools.Method(typeof(PopupDialog), "Update", Type.EmptyTypes));
            Assert.NotNull(AccessTools.Method(typeof(MenuNavigation), "CheckKeyboardInput", Type.EmptyTypes));
            Assert.NotNull(AccessTools.Method(typeof(MainMenu), "OnLoadDialogFinished", new[] { typeof(string) }));
            Assert.NotNull(AccessTools.Method(typeof(RnDBuilding), "OnClicked", Type.EmptyTypes));
        }
    }

    public class SpikeS6DifficultyTests
    {
        private static ConfigNode Node(string a, string b)
        {
            var n = new ConfigNode("d");
            n.AddValue("CanQuickLoad", a);
            n.AddValue("FundsGainMultiplier", b);
            return n;
        }

        [Fact]
        public void Check_PassesOnlyForExactlyThePlannedKeys()
        {
            ConfigNode before = Node("True", "1");
            Assert.Null(SpikeS6Difficulty.Check(before, Node("False", "1"), new[] { "CanQuickLoad" }));
            Assert.Contains("not changed: [CanQuickLoad]", SpikeS6Difficulty.Check(before, Node("True", "1"), new[] { "CanQuickLoad" }));
            Assert.Contains("changed by itself: [FundsGainMultiplier: 1 -> 0.8]", SpikeS6Difficulty.Check(before, Node("False", "0.8"), new[] { "CanQuickLoad" }));
            Assert.Empty(SpikeS6Difficulty.Diff(before, Node("True", "1")));
        }

        [Fact]
        public void PlannedKeys_AreAmongThoseARaceRecords()
        {
            string[] all = RaceDifficulty.FlightKeys.Concat(RaceDifficulty.DifficultyKeys).Concat(RaceDifficulty.CareerKeys)
                .Concat(RaceDifficulty.AdvancedKeys).Concat(RaceDifficulty.CommNetKeys).ToArray();
            Assert.Equal(43, all.Length);
            Assert.Equal(43, all.Distinct().Count());
            foreach (string key in new[] { "AllowOtherLaunchSites", "IndestructibleFacilities", "CanQuickLoad", "FundsGainMultiplier", "GKerbalLimits", "plasmaBlackout" })
                Assert.Contains(key, all);
        }
    }

    public class SpikeS6ContentTests
    {
        [Fact]
        public void TechLine_SortsParentsAndNormalizesCost()
        {
            Assert.Equal("survivability|15|True|basicScience,engineering101",
                SpikeS6Content.TechLine(" survivability ", "15.0", true, new[] { "engineering101", "basicScience", "" }));
            Assert.Equal("start|0|False|", SpikeS6Content.TechLine("start", "0", false, null));
        }

        [Fact]
        public void TechLinesFromCfg_ReadsTheStockShape()
        {
            string cfg = "TechTree\n{\n\tRDNode\n\t{\n\t\tid = start\n\t\tcost = 0\n\t}\n\tRDNode\n\t{\n" +
                "\t\tid = basicRocketry\n\t\tcost = 5\n\t\tanyToUnlock = False\n\t\tParent\n\t\t{\n" +
                "\t\t\tparentID = start\n\t\t\tlineFrom = RIGHT\n\t\t}\n\t}\n}\n";
            var lines = SpikeS6Content.TechLinesFromCfg(SpikeS6Cfg.Parse(cfg));
            Assert.Equal(new[] { "basicRocketry|5|False|start", "start|0|False|" }, lines.ToArray());
        }

        [Fact]
        public void CompareTech_NamesEachDifference()
        {
            var a = new[] { "start|0|False|", "basicRocketry|5|False|start", "x|1|False|" };
            var b = new[] { "start|0|False|", "basicRocketry|77|False|start", "y|1|False|" };
            var problems = SpikeS6Content.CompareTech(a, b, "mainmenu", "rnd");
            Assert.Equal(3, problems.Count);
            Assert.Contains("differs mainmenu=basicRocketry|5|False|start rnd=basicRocketry|77|False|start", problems);
            Assert.Contains("only-mainmenu x|1|False|", problems);
            Assert.Contains("only-rnd y|1|False|", problems);
            Assert.Empty(SpikeS6Content.CompareTech(a, a, "a", "b"));
        }
    }


    public class SpikeS6RegistrationTests
    {
        [Fact]
        public void S6_IsRegisteredOnceWithPatches()
        {
            SpikeRegistration s6 = Assert.Single(SpikeRegistry.All, r => r.Id == "S6");
            Assert.NotNull(s6.Apply);
        }
    }
}
