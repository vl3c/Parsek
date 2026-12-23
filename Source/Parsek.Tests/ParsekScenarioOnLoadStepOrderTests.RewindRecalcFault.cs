using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A plain rewind whose ledger recalculation throws (todo REWIND-FAILURE-LEFTOVERS).</summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        public static class RecalcFault
        {
            internal static bool Armed;
            internal static int Thrown;
            public static bool Prefix()
            {
                if (!Armed) return true;
                Thrown++;
                throw new InvalidOperationException("injected ledger fault");
            }
        }

        [Fact]
        public void ARewindLoadWhoseRecalculationThrows_DoesNotLeaveTheRewindArmed()
        {
            harmony.Patch(AccessTools.Method(typeof(LedgerOrchestrator), "RecalculateAndPatch"),
                prefix: new HarmonyMethod(typeof(RecalcFault), nameof(RecalcFault.Prefix)));
            ResetStatics();
            StaticField("initialLoadDone").SetValue(null, false);
            InstallPlanetarium(100.0);
            HighLogic.CurrentGame = null;
            FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_FILE;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            StepRecorder.Steps = null;
            LoadWith(null);

            StaticField("lastOnSaveScene").SetValue(null, GameScenes.SPACECENTER);
            RewindContext.BeginRewind(50.0, default(BudgetSummary), 0, 0, 0);
            logLines.Clear();
            StepRecorder.Steps = new List<string>();
            RecalcFault.Thrown = 0;
            RecalcFault.Armed = true;
            string rewindLoad;
            try { rewindLoad = LoadWith(null); }
            finally { RecalcFault.Armed = false; }
            Assert.True(RecalcFault.Thrown > 0, "the fault was not reached: " + rewindLoad);
            bool stillArmed = RewindContext.IsRewinding;

            // The next plain scene change (the fault is gone).
            logLines.Clear();
            string nextLoad = LoadWith(null);
            string classified = logLines.FirstOrDefault(l => l.Contains("Load classified:"));
            bool rewoundAgain = logLines.Any(l => l.Contains("OnLoad: rewind detected"));

            Assert.False(stillArmed || rewoundAgain,
                "rewind load: " + rewindLoad + "; still armed after it: " + stillArmed
                + "; next load ran the rewind again: " + rewoundAgain + " (" + ClassificationKinds(classified)
                + ", " + nextLoad + ")");
        }

        private static string LoadWith(ConfigNode node)
        {
            var instance = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(instance);
            try { instance.OnLoad(node ?? new ConfigNode("SCENARIO")); return "returned"; }
            catch (Exception ex) { return "threw " + ex.GetType().Name + ": " + ex.Message; }
            finally { instance.OnDestroy(); }
        }
    }
}
