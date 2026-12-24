using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the load rule of a race (multiplayer R1-29, design 7.16): saves made from the running game,
    /// as stock's quicksave makes them, handed to the two methods in which F9 and stock's Load windows end. A
    /// refused one must leave the game as it is. The xUnit suite proves the rule itself. Hosted by
    /// RACE-28-older-saves-refused; self-skips outside a race.
    /// </summary>
    public class RaceSaveLoadInGameTests
    {
        private const string Tag = "RaceSaveLoadInGame";

        /// <summary>The save stock would write now (decompiled <c>QuickSaveLoad.doSave</c>), with this start scene.</summary>
        private static ConfigNode SaveOfNow(GameScenes startScene)
        {
            Game game = HighLogic.CurrentGame.Updated();
            GameScenes before = game.startScene;
            var root = new ConfigNode();
            try
            {
                game.startScene = startScene;
                game.Save(root);
            }
            finally
            {
                game.startScene = before;
            }
            return root;
        }

        private static MethodBase RequireGuarded(Type stock, string method, Type guard)
        {
            MethodBase target = AccessTools.Method(stock, method);
            InGameAssert.IsNotNull(target, stock.Name + "." + method);
            HarmonyLib.Patches patches = Harmony.GetPatchInfo(target);
            // Without the guard the calls below would load the save and end the test's scene.
            InGameAssert.IsTrue(patches != null && patches.Prefixes.Any(p => p.PatchMethod.DeclaringType == guard),
                "Parsek's guard on " + stock.Name + "." + method);
            return target;
        }

        private static void AssertLetIn(ConfigNode save, string what)
        {
            string reason = RaceSaveLoadGuard.Reason(save, out _);
            InGameAssert.IsTrue(reason == null, what + " is refused: " + reason);
        }

        private static IEnumerator AssertRefused(MethodBase load, object owner, ConfigNode save, string expected)
        {
            string reason = RaceSaveLoadGuard.Reason(save, out _);
            InGameAssert.IsTrue(reason != null && reason.StartsWith(expected, StringComparison.Ordinal),
                "expected a refusal for " + expected + ", read " + (reason ?? "none"));
            Game game = HighLogic.CurrentGame;
            GameScenes scene = HighLogic.LoadedScene;
            double ut = Planetarium.GetUniversalTime();
            load.Invoke(owner, new object[] { save, HighLogic.SaveFolder, new Version(1, 12, 5) });
            yield return null;
            yield return null;
            InGameAssert.AreEqual(scene, HighLogic.LoadedScene, "the scene after a refused load");
            InGameAssert.IsTrue(ReferenceEquals(game, HighLogic.CurrentGame), "a refused load replaced the running game");
            InGameAssert.IsTrue(Planetarium.GetUniversalTime() >= ut, "a refused load turned the clock back");
        }

        [InGameTest(Category = "RaceSaveLoad", Scene = GameScenes.FLIGHT,
            Description = "In a race save, the quicksave of the flight in the air may be loaded, and one made at "
                + "the Space Center is turned back in the method F9 and the flight's Load window end in: "
                + "same scene, same game, not paused.")]
        public IEnumerator FlightLoadsOnlyItsOwnQuicksaves()
        {
            RaceTestContext.RequireRace();
            MethodBase load = RequireGuarded(typeof(QuickSaveLoad), "onQuickloadPipelineFinished", typeof(RaceQuickloadGuardPatch));
            AssertLetIn(SaveOfNow(GameScenes.FLIGHT), "the quicksave of this flight");
            IEnumerator refused = AssertRefused(load, QuickSaveLoad.fetch, SaveOfNow(GameScenes.SPACECENTER),
                RaceLoadRule.ReasonNotInFlight);
            while (refused.MoveNext())
                yield return refused.Current;
            InGameAssert.IsFalse(FlightDriver.Pause, "the flight is paused after a refused load");
            ParsekLog.Info(Tag, "FlightLoadsOnlyItsOwnQuicksaves: own let in, other refused");
        }

        [InGameTest(Category = "RaceSaveLoad", Scene = GameScenes.SPACECENTER,
            Description = "In a race save with a merged flight, a save made in a flight that still has it may be "
                + "loaded from the Space Center; the same save without it, and a Space Center save, are turned back "
                + "in the method the Load window ends in.")]
        public IEnumerator SpaceCenterLoadsNothingOlderThanAMergedFlight()
        {
            RaceTestContext.RequireRace();
            int merged = RaceSaveLoadGuard.MergedNow().Count;
            if (merged == 0)
                InGameAssert.Skip("requires a race save with a merged flight");
            MethodBase load = RequireGuarded(typeof(KSCPauseMenu), "onPipelineFinished", typeof(RaceSpaceCenterLoadGuardPatch));

            ConfigNode save = SaveOfNow(GameScenes.FLIGHT);
            AssertLetIn(save, "a flight's save that has every merged flight");
            ConfigNode older = save.CreateCopy();
            ScenarioNodeLookup.FindInGameNode(older.GetNode("GAME"), ScenarioNodeLookup.ParsekScenarioName)
                .RemoveNodes(RaceTreeFile.NodeTree);

            KSCPauseMenu menu = KSCPauseMenu.Create(() => { });
            try
            {
                foreach (IEnumerator refused in new[]
                {
                    AssertRefused(load, menu, older, RaceLoadRule.LacksFlightPrefix),
                    AssertRefused(load, menu, SaveOfNow(GameScenes.SPACECENTER), RaceLoadRule.ReasonNotInFlight),
                })
                {
                    while (refused.MoveNext())
                        yield return refused.Current;
                }
            }
            finally
            {
                AccessTools.Method(typeof(KSCPauseMenu), "Dismiss").Invoke(menu, null);
            }
            ParsekLog.Info(Tag, "SpaceCenterLoadsNothingOlderThanAMergedFlight: merged=" + merged + " older and Space Center refused");
        }
    }
}
