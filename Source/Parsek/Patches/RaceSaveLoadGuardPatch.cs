using System.Collections.Generic;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// In a race save, turns back F9 and both Load windows for a save the race does not let a player load
    /// (<see cref="RaceLoadRule"/>). Decompiled KSP 1.12.5: F9, the flight pause menu's Load window and
    /// Alt+F9 end in <c>QuickSaveLoad.onQuickloadPipelineFinished</c>, the Space Center's Load window in
    /// <c>KSCPauseMenu.onPipelineFinished</c>. Both are handed the parsed file, and nothing has changed by
    /// then: only afterwards do they announce the game and write it over <c>persistent.sfs</c>, long before
    /// <see cref="RaceLoadGatePatch"/> could ask. The main menu loads <c>persistent.sfs</c> only, and a
    /// revert, a rewind and a Re-Fly load through other calls: none of them comes through here.
    /// By <see cref="RaceGate.HasRaceMark"/>: it holds while Parsek is inert.
    /// </summary>
    [HarmonyPatch(typeof(QuickSaveLoad), "onQuickloadPipelineFinished")]
    internal static class RaceQuickloadGuardPatch
    {
        static bool Prefix(ConfigNode node)
        {
            if (!RaceGate.HasRaceMark || RaceSaveLoadGuard.Allow(node, "flight"))
                return true;
            // As stock does when it cannot use the file: the Load window has paused the flight.
            FlightDriver.SetPause(false);
            return false;
        }
    }

    /// <summary>The Space Center's Load window: see <see cref="RaceQuickloadGuardPatch"/>.</summary>
    [HarmonyPatch(typeof(KSCPauseMenu), "onPipelineFinished")]
    internal static class RaceSpaceCenterLoadGuardPatch
    {
        static bool Prefix(ConfigNode node)
        {
            return !RaceGate.HasRaceMark || RaceSaveLoadGuard.Allow(node, "space-center");
        }
    }

    internal static class RaceSaveLoadGuard
    {
        private const string Tag = "Race";

        internal static bool Allow(ConfigNode file, string from)
        {
            RaceMergedFlight missing;
            string reason = Reason(file, out missing);
            if (reason == null)
            {
                ParsekLog.Info(Tag, "Load rule: save let in from=" + from);
                return true;
            }
            ParsekLog.Warn(Tag, "Load rule: save refused from=" + from + " reason=" + reason
                + " flight=" + (missing.Name ?? "none"));
            ParsekLog.ScreenMessage(RaceLoadRule.MessageFor(reason, missing), RaceLoadRule.MessageSeconds);
            return false;
        }

        internal static string Reason(ConfigNode file, out RaceMergedFlight missing)
        {
            bool isOn = RaceGate.CurrentReason != RaceGate.ReasonInert;
            // While Parsek is off its lists can be empty; what it loaded and writes back is still in the game.
            List<RaceMergedFlight> merged = isOn ? MergedNow()
                : RaceLoadRule.MergedFlights(ScenarioNodeLookup.FindInProtoList(
                    HighLogic.CurrentGame?.scenarios, ScenarioNodeLookup.ParsekScenarioName));
            return RaceLoadRule.Refuse(file, RaceGate.CurrentLink, merged, isOn, out missing);
        }

        /// <summary>
        /// Every merged flight the running game holds, a replaced one and one this build cannot read included:
        /// they are all in each of its saves.
        /// </summary>
        internal static List<RaceMergedFlight> MergedNow()
        {
            var merged = new List<RaceMergedFlight>();
            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec.MergeState != MergeState.NotCommitted)
                        merged.Add(new RaceMergedFlight { Id = rec.RecordingId, EndUT = rec.ExplicitEndUT, Name = rec.VesselName });
                }
            }
            foreach (InertRecordingTrees.Entry held in InertRecordingTrees.Entries)
                RaceLoadRule.AddMergedFlights(held.Node, merged);
            return merged;
        }
    }
}
