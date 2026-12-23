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
    /// SCANsat (todo SCANSAT-SCANNERS-AND-MAPS): the scanner dishes on replays, the scanners of a
    /// vessel Parsek spawns, and the maps across a rewind. Every cell skips without the mod.
    /// </summary>
    public class ScanSatInGameTests
    {
        private const string PartsCategory = "ScanSatParts";
        private const string MapsCategory = "ScanSatMaps";
        private const string ModuleName = ModPartModuleTable.ScanSatModuleName;
        private const string StateField = "scanning";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static int IndexOf(Part prefab) => ModPartModulePoll.ModuleNames(prefab).IndexOf(ModuleName);

        private static string ClipName(Part prefab)
            => ModPartMember.ReadText(prefab.Modules[IndexOf(prefab)], "animationName");

        /// <summary>The scanners with a dish or panel that moves.</summary>
        private static List<Part> MovingScanners()
        {
            List<Part> found = PartLoader.LoadedPartsList
                .Select(ap => ap?.partPrefab)
                .Where(p => p != null && p.Modules != null && IndexOf(p) >= 0 && !string.IsNullOrEmpty(ClipName(p)))
                .ToList();
            if (found.Count == 0) InGameAssert.Skip("no loaded part carries a moving " + ModuleName + " scanner");
            return found;
        }

        [InGameTest(Category = PartsCategory, Scene = GameScenes.FLIGHT,
            Description = "The ghost of every SCANsat scanner unfolds on its event over the mod's own clip and folds again")]
        public void EveryScannerUnfoldsAndFolds()
        {
            foreach (Part prefab in MovingScanners())
            {
                string what = prefab.partInfo.name;
                double t0 = Planetarium.GetUniversalTime();
                int index = IndexOf(prefab);
                Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0, (ModuleName, StateField, "False"));
                ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, 0f, index);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 200.0, PartEventType.DeployableRetracted, 0f, index);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    DeployableGhostInfo clip = ModPartModuleGhostTests.ClipOf(state, what);
                    void At(double after, float low, float high, string when)
                    {
                        ModPartModuleGhostTests.Play(rec, state, t0 + after);
                        InGameAssert.IsTrue(clip.deployFraction >= low && clip.deployFraction <= high,
                            string.Format(IC, "{0} {1}: at {2:F2} of its clip", what, when, clip.deployFraction));
                    }
                    At(99.0, 0f, 0.01f, "before");
                    At(100.0, 0f, 0.1f, "at the event");
                    At(100.0 + clip.clipLengthSeconds * 0.5, 0.2f, 0.8f, "halfway out");
                    At(190.0, 0.99f, 1f, "out");
                    At(200.0, 0.9f, 1f, "at the second event");
                    At(290.0, 0f, 0.01f, "folded again");
                    ParsekLog.Info("TestRunner", string.Format(IC,
                        "ScanSatParts dish '{0}': clip={1} seconds={2:F2} transforms={3}",
                        what, ClipName(prefab), clip.clipLengthSeconds, clip.transforms.Count));
                });
            }
        }

        private static void Call(PartModule module, string method)
        {
            MethodInfo found = module.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            InGameAssert.IsNotNull(found, module.moduleName + " has no " + method);
            found.Invoke(module, null);
        }

        [InGameTest(Category = PartsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "On a real spawned scanner the recorder reads the scan start and stop at once, out of charge changes nothing, and a ghost of the open scanner stands as the real one does")]
        public IEnumerator ARealScannerIsReadAndItsGhostMatches()
        {
            // One part per clip: the recorder reads the clip, not the part.
            List<Part> prefabs = MovingScanners().GroupBy(ClipName).Select(g => g.First()).ToList();
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel active = FlightGlobals.ActiveVessel;
            foreach (Part prefab in prefabs)
            {
                string what = prefab.partInfo.name;
                Vessel real = null;
                try
                {
                    uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                        what, "parsektest-scan-" + what, VesselType.Probe, active, 120.0);
                    if (pid == 0) InGameAssert.Skip(what + " could not be spawned");
                    IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, what, v => real = v);
                    while (live.MoveNext()) yield return live.Current;
                    if (real == null) InGameAssert.Skip(what + " never loaded");

                    ModPartModuleEntry entry = ModPartModulePoll.Cache(real, "TestRunner")?.Find(e => e.row.moduleName == ModuleName);
                    InGameAssert.IsNotNull(entry, what + ": the recorder does not cover it");
                    InGameAssert.IsNotNull(entry.sharedClipSpeed, what + ": its clip cannot be read");
                    InGameAssert.AreEqual(ModPartStateRead.Off, entry.ReadState(), what + " reads folded");
                    // SCANsat lets Unity skip the clip of a scanner no camera sees.
                    foreach (Animation anim in real.rootPart.GetComponentsInChildren<Animation>(true))
                        anim.cullingType = AnimationCullingType.AlwaysAnimate;
                    Call(entry.module, "startScan");
                    InGameAssert.AreEqual(ModPartStateRead.On, entry.ReadState(), what + " reads out at the scan start");
                    // A lone scanner has no charge, so SCANsat clears its flag again and again.
                    int dark = 0;
                    for (float end = Time.time + 10f; Time.time < end;)
                    {
                        yield return null;
                        if (ModPartMember.ReadText(entry.module, StateField) != "True") dark++;
                        InGameAssert.AreEqual(ModPartStateRead.On, entry.ReadState(), what + " stays out");
                    }
                    CompareWithGhost(real, prefab, what, dark);
                    Call(entry.module, "stopScan");
                    InGameAssert.AreEqual(ModPartStateRead.Off, entry.ReadState(), what + " reads folding at the scan stop");
                }
                finally
                {
                    if (real != null && real.state != Vessel.State.DEAD) real.Die();
                }
                yield return null;
            }
        }

        private static void CompareWithGhost(Vessel real, Part prefab, string what, int framesWithoutFlag)
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0, (ModuleName, StateField, "True"));
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                DeployableGhostInfo clip = ModPartModuleGhostTests.ClipOf(state, what);
                ModPartModuleGhostTests.Play(rec, state, t0 + 1.0);
                InGameAssert.IsTrue(clip.deployFraction > 0.99f, what + ": the ghost of an open scanner starts open");
                string liveClips = string.Join(", ", real.rootPart.GetComponentsInChildren<Animation>(true)
                    .Where(a => a[ClipName(prefab)] != null)
                    .Select(a => string.Format(IC, "playing={0} time={1:F2} speed={2:F1} enabled={3}",
                        a.IsPlaying(ClipName(prefab)), a[ClipName(prefab)].normalizedTime, a[ClipName(prefab)].speed, a.enabled)).ToArray());
                Transform[] live = real.rootPart.GetComponentsInChildren<Transform>(true);
                int compared = 0;
                foreach (DeployableTransformState moved in clip.transforms)
                {
                    Transform ghost = moved.t;
                    List<Transform> same = live.Where(l => l.name == ghost.name).ToList();
                    if (same.Count == 0) continue;
                    InGameAssert.IsTrue(same.Any(l => (l.localPosition - ghost.localPosition).magnitude < 0.02f
                            && Quaternion.Angle(l.localRotation, ghost.localRotation) < 1f
                            && (l.localScale - ghost.localScale).magnitude < 0.02f),
                        $"{what}: '{ghost.name}' of the ghost stands at {ghost.localPosition.ToString("F3")} " +
                        $"{ghost.localEulerAngles.ToString("F1")}, of the real scanner at " +
                        $"{same[0].localPosition.ToString("F3")} {same[0].localEulerAngles.ToString("F1")}, its clip {liveClips}");
                    compared++;
                }
                InGameAssert.IsTrue(compared > 0, what + ": nothing to compare");
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ScanSatParts real '{0}': {1} of {2} moving transforms match the real scanner, frames without charge={3}",
                    what, compared, clip.transforms.Count, framesWithoutFlag));
            });
        }

        [InGameTest(Category = PartsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A satellite Parsek spawns out of range with its scanner running is one SCANsat scans with")]
        public void ASatelliteSpawnedOutOfRangeScans()
        {
            string what = MovingScanners()[0].partInfo.name;
            object controller = ScanSatProgressAdapter.Instance.LiveController();
            InGameAssert.IsNotNull(controller, "SCANsat is not running");
            MethodInfo known = controller.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "isVesselKnown" && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType == typeof(Guid));
            InGameAssert.IsNotNull(known, "SCANsat has no isVesselKnown(Guid)");
            foreach (bool scanning in new[] { false, true })
            {
                uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                    what, "parsektest-scan-far", VesselType.Probe, FlightGlobals.ActiveVessel, 60000.0,
                    part =>
                    {
                        // A made-up part node holds no module; a satellite saved in flight has this one.
                        ConfigNode module = part.AddNode("MODULE");
                        module.AddValue("name", ModuleName);
                        module.AddValue("isEnabled", "True");
                        module.AddValue(StateField, scanning.ToString());
                    });
                Vessel far = FlightGlobals.Vessels.Find(v => v != null && v.persistentId == pid);
                if (pid == 0 || far == null) InGameAssert.Skip(what + " could not be spawned");
                try
                {
                    InGameAssert.IsFalse(far.loaded, "the satellite is out of range");
                    InGameAssert.AreEqual(scanning, (bool)known.Invoke(controller, new object[] { far.id }),
                        "SCANsat scans with a satellite whose scanner is " + (scanning ? "on" : "off"));
                }
                finally
                {
                    far.Die();
                }
            }
        }

        // ------------------------------------------------------------- the maps across a rewind

        private const string MapBody = "Mun";
        private const int StripColumns = 60;
        private const int StripRows = 60;

        /// <summary>When the first run of the cell put its strip on the map; survives the loads
        /// between the runs because it lives as long as the process.</summary>
        private static double stripMadeUT = double.NaN;

        /// <summary>
        /// One cell for the whole lane: the first run scans a strip of the Mun and waits for the
        /// row that dates it, every later run finds the strip on the map exactly when the clock is
        /// at that date or after. Only under the test-command seam: it writes on the save's map.
        /// </summary>
        [InGameTest(Category = MapsCategory,
            Description = "A scanned strip of the Mun is off the map before the date it was scanned at and on it from then on")]
        public IEnumerator TheMapFollowsTheClock()
        {
            if (!TestCommands.ParsekTestCommandAddon.IsArmed(
                    Environment.GetEnvironmentVariable(TestCommands.ParsekTestCommandAddon.EnvVarName)))
                InGameAssert.Skip("writes on the save's own map; automation only");
            Dictionary<string, object> maps = null;
            for (float end = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < end;)
            {
                if (ScanSatProgressAdapter.Instance.TryReadLive(out maps)) break;
                yield return null;
            }
            if (maps == null)
            {
                bool installed = AssemblyLoader.loadedAssemblies.Any(a => a.assembly.GetName().Name == ScanSatProgressAdapter.AssemblyName);
                InGameAssert.IsFalse(installed, "SCANsat is loaded, but this game has no SCANsat scenario");
                InGameAssert.Skip("SCANsat is not installed");
            }
            // Several polls of the keeper.
            for (float end = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < end;) yield return null;

            double now = Planetarium.GetUniversalTime();
            int cells = StripCells();
            string stage;
            if (double.IsNaN(stripMadeUT))
            {
                InGameAssert.AreEqual(0, cells, "the strip is not on the fixture's map");
                var strip = new short[ScanSatCoverage.Cells];
                for (int x = 0; x < StripColumns; x++)
                    for (int y = 0; y < StripRows; y++) strip[x * 180 + y] = 1;
                ScanSatProgressAdapter.Instance.MergeIntoLive(new Dictionary<string, object> { [MapBody] = strip });
                GameAction row = null;
                for (float end = Time.realtimeSinceStartup + 5f; row == null && Time.realtimeSinceStartup < end;)
                {
                    yield return null;
                    row = EffectiveState.ComputeELS().LastOrDefault(a => ModProgressRows.IsModProgressRow(a)
                        && a.ModSubject == MapBody && a.UT >= now);
                }
                InGameAssert.IsNotNull(row, "the scanned strip got no row on the timeline");
                stripMadeUT = row.UT;
                stage = "made";
            }
            else
            {
                InGameAssert.IsTrue(EffectiveState.ComputeELS().Any(a => ModProgressRows.IsModProgressRow(a)
                    && a.ModSubject == MapBody && Math.Abs(a.UT - stripMadeUT) < 0.01), "the strip's row is still on the timeline");
                bool due = now >= stripMadeUT;
                InGameAssert.AreEqual(due ? StripColumns * StripRows : 0, cells,
                    string.Format(IC, "strip cells on the map at UT {0:F1}, scanned at UT {1:F1}", now, stripMadeUT));
                stage = due ? "present" : "absent";
            }
            ParsekLog.Info("TestRunner", string.Format(IC,
                "ScanSatMaps stage={0} ut={1:F1} scannedUT={2:F1} cells={3} scene={4}",
                stage, Planetarium.GetUniversalTime(), stripMadeUT, StripCells(), HighLogic.LoadedScene));
        }

        private static int StripCells()
        {
            InGameAssert.IsTrue(ScanSatProgressAdapter.Instance.TryReadLive(out Dictionary<string, object> maps), "SCANsat is running");
            if (!maps.TryGetValue(MapBody, out object map)) return 0;
            var live = (short[,])map;
            int cells = 0;
            for (int x = 0; x < StripColumns; x++)
                for (int y = 0; y < StripRows; y++) cells += live[x, y] & 1;
            return cells;
        }
    }
}
