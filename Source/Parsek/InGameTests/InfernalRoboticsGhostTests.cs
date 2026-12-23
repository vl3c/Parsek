using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Infernal Robotics Next servos on ghosts (todo INFERNAL-ROBOTICS-REPLAY): a real arm of three
    /// servos moves, the recorder's own poll reads it, and the ghost built from the snapshot taken
    /// before must stand like the arm half way and at the end. Skips when the mod is not installed.
    /// </summary>
    public class InfernalRoboticsGhostTests
    {
        private const string Category = "InfernalRobotics";
        private const string LogTag = "TestRunner";
        private const string CorePart = "probeCoreOcto2.v2";
        private const string TipPart = "batteryBankMini";
        private const double AlongTrackMeters = 90.0;
        private const float RestMeters = 0.05f;
        private const float RestDegrees = 2f;
        // Half way the arm moves while it is read, the recorder keeps four samples a second.
        private const float MovingMeters = 0.12f;
        private const float MovingDegrees = 4f;
        private const float ScaleTolerance = 0.01f;
        private const float MoveTimeoutSeconds = 45f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One part of the arm: which of its nodes holds it on the part before it.</summary>
        private struct Link
        {
            public string part, ownNode, parentNode;
            public float size;
        }

        private static readonly Link[] Arm =
        {
            new Link { part = CorePart, size = 1f },
            new Link { part = "IR.Pivotron.Basic.v3", ownNode = "bottom", parentNode = "top", size = 1f },
            // Built at half size in the editor: the slide is in real metres, the model is scaled.
            new Link { part = "IR.Extendatron.Basic.v3", ownNode = "bottom", parentNode = "top", size = 0.5f },
            // Held by the side that normally turns: the mod's "swap".
            new Link { part = "IR.Rotatron.OffAxis.v3", ownNode = "top", parentNode = "top", size = 1f },
            new Link { part = TipPart, ownNode = "bottom", parentNode = "bottom", size = 1f },
        };

        private struct Pose
        {
            public Vector3 position;
            public Quaternion rotation;
            public float scale;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real Infernal Robotics arm (hinge, half-size piston, reversed off-axis rotator) moves; the ghost of the same recording stands as the arm does half way and at the end, before and after the craft is loaded again")]
        public IEnumerator AMovingArmAndItsGhostMatch()
        {
            foreach (Link link in Arm)
                if (PartLoader.getPartInfoByName(link.part) == null)
                    InGameAssert.Skip(link.part + " is not installed");
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;

            Vessel real = null;
            try
            {
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(
                    AuthorArm(anchor), anchor, AlongTrackMeters, "infernal-arm", LogTag);
                if (pid == 0) InGameAssert.Skip("the arm could not be spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "infernal-arm", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the arm never loaded");
                InGameAssert.AreEqual(Arm.Length, real.parts.Count, "the arm must be whole");

                IEnumerator first = MoveAndCompare(real, "first move", 50f, 0.6f, 70f);
                while (first.MoveNext()) yield return first.Current;

                // Loaded again, each servo starts from the pose it was saved in: the mod builds a
                // straight joint and keeps the old angle in its correction fields.
                ConfigNode moved = FlightRecorder.TryBackupSnapshot(real);
                InGameAssert.IsNotNull(moved, "no snapshot of the moved arm");
                real.Die();
                real = null;
                yield return new WaitForSeconds(1f);
                pid = GhostCoOrbitalRig.SpawnCoOrbital(moved, anchor, AlongTrackMeters, "infernal-arm-again", LogTag);
                InGameAssert.IsTrue(pid != 0, "the moved arm could not be spawned again");
                live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "infernal-arm-again", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the moved arm never loaded");

                IEnumerator second = MoveAndCompare(real, "second move", -20f, 0.2f, -40f);
                while (second.MoveNext()) yield return second.Current;
            }
            finally
            {
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static ConfigNode AuthorArm(Vessel anchor)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(Arm.Length);
            var nodes = new ConfigNode[Arm.Length];
            var pose = new Pose { rotation = Quaternion.identity };
            for (int i = 0; i < Arm.Length; i++)
            {
                Link link = Arm[i];
                AvailablePart info = PartLoader.getPartInfoByName(link.part);
                var attached = new Dictionary<string, int>();
                if (i > 0)
                {
                    AttachNode parentNode = NodeOf(PartLoader.getPartInfoByName(Arm[i - 1].part), link.parentNode);
                    AttachNode ownNode = NodeOf(info, link.ownNode);
                    Quaternion rotation = Quaternion.FromToRotation(
                        ownNode.orientation, -(pose.rotation * parentNode.orientation));
                    pose.position += pose.rotation * parentNode.position * Arm[i - 1].size
                        - rotation * ownNode.position * link.size;
                    pose.rotation = rotation;
                    attached[link.ownNode] = i - 1;
                }
                if (i + 1 < Arm.Length) attached[Arm[i + 1].parentNode] = i + 1;
                string size = link.size.ToString("R", IC);
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(info, ids[i], Math.Max(0, i - 1), pose.position, attached, null,
                    (module, name) =>
                    {
                        if (name == InfernalRoboticsServo.SizeModuleName)
                            module.AddValue(InfernalRoboticsServo.SizeFactorKey, size);
                    });
                nodes[i].SetValue("rotation", KSPUtil.WriteQuaternion(pose.rotation), true);
            }
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode("parsektest-infernal-arm", VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode NodeOf(AvailablePart info, string id)
        {
            AttachNode node = info.partPrefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, info.name + " has no node " + id);
            return node;
        }

        private static PartModule ServoOf(Part part)
            => part.Modules.Cast<PartModule>().FirstOrDefault(m => InfernalRoboticsServo.IsServoModuleName(m.moduleName));

        private static IEnumerator MoveAndCompare(
            Vessel real, string what, float hinge, float piston, float rotator)
        {
            // The mod builds its joints a few frames after the craft is off rails.
            yield return new WaitForSeconds(3f);
            foreach (Part part in real.parts)
                foreach (PartResource r in part.Resources)
                    if (r.resourceName == "ElectricCharge") r.amount = r.maxAmount;

            List<Part> parts = real.parts.ToList();
            var targets = new Dictionary<string, float>
            {
                { Arm[1].part, hinge }, { Arm[2].part, piston }, { Arm[3].part, rotator },
            };
            var servos = new List<PartModule>();
            foreach (Part part in parts)
            {
                PartModule servo = ServoOf(part);
                if (servo == null) continue;
                servos.Add(servo);
            }
            InGameAssert.AreEqual(targets.Count, servos.Count, what + ": the arm has its servos");
            MethodInfo moveTo = servos[0].GetType().GetMethod("MoveTo", new[] { typeof(float) });
            PropertyInfo isMoving = servos[0].GetType().GetProperty("IsMoving");
            InGameAssert.IsTrue(moveTo != null && isMoving != null, "the mod's servo has MoveTo and IsMoving");

            ConfigNode before = FlightRecorder.TryBackupSnapshot(real);
            InGameAssert.IsNotNull(before, what + ": no snapshot");
            double startUT = Planetarium.GetUniversalTime();
            var sink = new TestCommands.PartParityPollSink();
            var modules = FlightRecorder.CacheRoboticModules(real);
            InGameAssert.AreEqual(targets.Count, modules.Count, what + ": the recorder watches every servo");
            var active = new HashSet<ulong>();
            var lastPosition = new Dictionary<ulong, float>();
            var lastSample = new Dictionary<ulong, double>();
            var windows = new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
            var logged = new HashSet<ulong>();
            Action poll = () => PartStatePoller.PollRobotics(real, modules, active, lastPosition, lastSample,
                windows, logged, FlightRecorder.roboticSampleIntervalSeconds, Planetarium.GetUniversalTime(), sink);

            Dictionary<string, Pose> startPoses = LivePoses(real, parts);
            poll();
            foreach (PartModule servo in servos)
                moveTo.Invoke(servo, new object[] { targets[servo.part.partInfo.name] });

            Dictionary<string, Pose> midPoses = null;
            double midUT = double.NaN, begun = Planetarium.GetUniversalTime();
            float deadline = Time.realtimeSinceStartup + MoveTimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                poll();
                double ut = Planetarium.GetUniversalTime();
                bool moving = servos.Any(s => (bool)isMoving.GetValue(s, null));
                if (midPoses == null && moving && ut - begun > 1.8)
                {
                    midPoses = LivePoses(real, parts);
                    midUT = ut;
                }
                if (!moving && ut - begun > 1.0) break;
            }
            InGameAssert.IsFalse(servos.Any(s => (bool)isMoving.GetValue(s, null)), what + ": the arm stopped in time");
            InGameAssert.IsNotNull(midPoses, what + ": the arm was seen on its way");
            for (float until = Time.time + 2f; Time.time < until;)
            {
                yield return null;
                poll();
            }
            Dictionary<string, Pose> endPoses = LivePoses(real, parts);
            double endUT = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(sink.Events.Count >= targets.Count * 2, what + ": the recorder wrote the motion");

            string tip = Key(parts.First(p => p.partInfo.name == TipPart), null);
            float carried = (endPoses[tip].position - startPoses[tip].position).magnitude;
            InGameAssert.IsTrue(carried > 0.3f, what + ": the arm carried its tip " + carried.ToString("F2", IC) + " m");

            GhostCoOrbitalRig.LiveGhost ghost = null, atRest = null;
            try
            {
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-infernal",
                    "ParsekTest_Infernal", sink.Events, real.vesselName, real.persistentId, startUT,
                    out ghost, out string fail), what + ": no ghost: " + fail);
                CompareAt(ghost, startUT, startPoses, parts, what + ", start", RestMeters, RestDegrees);
                CompareAt(ghost, midUT, midPoses, parts, what + ", half way", MovingMeters, MovingDegrees);
                CompareAt(ghost, endUT, endPoses, parts, what + ", end", RestMeters, RestDegrees);

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-infernal-rest",
                    "ParsekTest_InfernalRest", out atRest, out fail), what + ": no ghost of the moved arm: " + fail);
                CompareAt(atRest, double.NaN, endPoses, parts, what + ", snapshot of the end", RestMeters, RestDegrees);
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                GhostCoOrbitalRig.DestroyLiveGhost(atRest);
            }
        }

        private static string Key(Part part, string half)
            => part.persistentId.ToString(IC) + "/" + part.partInfo.name + (half == null ? "" : "/" + half);

        /// <summary>Every part, and the two mesh halves of every servo, seen from the root part.</summary>
        private static Dictionary<string, Pose> LivePoses(Vessel real, List<Part> parts)
        {
            var poses = new Dictionary<string, Pose>();
            Transform root = real.rootPart.transform;
            foreach (Part part in parts)
            {
                InGameAssert.IsTrue(part != null && part.vessel == real, "the arm stays in one piece");
                poses[Key(part, null)] = Seen(root, part.transform);
                PartModule servo = ServoOf(part);
                if (servo == null) continue;
                // The mod's own fields, already exchanged for a reversed servo.
                poses[Key(part, "parentHalf")] = Seen(root, MeshOf(servo, "fixedMeshTransform"));
                poses[Key(part, "ownHalf")] = Seen(root, MeshOf(servo, "movingMeshTransform"));
            }
            return poses;
        }

        private static Transform MeshOf(PartModule servo, string field)
        {
            var mesh = servo.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(servo) as Transform;
            InGameAssert.IsNotNull(mesh, servo.part.partInfo.name + " has no " + field);
            return mesh;
        }

        private static Pose Seen(Transform root, Transform t)
        {
            Quaternion inverse = Quaternion.Inverse(root.rotation);
            return new Pose
            {
                position = inverse * (t.position - root.position),
                rotation = inverse * t.rotation,
                scale = t.lossyScale.magnitude / root.lossyScale.magnitude,
            };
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
            foreach (Part part in parts)
            {
                Transform drawn = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
                InGameAssert.IsNotNull(drawn, what + ": the ghost has " + part.partInfo.name);
                var pairs = new List<KeyValuePair<string, Transform>>
                {
                    new KeyValuePair<string, Transform>(Key(part, null), drawn),
                };
                if (ServoOf(part) != null)
                {
                    RoboticGhostInfo info = null;
                    ghost.State.roboticInfos?.TryGetValue(FlightRecorder.EncodeEngineKey(part.persistentId, 0), out info);
                    InGameAssert.IsTrue(info?.infernalJoint != null && info.servoTransform != null,
                        what + ": the ghost has the joint of " + part.partInfo.name);
                    pairs.Add(new KeyValuePair<string, Transform>(Key(part, "parentHalf"), info.infernalJoint.parentHalf.mesh));
                    pairs.Add(new KeyValuePair<string, Transform>(Key(part, "ownHalf"), info.infernalJoint.ownHalf.mesh));
                }
                foreach (KeyValuePair<string, Transform> pair in pairs)
                {
                    Pose shown = Seen(root, pair.Value), expected = live[pair.Key];
                    float off = (shown.position - expected.position).magnitude;
                    float turned = Quaternion.Angle(shown.rotation, expected.rotation);
                    worstMetres = Mathf.Max(worstMetres, off);
                    worstDegrees = Mathf.Max(worstDegrees, turned);
                    if (off > metres || turned > degrees || Mathf.Abs(shown.scale / expected.scale - 1f) > ScaleTolerance)
                        misses.Add(string.Format(IC, "{0} off {1:F3} m {2:F1} deg (ghost {3} live {4}, scale {5:F3} live {6:F3})",
                            pair.Key, off, turned, shown.position.ToString("F3"), expected.position.ToString("F3"),
                            shown.scale, expected.scale));
                }
            }
            ParsekLog.Info(LogTag, string.Format(IC, "InfernalRobotics {0}: worst {1:F3} m {2:F2} deg, misses={3} {4}",
                what, worstMetres, worstDegrees, misses.Count, string.Join("; ", misses.ToArray())));
            InGameAssert.IsTrue(misses.Count == 0, what + ": " + string.Join("; ", misses.ToArray()));
        }
    }
}
