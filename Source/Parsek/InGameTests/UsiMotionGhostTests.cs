using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The moving parts of Konstruction and MKS on ghosts (todo USI-KONSTRUCTION-AND-MKS): the arms on
    /// every loaded part against the mod's own calls, the shipyards' frames, the habitat ring, and one
    /// real ship of them whose recorded ghost must stand as it does.
    /// </summary>
    public class UsiMotionGhostTests
    {
        private const string Category = "UsiMotion";
        private const string LogTag = "TestRunner";
        private const string CorePart = "probeCoreOcto2.v2";
        private const string YardPart = "Konstruction.Orbital.Shipyard.250";
        private const string CranePart = "PAL.Crane";
        private const string TankPart = "MKS.InflationTank";
        private const string YardModule = "USI_BasicDeployableModule";
        private const string MeshModule = "USI_DeployableMeshModule";
        private const string PaidField = "PartialDeployPercentage";
        private const float Metres = 0.002f, Degrees = 0.2f;
        // On the move the recorder keeps four samples a second.
        private const float MovingMetres = 0.12f, MovingDegrees = 8f;
        private const float RestMetres = 0.02f, RestDegrees = 1f;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Konstruction arm, claw, forklift and folding wheel stands on its ghost where the mod's own turns and slides put the model, from the snapshot and after its events")]
        public void EveryArmStandsWhereTheModPutsIt()
            => OnEveryPart("arms", new[] { KonstructionServo.ServoModuleName }, ArmProblem, Category);

        private static string ArmProblem(Part prefab)
        {
            var servos = new List<(PartModule module, int ordinal)>();
            int ordinal = 0;
            foreach (PartModule m in prefab.Modules)
            {
                if (m == null || !FlightRecorder.IsRoboticModuleName(m.moduleName)) continue;
                if (KonstructionServo.IsServoModuleName(m.moduleName)) servos.Add((m, ordinal));
                ordinal++;
            }
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0);
            ConfigNode part = rec.GhostVisualSnapshot.GetNode("PART");
            int seen = 0;
            foreach (PartModule m in prefab.Modules)
            {
                if (m == null) continue;
                ConfigNode node = part.AddNode("MODULE");
                node.AddValue("name", m.moduleName);
                if (KonstructionServo.IsServoModuleName(m.moduleName))
                    node.AddValue(KonstructionServo.DeltasField, Deltas(m, ValueOf(m, seen++, 0)));
            }
            for (int i = 0; i < servos.Count; i++)
                AddEvent(rec, t0 + 100.0, PartEventType.RoboticMotionStopped, ValueOf(servos[i].module, i, 1), servos[i].ordinal);

            string problem = null;
            WithGhost(rec, state =>
            {
                for (int step = 0; step < 2 && problem == null; step++)
                {
                    Play(rec, state, t0 + (step == 0 ? 50.0 : 200.0));
                    GhostPlaybackLogic.UpdateActiveRobotics(state, t0 + (step == 0 ? 50.0 : 200.0), null);
                    GameObject twin = UnityEngine.Object.Instantiate(prefab.transform.Find("model").gameObject);
                    try
                    {
                        for (int i = 0; i < servos.Count; i++)
                            MoveAsTheModDoes(twin.transform, servos[i].module, ValueOf(servos[i].module, i, step));
                        foreach (var (module, midx) in servos)
                            problem = problem ?? CompareArm(state, twin.transform, module, midx, step == 0 ? "snapshot" : "event");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(twin);
                    }
                }
            });
            return problem;
        }

        /// <summary>A value of its own for each servo and step: degrees, or centimetres.</summary>
        private static float ValueOf(PartModule servo, int index, int step)
            => (step == 0 ? 17f + 6f * index : -31f - 4f * index)
                * (KonstructionServo.Turns(ModPartMember.ReadText(servo, "mode")) ? 1f : 0.01f);

        private static string[] Config(PartModule servo) => ModPartMember.ReadText(servo, "transformConfig").Split(',');

        /// <summary>The way of one transform at a value of the first: in the ratio of the steps.</summary>
        private static Vector3 WayOf(string[] config, int at, float value)
        {
            float N(int i) => float.Parse(config[i], NumberStyles.Float, Ic);
            float lead = N(7) + N(8) + N(9);
            return new Vector3(N(at + 7), N(at + 8), N(at + 9)) * (value / lead);
        }

        private static string Deltas(PartModule servo, float value)
        {
            string[] config = Config(servo);
            var text = new List<string>();
            for (int i = 0; i < config.Length; i += 10)
            {
                Vector3 way = WayOf(config, i, value);
                text.Add(string.Format(Ic, "{0},{1:F6},{2:F6},{3:F6}", config[i], way.x, way.y, way.z));
            }
            return string.Join(",", text.ToArray());
        }

        private static void MoveAsTheModDoes(Transform model, PartModule servo, float value)
        {
            string[] config = Config(servo);
            bool turns = KonstructionServo.Turns(ModPartMember.ReadText(servo, "mode"));
            for (int i = 0; i < config.Length; i += 10)
            {
                Transform t = GhostVisualBuilder.FindTransformRecursive(model, config[i]);
                if (t == null) continue; // CompareArm
                if (turns) t.Rotate(WayOf(config, i, value));
                else t.Translate(WayOf(config, i, value), Space.Self);
            }
        }

        private static string CompareArm(GhostPlaybackState state, Transform twin, PartModule servo, int ordinal, string when)
        {
            RoboticGhostInfo info = null;
            state.roboticInfos?.TryGetValue(FlightRecorder.EncodeEngineKey(PartPid, ordinal), out info);
            string[] config = Config(servo);
            // The mod's gripper names two joints of the claw that its own model does not have: nothing moves
            // there, in the game or on the ghost.
            var joints = new List<(string name, Transform real)>();
            for (int i = 0; i < config.Length; i += 10)
            {
                Transform real = GhostVisualBuilder.FindTransformRecursive(twin, config[i]);
                if (real != null) joints.Add((config[i], real));
                else if (servo.part.partInfo?.name != "PAL.Gripper") return $"servo {ordinal}: the model lacks '{config[i]}'";
            }
            int drawn = info?.konstructionServo?.ways.Count ?? 0;
            if (drawn != joints.Count) return $"servo {ordinal} moves {drawn} of {joints.Count} transforms";
            for (int i = 0; i < joints.Count; i++)
            {
                Transform real = joints[i].real;
                Transform shown = info.konstructionServo.moved[i].t;
                float off = (real.localPosition - shown.localPosition).magnitude;
                float turned = Quaternion.Angle(real.localRotation, shown.localRotation);
                if (off > Metres || turned > Degrees)
                    return string.Format(Ic, "{0}: '{1}' of servo {2} off {3:F4} by {4:F2} deg", when, joints[i].name, ordinal, off, turned);
            }
            return null;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every orbital shipyard shows the frames its material pays for, from the snapshot and after each payment")]
        public void EveryShipyardShowsWhatIsPaidFor()
            => OnEveryPart("shipyards", new[] { YardModule }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0, (YardModule, PaidField, "0.4"));
                int pose = ModPartPoses.FirstOrdinal(ModPartModulePoll.ModuleNames(prefab),
                    ModPartModulePoll.ModuleNames(prefab).IndexOf(YardModule));
                AddEvent(rec, t0 + 100.0, PartEventType.ModulePoseSet, 0.85f, pose);
                AddEvent(rec, t0 + 200.0, PartEventType.ModulePoseSet, 1f, pose);
                string problem = null;
                WithGhost(rec, state =>
                {
                    foreach (var (at, paid) in new[] { (50.0, 0.4), (150.0, 0.85), (250.0, 1.0) })
                    {
                        Play(rec, state, t0 + at);
                        problem = problem ?? FramesProblem(state, prefab, PartPid, paid);
                    }
                });
                return problem;
            }, Category);

        private static string FramesProblem(GhostPlaybackState state, Part prefab, uint pid, double paid)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            int frames = 0;
            foreach (PartModule m in prefab.Modules)
            {
                if (m == null || m.moduleName != MeshModule) continue;
                string name = ModPartMember.ReadText(m, "MeshName");
                GameObject real = prefab.gameObject.GetChild(name);
                if (real == null) continue;
                frames++;
                Transform shown = part == null ? null : GhostVisualBuilder.FindTransformRecursive(part, name);
                if (shown == null) return "no " + name + " on the ghost";
                bool should = double.Parse(ModPartMember.ReadText(m, "ShowAtPercentage"), Ic) <= paid;
                if (shown.gameObject.activeSelf != should)
                    return string.Format(Ic, "{0} is {1} at {2:F2}", name, should ? "missing" : "in sight", paid);
                if (shown.GetComponentsInChildren<Renderer>(true).Length == 0) return name + " draws nothing";
            }
            return frames == 0 ? "no frame of its config is on the model" : null;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The MKS habitat ring turns once it is out and stands still after the retract")]
        public void TheHabitatRingTurnsWhileItIsOut()
        {
            Part ring = PartLoader.LoadedPartsList.Select(ap => ap?.partPrefab).FirstOrDefault(p => p?.Modules != null
                && p.Modules.Cast<PartModule>().Any(m => m != null && m.moduleName == "USIAnimation"
                    && !string.IsNullOrEmpty(ModPartMember.ReadText(m, "secondaryAnimationName"))));
            if (ring == null) InGameAssert.Skip("no loaded part has a USIAnimation with a second clip");
            int midx = ModPartModulePoll.ModuleNames(ring).IndexOf("USIAnimation");
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(ring, t0, ("USIAnimation", "isDeployed", "False"));
            AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, midx: midx);
            AddEvent(rec, t0 + 300.0, PartEventType.DeployableRetracted, midx: midx);
            WithGhost(rec, state =>
            {
                int MovedBetween(double from, double to)
                {
                    Play(rec, state, t0 + from);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                    Play(rec, state, t0 + to);
                    return MovedSince(before);
                }
                InGameAssert.AreEqual(0, MovedBetween(98.0, 99.0), "it stands before it is out");
                InGameAssert.IsTrue(MovedBetween(99.0, 250.0) > 0, "the deploy moves it");
                InGameAssert.IsTrue(MovedBetween(250.0, 251.0) > 0, "it turns while it is out");
                InGameAssert.IsTrue(MovedBetween(251.0, 299.0) >= 0 && MovedBetween(480.0, 481.0) == 0, "it stands after the retract");
            });
        }

        // ------------------------------------------------------------------ a real ship

        private struct Link
        {
            public string part, ownNode, parentNode;
            public int parent;
        }

        private static readonly Link[] Ship =
        {
            new Link { part = CorePart },
            new Link { part = YardPart, ownNode = "bottom", parentNode = "top", parent = 0 },
            new Link { part = CranePart, ownNode = "bottom", parentNode = "top", parent = 1 },
            new Link { part = TankPart, ownNode = "bottom", parentNode = "bottom", parent = 0 },
        };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real crane moves on a shipyard that is paid for while its tank fills; the ghost of the same recording stands as the ship does at the start, on the way and at the end")]
        public IEnumerator AWorkingShipyardAndItsGhostMatch()
        {
            foreach (Link link in Ship)
                if (PartLoader.getPartInfoByName(link.part) == null) InGameAssert.Skip(link.part + " is not installed");
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;
            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null, atRest = null;
            try
            {
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(AuthorShip(anchor), anchor, 120.0, "usi-motion", LogTag);
                if (pid == 0) InGameAssert.Skip("the ship could not be spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "usi-motion", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the ship never loaded");
                InGameAssert.AreEqual(Ship.Length, real.parts.Count, "the ship must be whole");
                yield return new WaitForSeconds(3f);

                Part yard = real.parts.First(p => p.partInfo.name == YardPart);
                Part crane = real.parts.First(p => p.partInfo.name == CranePart);
                Part tank = real.parts.First(p => p.partInfo.name == TankPart);
                Fill(tank, 0.0);
                yield return null;
                yield return new WaitForFixedUpdate();

                ConfigNode before = FlightRecorder.TryBackupSnapshot(real);
                InGameAssert.IsNotNull(before, "no snapshot");
                var tracking = new PartTrackingSets();
                foreach (Part p in real.parts) ModPartModulePoll.SeedPart(p, tracking, LogTag);
                List<ModPartModuleEntry> modules = ModPartModulePoll.Cache(real, LogTag);
                var servos = FlightRecorder.CacheRoboticModules(real);
                List<PartModule> arms = crane.Modules.Cast<PartModule>()
                    .Where(m => KonstructionServo.IsServoModuleName(m.moduleName)).ToList();
                InGameAssert.AreEqual(arms.Count, servos.Count, "the recorder watches every servo of the crane");
                InGameAssert.IsTrue(modules != null && modules.Count == 2, "the recorder watches the shipyard and the tank");
                var sink = new TestCommands.PartParityPollSink();
                var active = new HashSet<ulong>();
                var lastPosition = new Dictionary<ulong, float>();
                var lastSample = new Dictionary<ulong, double>();
                var windows = new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
                var logged = new HashSet<ulong>();
                Action poll = () =>
                {
                    double ut = Planetarium.GetUniversalTime();
                    PartStatePoller.PollRobotics(real, servos, active, lastPosition, lastSample, windows, logged,
                        FlightRecorder.roboticSampleIntervalSeconds, ut, sink);
                    ModPartModulePoll.Poll(real, modules, ModPartStateSets.From(tracking), ut, sink);
                };

                double startUT = Planetarium.GetUniversalTime();
                poll();
                Dictionary<string, (Vector3, Quaternion, Vector3)> start = LivePoses(crane, tank);
                float[] goals = { 50f, -0.6f, 35f, -20f };
                MethodInfo setGoal = arms[0].GetType().GetMethod("SetGoal");
                InGameAssert.IsTrue(setGoal != null && arms.Count == goals.Length, "the crane has its four servos");
                // Speed 40: 20 degrees or 0.2 m a second.
                for (int i = 0; i < arms.Count; i++) setGoal.Invoke(arms[i], new object[] { goals[i], 40f });
                Pay(yard, 0.45);
                Fill(tank, 0.6);
                for (float until = Time.time + 1.6f; Time.time < until;)
                {
                    yield return null;
                    poll();
                }
                double midUT = Planetarium.GetUniversalTime();
                Dictionary<string, (Vector3, Quaternion, Vector3)> mid = LivePoses(crane, null);
                string midFrames = LiveFrames(yard);
                for (float until = Time.time + 6f; Time.time < until;)
                {
                    yield return null;
                    poll();
                }
                Pay(yard, 1.0);
                for (float until = Time.time + 2f; Time.time < until;)
                {
                    yield return null;
                    poll();
                }
                double endUT = Planetarium.GetUniversalTime();
                Dictionary<string, (Vector3, Quaternion, Vector3)> end = LivePoses(crane, tank);
                string endFrames = LiveFrames(yard);
                InGameAssert.IsTrue(midFrames != endFrames && endFrames.Length > 0,
                    "the shipyard grew: '" + midFrames + "' then '" + endFrames + "'");
                float swung = Quaternion.Angle(start["PAL.Crane/MountBase"].Item2, end["PAL.Crane/MountBase"].Item2);
                InGameAssert.IsTrue(Mathf.Abs(swung - goals[0]) < 2f, "the crane turned " + swung.ToString("F1", Ic));

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-usi-motion",
                    "ParsekTest_UsiMotion", sink.Events, real.vesselName, real.persistentId, startUT,
                    out ghost, out string fail), "no ghost: " + fail);
                CompareAt(ghost, startUT, start, "start", yard, 0.0, RestMetres, RestDegrees);
                CompareAt(ghost, midUT, mid, "on the way", yard, 0.45, MovingMetres, MovingDegrees);
                CompareAt(ghost, endUT, end, "end", yard, 1.0, RestMetres, RestDegrees);

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-usi-motion-rest",
                    "ParsekTest_UsiMotionRest", out atRest, out fail), "no ghost of the moved ship: " + fail);
                CompareAt(atRest, double.NaN, end, "snapshot of the end", yard, 1.0, RestMetres, RestDegrees);
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                GhostCoOrbitalRig.DestroyLiveGhost(atRest);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static ConfigNode AuthorShip(Vessel anchor)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(Ship.Length);
            var positions = new Vector3[Ship.Length];
            var rotations = new Quaternion[Ship.Length];
            var attached = new Dictionary<string, int>[Ship.Length];
            rotations[0] = Quaternion.identity;
            for (int i = 0; i < Ship.Length; i++)
            {
                attached[i] = new Dictionary<string, int>();
                if (i == 0) continue;
                Link link = Ship[i];
                AttachNode on = NodeOf(Ship[link.parent].part, link.parentNode), own = NodeOf(link.part, link.ownNode);
                rotations[i] = Quaternion.FromToRotation(own.orientation, -(rotations[link.parent] * on.orientation));
                positions[i] = positions[link.parent] + rotations[link.parent] * on.position - rotations[i] * own.position;
                attached[i][link.ownNode] = link.parent;
                attached[link.parent][link.parentNode] = i;
            }
            var nodes = new ConfigNode[Ship.Length];
            for (int i = 0; i < Ship.Length; i++)
            {
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(PartLoader.getPartInfoByName(Ship[i].part), ids[i],
                    Ship[i].parent, positions[i], attached[i], null, null);
                nodes[i].SetValue("rotation", KSPUtil.WriteQuaternion(rotations[i]), true);
            }
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode("parsektest-usi-motion", VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode NodeOf(string part, string id)
        {
            AttachNode node = PartLoader.getPartInfoByName(part).partPrefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, part + " has no node " + id);
            return node;
        }

        private static void Fill(Part tank, double share)
        {
            foreach (PartResource r in tank.Resources) r.amount = r.maxAmount * share;
        }

        /// <summary>What the mod's payment does: the share, then its own call that shows the frames.</summary>
        private static void Pay(Part yard, double share)
        {
            PartModule module = yard.Modules[YardModule];
            module.GetType().GetField(PaidField).SetValue(module, share);
            MethodInfo show = module.GetType().GetMethod("SetMeshVisibility", BindingFlags.Instance | BindingFlags.NonPublic);
            InGameAssert.IsNotNull(show, "the shipyard has SetMeshVisibility");
            show.Invoke(module, null);
        }

        private static string LiveFrames(Part yard)
            => string.Join(",", yard.Modules.Cast<PartModule>().Where(m => m.moduleName == MeshModule)
                .Select(m => ModPartMember.ReadText(m, "MeshName"))
                .Where(n => yard.gameObject.GetChild(n)?.activeSelf == true).ToArray());

        /// <summary>Every transform a servo or the tank's clip moves, seen from its own part.</summary>
        private static Dictionary<string, (Vector3, Quaternion, Vector3)> LivePoses(Part crane, Part tank)
        {
            var poses = new Dictionary<string, (Vector3, Quaternion, Vector3)>();
            foreach (PartModule m in crane.Modules)
            {
                if (!KonstructionServo.IsServoModuleName(m.moduleName)) continue;
                string[] config = Config(m);
                for (int i = 0; i < config.Length; i += 10)
                    poses["PAL.Crane/" + config[i]] = Seen(crane.transform, crane.FindModelTransform(config[i]));
            }
            if (tank == null) return poses;
            foreach (Renderer r in tank.transform.Find("model").GetComponentsInChildren<Renderer>(false))
                poses["MKS.InflationTank/" + r.name] = Seen(tank.transform, r.transform);
            return poses;
        }

        private static (Vector3, Quaternion, Vector3) Seen(Transform part, Transform t)
        {
            Quaternion inverse = Quaternion.Inverse(part.rotation);
            return (inverse * (t.position - part.position), inverse * t.rotation, t.lossyScale);
        }

        private static void CompareAt(GhostCoOrbitalRig.LiveGhost ghost, double ut,
            Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> live, string what, Part yard, double paid,
            float metres, float degrees)
        {
            if (!double.IsNaN(ut))
            {
                GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
                GhostPlaybackLogic.UpdateActiveRobotics(ghost.State, ut, null);
                GhostPlaybackLogic.UpdateSynthesizedMotion(ghost.State, ut);
            }
            var misses = new List<string>();
            float worstMetres = 0f, worstDegrees = 0f, worstScale = 0f;
            foreach (var pair in live)
            {
                string[] key = pair.Key.Split('/');
                Part part = yard.vessel.parts.First(p => p.partInfo.name == key[0]);
                Transform root = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
                Transform t = root == null ? null : GhostVisualBuilder.FindTransformRecursive(root, key[1]);
                if (t == null)
                {
                    misses.Add(pair.Key + " is not on the ghost");
                    continue;
                }
                var (pos, rot, scale) = Seen(root, t);
                float off = (pos - pair.Value.pos).magnitude, turned = Quaternion.Angle(rot, pair.Value.rot);
                float grown = (scale - pair.Value.scale).magnitude;
                worstMetres = Mathf.Max(worstMetres, off);
                worstDegrees = Mathf.Max(worstDegrees, turned);
                worstScale = Mathf.Max(worstScale, grown);
                if (off > metres || turned > degrees || grown > 0.02f)
                    misses.Add(string.Format(Ic, "{0} off {1:F3} m {2:F1} deg scale {3:F3}", pair.Key, off, turned, grown));
            }
            string frames = FramesProblem(ghost.State, yard.partInfo.partPrefab, yard.persistentId, paid);
            if (frames != null) misses.Add("shipyard: " + frames);
            ParsekLog.Info(LogTag, string.Format(Ic, "UsiMotion {0}: transforms={1} worst {2:F3} m {3:F2} deg scale {4:F3} misses={5} {6}",
                what, live.Count, worstMetres, worstDegrees, worstScale, misses.Count, string.Join("; ", misses.ToArray())));
            InGameAssert.IsTrue(misses.Count == 0, what + ": " + string.Join("; ", misses.ToArray()));
        }
    }
}
