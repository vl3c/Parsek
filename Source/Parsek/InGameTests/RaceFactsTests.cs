using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the facts only a race reads (multiplayer R3E-08): a recording started and
    /// cheated on in the running game holds its tools in a race save, and holds none, nor writes
    /// one, in a single-player save. Each cell reads both halves from the save it runs in: RACE-10
    /// (a race save) and RACE-20 (a single-player save). It drops the recording it started. The last
    /// cell is R7-03's: the cheats a normal game keeps off.
    /// </summary>
    public class RaceFactsTests
    {
        private const string Category = "RaceFacts";
        private const string Tag = "RaceFactsInGame";
        private const float FirstPointTimeoutSeconds = 10f;
        // Two looks of the recorder.
        private const float LookSeconds = 2.5f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // The date the test's own recording started at.
        private double startedUT;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A recording started while this test runs, then teleported by a call of stock's "
                + "teleport handler with no move: in a race save it carries the test-tools mark from its start "
                + "and the teleport; in a single-player save it carries nothing and its save node says nothing.")]
        public IEnumerator ToolsMarkARaceFlightOnly()
        {
            IEnumerator start = StartOwnRecording("ToolsMarkARaceFlightOnly");
            while (start.MoveNext())
                yield return start.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            try
            {
                IEnumerator point = RuntimeTests.WaitForActiveRecordingPoint(flight, FirstPointTimeoutSeconds);
                while (point.MoveNext())
                    yield return point.Current;
                Recording rec = ActiveRecording(flight);
                Vessel vessel = FlightGlobals.ActiveVessel;
                double teleportUT = Planetarium.GetUniversalTime();
                InGameAssert.IsTrue(flight.HandleCheatTeleport(vessel, vessel.mainBody), "the recorder took the teleport");
                string uses = Describe(rec.ToolUses);
                ParsekLog.Info("TestRunner", Tag + ": armed=" + (FactCapture.Armed ? "1" : "0") + " uses=" + uses);
                if (!FactCapture.Armed)
                {
                    AssertNothingKept(rec, uses);
                    yield break;
                }
                InGameAssert.IsTrue(FactCapture.TestToolingUsed, "the race save must be marked by this batch");
                InGameAssert.IsTrue(Has(rec, ToolKind.TestTooling, null, startedUT),
                    "the test-tools mark must be there from the start (UT " + startedUT.ToString("R", IC) + "): " + uses);
                InGameAssert.IsTrue(Has(rec, ToolKind.CheatTeleport, null, teleportUT), "the teleport must be there: " + uses);
            }
            finally
            {
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceFacts test cleanup");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The debug menu's funds button pressed up and down during a recording, with the answer for a normal "
                + "game: it works, and a race save marks the flight with the funds tool and tells the player that he scores no "
                + "more; a single-player save keeps nothing.")]
        public IEnumerator CheatedFundsMarkARaceFlightOnly()
        {
            if (Funding.Instance == null)
            {
                InGameAssert.Skip("requires a career save (funds)");
                yield break;
            }
            IEnumerator start = StartOwnRecording("CheatedFundsMarkARaceFlightOnly");
            while (start.MoveNext())
                yield return start.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            // Inactive, so that the page's own Awake does not look for its buttons.
            var page = new GameObject("RaceFactsFunds");
            page.SetActive(false);
            try
            {
                IEnumerator point = RuntimeTests.WaitForActiveRecordingPoint(flight, FirstPointTimeoutSeconds);
                while (point.MoveNext())
                    yield return point.Current;
                Recording rec = ActiveRecording(flight);
                double cheatUT = Planetarium.GetUniversalTime(), funds = Funding.Instance.Funds;
                ParsekRaceCheatHold.TestGameForTesting = false;
                CheatsCareer career = page.AddComponent<CheatsCareer>();
                FieldInfo small = AccessTools.Field(typeof(CheatsCareer), "fundsSmall");
                small.SetValue(career, System.Convert.ChangeType(1000, small.FieldType));
                AccessTools.Method(typeof(CheatsCareer), "OnFundsPosClick").Invoke(career, null);
                InGameAssert.ApproxEqual(funds + 1000, Funding.Instance.Funds, 0.5, "the button adds the funds");
                AccessTools.Method(typeof(CheatsCareer), "OnFundsNegClick").Invoke(career, null);
                string uses = Describe(rec.ToolUses);
                ParsekLog.Info("TestRunner", Tag + ": funds armed=" + (FactCapture.Armed ? "1" : "0") + " uses=" + uses);
                if (FactCapture.Armed)
                    InGameAssert.IsTrue(Has(rec, ToolKind.CheatCurrency, ToolUseDecision.FundsDetail, cheatUT),
                        "the cheated funds must mark the flight: " + uses);
                else
                    AssertNothingKept(rec, uses);
            }
            finally
            {
                ParsekRaceCheatHold.TestGameForTesting = null;
                UnityEngine.Object.Destroy(page);
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceFacts test cleanup");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A cheat switch of KSP turned on during a recording: a race save marks the flight with it "
                + "at the next look, a single-player save keeps nothing.")]
        public IEnumerator ACheatSwitchMarksARaceFlightOnly()
        {
            if (CheatOptions.UnbreakableJoints)
            {
                InGameAssert.Skip("requires KSP's unbreakable joints switch to be off");
                yield break;
            }
            IEnumerator start = StartOwnRecording("ACheatSwitchMarksARaceFlightOnly");
            while (start.MoveNext())
                yield return start.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            try
            {
                Recording rec = ActiveRecording(flight);
                InGameAssert.IsFalse(Has(rec, ToolKind.CheatOption, "UnbreakableJoints", double.MaxValue), "a switch that is off marks nothing");
                CheatOptions.UnbreakableJoints = true;
                float until = Time.realtimeSinceStartup + LookSeconds;
                while (Time.realtimeSinceStartup < until)
                    yield return null;
                string uses = Describe(rec.ToolUses);
                ParsekLog.Info("TestRunner", Tag + ": switch armed=" + (FactCapture.Armed ? "1" : "0") + " uses=" + uses);
                if (FactCapture.Armed)
                    InGameAssert.IsTrue(Has(rec, ToolKind.CheatOption, "UnbreakableJoints", Planetarium.GetUniversalTime()),
                        "the switch must mark the flight: " + uses);
                else
                    AssertNothingKept(rec, uses);
            }
            finally
            {
                CheatOptions.UnbreakableJoints = false;
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceFacts test cleanup");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A right click on the debug menu's Max Progression during a recording: a race save keeps the "
                + "milestones it completed and marks the flight, a single-player save keeps nothing.")]
        public IEnumerator MaxProgressionMarksARaceFlightOnly()
        {
            if (ProgressTracking.Instance == null)
            {
                InGameAssert.Skip("requires a game with stock's progress tracking");
                yield break;
            }
            IEnumerator start = StartOwnRecording("MaxProgressionMarksARaceFlightOnly");
            while (start.MoveNext())
                yield return start.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            var button = new GameObject("RaceFactsMaxProgression");
            try
            {
                Recording rec = ActiveRecording(flight);
                // The four that stock's right click completes (decompiled ProgressTracking.CheatEarlyProgression).
                ProgressTracking progress = ProgressTracking.Instance;
                KSPAchievements.CelestialBodySubtree home = progress.GetBodyTree(FlightGlobals.GetHomeBody());
                int open = 0;
                foreach (ProgressNode node in new ProgressNode[] { progress.firstLaunch, progress.reachSpace, home.orbit, home.science })
                    open += node.IsComplete ? 0 : 1;
                int before = FactCapture.DebugCompletions().Count;
                double pressUT = Planetarium.GetUniversalTime();
                button.AddComponent<MaxProgression>().OnPointerClick(
                    new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Right });
                int kept = FactCapture.DebugCompletions().Count - before;
                string uses = Describe(rec.ToolUses);
                ParsekLog.Info("TestRunner", Tag + ": progression armed=" + (FactCapture.Armed ? "1" : "0")
                    + " open=" + open.ToString(IC) + " kept=" + kept.ToString(IC) + " uses=" + uses);
                if (!FactCapture.Armed)
                {
                    InGameAssert.AreEqual(0, kept, "a single-player save keeps no completion");
                    AssertNothingKept(rec, uses);
                    yield break;
                }
                InGameAssert.AreEqual(open, kept, "one fact for each milestone that was still open");
                InGameAssert.IsTrue(Has(rec, ToolKind.DebugAction, DebugActions.MaxProgression, pressUT), "the press must mark the flight: " + uses);
            }
            finally
            {
                UnityEngine.Object.Destroy(button);
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceFacts test cleanup");
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A cheat switch of the debug menu pressed on, and one that was left on when the scene loaded: a normal "
                + "game of a race save puts both off, a single-player save leaves both on. The host is a test game, which "
                + "keeps its cheats, so the cell answers for a normal one.")]
        public IEnumerator CheatsStayOffInARaceOnly()
        {
            if (CheatOptions.NoCrashDamage || CheatOptions.UnbreakableJoints)
            {
                InGameAssert.Skip("requires KSP's crash damage and unbreakable joints switches to be off");
                yield break;
            }
            var page = new GameObject("RaceFactsCheatSwitch");
            page.SetActive(false);
            try
            {
                ParsekRaceCheatHold.TestGameForTesting = false;
                NoCrashDamage control = page.AddComponent<NoCrashDamage>();
                control.toggle = page.AddComponent<UnityEngine.UI.Toggle>();
                // Stock's own Awake listens to the switch from here on.
                page.SetActive(true);
                yield return null;
                control.toggle.isOn = true;
                bool pressed = CheatOptions.NoCrashDamage, shown = control.toggle.isOn;
                CheatOptions.UnbreakableJoints = true;
                List<string> swept = ParsekRaceCheatHold.Sweep("in-game test");
                bool left = CheatOptions.UnbreakableJoints, race = RaceGate.HasRaceMark;
                ParsekLog.Info("TestRunner", Tag + ": cheats race=" + (race ? "1" : "0")
                    + " pressed=" + (pressed ? "on" : "off") + " left=" + (left ? "on" : "off"));
                InGameAssert.AreEqual(!race, pressed, "a pressed cheat switch");
                InGameAssert.AreEqual(pressed, shown, "the switch shows what it is");
                InGameAssert.AreEqual(!race, left, "a cheat switch that was left on");
                InGameAssert.AreEqual(race ? "UnbreakableJoints" : "", string.Join(",", swept.ToArray()), "what was switched off");
            }
            finally
            {
                ParsekRaceCheatHold.TestGameForTesting = null;
                CheatOptions.NoCrashDamage = CheatOptions.UnbreakableJoints = false;
                UnityEngine.Object.Destroy(page);
            }
        }

        private IEnumerator StartOwnRecording(string test)
        {
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext())
                yield return unpack.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (flight == null || vessel == null || vessel.packed)
                InGameAssert.Skip("requires a flight with an unpacked active vessel");
            if (flight.IsRecording || flight.HasActiveTree)
                InGameAssert.Skip("requires no recording of its own running: this test starts and drops one");
            flight.StartRecording(suppressStartScreenMessage: true);
            startedUT = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(flight.IsRecording, test + ": the recording did not start");
        }

        private static Recording ActiveRecording(ParsekFlight flight)
        {
            RecordingTree tree = flight.ActiveTreeForSerialization;
            Recording rec = null;
            InGameAssert.IsTrue(tree != null && tree.ActiveRecordingId != null
                && tree.Recordings.TryGetValue(tree.ActiveRecordingId, out rec) && rec != null, "the active recording");
            return rec;
        }

        private static void AssertNothingKept(Recording rec, string uses)
        {
            InGameAssert.IsTrue(rec.ToolUses == null, "a single-player recording must hold no tool use: " + uses);
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            InGameAssert.AreEqual(0, node.GetNodes(ToolUseFacts.NodeName).Length, "tool uses in its save node");
        }

        /// <summary>A use of this kind (and detail, when given) first made at or before a date.</summary>
        private static bool Has(Recording rec, ToolKind kind, string detail, double byUT)
        {
            return rec.ToolUses != null
                && rec.ToolUses.Exists(u => u.Kind == kind && (detail == null || u.Detail == detail) && u.FirstUT <= byUT);
        }

        private static string Describe(List<ToolUse> uses)
        {
            if (uses == null)
                return "none";
            var parts = new List<string>();
            foreach (ToolUse u in uses)
                parts.Add(u.Kind + "/" + (u.Detail ?? "-") + "@" + u.FirstUT.ToString("R", IC));
            return string.Join(",", parts.ToArray());
        }
    }
}
