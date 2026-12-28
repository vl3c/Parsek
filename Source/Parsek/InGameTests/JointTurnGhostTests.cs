using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Docked parts that turn (<see cref="JointTurn"/>): two real ships docked at their ports, one
    /// turned against the other by stock's docking port or by the mod Dock Rotate, read by the
    /// recorders' own poll. The ghost built from the snapshot taken before must stand like the ship at
    /// the start, half way, at the end and at the start of a loop's next pass.
    /// </summary>
    public class JointTurnGhostTests
    {
        internal const string StockCategory = "DockingPortTurns";
        internal const string DockRotateCategory = "DockRotate";
        internal const string CorePart = "probeCoreOcto2.v2";
        internal const string PortPart = "dockingPort2";
        internal const string MotorPart = "motorPoint1";
        internal const string FarPart = "batteryBankMini";
        private const string LogTag = "TestRunner";
        private const double AlongTrackMeters = 90.0;
        // The far part stands beside the axis, so that a turn carries it through an arc.
        private const float FarPartAside = 0.8f;
        private const float RestMeters = 0.05f;
        private const float RestDegrees = 2f;
        private const float MovingMeters = 0.12f;
        private const float MovingDegrees = 4f;
        // Stock ports turn 2.5 degrees a second unless their part says otherwise.
        private const float TurnTimeoutSeconds = 90f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One part of a rig: which of its nodes holds it on the part before it. A null node is
        /// the side of a docking port away from its docking face.</summary>
        internal struct Link
        {
            public string part, ownNode, parentNode;
            public bool docked;
            public float aside;
        }

        internal static readonly Link[] DockedShips =
        {
            new Link { part = CorePart },
            new Link { part = PortPart, parentNode = "top" },
            new Link { part = PortPart, docked = true },
            new Link { part = FarPart, ownNode = "bottom", aside = FarPartAside },
        };

        // Dock Rotate's motor turns the part on its top node: the part that hangs on it, or itself.
        private static readonly Link[] MotorCarries =
        {
            new Link { part = CorePart },
            new Link { part = MotorPart, ownNode = "bottom", parentNode = "top" },
            new Link { part = FarPart, ownNode = "bottom", parentNode = "top", aside = FarPartAside },
        };

        private static readonly Link[] MotorIsCarried =
        {
            new Link { part = CorePart },
            new Link { part = MotorPart, ownNode = "top", parentNode = "top" },
            new Link { part = FarPart, ownNode = "bottom", parentNode = "bottom", aside = FarPartAside },
        };

        [InGameTest(Category = StockCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Two docked ships are turned at the docking port of the one and, loaded again, at the port of the other; the ghost of each recording stands as the ships do at the start, half way, at the end and at a loop's next pass")]
        public IEnumerator ShipsTurnedAtEitherPortAndTheirGhostMatch()
            => TurnLoadAndTurn(DockedShips, "stock-ports",
                ship => TurnStockPort(ship.parts[2], 24f), ship => TurnStockPort(ship.parts[1], -18f));

        [InGameTest(Category = StockCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A ship that undocks in the middle of a turn ends the recorded turn there, at the angle it had")]
        public IEnumerator UndockingInTheMiddleOfATurnEndsIt()
        {
            Vessel ship = null;
            Part[] parts = null;
            try
            {
                IEnumerator spawn = Spawn(DockedShips, "stock-undock", v => ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                parts = ship.parts.ToArray();
                var poll = new Poller(ship);
                Func<bool> turning = TurnStockPort(ship.parts[2], 60f);
                ulong joint = PartModuleKey.Encode(parts[2].persistentId, JointTurn.PortJointBase);
                float deadline = Time.realtimeSinceStartup + TurnTimeoutSeconds;
                while (poll.Turned(joint) < 6f && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    poll.Read();
                }
                InGameAssert.IsTrue(turning() && poll.Turned(joint) >= 6f, "the ships were turning, by "
                    + poll.Turned(joint).ToString("F1", IC) + " degrees");
                float before = JointDegrees(parts[2], parts[1]);
                parts[2].FindModuleImplementing<ModuleDockingNode>().Undock();
                InGameAssert.IsTrue(parts[2].vessel != parts[1].vessel, "the port let the ship go");
                for (int i = 0; i < 5; i++)
                {
                    poll.Read();
                    yield return null;
                }
                PartEvent last = poll.Sink.Events.Last(e => e.partPersistentId == parts[2].persistentId
                    && e.moduleIndex == JointTurn.PortJointBase);
                InGameAssert.AreEqual(PartEventType.RoboticMotionStopped, last.eventType, "the turn ends with the undock");
                float off = JointTurn.WrapDegrees(last.value - before);
                InGameAssert.IsTrue(Mathf.Abs(off) < RestDegrees,
                    "it ends at the angle the ships had: off by " + off.ToString("F2", IC) + " degrees");
                InGameAssert.IsFalse(poll.Active.Contains(joint), "the joint is still for the recorder");
                ParsekLog.Info(LogTag, "JointTurn undock: turned=" + poll.Turned(joint).ToString("F2", IC)
                    + " off=" + off.ToString("F2", IC) + " events=" + poll.Sink.Events.Count.ToString(IC));
            }
            finally
            {
                foreach (Vessel left in (parts ?? new Part[0]).Where(p => p != null).Select(p => p.vessel)
                             .Where(v => v != null).Distinct().ToList())
                    left.Die();
            }
        }

        [InGameTest(Category = DockRotateCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The same two ships turned by Dock Rotate, from the module of either port")]
        public IEnumerator ShipsTurnedByDockRotateAndTheirGhostMatch()
        {
            SkipWithoutDockRotate();
            return TurnLoadAndTurn(DockedShips, "dockrotate-ports",
                ship => TurnByDockRotate(ship.parts[2], 40f), ship => TurnByDockRotate(ship.parts[1], -25f));
        }

        [InGameTest(Category = DockRotateCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A Dock Rotate motor turns the part on it")]
        public IEnumerator AMotorAndItsGhostMatch()
        {
            SkipWithoutDockRotate();
            return TurnLoadAndTurn(MotorCarries, "dockrotate-motor",
                ship => TurnByDockRotate(ship.parts[1], 40f), ship => TurnByDockRotate(ship.parts[1], -25f));
        }

        [InGameTest(Category = DockRotateCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A Dock Rotate motor that hangs by the side it turns, so that it is turned itself")]
        public IEnumerator AHangingMotorAndItsGhostMatch()
        {
            SkipWithoutDockRotate();
            return TurnLoadAndTurn(MotorIsCarried, "dockrotate-hanging",
                ship => TurnByDockRotate(ship.parts[1], 40f), ship => TurnByDockRotate(ship.parts[1], -25f));
        }

        internal static void SkipWithoutDockRotate()
        {
            if (PartLoader.getPartInfoByName(MotorPart) == null) InGameAssert.Skip("Dock Rotate is not installed");
        }

        // ------------------------------------------------------------------ the rig

        internal static IEnumerator Spawn(Link[] links, string label, Action<Vessel> onLive)
        {
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;
            IEnumerator spawn = SpawnSaved(Author(links, anchor, "parsektest-" + label), links.Length, label, onLive);
            while (spawn.MoveNext()) yield return spawn.Current;
        }

        private static IEnumerator SpawnSaved(ConfigNode saved, int partCount, string label, Action<Vessel> onLive)
        {
            uint pid = GhostCoOrbitalRig.SpawnCoOrbital(
                saved, FlightGlobals.ActiveVessel, AlongTrackMeters, label, LogTag);
            if (pid == 0) InGameAssert.Skip(label + ": the ships could not be spawned");
            Vessel ship = null;
            IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, label, v => ship = v);
            while (live.MoveNext()) yield return live.Current;
            InGameAssert.IsNotNull(ship, label + ": the ships never loaded");
            InGameAssert.AreEqual(partCount, ship.parts.Count, label + ": the ships must be whole");
            onLive(ship);
            // Stock's port state machine and Dock Rotate's joints are set up in the first frames.
            for (float until = Time.time + 3f; Time.time < until;) yield return null;
            foreach (Part part in ship.parts)
                foreach (PartResource resource in part.Resources)
                    if (resource.resourceName == "ElectricCharge") resource.amount = resource.maxAmount;
        }

        /// <summary>The rig as a saved vessel; docked ports carry what stock saves of a dock in flight.</summary>
        internal static ConfigNode Author(Link[] links, Vessel anchor, string name)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(links.Length);
            var nodes = new ConfigNode[links.Length];
            Vector3 position = Vector3.zero;
            Quaternion rotation = Quaternion.identity;
            for (int i = 0; i < links.Length; i++)
            {
                AvailablePart info = PartLoader.getPartInfoByName(links[i].part);
                InGameAssert.IsNotNull(info, links[i].part + " is not in the part loader");
                var attached = new Dictionary<string, int>();
                if (i > 0)
                {
                    AttachNode own = OwnNode(links, i), parentNode = ParentNode(links, i);
                    Quaternion turned = Quaternion.FromToRotation(own.orientation, -(rotation * parentNode.orientation));
                    position += rotation * parentNode.position - turned * own.position;
                    rotation = turned;
                    position += rotation * new Vector3(links[i].aside, 0f, 0f);
                    attached[own.id] = i - 1;
                }
                if (i + 1 < links.Length) attached[ParentNode(links, i + 1).id] = i + 1;
                int partner = links[i].docked ? i - 1 : i + 1 < links.Length && links[i + 1].docked ? i + 1 : -1;
                bool docker = links[i].docked;
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(info, ids[i], Math.Max(0, i - 1), position, attached, null,
                    (module, moduleName) =>
                    {
                        if (moduleName != nameof(ModuleDockingNode) || partner < 0) return;
                        module.AddValue("state", docker ? "Docked (docker)" : "Docked (dockee)");
                        module.AddValue("dockUId", ids[partner].ToString(IC));
                        module.AddValue("dockNodeIdx", PortModuleIndex(links[partner].part).ToString(IC));
                        module.AddValue("nodeIsLocked", "False");
                        ConfigNode ship = module.AddNode("DOCKEDVESSEL");
                        ship.AddValue("vesselName", name + (docker ? "-visitor" : "-station"));
                        ship.AddValue("vesselType", VesselType.Probe.ToString());
                        ship.AddValue("rootUId", ids[docker ? i : 0].ToString(IC));
                    });
                nodes[i].SetValue("rotation", KSPUtil.WriteQuaternion(rotation), true);
            }
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode(name, VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode OwnNode(Link[] links, int index)
        {
            Part prefab = PartLoader.getPartInfoByName(links[index].part).partPrefab;
            return links[index].docked ? PortNode(prefab, facing: true)
                : links[index].ownNode != null ? NodeOf(prefab, links[index].ownNode) : PortNode(prefab, facing: false);
        }

        private static AttachNode ParentNode(Link[] links, int index)
        {
            Part prefab = PartLoader.getPartInfoByName(links[index - 1].part).partPrefab;
            return links[index].docked ? PortNode(prefab, facing: true)
                : links[index].parentNode != null ? NodeOf(prefab, links[index].parentNode)
                : PortNode(prefab, facing: false);
        }

        /// <summary>A docking port's attach node at its docking face, or the one behind it.</summary>
        private static AttachNode PortNode(Part prefab, bool facing)
        {
            string face = prefab.FindModuleImplementing<ModuleDockingNode>().referenceAttachNode;
            AttachNode node = prefab.attachNodes.FirstOrDefault(n => (n.id == face) == facing);
            InGameAssert.IsNotNull(node, prefab.partInfo.name + " has no node for facing=" + facing);
            return node;
        }

        private static AttachNode NodeOf(Part prefab, string id)
        {
            AttachNode node = prefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, prefab.partInfo.name + " has no node " + id);
            return node;
        }

        private static int PortModuleIndex(string partName)
        {
            Part prefab = PartLoader.getPartInfoByName(partName).partPrefab;
            return prefab.Modules.IndexOf(prefab.FindModuleImplementing<ModuleDockingNode>());
        }

        // ------------------------------------------------------------------ the turn

        /// <summary>Turns the port of one part as its slider does; returns "is it still turning".</summary>
        internal static Func<bool> TurnStockPort(Part part, float degrees)
        {
            ModuleDockingNode port = part.FindModuleImplementing<ModuleDockingNode>();
            InGameAssert.IsTrue(port != null && port.canRotate, part.partInfo.name
                + " is a docking port with stock rotation");
            InGameAssert.IsTrue(port.otherNode != null, "the port is docked, its state is " + port.state);
            port.nodeIsLocked = false;
            port.targetAngle += degrees;
            return () => port != null && port.IsRotating;
        }

        /// <summary>Turns a joint as the "Rotate Clockwise" buttons of Dock Rotate do.</summary>
        private static Func<bool> TurnByDockRotate(Part part, float degrees)
        {
            PartModule module = part.Modules.Cast<PartModule>().FirstOrDefault(m =>
                m.moduleName == JointTurnPoll.DockRotateModuleName || m.moduleName == JointTurnPoll.NodeRotateModuleName);
            InGameAssert.IsNotNull(module, part.partInfo.name + " has a Dock Rotate module");
            module.Fields["rotationEnabled"].SetValue(true, module);
            module.Fields["rotationStep"].SetValue(Mathf.Abs(degrees), module);
            string button = degrees > 0f ? "RotateClockwise" : "RotateCounterclockwise";
            var press = module.GetType().GetMethod(button, Type.EmptyTypes);
            InGameAssert.IsNotNull(press, "Dock Rotate has " + button);
            press.Invoke(module, null);
            return () => module != null && (bool)module.Fields[JointTurnPoll.MovingField].GetValue(module);
        }

        /// <summary>The angle between two docked parts about the port's axis, measured on the ship itself.</summary>
        internal static float JointDegrees(Part child, Part parent)
        {
            Transform node = child.FindModuleImplementing<ModuleDockingNode>().nodeTransform;
            return JointTurn.JointAngleDegrees(child.transform.rotation, parent.transform.rotation,
                child.transform.InverseTransformDirection(node.forward).normalized);
        }

        /// <summary>The recorders' poll of turning parts, over a ship that no recorder has.</summary>
        internal sealed class Poller
        {
            internal readonly TestCommands.PartParityPollSink Sink = new TestCommands.PartParityPollSink();
            internal readonly HashSet<ulong> Active = new HashSet<ulong>();
            private readonly Dictionary<ulong, float> last = new Dictionary<ulong, float>();
            private readonly JointTurnState state = new JointTurnState();
            private readonly Vessel ship;

            internal Poller(Vessel ship)
            {
                this.ship = ship;
                Read();
            }

            internal void Read()
                => JointTurnPoll.Poll(ship, state, Active, last, Planetarium.GetUniversalTime(), Sink);

            /// <summary>How far the joint has turned since its first event.</summary>
            internal float Turned(ulong key)
                => last.TryGetValue(key, out float now) && JointTurn.FirstValues(Sink.Events) is Dictionary<ulong, float> first
                    && first.TryGetValue(key, out float start) ? Mathf.Abs(now - start) : 0f;
        }

        private static IEnumerator TurnLoadAndTurn(
            Link[] links, string label, Func<Vessel, Func<bool>> first, Func<Vessel, Func<bool>> second)
        {
            Vessel ship = null;
            try
            {
                IEnumerator spawn = Spawn(links, label, v => ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                IEnumerator turn = TurnAndCompare(ship, label + " first turn", first);
                while (turn.MoveNext()) yield return turn.Current;

                // Saved turned and loaded again: every angle now starts from the turned pose.
                ConfigNode turned = FlightRecorder.TryBackupSnapshot(ship);
                InGameAssert.IsNotNull(turned, label + ": no snapshot of the turned ships");
                ship.Die();
                ship = null;
                yield return new WaitForSeconds(1f);
                spawn = SpawnSaved(turned, links.Length, label + "-again", v => ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                turn = TurnAndCompare(ship, label + " second turn", second);
                while (turn.MoveNext()) yield return turn.Current;
            }
            finally
            {
                if (ship != null && ship.state != Vessel.State.DEAD) ship.Die();
            }
        }

        private static IEnumerator TurnAndCompare(Vessel ship, string what, Func<Vessel, Func<bool>> start)
        {
            List<Part> parts = ship.parts.ToList();
            ConfigNode before = FlightRecorder.TryBackupSnapshot(ship);
            InGameAssert.IsNotNull(before, what + ": no snapshot");
            double startUT = Planetarium.GetUniversalTime();
            var poll = new Poller(ship);
            Dictionary<string, Pose> startPoses = LivePoses(ship, parts), midPoses = null;
            Func<bool> turning = start(ship);

            double midUT = double.NaN, begun = Planetarium.GetUniversalTime();
            bool stopped = false;
            float deadline = Time.realtimeSinceStartup + TurnTimeoutSeconds;
            while (!stopped && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                poll.Read();
                double ut = Planetarium.GetUniversalTime();
                if (midPoses == null && turning() && ut - begun > 2.5)
                {
                    midPoses = LivePoses(ship, parts);
                    midUT = ut;
                }
                stopped = !turning() && ut - begun > 1.0;
            }
            InGameAssert.IsTrue(stopped, what + ": the turn ended in time");
            InGameAssert.IsNotNull(midPoses, what + ": the ships were seen turning");
            for (float until = Time.time + 2.5f; Time.time < until;)
            {
                yield return null;
                poll.Read();
            }
            Dictionary<string, Pose> endPoses = LivePoses(ship, parts);
            double endUT = Planetarium.GetUniversalTime();

            List<PartEvent> events = poll.Sink.Events;
            int joints = events.Where(e => !JointTurn.IsPortRing(e.moduleIndex)).Select(e => e.moduleIndex).Distinct().Count();
            InGameAssert.AreEqual(1, joints, what + ": one joint turned and one is recorded");
            InGameAssert.AreEqual(0, poll.Active.Count, what + ": nothing turns any more");
            string far = Key(parts[parts.Count - 1], null);
            float carried = (endPoses[far].position - startPoses[far].position).magnitude;
            InGameAssert.IsTrue(carried > 0.15f, what + ": the turn carried the far part " + carried.ToString("F2", IC) + " m");

            GhostCoOrbitalRig.LiveGhost ghost = null, atRest = null;
            try
            {
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-jointturn",
                    "ParsekTest_JointTurn", events, ship.vesselName, ship.persistentId, startUT,
                    out ghost, out string fail), what + ": no ghost: " + fail);
                CompareAt(ghost, startUT, startPoses, parts, what + ", start", RestMeters, RestDegrees);
                CompareAt(ghost, midUT, midPoses, parts, what + ", half way", MovingMeters, MovingDegrees);
                CompareAt(ghost, endUT, endPoses, parts, what + ", end", RestMeters, RestDegrees);
                GhostPlaybackLogic.ResetForLoopCycle(ghost.State, ghost.State.loopCycleIndex + 1);
                GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
                CompareAt(ghost, startUT, startPoses, parts, what + ", next pass of a loop", RestMeters, RestDegrees);
                CompareAt(ghost, endUT, endPoses, parts, what + ", end of the next pass", RestMeters, RestDegrees);

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(ship, "parsektest-jointturn-rest",
                    "ParsekTest_JointTurnRest", out atRest, out fail), what + ": no ghost of the turned ships: " + fail);
                CompareAt(atRest, double.NaN, endPoses, parts, what + ", snapshot of the end", RestMeters, RestDegrees);
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                GhostCoOrbitalRig.DestroyLiveGhost(atRest);
            }
        }

        // ------------------------------------------------------------------ ship against ghost

        private struct Pose
        {
            public Vector3 position;
            public Quaternion rotation;
        }

        private static string Key(Part part, string ring)
            => part.persistentId.ToString(IC) + "/" + part.partInfo.name + (ring == null ? "" : "/" + ring);

        private static string RingOf(Part part)
        {
            ModuleDockingNode port = part.FindModuleImplementing<ModuleDockingNode>();
            // A mod's own model of the port may have no turning ring.
            return port != null && port.canRotate && part.FindModelTransform(port.rotationTransformName) != null
                ? port.rotationTransformName : null;
        }

        /// <summary>Every part, and the turning ring of every docking port, seen from the root part.</summary>
        private static Dictionary<string, Pose> LivePoses(Vessel ship, List<Part> parts)
        {
            var poses = new Dictionary<string, Pose>();
            foreach (Part part in parts)
            {
                InGameAssert.IsTrue(part != null && part.vessel == ship, "the ships stay docked");
                poses[Key(part, null)] = Seen(ship.rootPart.transform, part.transform);
                string ring = RingOf(part);
                if (ring != null)
                    poses[Key(part, ring)] = Seen(ship.rootPart.transform, part.FindModelTransform(ring));
            }
            return poses;
        }

        private static Pose Seen(Transform root, Transform t)
        {
            Quaternion inverse = Quaternion.Inverse(root.rotation);
            return new Pose { position = inverse * (t.position - root.position), rotation = inverse * t.rotation };
        }

        private static void CompareAt(GhostCoOrbitalRig.LiveGhost ghost, double ut,
            Dictionary<string, Pose> live, List<Part> parts, string what, float metres, float degrees)
        {
            if (!double.IsNaN(ut))
            {
                GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
                GhostPlaybackLogic.UpdateActiveRobotics(ghost.State, ut, null);
            }
            Transform root = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, parts[0].vessel.rootPart.persistentId);
            InGameAssert.IsNotNull(root, what + ": the ghost has a root part");
            var misses = new List<string>();
            float worstMetres = 0f, worstDegrees = 0f;
            int rings = 0;
            foreach (Part part in parts)
            {
                Transform drawn = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
                InGameAssert.IsNotNull(drawn, what + ": the ghost has " + part.partInfo.name);
                Check(Key(part, null), Seen(root, drawn));
                string ringName = RingOf(part);
                Transform ring = ringName != null
                    ? drawn.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == ringName) : null;
                if (ring == null) continue;
                rings++;
                Check(Key(part, ringName), Seen(root, ring));
            }
            ParsekLog.Info(LogTag, string.Format(IC, "JointTurn {0}: worst {1:F3} m {2:F2} deg rings={3} misses={4} {5}",
                what, worstMetres, worstDegrees, rings, misses.Count, string.Join("; ", misses.ToArray())));
            InGameAssert.IsTrue(misses.Count == 0, what + ": " + string.Join("; ", misses.ToArray()));

            void Check(string key, Pose shown)
            {
                Pose expected = live[key];
                float off = (shown.position - expected.position).magnitude;
                float turned = Quaternion.Angle(shown.rotation, expected.rotation);
                worstMetres = Mathf.Max(worstMetres, off);
                worstDegrees = Mathf.Max(worstDegrees, turned);
                if (off > metres || turned > degrees)
                    misses.Add(string.Format(IC, "{0} off {1:F3} m {2:F1} deg (ghost {3} live {4})",
                        key, off, turned, shown.position.ToString("F3"), expected.position.ToString("F3")));
            }
        }
    }
}
