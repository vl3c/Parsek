using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the facts only a race reads (multiplayer R3E-08): a recording started and
    /// cheated on in the running game holds its tools in a race save, and holds none, nor writes
    /// one, in a single-player save. Each cell reads both halves from the save it runs in: RACE-10
    /// (a race save) and RACE-20 (a single-player save). It drops the recording it started.
    /// </summary>
    public class RaceFactsTests
    {
        private const string Category = "RaceFacts";
        private const string Tag = "RaceFactsInGame";
        private const float FirstPointTimeoutSeconds = 10f;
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
            Description = "Funds added and taken back under the debug menu's reason during a recording: a race "
                + "save marks the flight with the funds tool, a single-player save keeps nothing.")]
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
            try
            {
                IEnumerator point = RuntimeTests.WaitForActiveRecordingPoint(flight, FirstPointTimeoutSeconds);
                while (point.MoveNext())
                    yield return point.Current;
                Recording rec = ActiveRecording(flight);
                double cheatUT = Planetarium.GetUniversalTime();
                Funding.Instance.AddFunds(1000, TransactionReasons.Cheating);
                Funding.Instance.AddFunds(-1000, TransactionReasons.Cheating);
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
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceFacts test cleanup");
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
