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
        // With the grapple cells of RouteDockCaptureInGameTest: lane PP-47 pins Category's count.
        private const string ArmsCategory = "InfernalArms";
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

        private static readonly Link[] RotorRig =
        {
            new Link { part = CorePart, size = 1f },
            new Link { part = "IR.Rotatron.Basic.v3", ownNode = "bottom", parentNode = "top", size = 1f },
            new Link { part = TipPart, ownNode = "bottom", parentNode = "top", size = 1f },
        };
        // About 12 turns a minute: slow enough that the replayed angle is held to the recorded one.
        private const float RotorSpeedPercent = 50f;
        // The recorder writes an angle when a replay would be 10 degrees off.
        private const float SpinningDegrees = 20f;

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

        [InGameTest(Category = ArmsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A servo set to rotor mode turns without end: it is recorded as a speed, and the ghost turns the same way at the same speed and stops where the real one stops")]
        public IEnumerator ASpinningRotorAndItsGhostMatch()
        {
            foreach (Link link in RotorRig)
                if (PartLoader.getPartInfoByName(link.part) == null)
                    InGameAssert.Skip(link.part + " is not installed");
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            try
            {
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(AuthorRig(anchor, RotorRig, "parsektest-infernal-rotor", rotor: true),
                    anchor, AlongTrackMeters, "infernal-rotor", LogTag);
                if (pid == 0) InGameAssert.Skip("the rotor could not be spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "infernal-rotor", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the rotor never loaded");
                yield return new WaitForSeconds(3f);
                foreach (Part part in real.parts)
                    foreach (PartResource r in part.Resources)
                        if (r.resourceName == "ElectricCharge") r.amount = r.maxAmount;

                List<Part> parts = real.parts.ToList();
                PartModule servo = parts.Select(ServoOf).Single(m => m != null);
                PropertyInfo running = servo.GetType().GetProperty("IsRunning");
                PropertyInfo speed = servo.GetType().GetProperty("BaseSpeed");
                InGameAssert.IsTrue(running != null && speed != null, "the mod's servo has IsRunning and BaseSpeed");

                ConfigNode before = FlightRecorder.TryBackupSnapshot(real);
                InGameAssert.IsNotNull(before, "no snapshot");
                double startUT = Planetarium.GetUniversalTime();
                var sink = new TestCommands.PartParityPollSink();
                Action poll = RecorderPoll(real, 1, sink);
                poll();
                speed.SetValue(servo, RotorSpeedPercent, null);
                running.SetValue(servo, true, null);

                var seen = new List<KeyValuePair<double, Dictionary<string, Pose>>>();
                foreach (float seconds in new[] { 6f, 2.1f, 3.3f })
                {
                    IEnumerator turning = PollFor(seconds, poll);
                    while (turning.MoveNext()) yield return turning.Current;
                    seen.Add(new KeyValuePair<double, Dictionary<string, Pose>>(
                        Planetarium.GetUniversalTime(), LivePoses(real, parts)));
                }
                running.SetValue(servo, false, null);
                // The mod brakes over 4 fixed frames for each percent of speed.
                IEnumerator braking = PollFor(10f, poll);
                while (braking.MoveNext()) yield return braking.Current;
                double endUT = Planetarium.GetUniversalTime();
                Dictionary<string, Pose> endPoses = LivePoses(real, parts);

                List<PartEvent> rates = sink.Events.Where(e => e.eventType == PartEventType.RoboticSpinRate).ToList();
                float top = rates.Count == 0 ? 0f : rates.Max(e => Mathf.Abs(e.value));
                ParsekLog.Info(LogTag, string.Format(IC, "InfernalRobotics rotor: events={0} rates={1} top={2:F1} rpm seconds={3:F1}",
                    sink.Events.Count, rates.Count, top, endUT - startUT));
                InGameAssert.IsTrue(top > 5f && top < 60f, "the rotor is recorded as a speed, top " + top.ToString("F1", IC) + " rpm");
                InGameAssert.IsTrue(rates.All(e => e.value * rates[0].value > 0f), "it never turned back");
                InGameAssert.IsTrue(sink.Events.Count(e => e.eventType == PartEventType.RoboticMotionStopped) == 1,
                    "one stop is one event");
                InGameAssert.IsTrue(sink.Events.Count < 4 * (endUT - startUT), "a speed takes fewer events than angles would");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-infernal-rotor",
                    "ParsekTest_InfernalRotor", sink.Events, real.vesselName, real.persistentId, startUT,
                    out ghost, out string fail), "no ghost: " + fail);
                double ut = startUT;
                foreach (KeyValuePair<double, Dictionary<string, Pose>> at in seen)
                {
                    PlayUntil(ghost, ref ut, at.Key);
                    CompareAt(ghost, at.Key, at.Value, parts, "rotor at " + (at.Key - startUT).ToString("F1", IC) + " s",
                        MovingMeters, SpinningDegrees);
                }
                PlayUntil(ghost, ref ut, endUT);
                CompareAt(ghost, endUT, endPoses, parts, "rotor at rest", RestMeters, MovingDegrees);
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static IEnumerator PollFor(float seconds, Action poll)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                yield return null;
                poll();
            }
        }

        /// <summary>Plays the ghost forward in steps of a frame: a spin runs on from frame to frame.</summary>
        private static void PlayUntil(GhostCoOrbitalRig.LiveGhost ghost, ref double ut, double untilUT)
        {
            while (ut < untilUT)
            {
                ut = Math.Min(untilUT, ut + 0.02);
                GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
                GhostPlaybackLogic.UpdateActiveRobotics(ghost.State, ut, null);
            }
        }

        /// <summary>The recorder's own poll over the vessel's servos, into <paramref name="sink"/>.</summary>
        private static Action RecorderPoll(Vessel real, int servos, TestCommands.PartParityPollSink sink)
        {
            var modules = FlightRecorder.CacheRoboticModules(real);
            InGameAssert.AreEqual(servos, modules.Count, "the recorder watches every servo");
            var active = new HashSet<ulong>();
            var lastPosition = new Dictionary<ulong, float>();
            var lastSample = new Dictionary<ulong, double>();
            var windows = new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
            var logged = new HashSet<ulong>();
            return () => PartStatePoller.PollRobotics(real, modules, active, lastPosition, lastSample,
                windows, logged, FlightRecorder.roboticSampleIntervalSeconds, Planetarium.GetUniversalTime(), sink);
        }

        private static ConfigNode AuthorArm(Vessel anchor) => AuthorRig(anchor, Arm, "parsektest-infernal-arm", rotor: false);

        private static ConfigNode AuthorRig(Vessel anchor, Link[] links, string name, bool rotor)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(links.Length);
            var nodes = new ConfigNode[links.Length];
            var pose = new Pose { rotation = Quaternion.identity };
            for (int i = 0; i < links.Length; i++)
            {
                Link link = links[i];
                AvailablePart info = PartLoader.getPartInfoByName(link.part);
                var attached = new Dictionary<string, int>();
                if (i > 0)
                {
                    AttachNode parentNode = NodeOf(PartLoader.getPartInfoByName(links[i - 1].part), link.parentNode);
                    AttachNode ownNode = NodeOf(info, link.ownNode);
                    Quaternion rotation = Quaternion.FromToRotation(
                        ownNode.orientation, -(pose.rotation * parentNode.orientation));
                    pose.position += pose.rotation * parentNode.position * links[i - 1].size
                        - rotation * ownNode.position * link.size;
                    pose.rotation = rotation;
                    attached[link.ownNode] = i - 1;
                }
                if (i + 1 < links.Length) attached[links[i + 1].parentNode] = i + 1;
                string size = link.size.ToString("R", IC);
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(info, ids[i], Math.Max(0, i - 1), pose.position, attached, null,
                    (module, moduleName) =>
                    {
                        if (moduleName == InfernalRoboticsServo.SizeModuleName)
                            module.AddValue(InfernalRoboticsServo.SizeFactorKey, size);
                        if (!rotor || !InfernalRoboticsServo.IsServoModuleName(moduleName)) return;
                        // The editor's Mode choice; it cannot be changed in flight.
                        module.AddValue(InfernalRoboticsServo.ModeField, InfernalRoboticsServo.RotorModeName);
                        module.AddValue("modeIndex", "1");
                    });
                nodes[i].SetValue("rotation", KSPUtil.WriteQuaternion(pose.rotation), true);
            }
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode(name, VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode NodeOf(AvailablePart info, string id)
        {
            AttachNode node = info.partPrefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, info.name + " has no node " + id);
            return node;
        }

        internal static PartModule ServoOf(Part part)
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
            Action poll = RecorderPoll(real, targets.Count, sink);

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

        internal static Transform MeshOf(PartModule servo, string field)
        {
            var mesh = servo.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(servo) as Transform;
            InGameAssert.IsNotNull(mesh, servo.part.partInfo.name + " has no " + field);
            return mesh;
        }

        /// <summary>The ghost's joint of a servo part.</summary>
        internal static InfernalJointGhostInfo JointOf(GhostCoOrbitalRig.LiveGhost ghost, Part part, string what)
        {
            RoboticGhostInfo info = null;
            ghost.State.roboticInfos?.TryGetValue(FlightRecorder.EncodeEngineKey(part.persistentId, 0), out info);
            InGameAssert.IsTrue(info?.infernalJoint != null && info.servoTransform != null,
                what + ": the ghost has the joint of " + part.partInfo.name);
            return info.infernalJoint;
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
                    InfernalJointGhostInfo joint = JointOf(ghost, part, what);
                    pairs.Add(new KeyValuePair<string, Transform>(Key(part, "parentHalf"), joint.parentHalf.mesh));
                    pairs.Add(new KeyValuePair<string, Transform>(Key(part, "ownHalf"), joint.ownHalf.mesh));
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
