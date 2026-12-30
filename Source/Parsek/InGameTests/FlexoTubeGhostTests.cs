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
    /// Flexible Docking's tube on ghosts (todo FLEXIBLE-DOCKING-TUBE): a real tube goes out, bends to a port
    /// that stands beside and tilted to it, docks, undocks and goes in, read by the recorders' own poll. The
    /// ghosts built from the snapshots taken with the tube in, out and docked must stand like it at every
    /// stop, and the docked ship put back into the world must have its tube bent as it was. Skips when the
    /// mod is not installed.
    /// </summary>
    public class FlexoTubeGhostTests
    {
        private const string Category = "FlexoTube";
        private const string LogTag = "TestRunner";
        private const string CorePart = "probeCoreOcto2.v2";
        private const string TubePart = "dmFlexoTube";
        private const string PortPart = "dockingPort2";
        private const string HeadTransform = "DockCap";
        /// <summary>The module turns it by code to aim, and nothing is drawn on it.</summary>
        private const string AimTransform = "ReferenceTransform";
        private const double TubeAlongTrackMeters = 90.0;
        private const double PortAlongTrackMeters = 140.0;
        private const float RestMeters = 0.02f;
        private const float RestDegrees = 1f;
        // Where the port is put in front of the head: inside the tube's 0.625 m and 10 degrees.
        private const float AheadMeters = 0.4f;
        private const float SideMeters = 0.3f;
        private const float UpMeters = 0.15f;
        private const float TiltDegrees = 5f;
        private const float ClosingMetersPerSecond = 0.1f;
        private const float MagnetsAfterSeconds = 12f;
        private const float StopTimeoutSeconds = 40f;
        /// <summary>Longer than the recorder's half second and the ghost's slowest way back.</summary>
        private const float StandSeconds = 4f;
        private const double PlayStepSeconds = 0.05;
        private const int DockedStop = 2;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A moment at which the real tube stood still: where its transforms were, seen from the part.</summary>
        private sealed class Stop
        {
            internal string What;
            internal double UT;
            internal Dictionary<string, (Vector3 pos, Quaternion rot)> Poses;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every member and clip Parsek reads of Flexible Docking's tube exists on each of its parts, and the ghost gets all four of its movements")]
        public void EveryNamedMemberAndClipExists()
        {
            var tubes = new List<Part>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
                if (ap?.partPrefab != null && TubeOf(ap.partPrefab) != null) tubes.Add(ap.partPrefab);
            if (tubes.Count == 0) InGameAssert.Skip("Flexible Docking is not installed");
            InGameAssert.IsTrue(ModPartModuleTable.TryGetRow(
                ModPartModuleTable.FlexoTubeModuleName, ModPartStateFamily.Deploy, out ModPartModuleRow deploy), "no deploy row");
            InGameAssert.IsTrue(ModPartModuleTable.TryGetRow(
                ModPartModuleTable.FlexoTubeModuleName, ModPartStateFamily.Pose, out ModPartModuleRow poses), "no pose row");
            var members = new List<string> { deploy.stateField };
            var clips = new List<string> { deploy.clipName };
            foreach (ModPoseRow pose in poses.poses)
            {
                members.AddRange(new[] { pose.targetField, pose.liveField, pose.onlyWhileFlag, pose.busyFlag, pose.savedStateField });
                clips.Add(pose.clipName);
            }
            foreach (Part prefab in tubes)
            {
                string name = prefab.partInfo.name;
                PartModule tube = TubeOf(prefab);
                foreach (string member in members)
                    InGameAssert.IsNotNull(ModPartMember.Resolve(tube, member), name + " has no member " + member);
                InGameAssert.IsNotNull(tube.GetType().GetMethod(deploy.pressEvent), name + " has no " + deploy.pressEvent);
                foreach (string clip in clips)
                    InGameAssert.IsTrue(prefab.FindModelAnimators(clip).Length > 0, name + " has no clip " + clip);
                ModPartModuleGhostTests.WithGhost(
                    ModPartModuleGhostTests.Fixture(prefab, Planetarium.GetUniversalTime()),
                    state => InGameAssert.AreEqual(poses.poses.Length, state.synthesizedMotionInfos?.modPoses?.Count ?? 0,
                        name + ": movements on the ghost"));
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real Flexible Docking tube goes out, docks bent to a port beside it, undocks and goes in; the ghosts of the same recording, started with the tube in, out and docked, stand as it does, and the docked ship put back has its tube bent as it was")]
        public IEnumerator ABentTubeAndItsGhostsMatch()
        {
            foreach (string name in new[] { CorePart, TubePart, PortPart })
                if (PartLoader.getPartInfoByName(name) == null) InGameAssert.Skip(name + " is not installed");
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;

            var ships = new List<Vessel>();
            var ghosts = new List<GhostCoOrbitalRig.LiveGhost>();
            try
            {
                IEnumerator spawn = Spawn(AuthorShip(anchor, TubePart), anchor, TubeAlongTrackMeters, "flexo-tube", ships);
                while (spawn.MoveNext()) yield return spawn.Current;
                spawn = Spawn(AuthorShip(anchor, PortPart), anchor, PortAlongTrackMeters, "flexo-port", ships);
                while (spawn.MoveNext()) yield return spawn.Current;
                yield return new WaitForSeconds(2f);
                Part tubePart = ships[0].parts.First(p => TubeOf(p) != null);
                Part portPart = ships[1].parts.First(p => p.partInfo.name == PortPart);
                var tube = (ModuleDockingNode)TubeOf(tubePart);
                var port = portPart.FindModuleImplementing<ModuleDockingNode>();

                // The recorders' own poll over the tube's part, seeded as they seed it.
                var sink = new TestCommands.PartParityPollSink();
                var tracking = new PartTrackingSets();
                ModPartModulePoll.SeedPart(tubePart, tracking, LogTag);
                ModPartStateSets sets = ModPartStateSets.From(tracking);
                List<ModPartModuleEntry> modules = ModPartModulePoll.Cache(ships[0], LogTag);
                InGameAssert.IsNotNull(modules, "the recorder watches the tube");
                Action poll = () => ModPartModulePoll.Poll(
                    tubePart.vessel, modules, sets, Planetarium.GetUniversalTime(), sink);

                var stops = new List<Stop>();
                ConfigNode startedIn = Snapshot(ships[0], "tube in");
                stops.Add(StopNow("tube in", tubePart));

                // ----- out, with the magnets off: they would turn the light ships straight -----
                Call(tube, "ToggleMagnets");
                Call(tube, "Deploy");
                IEnumerator wait = PollUntil(poll, () => !Bool(tube, "moving"), "the tube goes out");
                while (wait.MoveNext()) yield return wait.Current;
                ConfigNode startedOut = Snapshot(tubePart.vessel, "tube out");
                stops.Add(StopNow("tube out", tubePart));
                InGameAssert.IsTrue(HeadMove(stops[0], stops[1]) > 0.1f, "the tube is longer out than in");

                // ----- docked, beside and tilted -----
                PutInFront(port, tube);
                float magnetsAt = Time.time + MagnetsAfterSeconds;
                bool magnets = false;
                wait = PollUntil(() =>
                {
                    poll();
                    if (magnets || Time.time < magnetsAt || tubePart.vessel == portPart.vessel) return;
                    magnets = true;
                    ParsekLog.Info(LogTag, string.Format(IC, "FlexoTube: not docked by itself, ports {0:F3} m and {1:F1} deg apart, magnets on",
                        (tube.nodeTransform.position - port.nodeTransform.position).magnitude,
                        Vector3.Angle(tube.nodeTransform.forward, -port.nodeTransform.forward)));
                    Call(tube, "ToggleMagnets");
                }, () => tubePart.vessel == portPart.vessel, "the tube docks");
                while (wait.MoveNext()) yield return wait.Current;
                InGameAssert.IsTrue(IsDocked(tube), "the tube is docked, it says " + tube.state);
                ConfigNode startedDocked = Snapshot(tubePart.vessel, "docked");
                stops.Add(StopNow("docked", tubePart));
                float side = HeadMove(stops[1], stops[DockedStop]);
                float tilt = Quaternion.Angle(stops[1].Poses[HeadTransform].rot, stops[DockedStop].Poses[HeadTransform].rot);
                ParsekLog.Info(LogTag, string.Format(IC, "FlexoTube: docked bent by {0:F3} m and {1:F1} deg, frames {2}",
                    side, tilt, Frames(tube)));
                InGameAssert.IsTrue(side > 0.1f && tilt > 1.5f, string.Format(IC,
                    "the tube must dock bent, or this test shows nothing: {0:F3} m, {1:F1} deg", side, tilt));

                // ----- undocked: the head goes back to the middle -----
                tube.Undock();
                yield return null;
                ships.Add(tubePart.vessel);
                ships.Add(portPart.vessel);
                InGameAssert.IsTrue(tubePart.vessel != portPart.vessel, "the ships are apart");
                Move(portPart.vessel, tubePart.transform.right * 40f, tubePart.rb.velocity);
                wait = PollUntil(poll, () => HeadInTheMiddle(tube), "the head goes back");
                while (wait.MoveNext()) yield return wait.Current;
                stops.Add(StopNow("undocked", tubePart));

                Call(tube, "Retract");
                wait = PollUntil(poll, () => !Bool(tube, "IsDeployed") && !Bool(tube, "moving"), "the tube goes in");
                while (wait.MoveNext()) yield return wait.Current;
                stops.Add(StopNow("tube in again", tubePart));
                InGameAssert.IsTrue(sink.Events.Count(e => e.eventType == PartEventType.ModulePoseSet) >= 4,
                    "the recorder wrote the head's way there and back");

                // ----- the replays -----
                string wrong = ComparePlayed(startedIn, "started in", stops, 0, sink.Events, tubePart.persistentId, ghosts)
                    + ComparePlayed(startedOut, "started out", stops, 1, sink.Events, tubePart.persistentId, ghosts)
                    + ComparePlayed(startedDocked, "started docked", stops, DockedStop, sink.Events, tubePart.persistentId, ghosts);

                // ----- the docked ship, put back as at the end of a replay -----
                KillAll(ships);
                yield return new WaitForSeconds(1f);
                spawn = Spawn(startedDocked, anchor, TubeAlongTrackMeters, "flexo-put-back", ships);
                while (spawn.MoveNext()) yield return spawn.Current;
                yield return new WaitForSeconds(StandSeconds);
                Part putBack = ships[0].parts.First(p => TubeOf(p) != null);
                InGameAssert.IsTrue(IsDocked(TubeOf(putBack)), "the ship put back is still docked, its tube says "
                    + ((ModuleDockingNode)TubeOf(putBack)).state);
                Stop back = StopNow("put back", putBack);
                wrong += Compare("put back", stops[DockedStop].Poses, back.Poses, stops[DockedStop].Poses.Keys);
                InGameAssert.IsTrue(wrong.Length == 0, wrong);
            }
            finally
            {
                foreach (GhostCoOrbitalRig.LiveGhost ghost in ghosts) GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                KillAll(ships);
            }
        }

        private static void KillAll(List<Vessel> ships)
        {
            foreach (Vessel v in ships)
                if (v != null && v.state != Vessel.State.DEAD) v.Die();
            ships.Clear();
        }

        /// <summary>Plays the recorded events on a ghost of the snapshot, in small steps as a replay does, and
        /// compares it with the real tube at the stop it starts from and at each later one.</summary>
        private static string ComparePlayed(ConfigNode snapshot, string what, List<Stop> stops, int from,
            List<PartEvent> events, uint tubePid, List<GhostCoOrbitalRig.LiveGhost> ghosts)
        {
            double startUT = stops[from].UT;
            InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(snapshot, "parsektest-flexo-" + from.ToString(IC),
                "ParsekTest_FlexoTube", events.FindAll(e => e.ut > startUT), "parsektest-flexo", tubePid, startUT,
                out GhostCoOrbitalRig.LiveGhost ghost, out string fail), what + ": no ghost: " + fail);
            ghosts.Add(ghost);
            ghost.Recording.ExplicitEndUT = stops[stops.Count - 1].UT + 10.0;
            Transform part = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, tubePid);
            InGameAssert.IsNotNull(part, what + ": the ghost has the tube");
            var moved = new HashSet<string>();
            foreach (ModPoseGhostInfo pose in ghost.State.synthesizedMotionInfos?.modPoses ?? new List<ModPoseGhostInfo>())
                if (pose.partPersistentId == tubePid) moved.UnionWith(pose.clip.Select(c => c.t.name));
            moved.Remove(AimTransform);
            InGameAssert.IsTrue(moved.Contains(HeadTransform) || part.GetComponentsInChildren<Transform>(true).Any(
                t => moved.Contains(t.name) && t.Find(HeadTransform) != null), what + ": the ghost moves the tube's head");
            moved.Add(HeadTransform);

            // Once up to the bent stop, then again from the start as the next cycle of a loop: nothing of the
            // bent tube may be left over.
            string wrong = PlayThrough(ghost, part, what, stops, from, DockedStop, moved);
            GhostPlaybackLogic.ResetForLoopCycle(ghost.State, 1);
            GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
            return wrong + PlayThrough(ghost, part, what + " again", stops, from, stops.Count - 1, moved);
        }

        private static string PlayThrough(GhostCoOrbitalRig.LiveGhost ghost, Transform part, string what,
            List<Stop> stops, int from, int last, HashSet<string> moved)
        {
            string wrong = string.Empty;
            double ut = stops[from].UT;
            for (int i = from; i <= last; i++)
            {
                for (; ut < stops[i].UT; ut += PlayStepSeconds) ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, ut);
                ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, stops[i].UT);
                wrong += Compare(what + ", " + stops[i].What, stops[i].Poses, Seen(part), moved);
            }
            return wrong;
        }

        /// <summary>Empty when every named transform stands where it should, else the worst ones.</summary>
        private static string Compare(string what, Dictionary<string, (Vector3 pos, Quaternion rot)> real,
            Dictionary<string, (Vector3 pos, Quaternion rot)> shown, IEnumerable<string> names)
        {
            var misses = new List<string>();
            float worstMeters = 0f, worstDegrees = 0f;
            int checkedCount = 0;
            foreach (string name in names)
            {
                if (name == AimTransform) continue;
                if (!real.TryGetValue(name, out var expected) || !shown.TryGetValue(name, out var pose))
                {
                    misses.Add(name + " is missing");
                    continue;
                }
                checkedCount++;
                float off = (pose.pos - expected.pos).magnitude, turned = Quaternion.Angle(pose.rot, expected.rot);
                worstMeters = Mathf.Max(worstMeters, off);
                worstDegrees = Mathf.Max(worstDegrees, turned);
                if (off > RestMeters || turned > RestDegrees)
                    misses.Add(string.Format(IC, "{0} off {1:F3} m {2:F1} deg", name, off, turned));
            }
            ParsekLog.Info(LogTag, string.Format(IC, "FlexoTube {0}: checked={1} worst {2:F3} m {3:F2} deg, misses={4} {5}",
                what, checkedCount, worstMeters, worstDegrees, misses.Count, string.Join("; ", misses.ToArray())));
            return misses.Count == 0 ? string.Empty
                : string.Format(IC, "{0}: {1} of {2} wrong, first {3}. ", what, misses.Count, checkedCount, misses[0]);
        }

        private static Stop StopNow(string what, Part tube)
            => new Stop { What = what, UT = Planetarium.GetUniversalTime(), Poses = Seen(tube.transform) };

        /// <summary>Every transform below the part by name, seen from the part.</summary>
        internal static Dictionary<string, (Vector3 pos, Quaternion rot)> Seen(Transform part)
        {
            var seen = new Dictionary<string, (Vector3 pos, Quaternion rot)>();
            Quaternion inverse = Quaternion.Inverse(part.rotation);
            foreach (Transform t in part.GetComponentsInChildren<Transform>(true))
                if (t != part && !seen.ContainsKey(t.name))
                    seen[t.name] = (inverse * (t.position - part.position), inverse * t.rotation);
            return seen;
        }

        private static float HeadMove(Stop a, Stop b)
            => (a.Poses[HeadTransform].pos - b.Poses[HeadTransform].pos).magnitude;

        /// <summary>Polls each frame until the condition holds, then as long again as the tube must stand.</summary>
        private static IEnumerator PollUntil(Action poll, Func<bool> done, string what)
        {
            float deadline = Time.realtimeSinceStartup + StopTimeoutSeconds;
            // The module starts a clip on the frame after its button.
            for (int i = 0; i < 3; i++)
            {
                yield return null;
                poll();
            }
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline, what + ": not within "
                    + StopTimeoutSeconds.ToString("F0", IC) + " s");
                yield return null;
                poll();
            }
            for (float until = Time.time + StandSeconds; Time.time < until;)
            {
                yield return null;
                poll();
            }
        }

        /// <summary>Puts the port's ship before the tube's head, to the side and tilted, closing in slowly.</summary>
        private static void PutInFront(ModuleDockingNode port, ModuleDockingNode tube)
        {
            Transform head = tube.nodeTransform, ours = port.nodeTransform;
            Vector3 axis = Quaternion.AngleAxis(TiltDegrees, head.right) * head.forward;
            Vector3 place = head.position + axis * AheadMeters + head.right * SideMeters + head.up * UpMeters;
            Vessel ship = port.vessel;
            Quaternion turn = Quaternion.LookRotation(-axis, head.up) * Quaternion.Inverse(ours.rotation);
            ship.SetRotation(turn * ship.transform.rotation);
            Move(ship, place - ours.position, tube.part.rb.velocity - axis * ClosingMetersPerSecond);
        }

        private static void Move(Vessel ship, Vector3 by, Vector3 velocity)
        {
            ship.SetPosition(ship.transform.position + by);
            foreach (Part part in ship.parts)
            {
                if (part.rb == null) continue;
                part.rb.velocity = velocity;
                part.rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        private static IEnumerator Spawn(
            ConfigNode node, Vessel anchor, double alongTrack, string label, List<Vessel> ships)
        {
            uint pid = GhostCoOrbitalRig.SpawnCoOrbital(node, anchor, alongTrack, label, LogTag);
            InGameAssert.IsTrue(pid != 0, label + " could not be spawned");
            Vessel ship = null;
            IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, label, v => ship = v);
            while (live.MoveNext()) yield return live.Current;
            InGameAssert.IsNotNull(ship, label + " never loaded");
            ships.Add(ship);
        }

        internal static ConfigNode Snapshot(Vessel ship, string what)
        {
            ConfigNode node = FlightRecorder.TryBackupSnapshot(ship);
            InGameAssert.IsNotNull(node, what + ": no snapshot");
            return node;
        }

        /// <summary>A probe core with the part standing on its top node.</summary>
        private static ConfigNode AuthorShip(Vessel anchor, string onTop)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(2);
            AvailablePart core = PartLoader.getPartInfoByName(CorePart), top = PartLoader.getPartInfoByName(onTop);
            Vector3 place = NodeOf(core, "top").position - NodeOf(top, "bottom").position;
            var nodes = new[]
            {
                GhostCoOrbitalRig.AuthorPartNode(core, ids[0], 0, Vector3.zero,
                    new Dictionary<string, int> { { "top", 1 } }, null, null),
                GhostCoOrbitalRig.AuthorPartNode(top, ids[1], 0, place,
                    new Dictionary<string, int> { { "bottom", 0 } }, null, null),
            };
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode("parsektest-" + onTop, VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode NodeOf(AvailablePart info, string id)
        {
            AttachNode node = info.partPrefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, info.name + " has no node " + id);
            return node;
        }

        private static PartModule TubeOf(Part part)
            => part.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.moduleName == ModPartModuleTable.FlexoTubeModuleName);

        private static bool IsDocked(PartModule tube)
            => ((ModuleDockingNode)tube).state.StartsWith("Docked", StringComparison.Ordinal);

        private static object Field(PartModule tube, string name)
        {
            FieldInfo field = tube.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            InGameAssert.IsNotNull(field, "the tube has no " + name);
            return field.GetValue(tube);
        }

        private static bool Bool(PartModule tube, string name) => (bool)Field(tube, name);

        private static string Frames(PartModule tube) => string.Join("/", new[]
            { "lastXTransFrame", "lastYTransFrame", "lastXRotFrame", "lastYRotFrame" }
            .Select(f => ((int)Field(tube, f)).ToString(IC)).ToArray());

        private static bool HeadInTheMiddle(PartModule tube) => Frames(tube) == "200/200/200/200";

        private static void Call(PartModule tube, string method)
        {
            MethodInfo info = tube.GetType().GetMethod(method, Type.EmptyTypes);
            InGameAssert.IsNotNull(info, "the tube has no " + method);
            info.Invoke(tube, null);
        }
    }
}
