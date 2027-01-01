using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A weld by the mod Konstruction in a real recording, on the recorded ship and on a ship in the
    /// background; <see cref="KonstructionWeldTests"/> checks the ghost drawn from the same events.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        // Three ships in a row, docked twice.
        private static readonly JointTurnGhostTests.Link[] ShipsToWeld =
            KonstructionWeldTests.TwoShips.Concat(new[]
            {
                new JointTurnGhostTests.Link { part = KonstructionWeldTests.PortPart, parentNode = "top" },
                new JointTurnGhostTests.Link { part = KonstructionWeldTests.PortPart, docked = true },
                new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom" },
            }).ToArray();

        [InGameTest(Category = "KonstructionWeld", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Ships welded by Konstruction, one weld on the recorded ship and one on a ship in the background, stay whole in the recording: nothing separates, the two ports explode and the second ship moves up")]
        public IEnumerator AKonstructionWeldIsNoSeparation()
        {
            KonstructionWeldTests.SkipWithoutKonstruction();
            var ctx = new CellContext("konstruction");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangShips(ShipsToWeld, "konstruction", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                uint[] pids = parts.Select(p => p.persistentId).ToArray();
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string flown = ctx.Tree.ActiveRecordingId;
                int branches = ctx.Tree.BranchPoints.Count;

                float gap = Distance(parts[0], parts[3]);
                KonstructionWeldTests.Weld(parts[2]);
                IEnumerator settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(parts[1] == null && parts[2] == null && parts[3] != null
                    && parts[3].parent == parts[0], "the first two ships are welded and their ports are gone");
                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == flown
                    && ctx.Tree.BranchPoints.Count == branches, "a weld is no split of the recording");
                float moved = gap - Distance(parts[0], parts[3]);

                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                AssertWeld(ctx.Tree.Recordings[flown].PartEvents, pids, new[] { 1, 2 }, 3, moved, "the flown ship");

                Vessel left = parts[0].vessel;
                InGameAssert.IsTrue(left != FlightGlobals.ActiveVessel, "the welded ships left");
                InGameAssert.IsTrue(ctx.Tree.BackgroundMap.TryGetValue(left.persistentId, out string background),
                    "the ships that left are recorded in the background");
                gap = Distance(parts[4], parts[7]);
                KonstructionWeldTests.Weld(parts[6]);
                settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(parts[5] == null && parts[6] == null && parts[7] != null
                    && parts[7].parent == parts[4], "the third ship is welded on");
                InGameAssert.IsTrue(parts[7].vessel == parts[0].vessel
                    && ctx.Tree.BackgroundMap.TryGetValue(left.persistentId, out string still) && still == background,
                    "the ship in the background goes on in one recording");
                AssertWeld(ctx.Tree.Recordings[background].PartEvents, pids, new[] { 5, 6 }, 7, gap - Distance(parts[4], parts[7]),
                    "the ship in the background");
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // The battery pack between two others is the shortest thing these tests take out.
        private const float ShortestWeldMetres = 0.1f;

        private static float Distance(Part a, Part b) => Vector3.Distance(a.transform.position, b.transform.position);

        /// <summary>The weld that took these parts out of the row and moved the next one up.</summary>
        private static void AssertWeld(List<PartEvent> all, uint[] pids, int[] gone, int joined, float moved,
            string what)
        {
            List<PartEvent> events = all.Where(e => pids.Skip(1).Contains(e.partPersistentId)).ToList();
            ParsekLog.Info("TestRunner", "Weld recorded by " + what + ": moved " + moved.ToString("F3", IC)
                + " m, events=" + string.Join(",", events.Select(e => e.eventType + ":" + e.partName + ":"
                + e.value.ToString("F3", IC)).ToArray()));
            InGameAssert.IsFalse(events.Any(e => e.eventType == PartEventType.Decoupled), what + ": no part separates");
            foreach (int i in gone)
                InGameAssert.AreEqual(1, events.Count(e => e.eventType == PartEventType.Destroyed
                    && e.partPersistentId == pids[i]), what + ": part " + i.ToString(IC) + " explodes, once");
            InGameAssert.AreEqual(gone.Length, events.Count(e => e.eventType == PartEventType.Destroyed), what
                + ": nothing else explodes");
            List<PartEvent> slide = events.Where(e => JointTurn.IsWeldSlide(e.moduleIndex)).ToList();
            InGameAssert.IsTrue(slide.Count == 2 && slide.All(e => e.partPersistentId == pids[joined])
                && slide[0].eventType == PartEventType.RoboticMotionStarted
                && slide[1].eventType == PartEventType.RoboticMotionStopped, what + ": the move is recorded, once");
            InGameAssert.IsTrue(moved > ShortestWeldMetres && Mathf.Abs(slide[1].value - moved) < 0.05f, what + ": recorded "
                + slide[1].value.ToString("F3", IC) + " m, the ship moved " + moved.ToString("F3", IC) + " m");
        }
    }
}
