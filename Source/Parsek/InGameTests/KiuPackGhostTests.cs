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
    /// The KIU Pack's launch tower and recovery ship beside their ghosts (todo KIU-PACK-SUPPORT). Both
    /// parts pose themselves by code, so the pack's own module on a real ship is the yardstick: every
    /// drawn mesh of the ghost must stand where the module puts it. The part parity sweep can show
    /// neither: it has no ground for a tower and hangs no booster in a net.
    /// </summary>
    public class KiuPackGhostTests
    {
        private const string Category = "KiuPack";
        private const string LogTag = "TestRunner";
        private const string TowerPart = "KCLV.CZ-10B.Launch.Erector";
        private const string HookPart = "KCLV.CZ-10B.Recovery.Hook";
        private const string CorePart = "probeCoreOcto2.v2";
        private const string BoosterPart = "Rockomax32.BW";
        private const int TowerSegments = 15;
        private const int NetSegments = 4;
        /// <summary>Loaded and still on rails: a tower off rails would hold on to the ground of an orbit.</summary>
        private const double TowerMeters = 900.0;
        private const double NetMeters = 150.0;
        private const float TowerTolerance = 0.02f;
        /// <summary>The joints of a real ship give a little, and the pack finds a hook's angle to 0.2 degrees.</summary>
        private const float NetTolerance = 0.08f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ----- drawn meshes -----

        /// <summary>One drawn mesh: three corners of its bounds, seen from the part under test.</summary>
        private struct Drawn
        {
            public string mesh;
            /// <summary>Its part and object, for the reader: most meshes of the pack have no name.</summary>
            public string label;
            public Vector3 a, b, c;
        }

        private static void AddDrawn(List<Drawn> into, Transform seenFrom, MeshRenderer renderer, string part)
        {
            Mesh mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return;
            Bounds bounds = mesh.bounds;
            Matrix4x4 to = seenFrom.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            into.Add(new Drawn
            {
                mesh = mesh.name, label = part + "/" + renderer.name,
                a = to.MultiplyPoint3x4(bounds.min), b = to.MultiplyPoint3x4(bounds.max),
                c = to.MultiplyPoint3x4(new Vector3(bounds.min.x, bounds.max.y, bounds.max.z)),
            });
        }

        private static List<Drawn> DrawnBy(IEnumerable<Part> parts, Transform seenFrom)
        {
            var drawn = new List<Drawn>();
            foreach (Part part in parts)
                foreach (MeshRenderer r in part.GetComponentsInChildren<MeshRenderer>(false))
                    // A child part hangs below its parent part.
                    if (r.enabled && r.GetComponentInParent<Part>() == part) AddDrawn(drawn, seenFrom, r, part.partInfo.name);
            return drawn;
        }

        private static List<Drawn> DrawnBy(GhostCoOrbitalRig.LiveGhost ghost, IEnumerable<uint> pids, Transform seenFrom)
        {
            var drawn = new List<Drawn>();
            foreach (uint pid in pids)
                foreach (MeshRenderer r in GhostPart(ghost, pid).GetComponentsInChildren<MeshRenderer>(false))
                    if (r.enabled) AddDrawn(drawn, seenFrom, r, "ghost " + pid.ToString(IC));
            return drawn;
        }

        private static Transform GhostPart(GhostCoOrbitalRig.LiveGhost ghost, uint pid)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, pid);
            InGameAssert.IsNotNull(part, "the ghost has part " + pid.ToString(IC));
            return part;
        }

        private static float Off(Drawn x, Drawn y)
            => Mathf.Max((x.a - y.a).magnitude, Mathf.Max((x.b - y.b).magnitude, (x.c - y.c).magnitude));

        /// <summary>Pairs every real mesh with a ghost mesh of its name at its place; nothing may be left
        /// over. A difference goes to <paramref name="faults"/>, so one flight tells about every state.</summary>
        private static void Compare(List<Drawn> real, List<Drawn> ghost, string what, float metres, List<string> faults)
        {
            InGameAssert.IsTrue(real.Count > 0, what + ": the real ship draws something");
            var free = new List<Drawn>(ghost);
            var misses = new List<string>();
            float worst = 0f;
            foreach (Drawn mesh in real)
            {
                int nearest = -1;
                float off = float.PositiveInfinity;
                for (int i = 0; i < free.Count; i++)
                {
                    if (free[i].mesh != mesh.mesh) continue;
                    float distance = Off(mesh, free[i]);
                    if (distance >= off) continue;
                    off = distance;
                    nearest = i;
                }
                if (nearest >= 0 && off <= metres)
                {
                    worst = Mathf.Max(worst, off);
                    free.RemoveAt(nearest);
                }
                else misses.Add(mesh.label + (nearest < 0 ? " missing" : " off " + off.ToString("F3", IC) + " m"));
            }
            foreach (Drawn mesh in free) misses.Add(mesh.label + " only on the ghost");
            ParsekLog.Info(LogTag, string.Format(IC, "KIU Pack {0}: real={1} ghost={2} worst={3:F3} m misses={4}",
                what, real.Count, ghost.Count, worst, misses.Count));
            if (misses.Count == 0) return;
            string fault = string.Format(IC, "{0}: {1} differences in {2} meshes: {3}",
                what, misses.Count, real.Count, string.Join("; ", misses.Take(12).ToArray()));
            ParsekLog.Warn(LogTag, "KIU Pack " + fault);
            faults.Add(fault);
        }

        // ----- the pack's modules -----

        private static PartModule ModuleOf(Part part, string name)
        {
            PartModule module = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.moduleName == name);
            InGameAssert.IsNotNull(module, part.partInfo.name + " has no " + name);
            return module;
        }

        private static FieldInfo FieldOf(PartModule module, string name)
        {
            FieldInfo field = module.GetType().GetField(
                name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            InGameAssert.IsNotNull(field, module.moduleName + " has no field " + name);
            return field;
        }

        private static void Call(PartModule module, string name)
        {
            MethodInfo method = module.GetType().GetMethod(name, Type.EmptyTypes);
            InGameAssert.IsNotNull(method, module.moduleName + " has no " + name);
            method.Invoke(module, null);
        }

        /// <summary>What the recorder's poll would write for the module now, by slot.</summary>
        private static Dictionary<int, float> Polled(PartModule module)
        {
            InGameAssert.IsTrue(ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Deploy, out ModPartModuleRow row),
                module.moduleName + " has a row");
            ModPartModuleEntry entry = ModPartModulePoll.BuildEntry(module, row, out string failure);
            InGameAssert.IsTrue(entry != null && failure == null, module.moduleName + " is not readable: " + failure);
            InGameAssert.AreEqual(row.clips.Length, entry.clips.Count, module.moduleName + ": every clip is readable");
            var levels = new Dictionary<int, float>();
            foreach (var clip in entry.clips)
            {
                PartEvent? written = ModPartModulePoll.PollClip(clip, module, module.part.persistentId,
                    module.part.partInfo.name, new ModPartStateSets { clipLevels = new Dictionary<ulong, float>() }, 0.0);
                if (written.HasValue) levels[written.Value.moduleIndex] = written.Value.value;
            }
            return levels;
        }

        private static AvailablePart Need(string partName)
        {
            AvailablePart info = PartLoader.getPartInfoByName(partName);
            if (info == null) InGameAssert.Skip(partName + " is not installed");
            return info;
        }

        private static ConfigNode Ship(string name, Vessel anchor, params ConfigNode[] parts)
        {
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode(name, VesselType.Ship,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, parts);
        }

        // ----- the launch tower -----

        private static PartEvent ClipEvent(double ut, uint pid, int slot, float level) => new PartEvent
        {
            ut = ut, partPersistentId = pid, partName = TowerPart,
            eventType = PartEventType.ModuleClipPlayed, moduleIndex = slot, value = level,
        };

        private static void SetTower(PartModule tower, float bottom, float top, float prepare, float release, bool released)
        {
            FieldOf(tower, "bottomProgress").SetValue(tower, bottom);
            FieldOf(tower, "topProgress").SetValue(tower, top);
            FieldOf(tower, "prepareProgress").SetValue(tower, prepare);
            FieldOf(tower, "releaseProgress").SetValue(tower, release);
            FieldOf(tower, "released").SetValue(tower, released);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real CZ-10B launch tower of a chosen height, locked, opening, ready and released: its ghost has every bay, arm and clamp where the tower has them")]
        public IEnumerator TheLaunchTowerAndItsGhostMatch()
        {
            AvailablePart towerInfo = Need(TowerPart), core = Need(CorePart);
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            var faults = new List<string>();
            try
            {
                List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(2);
                ConfigNode towerNode = GhostCoOrbitalRig.AuthorPartNode(
                    towerInfo, ids[1], 0, new Vector3(3f, 0f, 0f), null, null, (module, name) =>
                    {
                        if (name == ModPartModuleTable.LaunchErectorModuleName)
                            module.AddValue(GhostExtensibleMast.SegmentsKey, TowerSegments.ToString(IC));
                    });
                towerNode.SetValue("srfN", "srfAttach, 0", true);
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(
                    Ship("parsektest-kiu-tower", anchor,
                        GhostCoOrbitalRig.AuthorPartNode(core, ids[0], 0, Vector3.zero, null, null, null), towerNode),
                    anchor, TowerMeters, "kiu-tower", LogTag);
                InGameAssert.IsTrue(pid != 0, "the tower could not be spawned");
                PartModule tower = null;
                for (float until = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < until;)
                {
                    yield return null;
                    real = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.persistentId == pid);
                    if (real == null || !real.loaded || real.parts.Count != 2) continue;
                    PartModule found = ModuleOf(real.parts[1], ModPartModuleTable.LaunchErectorModuleName);
                    if (!(bool)FieldOf(found, "initialized").GetValue(found)) continue;
                    tower = found;
                    break;
                }
                InGameAssert.IsNotNull(tower, "the tower never started");
                InGameAssert.IsTrue(real.packed, "the tower stays on rails");
                Part part = tower.part;
                var pids = new[] { part.persistentId };
                InGameAssert.AreEqual(TowerSegments, (int)FieldOf(tower, "heightSegments").GetValue(tower), "the tower's height");

                var states = new[]
                {
                    new { what = "locked", bottom = 0f, top = 0f, prepare = 0f, release = 0f, released = false },
                    new { what = "opening", bottom = 1f, top = 0.5f, prepare = 0f, release = 0f, released = false },
                    new { what = "leaning back", bottom = 1f, top = 1f, prepare = 0.5f, release = 0f, released = false },
                    new { what = "ready", bottom = 1f, top = 1f, prepare = 1f, release = 0f, released = false },
                    new { what = "letting go", bottom = 1f, top = 1f, prepare = 1f, release = 0.5f, released = true },
                    new { what = "released", bottom = 1f, top = 1f, prepare = 1f, release = 1f, released = true },
                };
                ConfigNode locked = null;
                foreach (var s in states)
                {
                    SetTower(tower, s.bottom, s.top, s.prepare, s.release, s.released);
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Dictionary<int, float> levels = Polled(tower);
                    float[] expected = { s.bottom, s.top, s.prepare, s.release, s.release };
                    for (int slot = 0; slot < expected.Length; slot++)
                        InGameAssert.ApproxEqual(expected[slot], levels.TryGetValue(slot, out float level) ? level : 0f, 0.001f,
                            s.what + ": the recorder reads slot " + slot.ToString(IC));
                    // The recorder's start seeds say when a clip on its way was read; without them the
                    // snapshot's level belongs to long ago and the clip has ended.
                    List<PartEvent> seeds = levels.Select(l => ClipEvent(
                        Planetarium.GetUniversalTime(), pids[0], l.Key, l.Value)).ToList();
                    InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(
                        real, "parsektest-kiu-tower", "ParsekTest_KiuTower", seeds, null, out ghost, out string fail),
                        s.what + ": no ghost: " + fail);
                    ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, ghost.Recording.StartUT);
                    Compare(DrawnBy(new[] { part }, part.transform),
                        DrawnBy(ghost, pids, GhostPart(ghost, pids[0])), "tower " + s.what, TowerTolerance, faults);
                    if (locked == null) locked = ghost.Snapshot;
                    GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                    ghost = null;
                }

                // The same by events: a launch as the recorder writes it, from the locked tower on.
                double t0 = Planetarium.GetUniversalTime();
                var events = new List<PartEvent>();
                Action<double, int, float> add = (after, slot, level)
                    => events.Add(ClipEvent(t0 + after, pids[0], slot, level));
                add(10.0, 0, 0.01f); add(12.0, 0, 1f); add(12.0, 1, 0.01f); add(14.0, 1, 1f); add(14.0, 2, 0.01f);
                add(16.0, 2, 1f); add(20.0, 3, 0.01f); add(20.0, 4, 0.01f); add(24.0, 3, 1f); add(24.0, 4, 1f);
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(locked, "parsektest-kiu-launch",
                    "ParsekTest_KiuLaunch", events, real.vesselName, real.persistentId, t0, out ghost, out string launchFail),
                    "no ghost of the launch: " + launchFail);
                ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, t0 + 14.99);
                SetTower(tower, 1f, 1f, 0.505f, 0f, false);
                yield return null;
                yield return new WaitForEndOfFrame();
                Compare(DrawnBy(new[] { part }, part.transform),
                    DrawnBy(ghost, pids, GhostPart(ghost, pids[0])), "tower replayed, leaning back", TowerTolerance, faults);
                ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, t0 + 30.0);
                SetTower(tower, 1f, 1f, 1f, 1f, true);
                yield return null;
                yield return new WaitForEndOfFrame();
                Compare(DrawnBy(new[] { part }, part.transform),
                    DrawnBy(ghost, pids, GhostPart(ghost, pids[0])), "tower replayed, released", TowerTolerance, faults);
                InGameAssert.IsTrue(faults.Count == 0, string.Join(" | ", faults.ToArray()));
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        // ----- the booster in the net -----

        private sealed class NetSample
        {
            public float elapsed;
            public Vector3[][] cables;
            public List<Drawn> meshes;
        }

        private static ConfigNode AuthorCatch(AvailablePart shipInfo, Vessel anchor)
        {
            AvailablePart hookInfo = Need(HookPart), boosterInfo = Need(BoosterPart);
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(6);
            // The hooks stand round the booster, each over its own cable: cable 0 runs along X behind
            // the middle, 1 in front of it, 2 along Z on the left, 3 on the right.
            float[] turns = { 90f, 270f, 180f, 0f };
            float height = 62.5f + NetSegments - 1.25f;
            var middle = new Vector3(0f, height, GhostRecoveryNet.CenterZ);
            var parts = new ConfigNode[6];
            int[] hookAt = { 1, 3, 4, 5 };
            for (int h = 0; h < hookAt.Length; h++)
            {
                Quaternion turn = Quaternion.AngleAxis(turns[h], Vector3.up);
                parts[hookAt[h]] = GhostCoOrbitalRig.AuthorPartNode(hookInfo, ids[hookAt[h]], h == 0 ? 0 : 2,
                    middle + turn * new Vector3(1.42f, 0f, 0f),
                    h == 0 ? new Dictionary<string, int> { { "lhzCapture", 0 } } : null, null, null);
                parts[hookAt[h]].SetValue("rotation", KSPUtil.WriteQuaternion(turn), true);
                parts[hookAt[h]].SetValue("srfN", "srfAttach, 2", true);
                parts[hookAt[h]].SetValue("attm", h == 0 ? "0" : "1", true);
                foreach (ConfigNode module in parts[hookAt[h]].GetNodes("MODULE"))
                    if (module.GetValue("name") == "ModuleAnimateGeneric")
                    {
                        module.AddValue("aniState", "LOCKED");
                        module.AddValue("animSwitch", "False");
                        module.AddValue("animTime", "1");
                    }
            }
            parts[2] = GhostCoOrbitalRig.AuthorPartNode(boosterInfo, ids[2], 1, middle, null, null, null);
            parts[2].SetValue("attm", "1", true);
            string pairs = string.Join(",", hookAt.Select(
                (at, cable) => parts[at].GetValue("persistentId") + ":" + cable.ToString(IC)).ToArray());
            parts[0] = GhostCoOrbitalRig.AuthorPartNode(shipInfo, ids[0], 0, Vector3.zero,
                new Dictionary<string, int> { { "lhzCapture", 1 } }, null, (module, name) =>
                {
                    if (name != ModPartModuleTable.RecoveryNetModuleName) return;
                    module.AddValue("recoveryState", "Locked");
                    module.AddValue("hookRopePairs", pairs);
                    module.AddValue(GhostExtensibleMast.SegmentsKey, NetSegments.ToString(IC));
                    module.AddValue("bufferActive", "True");
                    module.AddValue("bufferRevision", "3");
                    module.AddValue("bufferElapsed", "0");
                });
            foreach (ConfigNode module in parts[1].GetNodes("MODULE"))
                if (module.GetValue("name") == VesselSnapshotOps.NetHookModuleName)
                {
                    module.AddValue("captureState", "Locked");
                    module.AddValue("receiverId", parts[0].GetValue("persistentId"));
                    module.AddValue("sourceRootFlightId", ids[2].ToString(IC));
                    module.AddValue("receiverRootFlightId", ids[0].ToString(IC));
                    module.AddValue("sourceName", "parsektest-kiu-booster");
                }
            return Ship("parsektest-kiu-catch", anchor, parts);
        }

        private static Vector3[][] CablesOf(Transform ship, string prefix)
        {
            var cables = new Vector3[GhostRecoveryNet.CableCount][];
            for (int c = 0; c < cables.Length; c++)
            {
                LineRenderer line = ship.Find(prefix + c.ToString(IC))?.GetComponent<LineRenderer>();
                InGameAssert.IsNotNull(line, "no cable " + prefix + c.ToString(IC));
                cables[c] = new Vector3[line.positionCount];
                line.GetPositions(cables[c]);
            }
            return cables;
        }

        private static void CompareNet(NetSample real, GhostCoOrbitalRig.LiveGhost ghost, uint[] pids, string what, List<string> faults)
        {
            Transform ship = GhostPart(ghost, pids[0]);
            Compare(real.meshes, DrawnBy(ghost, pids, ship), what, NetTolerance, faults);
            Vector3[][] cables = CablesOf(ship, "ParsekNetCable_");
            float worst = 0f;
            for (int c = 0; c < cables.Length; c++)
            {
                InGameAssert.AreEqual(real.cables[c].Length, cables[c].Length, what + ": points of a cable");
                for (int i = 0; i < cables[c].Length; i++)
                    worst = Mathf.Max(worst, (cables[c][i] - real.cables[c][i]).magnitude);
            }
            ParsekLog.Info(LogTag, string.Format(IC, "KIU Pack {0}: cables worst={1:F3} m elapsed={2:F2} s", what, worst, real.elapsed));
            if (worst > NetTolerance) faults.Add(string.Format(IC, "{0}: a cable is {1:F3} m off", what, worst));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A recovery ship with a caught booster, put into the world by Parsek: the ghost sinks, folds its hooks and bends the cables as the real one does, and the real booster can be let go")]
        public IEnumerator ACaughtBoosterAndItsGhostMatch_AndItCanBeLetGo()
        {
            AvailablePart shipInfo = ModPartModuleGhostTests.FindPrefab(ModPartModuleTable.RecoveryNetModuleName).partInfo;
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel anchor = FlightGlobals.ActiveVessel;

            Vessel real = null, booster = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            var faults = new List<string>();
            try
            {
                // The ship is long along X: across the flight path, its deck up.
                Vector3 up = (anchor.CoMD - anchor.mainBody.position).normalized;
                Vector3 ahead = Vector3.ProjectOnPlane(anchor.obt_velocity, up).normalized;
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(AuthorCatch(shipInfo, anchor), anchor, NetMeters,
                    "kiu-catch", LogTag, Quaternion.LookRotation(ahead, up));
                InGameAssert.IsTrue(pid != 0, "the ship could not be spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "kiu-catch", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the ship never loaded");
                InGameAssert.AreEqual(6, real.parts.Count, "the ship and its booster are whole");
                Part ship = real.rootPart;
                PartModule net = ModuleOf(ship, ModPartModuleTable.RecoveryNetModuleName);
                FieldInfo elapsed = FieldOf(net, "bufferElapsed"), locked = FieldOf(net, "lockedHook");
                yield return new WaitForSeconds(1f);
                InGameAssert.IsTrue(locked.GetValue(net) as PartModule != null,
                    "the net knows its booster under the ids Parsek gave the put-back ship");

                // The pack's own button plays the sinking again, now with somebody watching.
                Call(net, "ReplayBuffer");
                float[] wanted = { 0.3f, 1f, ModPartModuleTable.RecoveryNetSeconds };
                var samples = new List<NetSample>();
                for (float until = Time.realtimeSinceStartup + 30f;
                    samples.Count < wanted.Length && Time.realtimeSinceStartup < until;)
                {
                    yield return new WaitForEndOfFrame();
                    float at = (float)elapsed.GetValue(net);
                    if (at < wanted[samples.Count]) continue;
                    samples.Add(new NetSample
                    {
                        elapsed = at, cables = CablesOf(ship.transform, "LHZ_PlayerNet_"),
                        meshes = DrawnBy(real.parts, ship.transform),
                    });
                }
                InGameAssert.AreEqual(wanted.Length, samples.Count, "the booster sank in time");
                InGameAssert.IsTrue(Polled(net).TryGetValue(0, out float level) && level == 1f, "the recorder reads the catch");

                uint[] pids = real.parts.Select(p => p.persistentId).ToArray();
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(
                    real, "parsektest-kiu-catch", "ParsekTest_KiuCatch", out ghost, out string fail), "no ghost: " + fail);
                ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, ghost.Recording.StartUT);
                CompareNet(samples[samples.Count - 1], ghost, pids, "catch as saved", faults);
                ModClipGhostInfo clip = ghost.State.synthesizedMotionInfos?.modClips?.Find(c => c.write != null);
                InGameAssert.IsNotNull(clip, "the ghost's booster can sink");
                foreach (NetSample sample in samples)
                {
                    GhostPlaybackLogic.WriteModClip(clip, sample.elapsed / ModPartModuleTable.RecoveryNetSeconds);
                    CompareNet(sample, ghost, pids, "catch after " + sample.elapsed.ToString("F2", IC) + " s", faults);
                }

                Part hook = real.parts[1];
                Call(net, "ReleaseStage");
                yield return new WaitForSeconds(1f);
                booster = hook.vessel != real ? hook.vessel : null;
                InGameAssert.IsNotNull(booster, "the booster is let go");
                InGameAssert.AreEqual(5, booster.parts.Count, "the booster leaves whole");
                InGameAssert.IsTrue(locked.GetValue(net) as PartModule == null, "the net is free again");
                ParsekLog.Info(LogTag, "KIU Pack: a put-back booster was let go, parts=" + booster.parts.Count.ToString(IC));
                InGameAssert.IsTrue(faults.Count == 0, string.Join(" | ", faults.ToArray()));
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (booster != null && booster.state != Vessel.State.DEAD) booster.Die();
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }
    }
}
