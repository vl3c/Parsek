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
    /// Feline Utility Rovers' own modules on ghosts (todo FELINE-ROVER-PARTS), each compared with the real
    /// part: covers, mounts, lamp looks and tank labels, the lamps, the docking port's height and the rotors. Every
    /// cell skips when the mod is not installed.
    /// </summary>
    public class FelineRoverGhostTests
    {
        private const string Category = "FelineRoverParts";
        private const string Height = ModPartModuleTable.KerbetrotterDockingHeight;
        private const string Contents = ModPartModuleTable.KerbetrotterResourceSwitch;
        private const string Rotor = ModPartModuleTable.KerbetrotterRotor;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Each module that shows or hides objects, with the config field that lists them.</summary>
        private static readonly Dictionary<string, string> ListFields = new Dictionary<string, string>
        {
            { ModPartModuleTable.KerbetrotterMeshToggle, "transformNames" },
            { ModPartModuleTable.KerbetrotterMeshSwitch, "transforms" },
            { ModPartModuleTable.KerbetrotterMultiLight, "transforms" },
            { GhostMeshSwitches.KerbetrotterMeshHide, "transformNames" },
            { GhostMeshSwitches.KerbetrotterEditorMesh, "transformNames" },
        };

        internal static List<Part> PartsWith(params string[] modules)
        {
            List<Part> found = PartLoader.LoadedPartsList
                .Select(ap => ap?.partPrefab)
                .Where(p => p?.Modules != null && p.partInfo?.partConfig != null
                    && ModPartModulePoll.ModuleNames(p).Intersect(modules).Any())
                .ToList();
            if (found.Count == 0) InGameAssert.Skip("no loaded part carries " + string.Join(" / ", modules));
            return found;
        }

        // ------------------------------------------------------------- what is drawn

        internal static List<Transform> Named(Transform root, string name)
            => root.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToList();

        internal static bool ActiveUpTo(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        internal static int DrawnUnder(Transform root, string name)
            => Named(root, name).SelectMany(t => t.GetComponentsInChildren<MeshRenderer>(true)).Distinct()
                .Count(r => r.enabled && ActiveUpTo(r.transform, root));

        private static IEnumerable<string> NamesOf(Part part)
            => part.Modules.Cast<PartModule>()
                .Where(m => m != null && ListFields.ContainsKey(m.moduleName))
                .SelectMany(m => ModPartMember.ReadText(m, ListFields[m.moduleName]).Split(','))
                .Select(n => n.Trim()).Where(n => n.Length > 0).Distinct();

        /// <summary>What of the ghost differs from the real part in its switched objects and labels.</summary>
        private static string Difference(Part real, GhostPlaybackState state, uint pid)
        {
            Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            if (ghost == null) return "no part on the ghost";
            foreach (string name in NamesOf(real))
            {
                int onReal = DrawnUnder(real.transform, name), onGhost = DrawnUnder(ghost, name);
                if (onReal != onGhost) return $"'{name}' draws {onGhost} meshes, the real part {onReal}";
            }
            foreach (PartModule contents in real.Modules)
            {
                if (contents == null || contents.moduleName != Contents) continue;
                foreach (ModPoseLabelRule rule in ModPartPoses.LabelRules(
                    real.partInfo.partConfig, ModPartMember.ReadText(contents, "setupGroup")))
                    foreach (string name in rule.names)
                    {
                        Vector2[] wanted = Offsets(real.transform, name, rule.property), shown = Offsets(ghost, name, rule.property);
                        if (wanted.Length != shown.Length || wanted.Zip(shown, (a, b) => (a - b).magnitude > 1e-4f).Any(far => far))
                            return $"label '{name}' stands at {string.Join(" ", shown.Select(o => o.ToString("F4")).ToArray())}, " +
                                $"the real one at {string.Join(" ", wanted.Select(o => o.ToString("F4")).ToArray())}";
                    }
            }
            return null;
        }

        private static Vector2[] Offsets(Transform root, string name, string property)
            => Named(root, name).Select(t => t.GetComponent<Renderer>())
                .Where(r => r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty(property))
                .Select(r => r.sharedMaterial.GetTextureOffset(property)).ToArray();

        // ------------------------------------------------------------- the real part

        /// <summary>
        /// Spawns each part beside the ship, hands it to the check and takes it away again.
        /// <paramref name="asSaved"/> writes the part's modules into the spawned node, as every launched
        /// or loaded ship has them. Without them stock calls no module's OnLoad, and a module that finds
        /// its objects there never answers its own button (Wild Blue's WBIMeshHelper and WBIMeshToggle).
        /// </summary>
        internal static IEnumerator OnEveryRealPart(
            List<Part> prefabs, Func<Part, Part, IEnumerator> check, bool asSaved = false)
        {
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            foreach (Part prefab in prefabs)
            {
                string what = prefab.partInfo.name;
                Vessel real = null;
                try
                {
                    uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                        what, "parsektest-rover-" + what, VesselType.Rover, FlightGlobals.ActiveVessel, 60.0,
                        asSaved ? node => AddSavedModules(prefab.partInfo, node) : (Action<ConfigNode>)null);
                    InGameAssert.IsTrue(pid != 0, what + " could not be spawned");
                    IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, what, v => real = v);
                    while (live.MoveNext()) yield return live.Current;
                    InGameAssert.IsTrue(real != null, what + " never loaded");
                    IEnumerator run = check(prefab, real.rootPart);
                    while (run.MoveNext()) yield return run.Current;
                }
                finally
                {
                    if (real != null && real.state != Vessel.State.DEAD) real.Die();
                }
                yield return null;
            }
        }

        private static void AddSavedModules(AvailablePart info, ConfigNode partNode)
        {
            foreach (ConfigNode module in GhostCoOrbitalRig.AuthorPartNode(info, 0, 0, Vector3.zero, null, null, null).GetNodes("MODULE"))
                partNode.AddNode(module);
        }

        internal static IEnumerator Seconds(float seconds)
        {
            for (float end = Time.time + seconds; Time.time < end;) yield return null;
        }

        internal static Recording RecordingOf(Part prefab, Part real, double t0)
        {
            ConfigNode snapshot = FlightRecorder.TryBackupSnapshot(real.vessel);
            InGameAssert.IsNotNull(snapshot, prefab.partInfo.name + ": no snapshot");
            Recording rec = Fixture(prefab, t0);
            rec.GhostVisualSnapshot = snapshot.CreateCopy();
            rec.VesselSnapshot = snapshot.CreateCopy();
            rec.VesselPersistentId = real.persistentId;
            return rec;
        }

        internal static void AddPoseEvent(Recording rec, Part real, double ut, int ordinal, float target)
            => rec.PartEvents.Add(new PartEvent
            {
                ut = ut, partPersistentId = real.persistentId, partName = real.partInfo.name,
                eventType = PartEventType.ModulePoseSet, moduleIndex = ordinal, value = target,
            });

        internal static void SetField(PartModule module, string name, object value)
        {
            FieldInfo field = module.GetType().GetField(name, Any);
            InGameAssert.IsNotNull(field, module.moduleName + " has no " + name);
            field.SetValue(module, value);
        }

        /// <summary>What an engineer's click does, past the check that one stands beside the part.</summary>
        private static void Change(PartModule module)
        {
            switch (module.moduleName)
            {
                case ModPartModuleTable.KerbetrotterMeshToggle:
                    SetField(module, "transformsVisible", ModPartMember.ReadText(module, "transformsVisible") != "True");
                    MethodInfo update = module.GetType().GetMethod("updateMeshes", Any);
                    InGameAssert.IsNotNull(update, "the cover module has no updateMeshes");
                    update.Invoke(module, null);
                    break;
                case ModPartModuleTable.KerbetrotterMeshSwitch:
                case ModPartModuleTable.KerbetrotterMultiLight:
                    int groups = ModPartMember.ReadText(module, "transforms").Split(',').Length;
                    ModPartMember.TryReadFloat(module, "numModel", out float chosen);
                    SetField(module, "numModel", ((int)chosen + 1) % groups);
                    break;
                case Contents:
                    MethodInfo choose = module.GetType().GetMethod(
                        "updateSetup", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(int) }, null);
                    InGameAssert.IsNotNull(choose, "the contents module has no updateSetup");
                    ConfigNode[] setups = GameDatabase.Instance.GetConfigNodes(ModPartMember.ReadText(module, "resourceConfiguration"));
                    if (setups.Length > 1) choose.Invoke(module, new object[] { 1 });
                    break;
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every rover part with a cover, mount, lamp look or label: a ghost of the new part and one of the changed part draw what the real one draws, and the recorded changes turn the first into the second")]
        public IEnumerator EverySwitchedPartLooksLikeTheRealOne()
        {
            var wrong = new List<string>();
            int events = 0, parts = 0;
            string[] modules = ListFields.Keys.Concat(new[] { Contents }).ToArray();
            IEnumerator run = OnEveryRealPart(PartsWith(modules), (prefab, real) => CompareSwitches(prefab, real, wrong, n =>
            {
                parts++;
                events += n;
            }));
            while (run.MoveNext()) yield return run.Current;
            ParsekLog.Info("TestRunner", $"{Category} switches: parts={parts} events={events} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} switches wrong: {line}");
            InGameAssert.IsTrue(events > 0, "no part recorded a change");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static IEnumerator CompareSwitches(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            void Check(string when, Recording rec, double ut) => WithGhost(rec, state =>
            {
                Play(rec, state, ut);
                string problem = Difference(real, state, real.persistentId);
                if (problem != null) wrong.Add($"{what} {when}: {problem}");
            });
            // The switches work in their Update.
            for (int i = 0; i < 3; i++) yield return null;
            double t0 = Planetarium.GetUniversalTime();
            Recording first = RecordingOf(prefab, real, t0);
            Check("as built", first, t0 + 1.0);

            List<KeyValuePair<PartModule, ModPartPoseEntry>> poses = RecordedPoses(real);
            Dictionary<int, float?> before = poses.ToDictionary(p => p.Value.ordinal, Target);
            foreach (PartModule module in real.Modules.Cast<PartModule>().ToList()) if (module != null) Change(module);
            for (int i = 0; i < 3; i++) yield return null;

            int changes = 0;
            foreach (KeyValuePair<PartModule, ModPartPoseEntry> pose in poses)
            {
                float? now = Target(pose);
                if (now == null || now == before[pose.Value.ordinal]) continue;
                AddPoseEvent(first, real, t0 + 100.0, pose.Value.ordinal, now.Value);
                changes++;
            }
            Check("changed", RecordingOf(prefab, real, t0), t0 + 1.0);
            Check("changed in flight", first, t0 + 101.0);
            done(changes);
        }

        /// <summary>The recorder's poses of a part, each with its module.</summary>
        internal static List<KeyValuePair<PartModule, ModPartPoseEntry>> RecordedPoses(Part real)
            => (ModPartModulePoll.Cache(real.vessel, "TestRunner") ?? new List<ModPartModuleEntry>())
                .Where(e => e.poses != null)
                .SelectMany(e => e.poses.Select(p => new KeyValuePair<PartModule, ModPartPoseEntry>(e.module, p))).ToList();

        internal static float? Target(KeyValuePair<PartModule, ModPartPoseEntry> pose)
            => ModPartPoses.Read(pose.Value, pose.Key);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every field the rover rows name is on its module, so none is dropped in silence")]
        public void EveryFieldOfARowIsOnItsModule()
        {
            string[] names =
            {
                ModPartModuleTable.KerbetrotterMeshToggle, ModPartModuleTable.KerbetrotterMeshSwitch,
                ModPartModuleTable.KerbetrotterMultiLight, Contents, Height,
            };
            OnEveryPart("fields", names.Concat(new[] { Rotor }).ToArray(), prefab =>
            {
                foreach (PartModule module in prefab.Modules)
                {
                    if (module == null) continue;
                    string[] fields = module.moduleName == Rotor
                        ? new[] { "transformName", "maxRotationSpeed", "minRotationSpeed", "speedChangeRate" }
                        : !names.Contains(module.moduleName) ? new string[0]
                        : typeof(ModPoseRow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                            .Where(f => f.FieldType == typeof(string))
                            .Select(f => (string)f.GetValue(ModPartModuleTable.RowsOf(module.moduleName)[0].poses[0])).ToArray();
                    foreach (string field in fields)
                        if (field != null && ModPartMember.Resolve(module, field) == null) return $"{module.moduleName} has no {field}";
                }
                return null;
            }, Category);
        }

        // ------------------------------------------------------------- the docking port's height

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The bay docking port stands on the ghost where the real one stands: folded, out at its saved height, sent to another height in flight, and folded and taken out again")]
        public IEnumerator TheDockingPortStandsAtItsHeight()
        {
            IEnumerator run = OnEveryRealPart(PartsWith(Height), CompareHeight);
            while (run.MoveNext()) yield return run.Current;
        }

        private static IEnumerator CompareHeight(Part prefab, Part real)
        {
            const float high = 0.8f, low = 0.35f;
            PartModule height = real.Modules.Cast<PartModule>().First(m => m.moduleName == Height);
            var deploy = real.FindModuleImplementing<ModuleAnimateGeneric>();
            SetField(height, "dockPosition", high);
            IEnumerator wait = Seconds(1f);
            while (wait.MoveNext()) yield return wait.Current;
            double t0 = Planetarium.GetUniversalTime();
            Recording folded = RecordingOf(prefab, real, t0);
            SameHeight(prefab, real, folded, t0 + 1.0, "folded");

            deploy.Toggle();
            wait = Seconds(5f);
            while (wait.MoveNext()) yield return wait.Current;
            Recording open = RecordingOf(prefab, real, t0);
            SameHeight(prefab, real, open, t0 + 1.0, "out");
            void Deploy(Recording rec, double ut, PartEventType type) => rec.PartEvents.Add(new PartEvent
            {
                ut = ut, partPersistentId = real.persistentId, partName = real.partInfo.name, eventType = type,
            });
            Deploy(folded, t0 + 100.0, PartEventType.DeployableExtended);
            SameHeight(prefab, real, folded, t0 + 110.0, "taken out in flight");

            SetField(height, "dockPosition", low);
            wait = Seconds(3f);
            while (wait.MoveNext()) yield return wait.Current;
            AddPoseEvent(open, real, t0 + 100.0,
                RecordedPoses(real).Single(p => p.Value.row.kind == ModPoseKind.Clip).Value.ordinal, low);
            SameHeight(prefab, real, open, t0 + 110.0, "lowered in flight");

            foreach (PartEventType type in new[] { PartEventType.DeployableRetracted, PartEventType.DeployableExtended })
            {
                deploy.Toggle();
                wait = Seconds(5f);
                while (wait.MoveNext()) yield return wait.Current;
                Deploy(open, t0 + (type == PartEventType.DeployableRetracted ? 200.0 : 300.0), type);
            }
            SameHeight(prefab, real, open, t0 + 310.0, "taken out again");
        }

        private static void SameHeight(Part prefab, Part real, Recording rec, double ut, string when)
            => WithGhost(rec, state =>
            {
                string what = $"{prefab.partInfo.name} {when}";
                ModPoseGhostInfo port = state.synthesizedMotionInfos?.modPoses?.Find(p => p.heldClip != null);
                InGameAssert.IsNotNull(port, what + ": the ghost has no height");
                Play(rec, state, rec.ExplicitStartUT);
                if (ut > rec.ExplicitStartUT + 100.0) Play(rec, state, rec.ExplicitStartUT + 100.0);
                Play(rec, state, ut);
                float worst = 0f;
                foreach (ModClipTransform moved in port.heldClip.transforms)
                {
                    List<Transform> same = Named(real.transform, moved.t.name);
                    InGameAssert.IsTrue(same.Count > 0, $"{what}: the real port has no '{moved.t.name}'");
                    float far = same.Min(t => (t.localPosition - moved.t.localPosition).magnitude);
                    worst = Math.Max(worst, far);
                    // The module stops its clip a frame late, up to 0.05 m past the height on a slow frame.
                    InGameAssert.IsTrue(far < 0.06f, string.Format(IC, "{0}: '{1}' stands at {2}, on the real port at {3}",
                        what, moved.t.name, moved.t.localPosition.ToString("F3"), same[0].localPosition.ToString("F3")));
                }
                ParsekLog.Info("TestRunner", string.Format(IC, "{0} height: {1} transforms={2} worst={3:F4} m",
                    Category, what, port.heldClip.transforms.Count, worst));
            });

        // ------------------------------------------------------------- the trailer hitch

        private static JointTurnGhostTests.Link On(string part, string own, string parent, float aside = 0f)
            => new JointTurnGhostTests.Link { part = part, ownNode = own, parentNode = parent, aside = aside };

        private const string Hitch = "Lynx.Hitch.Active";
        private const string Bellows = "Lynx.BellowedJoint";

        // A hitch hangs on the rover by either of its ends; the last rig is a rover with two trailers.
        private static readonly Dictionary<string, JointTurnGhostTests.Link[]> HitchRigs =
            new Dictionary<string, JointTurnGhostTests.Link[]>
            {
                { "hitch-top", new[] { On(JointTurnGhostTests.CorePart, null, null), On(Hitch, "top", "top"),
                    On(JointTurnGhostTests.FarPart, "bottom", "bottom", 0.8f) } },
                { "hitch-bottom", new[] { On(JointTurnGhostTests.CorePart, null, null), On(Hitch, "bottom", "top"),
                    On(JointTurnGhostTests.FarPart, "bottom", "top", 0.8f) } },
                { "two-trailers", new[] { On(JointTurnGhostTests.CorePart, null, null), On(Bellows, "front", "top"),
                    On("fuelTankSmallFlat", "bottom", "back"), On(Hitch, "top", "top"),
                    On(JointTurnGhostTests.FarPart, "bottom", "bottom", 0.8f) } },
            };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real hitch and bellowed joint are bent on all three axes: the trailer, the hitch's own meshes and the bellows of the ghost stand like the real ones before, on the way, bent, on a loop's next pass and in a ghost built bent")]
        public IEnumerator AHitchBendsWithItsTrailer()
        {
            if (PartLoader.getPartInfoByName(Hitch) == null || PartLoader.getPartInfoByName(Bellows) == null)
                InGameAssert.Skip("no trailer hitch is installed");
            foreach (KeyValuePair<string, JointTurnGhostTests.Link[]> rig in HitchRigs)
            {
                Vessel ship = null;
                try
                {
                    IEnumerator run = JointTurnGhostTests.Spawn(rig.Value, rig.Key, v => ship = v);
                    while (run.MoveNext()) yield return run.Current;
                    run = BendAndCompare(ship, rig.Key);
                    while (run.MoveNext()) yield return run.Current;
                }
                finally
                {
                    if (ship != null && ship.state != Vessel.State.DEAD) ship.Die();
                }
                yield return null;
            }
        }

        private static IEnumerator BendAndCompare(Vessel ship, string what)
        {
            const float spring = 10f, rampSeconds = 4f;
            // Degrees about the hitch's own axes, within the limits of both parts.
            var wanted = new Vector3(12f, -6f, 15f);
            List<Part> parts = ship.parts.ToList();
            List<PartModule> hitches = parts.SelectMany(p => p.Modules.Cast<PartModule>())
                .Where(m => m.moduleName == HitchBend.ModuleName).ToList();
            foreach (PartModule hitch in hitches)
            {
                SetField(hitch, "jointSpringValue", spring);
                MethodInfo unlock = hitch.GetType().GetMethod("SetJointLock", new[] { typeof(bool) });
                InGameAssert.IsNotNull(unlock, "the hitch module has no SetJointLock");
                unlock.Invoke(hitch, new object[] { false });
            }
            IEnumerator wait = Seconds(1f);
            while (wait.MoveNext()) yield return wait.Current;

            ConfigNode before = FlightRecorder.TryBackupSnapshot(ship);
            InGameAssert.IsNotNull(before, what + ": no snapshot");
            double startUT = Planetarium.GetUniversalTime(), midUT = double.NaN, ut = startUT;
            Dictionary<string, JointTurnGhostTests.Pose> startPoses = JointTurnGhostTests.LivePoses(ship, parts), midPoses = null;
            var poll = new JointTurnGhostTests.Poller(ship);
            // The hitch and its parent are pushed against each other, so the ship itself does not spin up;
            // the spring holds the hitch where the push is as strong as it is.
            while (ut < startUT + rampSeconds + 2.5)
            {
                yield return new WaitForFixedUpdate();
                float share = Mathf.SmoothStep(0f, 1f, (float)(ut - startUT) / rampSeconds);
                foreach (PartModule hitch in hitches)
                {
                    Vector3 push = hitch.part.transform.rotation * (wanted * (Mathf.Deg2Rad * spring * share));
                    hitch.part.Rigidbody.AddTorque(push);
                    hitch.part.parent.Rigidbody.AddTorque(-push);
                }
                poll.Read();
                ut = Planetarium.GetUniversalTime();
                if (midPoses != null || ut < startUT + rampSeconds * 0.5) continue;
                midPoses = JointTurnGhostTests.LivePoses(ship, parts);
                midUT = ut;
            }
            Dictionary<string, JointTurnGhostTests.Pose> endPoses = JointTurnGhostTests.LivePoses(ship, parts);
            List<PartEvent> events = poll.Sink.Events;
            for (int h = 0; h < hitches.Count; h++)
            {
                Part part = hitches[h].part;
                float bent = Quaternion.Angle(startPoses[JointTurnGhostTests.Key(part, null)].rotation,
                    endPoses[JointTurnGhostTests.Key(part, null)].rotation);
                int recorded = events.Count(e => e.partPersistentId == part.persistentId);
                ParsekLog.Info("TestRunner", string.Format(IC, "{0} hitch {1}: '{2}' bent {3:F1} deg, events={4}",
                    Category, what, part.partInfo.name, bent, recorded));
                InGameAssert.IsTrue(bent > 6f, string.Format(IC, "{0}: the hitch bent only {1:F1} degrees", what, bent));
                InGameAssert.IsTrue(recorded >= 6 && recorded <= 60, what + ": the bend took " + recorded + " events");
            }
            JointTurnGhostTests.CompareGhosts(
                ship, parts, before, events, startUT, startPoses, midUT, midPoses, ut, endPoses, what);

            // The same bend run backwards, from the ship saved while bent.
            ConfigNode bentShip = FlightRecorder.TryBackupSnapshot(ship);
            InGameAssert.IsNotNull(bentShip, what + ": no snapshot of the bent ship");
            JointTurnGhostTests.CompareGhosts(ship, parts, bentShip, Backwards(events, startUT + ut), startUT, endPoses,
                startUT + ut - midUT, midPoses, ut, startPoses, what + " backwards", asItStandsNow: false);
        }

        /// <summary>The events in the opposite order: one at t comes at <paramref name="sum"/> - t.</summary>
        private static List<PartEvent> Backwards(List<PartEvent> events, double sum)
        {
            var turned = new List<PartEvent>();
            for (int i = events.Count - 1; i >= 0; i--)
            {
                PartEvent e = events[i];
                e.ut = sum - e.ut;
                if (e.eventType == PartEventType.RoboticMotionStarted) e.eventType = PartEventType.RoboticMotionStopped;
                else if (e.eventType == PartEventType.RoboticMotionStopped) e.eventType = PartEventType.RoboticMotionStarted;
                turned.Add(e);
            }
            return turned;
        }

        // ------------------------------------------------------------- lamps

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every lamp of a rover part is lit by its own switch alone: the ghost casts the light the real part casts, from its start and from the recorded switch, and only the lamp's own surfaces glow")]
        public IEnumerator EveryLampHasItsOwnSwitch()
        {
            var wrong = new List<string>();
            int lamps = 0, lights = 0;
            IEnumerator run = OnEveryRealPart(
                PartsWith(ModPartModuleTable.KerbetrotterLight, ModPartModuleTable.KerbetrotterMultiLight),
                (prefab, real) => CompareLamps(prefab, real, wrong, lit =>
                {
                    lamps++;
                    lights += lit;
                }));
            while (run.MoveNext()) yield return run.Current;
            ParsekLog.Info("TestRunner", $"{Category} lamps: lamps={lamps} lights={lights} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} lamps wrong: {line}");
            InGameAssert.IsTrue(lights > 0, "no real lamp cast a light");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static IEnumerator CompareLamps(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            List<int> changers = Enumerable.Range(0, real.Modules.Count).Where(m => real.Modules[m] is ModuleColorChanger).ToList();
            List<ConfigNode> configs = GhostVisualBuilder.CollectColorChangerModuleNodes(prefab.partInfo.partConfig);
            InGameAssert.AreEqual(configs.Count, changers.Count, what + ": the colour changers of the config and the part");
            List<int> numbered = ModPartModulePoll.LampNumbers(real) ?? new List<int>();
            int stock = ModPartLamps.StockLampIndex(real);
            IEnumerator wait = Seconds(0.5f);
            while (wait.MoveNext()) yield return wait.Current;
            double t0 = Planetarium.GetUniversalTime();
            Recording dark = RecordingOf(prefab, real, t0);
            for (int c = 0; c < changers.Count; c++)
            {
                int number = changers[c] == stock ? 0 : ModPartLamps.Number(changers[c]);
                if (number > 0 && !numbered.Contains(number))
                {
                    wrong.Add($"{what} lamp {number}: not recorded");
                    continue;
                }
                var changer = (ModuleColorChanger)real.Modules[changers[c]];
                changer.ToggleEvent();
                // The real lamp takes 1.25 s to its full light.
                wait = Seconds(2f);
                while (wait.MoveNext()) yield return wait.Current;
                List<string> lit = LitLights(real.transform);
                ParsekLog.Info("TestRunner", $"{Category} lamp {what} {number}: lights [{string.Join("; ", lit.ToArray())}] " +
                    $"real glow [{RealGlows(real)}]");
                int index = c;
                void Check(string when, Recording rec, double ut) => WithGhost(rec, state =>
                {
                    Play(rec, state, ut);
                    string problem = LampDifference(lit, configs, index, state, real.persistentId);
                    if (problem != null) wrong.Add($"{what} lamp {number} {when}: {problem}");
                });
                Check("lit at the start", RecordingOf(prefab, real, t0), t0 + 1.0);
                dark.PartEvents.Clear();
                dark.PartEvents.Add(new PartEvent
                {
                    ut = t0 + 100.0, partPersistentId = real.persistentId, partName = what,
                    eventType = PartEventType.LightOn, moduleIndex = number,
                });
                Check("lit in flight", dark, t0 + 110.0);
                done(lit.Count);
                changer.ToggleEvent();
                wait = Seconds(2f);
                while (wait.MoveNext()) yield return wait.Current;
            }
        }

        /// <summary>The Unity lights that shine under a part, by name and strength.</summary>
        internal static List<string> LitLights(Transform root)
            => root.GetComponentsInChildren<Light>(false).Where(l => l.enabled && l.intensity > 0.001f)
                .Select(l => string.Format(IC, "{0} {1} {2:F2} {3:F1}", l.name, l.type, l.intensity, l.range))
                .OrderBy(l => l, StringComparer.Ordinal).ToList();

        /// <summary>The surfaces of the real part that glow now. Logged, not judged: stock's part highlight
        /// writes a lamp's colour onto the part's other surfaces too.</summary>
        internal static string RealGlows(Part real)
        {
            var block = new MaterialPropertyBlock();
            return string.Join("; ", real.GetComponentsInChildren<MeshRenderer>(false).Where(r =>
            {
                r.GetPropertyBlock(block);
                return r.sharedMaterial != null && r.sharedMaterial.HasProperty("_EmissiveColor")
                    && block.GetColor("_EmissiveColor").maxColorComponent > 0.01f;
            }).Select(r => r.name).Distinct().ToArray());
        }

        private static string LampDifference(
            List<string> lit, List<ConfigNode> configs, int lamp, GhostPlaybackState state, uint pid)
        {
            Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            if (ghost == null) return "no part on the ghost";
            List<string> shown = LitLights(ghost);
            if (!shown.SequenceEqual(lit))
                return $"lights [{string.Join("; ", shown.ToArray())}], the real part [{string.Join("; ", lit.ToArray())}]";
            List<ColorChangerRendererFilter> filters = configs.ConvertAll(GhostVisualBuilder.ParseColorChangerRendererFilter);
            var surfaces = new int[configs.Count];
            foreach (MeshRenderer r in ghost.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material material = r.sharedMaterial;
                if (material == null) continue;
                // Where two lamps write one surface, the module that comes last is the one seen.
                int c = filters.FindLastIndex(f => GhostVisualBuilder.ColorChangerKeepsRenderer(f, r.name, new[] { material.name }));
                string property = c < 0 ? null : configs[c].GetValue("shaderProperty");
                if (c < 0 || !material.HasProperty(property)) continue;
                surfaces[c]++;
                Color wanted = GhostVisualBuilder.EvaluateColorChangerColor(configs[c], c == lamp ? 1f : 0f);
                Color glow = material.GetColor(property);
                if (Mathf.Abs(glow.r - wanted.r) + Mathf.Abs(glow.g - wanted.g) + Mathf.Abs(glow.b - wanted.b) > 0.01f)
                    return $"'{r.name}' of colour changer {c} glows {glow}, not {wanted}";
            }
            if (surfaces.Contains(0)) return $"colour changer {Array.IndexOf(surfaces, 0)} has no surface on the ghost";
            return null;
        }

        // ------------------------------------------------------------- rotors

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real hover engine's rotor module has no speed curve in flight, which is why the ghost's speed goes straight with the power")]
        public IEnumerator ARealRotorHasNoSpeedCurve()
        {
            IEnumerator run = OnEveryRealPart(PartsWith(Rotor), (prefab, real) =>
            {
                PartModule rotor = real.Modules.Cast<PartModule>().First(m => m.moduleName == Rotor);
                FieldInfo curve = rotor.GetType().GetField("speedCurve", Any), axis = rotor.GetType().GetField("rotationAxis", Any);
                InGameAssert.IsTrue(curve != null && axis != null, prefab.partInfo.name + ": the module changed");
                InGameAssert.IsTrue(curve.GetValue(rotor) == null, prefab.partInfo.name + ": the real rotor follows its curve");
                InGameAssert.AreEqual("FORWARD", axis.GetValue(rotor).ToString(), prefab.partInfo.name + ": the axis");
                return Seconds(0f);
            });
            while (run.MoveNext()) yield return run.Current;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every rotor and boat propeller turns at its engine's power and stands still with the engine off")]
        public void EveryRotorTurnsWithItsEngine()
            => OnEveryPart("rotors", new[] { Rotor }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                PartModule module = prefab.Modules.Cast<PartModule>().First(m => m.moduleName == Rotor);
                ModPartMember.TryReadFloat(module, "maxRotationSpeed", out float most);
                ModPartMember.TryReadFloat(module, "minRotationSpeed", out float least);
                string name = ModPartMember.ReadText(module, "transformName");
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.EngineIgnited, 1f);
                AddEvent(rec, t0 + 200.0, PartEventType.EngineThrottle, 0.5f);
                AddEvent(rec, t0 + 300.0, PartEventType.EngineShutdown);
                string problem = null;
                WithGhost(rec, state =>
                {
                    List<Transform> rotors = Named(state.ghost.transform, name);
                    if (rotors.Count == 0) problem = $"no '{name}' on the ghost";
                    void Turns(double after, double revolutionsPerSecond)
                    {
                        const double step = 0.0005;
                        Play(rec, state, t0 + after);
                        List<Quaternion> from = rotors.ConvertAll(r => r.localRotation);
                        Play(rec, state, t0 + after + step);
                        double wanted = revolutionsPerSecond * 360.0 * step;
                        for (int i = 0; i < rotors.Count; i++)
                        {
                            float turned = Quaternion.Angle(from[i], rotors[i].localRotation);
                            if (Math.Abs(turned - wanted) > 0.1 + wanted * 0.05)
                                problem = problem ?? string.Format(IC, "rotor {0} at +{1:F0} s turns {2:F2} degrees, not {3:F2}",
                                    i, after, turned, wanted);
                        }
                    }
                    Turns(50.0, 0.0);
                    Turns(150.0, most);
                    Turns(250.0, least + (most - least) * 0.5);
                    Turns(350.0, 0.0);
                });
                return problem;
            }, Category);
    }
}
