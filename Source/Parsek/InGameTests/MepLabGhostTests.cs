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
    /// Orbital Material Science's MEP-825 lab on ghosts (todo NEOS-PLATFORM-NOT-ON-REPLAYS): a real lab folds its
    /// platform out, moves its arm through every clip it has, jams it on both ways and folds in again, read by the
    /// recorders' own poll. The ghosts built from the lab in each of its five states must stand like it at every
    /// stop and be where it was on the way, and a recording that starts during a
    /// move must end like the lab. Skips when the mod is not installed.
    /// </summary>
    public class MepLabGhostTests
    {
        private const string Category = "MepLab";
        private const string LogTag = "TestRunner";
        private const string Platform = "Plattform_2";
        private const double AlongTrackMeters = 60.0;
        private const float RestMeters = 0.02f, RestDegrees = 1f;
        // A ghost's clip goes straight between ten samples a second, and an event is dated on the poll after the start.
        private const float MovingMeters = 0.06f, MovingDegrees = 5f;
        private const double NearbySeconds = 0.3;
        /// <summary>Longer than the recorder waits for a stale state to clear.</summary>
        private const float StandSeconds = 2f;
        /// <summary>How far into a move the late recording starts: inside the shortest clip, the platform's.</summary>
        private const double LateSeconds = 0.8;
        private const float StopTimeoutSeconds = 40f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A moment of the real lab: where its transforms were, seen from the part.</summary>
        private sealed class Shot
        {
            internal double UT;
            internal Dictionary<string, (Vector3 pos, Quaternion rot)> Poses;
        }

        /// <summary>The lab standing still in one of its states.</summary>
        private sealed class Stop
        {
            internal string State;
            internal Shot Shot;
            internal ConfigNode Snapshot;
        }

        /// <summary>A recorder of its own on the lab, seeded as the recorders are when they start.</summary>
        private sealed class Watcher
        {
            internal readonly TestCommands.PartParityPollSink Sink = new TestCommands.PartParityPollSink();
            private readonly ModPartStateSets sets;
            private readonly List<ModPartModuleEntry> modules;
            private readonly Vessel ship;

            internal Watcher(Vessel ship, bool writeSeeds)
            {
                this.ship = ship;
                Part part = ship.rootPart;
                var tracking = new PartTrackingSets();
                ModPartModulePoll.SeedPart(part, tracking, LogTag);
                sets = ModPartStateSets.From(tracking);
                modules = ModPartModulePoll.Cache(ship, LogTag);
                InGameAssert.IsNotNull(modules, "the recorder watches the lab");
                if (writeSeeds)
                    Sink.Events.AddRange(PartStateSeeder.EmitSeedEvents(tracking,
                        new Dictionary<uint, string> { { part.persistentId, part.partInfo.name } },
                        Planetarium.GetUniversalTime(), LogTag, ship));
            }

            internal void Poll() => ModPartModulePoll.Poll(ship, modules, sets, Planetarium.GetUniversalTime(), Sink);
        }

        /// <summary>A recording that starts while the lab moves.</summary>
        private sealed class LateStart
        {
            internal string What;
            internal Watcher Watcher;
            internal ConfigNode Snapshot;
            internal double UT;
            internal Shot End;
        }

        /// <summary>One move: the call MEP_Module makes for it, the state it ends in, and what is recorded.</summary>
        private sealed class Move
        {
            internal string What, EndsIn;
            internal Action<PartModule> Start;
            internal PartEventType Event;
            internal float Value;
        }

        private static Move Platforms(string what, string endsIn, float speed, float from, string callback, PartEventType evt)
            => new Move { What = what, EndsIn = endsIn, Start = m => PlayClip(m, "Deploy", speed, from, callback), Event = evt };

        private static Move Arm(string what, string endsIn, float place, bool works)
            => new Move
            {
                What = what, EndsIn = endsIn, Event = PartEventType.ModulePoseSet, Value = place,
                Start = m => Method(m, "animateRobotArm").Invoke(m, new object[] { works }),
            };

        // A repair plays the jam's clip the other way. The mod then starts the arm again by itself, which is the next
        // move here, so the plain callbacks stand in for its two.
        private static Move Repair(string what, string endsIn, float place, string clip, float speed, float from, string callback)
            => new Move
            {
                What = what, EndsIn = endsIn, Event = PartEventType.ModulePoseSet, Value = place,
                Start = m => PlayClip(m, clip, speed, from, callback),
            };

        private static readonly Move[] Moves =
        {
            Platforms("platform out", "READY", 1f, 0f, "onAnimationDeployPlatformFinished", PartEventType.DeployableExtended),
            Arm("arm out", "RUNNING", MepLabArm.AtWork, true),
            Arm("arm jams on the way back", "ERROR_ON_STOP", MepLabArm.JammedBack, false),
            Repair("arm repaired", "RUNNING", MepLabArm.AtWork, "ErrorOnStop", 1f, 0f, "onAnimExpStartFinished"),
            Arm("arm back", "READY", MepLabArm.Rest, true),
            Arm("arm jams on the way out", "ERROR_ON_START", MepLabArm.JammedOut, false),
            Repair("arm repaired again", "READY", MepLabArm.Rest, "ErrorOnStart", -1f, 1f, "onAnimExpStopFinished"),
            Platforms("platform in", "NOT_READY", -1f, 1f, "onAnimationRetractPlatformFinished", PartEventType.DeployableRetracted),
        };

        private static MethodInfo Method(PartModule lab, string name)
        {
            MethodInfo method = lab.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            InGameAssert.IsNotNull(method, "the lab has no " + name);
            return method;
        }

        private static void PlayClip(PartModule lab, string clip, float speed, float from, string callback)
        {
            MethodInfo play = Method(lab, "playAnimation");
            Delegate done = Delegate.CreateDelegate(play.GetParameters()[3].ParameterType, lab, Method(lab, callback));
            play.Invoke(lab, new object[] { clip, speed, from, done });
        }

        private static PartModule LabOf(Part part)
            => part.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.moduleName == MepLabArm.ModuleName);

        private static List<Part> Labs()
        {
            List<Part> labs = PartLoader.LoadedPartsList.Select(ap => ap?.partPrefab)
                .Where(p => p?.Modules != null && LabOf(p) != null).ToList();
            if (labs.Count == 0) InGameAssert.Skip("Orbital Material Science is not installed");
            return labs;
        }

        private static ModPartModuleRow Row(ModPartStateFamily family)
        {
            InGameAssert.IsTrue(ModPartModuleTable.TryGetRow(MepLabArm.ModuleName, family, out ModPartModuleRow row),
                "no row for the lab's " + family);
            return row;
        }

        private static string StateOf(PartModule lab) => ModPartMember.ReadText(lab, Row(ModPartStateFamily.Deploy).stateField);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The lab has the state and the four clips Parsek reads, and its ghost gets the platform and the arm")]
        public void EveryNamedMemberAndClipExists()
        {
            ModPartModuleRow row = Row(ModPartStateFamily.Deploy);
            foreach (Part prefab in Labs())
            {
                string name = prefab.partInfo.name;
                string state = StateOf(LabOf(prefab));
                InGameAssert.IsTrue(row.Classify(state) == ModPartStateRead.Off, name + ": a new lab is folded, it says " + state);
                foreach (string clip in MepLabArm.Clips.Concat(new[] { row.clipName }))
                    InGameAssert.IsTrue(prefab.FindModelAnimators(clip).Length > 0, name + " has no clip " + clip);
                ModPartModuleGhostTests.WithGhost(
                    ModPartModuleGhostTests.Fixture(prefab, Planetarium.GetUniversalTime()), ghost =>
                    {
                        ModPartModuleGhostTests.ClipOf(ghost, name);
                        InGameAssert.AreEqual(1, ghost.synthesizedMotionInfos?.modPoses?.Count(p => p.armClips != null) ?? 0,
                            name + ": arms on the ghost");
                    });
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real lab folds out, sends its arm out and back, jams it on both ways and folds in: each move is recorded once, and the ghosts started in each of its five states stand like it at every stop, on the way and on the next pass of a loop; a recording started during each move ends like it too")]
        public IEnumerator ALabAndItsGhostsMoveAlike()
        {
            Part prefab = Labs()[0];
            string name = prefab.partInfo.name;
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;

            Vessel ship = null;
            var ghosts = new List<GhostCoOrbitalRig.LiveGhost>();
            try
            {
                uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                    name, "parsektest-lab", VesselType.Station, FlightGlobals.ActiveVessel, AlongTrackMeters);
                InGameAssert.IsTrue(pid != 0, name + " could not be spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, name, v => ship = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(ship, name + " never loaded");
                yield return new WaitForSeconds(2f);

                Part part = ship.rootPart;
                PartModule lab = LabOf(part);
                var watcher = new Watcher(ship, false);
                TestCommands.PartParityPollSink sink = watcher.Sink;
                var lateStarts = new List<LateStart>();
                LateStart late = null;

                var shots = new List<Shot>();
                var stops = new List<Stop>();
                Shot Look()
                {
                    watcher.Poll();
                    late?.Watcher.Poll();
                    var shot = new Shot { UT = Planetarium.GetUniversalTime(), Poses = FlexoTubeGhostTests.Seen(part.transform) };
                    shots.Add(shot);
                    return shot;
                }
                void StopNow() => stops.Add(new Stop
                {
                    State = StateOf(lab), Shot = Look(), Snapshot = FlexoTubeGhostTests.Snapshot(ship, StateOf(lab)),
                });

                StopNow();
                InGameAssert.AreEqual("NOT_READY", stops[0].State, "a new lab is folded");
                string saved = stops[0].Snapshot.GetNode("PART").GetNodes("MODULE")
                    .First(m => m.GetValue("name") == MepLabArm.ModuleName).GetValue(Row(ModPartStateFamily.Deploy).SavedStateKey);
                InGameAssert.AreEqual("NOT_READY", saved, "the state in the saved lab");
                foreach (Move move in Moves)
                {
                    int before = sink.Events.Count;
                    double startUT = Planetarium.GetUniversalTime();
                    move.Start(lab);
                    float deadline = Time.realtimeSinceStartup + StopTimeoutSeconds;
                    while (StateOf(lab) != move.EndsIn)
                    {
                        InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline, $"{move.What}: still {StateOf(lab)}, not {move.EndsIn}");
                        yield return null;
                        Look();
                        if (late != null || Planetarium.GetUniversalTime() - startUT < LateSeconds || StateOf(lab) == move.EndsIn) continue;
                        late = new LateStart
                        {
                            What = "started during " + move.What, UT = Planetarium.GetUniversalTime(),
                            Snapshot = FlexoTubeGhostTests.Snapshot(ship, move.What), Watcher = new Watcher(ship, true),
                        };
                        lateStarts.Add(late);
                    }
                    double endUT = Planetarium.GetUniversalTime();
                    for (float until = Time.time + StandSeconds; Time.time < until;)
                    {
                        yield return null;
                        Look();
                    }
                    StopNow();
                    if (late != null) late.End = stops[stops.Count - 1].Shot;
                    late = null;
                    List<PartEvent> written = sink.Events.Skip(before).ToList();
                    ParsekLog.Info(LogTag, string.Format(IC, "MepLab {0}: {1:F2} s, recorded {2}", move.What, endUT - startUT,
                        string.Join(", ", written.Select(e => string.Format(IC, "{0} {1:F0} at +{2:F2}s", e.eventType, e.value, e.ut - startUT)).ToArray())));
                    InGameAssert.IsTrue(written.Count == 1 && written[0].eventType == move.Event
                        && (move.Event != PartEventType.ModulePoseSet || written[0].value == move.Value),
                        move.What + ": it must be recorded once, as " + move.Event);
                    InGameAssert.IsTrue(written[0].ut - startUT < NearbySeconds, move.What + ": the event is dated at its start");
                }

                string wrong = string.Empty;
                var tried = new HashSet<string>();
                for (int from = 0; from < stops.Count; from++)
                    if (tried.Add(stops[from].State))
                        wrong += ComparePlayed(stops, from, shots, sink.Events, part.persistentId, ghosts);
                InGameAssert.AreEqual(5, tried.Count, "states a ghost was started in");
                InGameAssert.AreEqual(Moves.Length, lateStarts.Count, "recordings started during a move");
                foreach (LateStart start in lateStarts) wrong += CompareLate(start, part.persistentId, ghosts);
                InGameAssert.IsTrue(wrong.Length == 0, wrong);
            }
            finally
            {
                foreach (GhostCoOrbitalRig.LiveGhost ghost in ghosts) GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (ship != null && ship.state != Vessel.State.DEAD) ship.Die();
            }
        }

        /// <summary>Plays the recorded moves on a ghost of the lab as it stood at a stop, twice, as a loop does.</summary>
        private static string ComparePlayed(List<Stop> stops, int from, List<Shot> shots, List<PartEvent> events,
            uint partPid, List<GhostCoOrbitalRig.LiveGhost> ghosts)
        {
            string what = "started " + stops[from].State;
            double startUT = stops[from].Shot.UT;
            GhostCoOrbitalRig.LiveGhost ghost = Ghost(what, stops[from].Snapshot, events.FindAll(e => e.ut > startUT), startUT,
                stops[stops.Count - 1].Shot.UT, partPid, ghosts, out Transform part, out HashSet<string> moved);

            string wrong = PlayThrough(ghost, part, what, stops, from, shots, moved);
            GhostPlaybackLogic.ResetForLoopCycle(ghost.State, 1);
            GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
            return wrong + PlayThrough(ghost, part, what + " again", stops, from, shots, moved);
        }

        private static GhostCoOrbitalRig.LiveGhost Ghost(string what, ConfigNode snapshot, List<PartEvent> events, double startUT,
            double endUT, uint partPid, List<GhostCoOrbitalRig.LiveGhost> ghosts, out Transform part, out HashSet<string> moved)
        {
            InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(snapshot,
                "parsektest-lab-" + ghosts.Count.ToString(IC), "ParsekTest_MepLab", events,
                "parsektest-lab", partPid, startUT, out GhostCoOrbitalRig.LiveGhost ghost, out string fail), what + ": no ghost: " + fail);
            ghosts.Add(ghost);
            ghost.Recording.ExplicitEndUT = endUT + 10.0;
            part = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, partPid);
            InGameAssert.IsNotNull(part, what + ": the ghost has the lab");
            moved = new HashSet<string>();
            foreach (ModPoseGhostInfo pose in ghost.State.synthesizedMotionInfos?.modPoses ?? new List<ModPoseGhostInfo>())
                if (pose.armClips != null) moved.UnionWith(pose.armClips.SelectMany(c => c.transforms).Select(t => t.t.name));
            InGameAssert.IsTrue(moved.Count >= 6, what + ": the ghost moves only " + moved.Count.ToString(IC) + " pieces of the arm");
            moved.Add(Platform);
            return ghost;
        }

        /// <summary>A replay that starts while the lab moves plays the move from its beginning, so it is late, but it
        /// must end where the lab did.</summary>
        private static string CompareLate(LateStart late, uint partPid, List<GhostCoOrbitalRig.LiveGhost> ghosts)
        {
            GhostCoOrbitalRig.LiveGhost ghost = Ghost(late.What, late.Snapshot, late.Watcher.Sink.Events, late.UT, late.End.UT,
                partPid, ghosts, out Transform part, out HashSet<string> moved);
            // Past the end by more than the late start, so the whole clip fits.
            double endUT = late.End.UT + LateSeconds + 1.0;
            for (double ut = late.UT; ut < endUT; ut += 0.05) ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, ut);
            return AtRest(late.What, late.End, FlexoTubeGhostTests.Seen(part), moved);
        }

        private static string PlayThrough(GhostCoOrbitalRig.LiveGhost ghost, Transform part, string what,
            List<Stop> stops, int from, List<Shot> shots, HashSet<string> moved)
        {
            string wrong = string.Empty, onTheWay = null;
            float worstMeters = 0f, worstDegrees = 0f, way = 0f;
            int first = shots.IndexOf(stops[from].Shot), next = from, low = first;
            for (int i = first; i < shots.Count; i++)
            {
                ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, shots[i].UT);
                Dictionary<string, (Vector3 pos, Quaternion rot)> shown = FlexoTubeGhostTests.Seen(part);
                if (next < stops.Count && shots[i] == stops[next].Shot)
                {
                    wrong += AtRest(what + ", " + stops[next].State, shots[i], shown, moved);
                    next++;
                    continue;
                }
                while (shots[low].UT < shots[i].UT - NearbySeconds) low++;
                foreach (string name in moved)
                {
                    // On the way the ghost must be where the lab was within a few frames of this moment.
                    float meters = float.MaxValue, degrees = float.MaxValue;
                    for (int n = low; n < shots.Count && shots[n].UT <= shots[i].UT + NearbySeconds; n++)
                    {
                        (float m, float d) = Apart(shots[n], shown, name);
                        if (m / MovingMeters + d / MovingDegrees < meters / MovingMeters + degrees / MovingDegrees) (meters, degrees) = (m, d);
                    }
                    worstMeters = Mathf.Max(worstMeters, meters);
                    worstDegrees = Mathf.Max(worstDegrees, degrees);
                    if (onTheWay == null && (meters > MovingMeters || degrees > MovingDegrees))
                        onTheWay = string.Format(IC, "{0}: {1} is {2:F3} m and {3:F1} deg off the lab's way at +{4:F2}s. ",
                            what, name, meters, degrees, shots[i].UT - stops[next - 1].Shot.UT);
                }
                way = Mathf.Max(way, Quaternion.Angle(shown[Platform].rot, shots[first].Poses[Platform].rot));
            }
            ParsekLog.Info(LogTag, string.Format(IC, "MepLab {0}: shots={1} stops={2} worst on the way {3:F3} m {4:F2} deg, platform turned {5:F0} deg",
                what, shots.Count - first, next - from, worstMeters, worstDegrees, way));
            if (next != stops.Count) wrong += what + ": not every stop was compared. ";
            return wrong + onTheWay;
        }

        private static (float meters, float degrees) Apart(
            Shot real, Dictionary<string, (Vector3 pos, Quaternion rot)> shown, string name)
            => real.Poses.TryGetValue(name, out var there) && shown.TryGetValue(name, out var here)
                ? ((here.pos - there.pos).magnitude, Quaternion.Angle(here.rot, there.rot))
                : (float.MaxValue, float.MaxValue);

        /// <summary>Empty when every piece stands where it should, else how many do not and the first.</summary>
        private static string AtRest(string what, Shot real, Dictionary<string, (Vector3 pos, Quaternion rot)> shown, HashSet<string> moved)
        {
            float worstMeters = 0f, worstDegrees = 0f;
            var misses = new List<string>();
            foreach (string name in moved)
            {
                (float meters, float degrees) = Apart(real, shown, name);
                worstMeters = Mathf.Max(worstMeters, meters);
                worstDegrees = Mathf.Max(worstDegrees, degrees);
                if (meters > RestMeters || degrees > RestDegrees)
                    misses.Add(string.Format(IC, "{0} off {1:F3} m {2:F1} deg", name, meters, degrees));
            }
            ParsekLog.Info(LogTag, string.Format(IC, "MepLab {0}: pieces={1} worst {2:F3} m {3:F2} deg, misses={4} {5}",
                what, moved.Count, worstMeters, worstDegrees, misses.Count, string.Join("; ", misses.ToArray())));
            return misses.Count == 0 ? string.Empty
                : string.Format(IC, "{0}: {1} of {2} wrong, first {3}. ", what, misses.Count, moved.Count, misses[0]);
        }
    }
}
