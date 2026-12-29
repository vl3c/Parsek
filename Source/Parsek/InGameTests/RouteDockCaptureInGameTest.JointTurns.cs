using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Docked parts that turn, in a real recording: the ships of <see cref="JointTurnGhostTests"/> hang
    /// on the recorded ship, then leave it and go on as a ship in the background. The other cells of
    /// that class check the ghost; these check that both recorders write what it is drawn from.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const float JointTurnWaitSeconds = 45f;
        // Dock Rotate welds with a 4 s slide and removes the ports at its end.
        private const float WeldWaitSeconds = 7f;

        [InGameTest(Category = "DockingPortTurns", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A docking port turned on the recorded ship and one turned on a ship in the background are both in the recording, each with the angle it was turned by")]
        public IEnumerator ATurnIsRecordedOnTheFlownShipAndInTheBackground()
        {
            var ctx = new CellContext("joint-turn");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangDockedShips("ships", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                float start = JointTurnGhostTests.JointDegrees(parts[2], parts[1]);
                IEnumerator turn = WaitForTurn(JointTurnGhostTests.TurnStockPort(parts[2], 15f), "the flown ship's turn");
                while (turn.MoveNext()) yield return turn.Current;
                float turned = JointTurnGhostTests.JointDegrees(parts[2], parts[1]);

                string flown = ctx.Tree.ActiveRecordingId;
                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                AssertTurn(ctx.Tree.Recordings[flown].PartEvents, parts, start, turned, "the flown ship");

                Vessel left = parts[0].vessel;
                InGameAssert.IsTrue(left != FlightGlobals.ActiveVessel
                    && ctx.Tree.BackgroundMap.TryGetValue(left.persistentId, out string background),
                    "the ships that left are recorded in the background");
                ctx.Tree.BackgroundMap.TryGetValue(left.persistentId, out background);
                turn = WaitForTurn(JointTurnGhostTests.TurnStockPort(parts[1], -12f), "the turn in the background");
                while (turn.MoveNext()) yield return turn.Current;
                AssertTurn(ctx.Tree.Recordings[background].PartEvents, parts, turned,
                    JointTurnGhostTests.JointDegrees(parts[2], parts[1]), "the ship in the background");
            }
            finally
            {
                ctx.Teardown();
            }
        }

        [InGameTest(Category = "DockingPortTurns", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The recorded ship lets the turning half go in the middle of a turn: the recorded turn ends there, at the angle it had")]
        public IEnumerator UndockingInTheMiddleOfATurnEndsIt()
        {
            var ctx = new CellContext("joint-undock");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangDockedShips("undock", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                ctx.WillLeave(parts[2]);
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string flown = ctx.Tree.ActiveRecordingId;

                float start = JointTurnGhostTests.JointDegrees(parts[2], parts[1]);
                Func<bool> turning = JointTurnGhostTests.TurnStockPort(parts[2], 15f);
                Func<float> turned = () => Mathf.Abs(JointTurn.WrapDegrees(
                    JointTurnGhostTests.JointDegrees(parts[2], parts[1]) - start));
                IEnumerator part = WaitUntil(() => turned() > 8f, JointTurnWaitSeconds, "the middle of the turn");
                while (part.MoveNext()) yield return part.Current;
                InGameAssert.IsTrue(turning() && turned() > 8f, "the ships were turning, by "
                    + turned().ToString("F1", IC) + " degrees");
                float before = JointTurnGhostTests.JointDegrees(parts[2], parts[1]);
                parts[2].FindModuleImplementing<ModuleDockingNode>().Undock();
                InGameAssert.IsTrue(parts[2].vessel != parts[1].vessel, "the port let the ship go");
                IEnumerator settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;

                // The next split writes the flown ship's recording out, if the undock did not.
                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                List<PartEvent> joint = ctx.Tree.Recordings[flown].PartEvents.Where(e =>
                    e.partPersistentId == parts[2].persistentId && e.moduleIndex == JointTurn.PortJointBase).ToList();
                InGameAssert.IsTrue(joint.Count >= 2, "the turn is recorded, " + joint.Count.ToString(IC) + " events");
                PartEvent last = joint[joint.Count - 1];
                float off = JointTurn.WrapDegrees(last.value - before);
                ParsekLog.Info("TestRunner", "JointTurn undock: ends with " + last.eventType + " off="
                    + off.ToString("F2", IC) + " events=" + joint.Count.ToString(IC));
                InGameAssert.AreEqual(PartEventType.RoboticMotionStopped, last.eventType, "the turn ends with the undock");
                // One physics frame of a turn at 2.5 degrees a second is 0.05; a stale sample is up to 4.4 off.
                InGameAssert.IsTrue(Mathf.Abs(off) < 0.5f, "it ends at the angle the ships had: off by "
                    + off.ToString("F2", IC) + " degrees");
            }
            finally
            {
                ctx.Teardown();
            }
        }

        [InGameTest(Category = "DockRotate", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Two ships welded by Dock Rotate stay whole in the recording: no part separates, the two docking ports go without an explosion, and the ghost closes the gap they leave as the ship did")]
        public IEnumerator AWeldIsNoSeparation()
        {
            JointTurnGhostTests.SkipWithoutDockRotate();
            var ctx = new CellContext("weld");
            GhostCoOrbitalRig.LiveGhost ghost = null;
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangDockedShips("welded", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                uint[] pids = parts.Select(p => p.persistentId).ToArray();
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string flown = ctx.Tree.ActiveRecordingId;
                int branches = ctx.Tree.BranchPoints.Count;

                Vessel flownShip = parts[0].vessel;
                // Seen from the near ship's core: the joint to the flown ship is 90 m long and gives.
                Part core = parts[0];
                var kept = new List<Part> { core, parts[3] };
                ConfigNode before = FlightRecorder.TryBackupSnapshot(flownShip);
                InGameAssert.IsNotNull(before, "no snapshot of the docked ships");
                double startUT = Planetarium.GetUniversalTime();
                Dictionary<string, JointTurnGhostTests.Pose> startPoses = JointTurnGhostTests.LivePoses(flownShip, kept, core);

                PartModule module = parts[2].Modules.Cast<PartModule>()
                    .First(m => m.moduleName == JointTurnPoll.DockRotateModuleName);
                var weld = module.GetType().GetMethod("WeldCouple", Type.EmptyTypes);
                InGameAssert.IsNotNull(weld, "Dock Rotate has WeldCouple");
                weld.Invoke(module, null);
                IEnumerator pause = Wait(WeldWaitSeconds);
                while (pause.MoveNext()) yield return pause.Current;
                InGameAssert.IsTrue(parts[1] == null && parts[2] == null && parts[3] != null
                    && parts[3].parent == parts[0], "the ships are welded and their ports are gone");
                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == flown
                    && ctx.Tree.BranchPoints.Count == branches, "a weld is no split of the recording");

                double endUT = Planetarium.GetUniversalTime();
                Dictionary<string, JointTurnGhostTests.Pose> endPoses = JointTurnGhostTests.LivePoses(flownShip, kept, core);
                string far = JointTurnGhostTests.Key(parts[3], null);
                float closed = (endPoses[far].position - startPoses[far].position).magnitude;
                InGameAssert.IsTrue(closed > 3f * JointTurnGhostTests.RestMeters,
                    "the weld closed the gap of the ports, " + closed.ToString("F2", IC) + " m");
                List<PartEvent> weldEvents = ctx.Flight.ActiveRecorderForSerialization.PartEvents.ToList();
                InGameAssert.AreEqual(1, weldEvents.Count(e => e.eventType == PartEventType.DockedEndSwitched
                    && e.partPersistentId == pids[3]), "the welded half hangs on the other ship, recorded once");
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-weld",
                    "ParsekTest_Weld", weldEvents, flownShip.vesselName, flownShip.persistentId, startUT,
                    out ghost, out string fail), "no ghost of the docked ships: " + fail);
                JointTurnGhostTests.CompareAt(ghost, startUT, startPoses, kept, "weld, start",
                    JointTurnGhostTests.RestMeters, JointTurnGhostTests.RestDegrees, core);
                JointTurnGhostTests.CompareAt(ghost, endUT, endPoses, kept, "weld, end",
                    JointTurnGhostTests.RestMeters, JointTurnGhostTests.RestDegrees, core);
                GhostPlaybackLogic.ResetForLoopCycle(ghost.State, ghost.State.loopCycleIndex + 1);
                GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
                JointTurnGhostTests.CompareAt(ghost, startUT, startPoses, kept, "weld, next pass of a loop",
                    JointTurnGhostTests.RestMeters, JointTurnGhostTests.RestDegrees, core);

                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                List<PartEvent> events = ctx.Tree.Recordings[flown].PartEvents
                    .Where(e => pids.Skip(1).Contains(e.partPersistentId)).ToList();
                ParsekLog.Info("TestRunner", "JointTurn weld: events="
                    + string.Join(",", events.Select(e => e.eventType + ":" + e.partName).ToArray()));
                InGameAssert.IsFalse(events.Any(e => e.eventType == PartEventType.Decoupled
                    || e.eventType == PartEventType.Destroyed), "no part separates and none explodes");
                for (int i = 1; i <= 2; i++)
                    InGameAssert.AreEqual(1, events.Count(e => e.eventType == PartEventType.InventoryPartRemoved
                        && e.partPersistentId == pids[i]), "docking port " + i.ToString(IC) + " is gone, once");
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                ctx.Teardown();
            }
        }

        private static IEnumerator WaitForTurn(Func<bool> turning, string what)
        {
            IEnumerator begin = WaitUntil(turning, 5f, what);
            while (begin.MoveNext()) yield return begin.Current;
            InGameAssert.IsTrue(turning(), what + " began");
            IEnumerator end = WaitUntil(() => !turning(), JointTurnWaitSeconds, what);
            while (end.MoveNext()) yield return end.Current;
            InGameAssert.IsFalse(turning(), what + " ended in time");
            IEnumerator settle = Wait(2.5f);
            while (settle.MoveNext()) yield return settle.Current;
        }

        private static void AssertTurn(List<PartEvent> events, Part[] parts, float from, float to, string what)
        {
            List<PartEvent> joint = events.Where(e => e.partPersistentId == parts[2].persistentId
                && e.moduleIndex == JointTurn.PortJointBase).ToList();
            InGameAssert.IsTrue(joint.Count >= 2, what + ": the joint's turn is recorded, "
                + joint.Count.ToString(IC) + " events");
            PartEvent first = joint[0], last = joint[joint.Count - 1];
            ParsekLog.Info("TestRunner", "JointTurn recorded by " + what + ": " + joint.Count.ToString(IC) + " events, "
                + first.value.ToString("F2", IC) + " to " + last.value.ToString("F2", IC) + " deg, the ship from "
                + from.ToString("F2", IC) + " to " + to.ToString("F2", IC));
            InGameAssert.AreEqual(PartEventType.RoboticMotionStarted, first.eventType, what + ": the first event");
            InGameAssert.AreEqual(PartEventType.RoboticMotionStopped, last.eventType, what + ": the last event");
            InGameAssert.IsTrue(Mathf.Abs(JointTurn.WrapDegrees(first.value - from)) < 2f
                && Mathf.Abs(JointTurn.WrapDegrees(last.value - to)) < 2f, what + ": the recorded angles are the ship's");
            InGameAssert.IsTrue(Mathf.Abs(JointTurn.WrapDegrees(to - from)) > 8f, what + ": the ship really turned");
            InGameAssert.IsFalse(events.Any(e => e.partPersistentId == parts[1].persistentId
                && e.moduleIndex == JointTurn.PortJointBase), what + ": one joint is recorded once");
        }

        private sealed partial class CellContext
        {
            /// <summary>Two docked ships, hanging by their root on the recorded ship.</summary>
            internal IEnumerator HangDockedShips(string label, Action<Part[]> onLive)
                => HangShips(JointTurnGhostTests.DockedShips, label, onLive);

            /// <summary>A ship of these parts, hanging by its root on the recorded ship.</summary>
            internal IEnumerator HangShips(JointTurnGhostTests.Link[] links, string label, Action<Part[]> onLive)
            {
                Vessel ships = null;
                IEnumerator spawn = JointTurnGhostTests.Spawn(links, label, v => ships = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                spawnedVessels.Add(ships);
                Part[] parts = ships.parts.ToArray();
                CoupleToTransport(parts[0]);
                // Dock Rotate sets its joints up again after a couple.
                for (int i = 0; i < 30; i++) yield return null;
                onLive(parts);
            }

            /// <summary>This part leaves the rig on its own, so the teardown removes its ship too.</summary>
            internal void WillLeave(Part root) => attachedRoots.Add(root);

            internal IEnumerator LetGo(Part root)
            {
                int branches = Tree.BranchPoints.Count;
                root.Undock(new DockedVesselInfo
                {
                    name = RunId + "-left",
                    vesselType = VesselType.Probe,
                    rootPartUId = root.flightID,
                });
                IEnumerator split = WaitUntil(() => Flight.IsRecording && Tree.BranchPoints.Count > branches,
                    UndockEventTimeoutSeconds, "the split");
                while (split.MoveNext()) yield return split.Current;
                InGameAssert.IsTrue(Tree.BranchPoints.Count > branches, "the ships left the recorded ship");
                IEnumerator settle = Wait(1f);
                while (settle.MoveNext()) yield return settle.Current;
            }
        }
    }
}
