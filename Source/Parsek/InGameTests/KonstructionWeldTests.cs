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
            Vessel ship = null;
            GhostCoOrbitalRig.LiveGhost ghost = null, welded = null;
            var events = new List<PartEvent>();
            // What the recorders' own handler does for a part that dies.
            EventData<Part>.OnEvent died = p =>
            {
                double ut = Planetarium.GetUniversalTime();
                JointWeld.RecordSlide(p, events, ut);
                events.Add(FlightRecorder.BuildDestroyedPartEvent(
                    p.persistentId, p.partInfo?.name, ut, PartEventType.Destroyed));
            };
            try
            {
                IEnumerator spawn = JointTurnGhostTests.Spawn(TwoShips, "konstruction-weld", v => ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                Part[] all = ship.parts.ToArray();
                uint[] ports = { all[1].persistentId, all[2].persistentId };
                var kept = new List<Part> { all[0], all[3], all[4] };
                ConfigNode before = FlightRecorder.TryBackupSnapshot(ship);
                InGameAssert.IsNotNull(before, "a snapshot of the docked ships");
                double startUT = Planetarium.GetUniversalTime();
                Dictionary<string, JointTurnGhostTests.Pose> start = JointTurnGhostTests.LivePoses(ship, kept);
                yield return new WaitForSeconds(1f);

                GameEvents.onPartDie.Add(died);
                Weld(all[2]);
                GameEvents.onPartDie.Remove(died);
                yield return new WaitForSeconds(2f);
                InGameAssert.IsTrue(all[1] == null && all[2] == null && all[3] != null && all[3].parent == all[0],
                    "the ships are welded and their ports are gone");
                Dictionary<string, JointTurnGhostTests.Pose> end = JointTurnGhostTests.LivePoses(ship, kept);
                double endUT = Planetarium.GetUniversalTime();
                float moved = LargestMove(start, end);
                ParsekLog.Info("TestRunner", string.Format(IC, "KonstructionWeld: moved {0:F3} m, events={1}", moved,
                    string.Join(",", events.Select(e => e.eventType + ":" + e.value.ToString("F3", IC)).ToArray())));
                InGameAssert.IsTrue(moved > ShortestMoveMetres, "the weld moved the second ship up, by "
                    + moved.ToString("F3", IC) + " m");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-konstruction",
                    "ParsekTest_Konstruction", events, ship.vesselName, ship.persistentId, startUT,
                    out ghost, out string fail), "no ghost: " + fail);
                JointTurnGhostTests.CompareAt(ghost, startUT, start, kept, "weld, before", Metres, Degrees);
                PortsAreDrawn(ghost, ports, true, "before the weld");
                JointTurnGhostTests.CompareAt(ghost, endUT, end, kept, "weld, after", Metres, Degrees);
                PortsAreDrawn(ghost, ports, false, "after the weld");
                // The engine's order at a cycle's start (ReusePrimaryGhostAcrossCycle).
                GhostPlaybackLogic.ResetForLoopCycle(ghost.State, ghost.State.loopCycleIndex + 1);
                GhostPlaybackLogic.ReactivateGhostPartHierarchyForLoopRewind(ghost.State);
                GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
                JointTurnGhostTests.CompareAt(ghost, startUT, start, kept, "weld, next pass of a loop", Metres, Degrees);
                PortsAreDrawn(ghost, ports, true, "in the next pass");
                JointTurnGhostTests.CompareAt(ghost, endUT, end, kept, "weld, end of the next pass", Metres, Degrees);

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(ship, "parsektest-konstruction-welded",
                    "ParsekTest_KonstructionWelded", out welded, out fail), "no ghost of the welded ship: " + fail);
                JointTurnGhostTests.CompareAt(welded, double.NaN, end, kept, "weld, snapshot after", Metres, Degrees);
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

        private static void PortsAreDrawn(GhostCoOrbitalRig.LiveGhost ghost, uint[] ports, bool drawn, string when)
        {
            foreach (uint pid in ports)
            {
                Transform port = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, pid);
                InGameAssert.IsNotNull(port, "the ghost has the port " + pid.ToString(IC));
                InGameAssert.AreEqual(drawn, port.gameObject.activeSelf, "a port is drawn " + when);
            }
        }
    }
}
