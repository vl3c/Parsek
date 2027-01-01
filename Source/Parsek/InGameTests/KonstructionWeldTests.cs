using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Two docked ships welded by the mod Konstruction (<see cref="JointWeld"/>): the ports go and the
    /// second ship moves up into their place. The ghost built from the snapshot taken before the weld
    /// must stand like the ships before it, after it and again in a loop's next pass.
    /// </summary>
    public class KonstructionWeldTests
    {
        internal const string Category = "KonstructionWeld";
        internal const string PortPart = "ConstructionPort1";
        // Two parts behind the weld: the one the mod joins and one that only hangs on it.
        internal static readonly JointTurnGhostTests.Link[] TwoShips =
        {
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart },
            new JointTurnGhostTests.Link { part = PortPart, parentNode = "top" },
            new JointTurnGhostTests.Link { part = PortPart, docked = true },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.FarPart, ownNode = "bottom" },
            new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart, ownNode = "bottom", parentNode = "top" },
        };
        private const float Metres = 0.05f;
        private const float Degrees = 2f;
        private const float ShortestMoveMetres = 0.3f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Two docked ships are welded by Konstruction; the ghost stands as they do before and after the weld and in a loop's next pass, and so does a ghost of the welded ship")]
        public IEnumerator WeldedShipsAndTheirGhostMatch()
        {
            SkipWithoutKonstruction();
            return ShipAndGhostMatch(TwoShips, "weld", 2, all => Weld(all[2]));
        }

        /// <summary>
        /// Parts 1 to <paramref name="lastGone"/> of the rig are taken out of it, one press after the
        /// other, and the next part must then hang on part 0. The ghost built from the snapshot taken
        /// before that is compared with the ship at the start, after each press and in a loop's next pass.
        /// </summary>
        internal static IEnumerator ShipAndGhostMatch(JointTurnGhostTests.Link[] rig, string label, int lastGone,
            params Action<Part[]>[] presses)
        {
            Vessel ship = null;
            GhostCoOrbitalRig.LiveGhost ghost = null, welded = null;
            var events = new List<PartEvent>();
            // What the recorders' own handler does for a part that dies.
            EventData<Part>.OnEvent died = p =>
            {
                double ut = Planetarium.GetUniversalTime();
                JointWeld.RecordSlide(p, null, events, ut);
                events.Add(FlightRecorder.BuildDestroyedPartEvent(
                    p.persistentId, p.partInfo?.name, ut, PartEventType.Destroyed));
            };
            try
            {
                IEnumerator spawn = JointTurnGhostTests.Spawn(rig, label + "-ships", v => ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                Part[] all = ship.parts.ToArray();
                uint[] gone = all.Skip(1).Take(lastGone).Select(p => p.persistentId).ToArray();
                List<Part> kept = all.Where((p, i) => i == 0 || i > lastGone).ToList();
                ConfigNode before = FlightRecorder.TryBackupSnapshot(ship);
                InGameAssert.IsNotNull(before, "a snapshot of the ships");
                var when = new List<double> { Planetarium.GetUniversalTime() };
                var poses = new List<Dictionary<string, JointTurnGhostTests.Pose>>
                    { JointTurnGhostTests.LivePoses(ship, kept) };

                GameEvents.onPartDie.Add(died);
                foreach (Action<Part[]> press in presses)
                {
                    // A press in the frame of the pose before it has that pose's time: the ghost has moved by then.
                    yield return new WaitForSeconds(1f);
                    press(all);
                    yield return new WaitForSeconds(2f);
                    InGameAssert.IsTrue(kept.All(p => p != null), "no other part is gone");
                    when.Add(Planetarium.GetUniversalTime());
                    poses.Add(JointTurnGhostTests.LivePoses(ship, kept));
                }
                GameEvents.onPartDie.Remove(died);
                int last = presses.Length;
                InGameAssert.IsTrue(all.Skip(1).Take(lastGone).All(p => p == null) && kept[1].parent == kept[0],
                    "the ship is joined and what was between is gone");
                float moved = LargestMove(poses[0], poses[last]);
                ParsekLog.Info("TestRunner", string.Format(IC, "{0}: moved {1:F3} m, events={2}", label, moved,
                    string.Join(",", events.Select(e => e.eventType + ":" + e.value.ToString("F3", IC)).ToArray())));
                InGameAssert.IsTrue(moved > ShortestMoveMetres, "the far ship moved up, by "
                    + moved.ToString("F3", IC) + " m");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-" + label,
                    "ParsekTest_" + label, events, ship.vesselName, ship.persistentId, when[0],
                    out ghost, out string fail), "no ghost: " + fail);
                JointTurnGhostTests.CompareAt(ghost, when[0], poses[0], kept, label + ", before", Metres, Degrees);
                AreDrawn(ghost, gone, true, "before");
                for (int i = 1; i < last; i++)
                    JointTurnGhostTests.CompareAt(ghost, when[i], poses[i], kept, label + ", step " + i.ToString(IC),
                        Metres, Degrees);
                JointTurnGhostTests.CompareAt(ghost, when[last], poses[last], kept, label + ", after", Metres, Degrees);
                AreDrawn(ghost, gone, false, "after");
                // The engine's order at a cycle's start (ReusePrimaryGhostAcrossCycle).
                GhostPlaybackLogic.ResetForLoopCycle(ghost.State, ghost.State.loopCycleIndex + 1);
                GhostPlaybackLogic.ReactivateGhostPartHierarchyForLoopRewind(ghost.State);
                GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
                JointTurnGhostTests.CompareAt(ghost, when[0], poses[0], kept, label + ", next pass of a loop", Metres, Degrees);
                AreDrawn(ghost, gone, true, "in the next pass");
                JointTurnGhostTests.CompareAt(ghost, when[last], poses[last], kept, label + ", end of the next pass",
                    Metres, Degrees);

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(ship, "parsektest-" + label + "-joined",
                    "ParsekTest_" + label + "Joined", out welded, out fail), "no ghost of the joined ship: " + fail);
                JointTurnGhostTests.CompareAt(welded, double.NaN, poses[last], kept, label + ", snapshot after",
                    Metres, Degrees);
            }
            finally
            {
                GameEvents.onPartDie.Remove(died);
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                GhostCoOrbitalRig.DestroyLiveGhost(welded);
                if (ship != null && ship.state != Vessel.State.DEAD) ship.Die();
            }
        }

        internal static void SkipWithoutKonstruction()
        {
            if (PartLoader.getPartInfoByName(PortPart) == null) InGameAssert.Skip("Konstruction is not installed");
        }

        /// <summary>Presses "Compress Parts" on a docked construction port.</summary>
        internal static void Weld(Part port)
        {
            PartModule module = port.Modules.Cast<PartModule>()
                .FirstOrDefault(m => m.moduleName == KonstructionWeldPatch.ModuleName);
            InGameAssert.IsNotNull(module, port.partInfo.name + " can be welded");
            var press = module.GetType().GetMethod("CompressParts", Type.EmptyTypes);
            InGameAssert.IsNotNull(press, "Konstruction has CompressParts");
            press.Invoke(module, null);
        }

        private static float LargestMove(Dictionary<string, JointTurnGhostTests.Pose> from,
            Dictionary<string, JointTurnGhostTests.Pose> to)
            => from.Max(kv => (to[kv.Key].position - kv.Value.position).magnitude);

        private static void AreDrawn(GhostCoOrbitalRig.LiveGhost ghost, uint[] gone, bool drawn, string when)
        {
            foreach (uint pid in gone)
            {
                Transform part = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, pid);
                InGameAssert.IsNotNull(part, "the ghost has the part " + pid.ToString(IC));
                InGameAssert.AreEqual(drawn, part.gameObject.activeSelf, "a part that goes is drawn " + when);
            }
        }
    }
}
