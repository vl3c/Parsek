using System.Collections;
using System.Linq;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Kaboom! in a real recording, on the recorded ship and on a ship in the background;
    /// <see cref="KaboomGlueTests"/> checks the ghost drawn from the same events.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private static readonly JointTurnGhostTests.Link[] ShipsToGlue =
        {
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom", parentNode = "top" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart, ownNode = "bottom", parentNode = "top" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.PortPart, parentNode = "top" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.PortPart, docked = true },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom" },
        };

        [InGameTest(Category = "KaboomGlue", Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Kaboom! with its glue on takes a battery out of the recorded ship and two docked ports out of a ship in the background: nothing separates in the recording, and a part blown up without glue only explodes")]
        public IEnumerator AKaboomGlueIsNoSeparation()
        {
            KaboomGlueTests.SkipWithoutKaboom();
            var ctx = new CellContext("kaboom");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Part[] parts = null;
                IEnumerator rig = ctx.HangShips(ShipsToGlue, "kaboom", p => parts = p);
                while (rig.MoveNext()) yield return rig.Current;
                uint[] pids = parts.Select(p => p.persistentId).ToArray();
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string flown = ctx.Tree.ActiveRecordingId;
                int branches = ctx.Tree.BranchPoints.Count;

                float gap = Distance(parts[0], parts[2]);
                KaboomGlueTests.Blow(parts[1], glued: true);
                IEnumerator settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(parts[1] == null && parts[2] != null && parts[2].parent == parts[0],
                    "the battery is gone and the parts beside it are joined");
                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == flown
                    && ctx.Tree.BranchPoints.Count == branches, "the glue is no split of the recording");
                float moved = gap - Distance(parts[0], parts[2]);

                IEnumerator leave = ctx.LetGo(parts[0]);
                while (leave.MoveNext()) yield return leave.Current;
                AssertWeld(ctx.Tree.Recordings[flown].PartEvents, pids, new[] { 1 }, 2, moved, "the flown ship");

                Vessel left = parts[0].vessel;
                InGameAssert.IsTrue(left != FlightGlobals.ActiveVessel
                    && ctx.Tree.BackgroundMap.ContainsKey(left.persistentId),
                    "the ships that left are recorded in the background");
                string background = ctx.Tree.BackgroundMap[left.persistentId];
                gap = Distance(parts[2], parts[5]);
                KaboomGlueTests.GluePorts(parts[3], parts[4]);
                settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(parts[3] == null && parts[4] == null && parts[5] != null
                    && parts[5].parent == parts[2] && parts[5].vessel == left, "the ports are gone and the ship is whole");
                AssertWeld(ctx.Tree.Recordings[background].PartEvents, pids, new[] { 3, 4 }, 5,
                    gap - Distance(parts[2], parts[5]), "the ship in the background");

                KaboomGlueTests.Blow(parts[5], glued: false);
                settle = Wait(1f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(ctx.Tree.BackgroundMap.TryGetValue(left.persistentId, out string still)
                    && still == background, "the ship in the background goes on in one recording");
                InGameAssert.AreEqual(1, ctx.Tree.Recordings[background].PartEvents.Count(e =>
                    e.partPersistentId == pids[5] && e.eventType == PartEventType.Destroyed),
                    "the part blown up without glue explodes, once");
            }
            finally
            {
                ctx.Teardown();
            }
        }
    }
}
