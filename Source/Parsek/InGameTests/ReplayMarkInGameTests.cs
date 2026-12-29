using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Losket's scorch, soot and dust on a ghost (<see cref="GhostMarks"/>): the same as on the real ship,
    /// growing along the replay, gone with their stage, and what they cost. Every cell skips without the mod.
    /// </summary>
    public class ReplayMarkInGameTests
    {
        private const string Category = "ReplayMarks";
        private const string Tag = "ReplayMarks";
        private const string Tank = "fuelTank", Pod = "mk1pod.v2", Engine = "liquidEngine3.v2", Decoupler = "Decoupler.1";
        private const int Tile = 512;
        private const uint FirstPid = 100000u, PidStep = 1111u;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly GhostMarkKind[] Kinds = { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust };

        private static void NeedsTheMod()
        {
            if (LoadedMods.Find(LosketBinding.AssemblyName) == null) InGameAssert.Skip("Losket is not installed");
            InGameAssert.IsTrue(LosketBinding.IsUsable, "Losket has every member a ghost needs");
        }

        private static AvailablePart PartNamed(string name)
        {
            AvailablePart found = PartLoader.getPartInfoByName(name);
            InGameAssert.IsNotNull(found?.partPrefab, "the part " + name);
            return found;
        }

        private static string Number(float value) => value.ToString("R", IC);

        // Totals with every number the mod keeps: scorched from below and in front, soot from the lower end,
        // red dust that came in low.
        private static void Mark(ConfigNode module, string name, float scorch, float soot, float dust)
        {
            if (name == GhostMarkPart.ScorchModule)
            {
                module.AddValue("dose", Number(scorch));
                module.AddValue("peakSkinTemp", scorch > 0f ? "640" : "300");
                module.AddValue("dirAccum", KSPUtil.WriteVector(new Vector3(0f, -0.55f, -0.75f) * scorch));
                module.AddValue("affectedBy", "Both");
                module.AddValue("autoConfigured", "True");
            }
            else if (name == GhostMarkPart.SootModule)
            {
                var spot = new Vector3(0f, -0.8f, -0.5f);
                module.AddValue("dose", Number(soot));
                module.AddValue("selfDose", Number(soot * 0.2f));
                module.AddValue("peakFlux", "0.3");
                module.AddValue("dirAccum", KSPUtil.WriteVector(new Vector3(0f, -0.7f, -0.6f) * soot));
                module.AddValue("flowAccum", KSPUtil.WriteVector(Vector3.up * soot));
                module.AddValue("posAccum", KSPUtil.WriteVector(spot * soot));
                module.AddValue("spreadAccum", Number((spot.sqrMagnitude + 0.25f) * soot));
            }
            else if (name == GhostMarkPart.DustModule)
            {
                module.AddValue("dose", Number(dust));
                module.AddValue("dirAccum", KSPUtil.WriteVector(new Vector3(0f, -0.4f, 0.8f) * dust));
                module.AddValue("colorAccum", KSPUtil.WriteVector(new Vector3(0.55f, 0.27f, 0.16f) * dust));
                module.AddValue("ringAccum", Number(dust * 0.4f));
            }
        }

        private static ConfigNode PartNode(string part, uint flightId, int parent, float height,
            Dictionary<string, int> attached, float scorch, float soot, float dust)
            => GhostCoOrbitalRig.AuthorPartNode(PartNamed(part), flightId, parent, Vector3.up * height, attached, null,
                (module, name) => Mark(module, name, scorch, soot, dust));

        private static Dictionary<string, int> On(params object[] nodes)
        {
            var attached = new Dictionary<string, int>();
            for (int i = 0; i + 1 < nodes.Length; i += 2) attached[(string)nodes[i]] = (int)nodes[i + 1];
            return attached;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A scorched, sooty and dusty pod, tank and engine and their ghost: the same marks on the same meshes with the same shader values, and the same picture after the ghost has turned (Screenshots/marks-real-and-replay.png)")]
        public IEnumerator TheGhostOfAMarkedShipWearsItsMarks()
        {
            NeedsTheMod();
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.LandedOrSplashed) InGameAssert.Skip("needs a ship in orbit");

            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(3);
            var parts = new[]
            {
                PartNode(Tank, ids[0], 0, 0f, On("top", 1, "bottom", 2), 2.5e7f, 4f, 0f),
                PartNode(Pod, ids[1], 0, 1.35f, On("bottom", 0), 1e7f, 0f, 200f),
                PartNode(Engine, ids[2], 0, -1.3f, On("top", 0), 0f, 6f, 90f),
            };
            Orbit src = active.orbit;
            ConfigNode ship = ProtoVessel.CreateVesselNode("parsektest-marks", VesselType.Probe,
                new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN, src.argumentOfPeriapsis,
                    src.meanAnomalyAtEpoch, src.epoch, src.referenceBody), 0, parts);

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            PartParityCapture camera = null;
            try
            {
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(ship, active, 120.0, "marks", Tag);
                InGameAssert.IsTrue(pid != 0, "the ship was spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "marks", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the ship loaded");
                for (float end = Time.time + 3f; Time.time < end;) yield return null;
                InGameAssert.AreEqual(parts.Length, real.parts.Count, "the ship is whole");

                int partsAlive = Part.allParts.Count;
                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-marks",
                    "ParsekTest_Marks", out ghost, out string failed), "ghost built: " + failed);
                GameObject root = ghost.Build.root;
                InGameAssert.AreEqual(partsAlive, Part.allParts.Count, "the game knows of no new part");
                InGameAssert.AreEqual(0, root.GetComponentsInChildren<Part>(true).Length, "no part is left on the ghost");
                root.SetActive(true);
                GhostMarks marks = root.GetComponent<GhostMarks>();
                InGameAssert.IsNotNull(marks, "the ghost has marks");
                // Marked in this pose, photographed in another: a mark must turn with the ghost.
                root.transform.rotation = Quaternion.Euler(70f, 130f, 20f) * root.transform.rotation;
                marks.Advance(ghost.Recording.EndUT, 0.0);
                yield return null;
                InGameAssert.AreEqual(partsAlive, Part.allParts.Count, "and still knows of none a frame later");

                int compared = 0;
                var problems = new List<string>();
                foreach (Part part in real.parts)
                    foreach (GhostMarkKind kind in Kinds) compared += Compare(part, kind, marks, problems);
                ParsekLog.Info(Tag, string.Format(IC, "real and ghost marks: compared={0} different={1} {2}",
                    compared, problems.Count, string.Join("; ", problems.Take(200))));
                // The picture is written before anything is judged, so that a red run has it too.
                camera = PartParityCapture.Create(Tile);
                ComparePictures(real, root, camera, problems);
                // Two kinds of mark on each of the three parts.
                InGameAssert.AreEqual(parts.Length * 2, compared, "every mark was compared");
                InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.Take(12)));
            }
            finally
            {
                camera?.Dispose();
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static string ModuleNameOf(GhostMarkKind kind)
            => kind == GhostMarkKind.Scorch ? GhostMarkPart.ScorchModule
                : kind == GhostMarkKind.Soot ? GhostMarkPart.SootModule : GhostMarkPart.DustModule;

        // One line per mesh: its name and every number of its mark that does not hang on where the ship is.
        private static List<string> Looks(IEnumerable<Renderer> overlays, IEnumerable<Material> materials)
        {
            var looks = new List<string>();
            foreach (var pair in overlays.Zip(materials, (overlay, material) => new { overlay, material }))
            {
                if (pair.overlay == null || !pair.overlay.enabled || !pair.overlay.gameObject.activeInHierarchy) continue;
                Shader shader = pair.material.shader;
                var text = new System.Text.StringBuilder(pair.overlay.transform.parent.name).Append(' ').Append(shader.name);
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    string name = shader.GetPropertyName(i);
                    // World axes on the real ship, the part's own on the ghost.
                    if (name == "_BurnDirW" || name == "_RestOn") continue;
                    string value = null;
                    switch (shader.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                            value = Rounded(pair.material.GetFloat(name));
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                            Vector4 v = pair.material.GetVector(name);
                            value = Rounded(v.x) + "," + Rounded(v.y) + "," + Rounded(v.z) + "," + Rounded(v.w);
                            break;
                    }
                    if (value != null) text.Append(' ').Append(name).Append('=').Append(value);
                }
                Vector3 at = pair.material.GetMatrix("_ObjToPattern").MultiplyPoint3x4(new Vector3(0.3f, 0.5f, 0.7f));
                text.Append(" at=").Append(Rounded(at.x)).Append(',').Append(Rounded(at.y)).Append(',').Append(Rounded(at.z));
                looks.Add(text.ToString());
            }
            looks.Sort(StringComparer.Ordinal);
            return looks;
        }

        private static string Rounded(float value) => (Mathf.Round(value * 50f) / 50f + 0f).ToString("F2", IC).Replace("-0.00", "0.00");

        private static int Compare(Part real, GhostMarkKind kind, GhostMarks marks, List<string> problems)
        {
            string what = real.partInfo.name + " " + kind;
            PartModule module = null;
            foreach (PartModule m in real.Modules)
                if (m.moduleName == ModuleNameOf(kind)) module = m;
            object rig = module != null ? ProceduralPartCopy.Get(module, "rig") : null;
            LosketMark drawing = marks.DrawingOf(real.persistentId, kind);
            if (rig == null && drawing == null) return 0;
            if (rig == null || drawing == null)
            {
                problems.Add(what + ": only on the " + (rig == null ? "ghost" : "real part"));
                return 1;
            }
            var live = new LosketMark(rig, (IList)rig.GetType().GetProperty(LosketBinding.OverlaysProperty).GetValue(rig, null),
                (IList)rig.GetType().GetProperty(LosketBinding.MaterialsProperty).GetValue(rig, null));
            List<string> onReal = Looks(live.Overlays, live.Materials), onGhost = Looks(drawing.Overlays, drawing.Materials);
            if (onReal.Count != onGhost.Count)
                problems.Add(string.Format(IC, "{0}: {1} meshes on the real part ({2}), {3} on the ghost ({4})", what, onReal.Count,
                    string.Join(",", onReal.Select(l => l.Split(' ')[0])), onGhost.Count, string.Join(",", onGhost.Select(l => l.Split(' ')[0]))));
            else
                for (int i = 0; i < onReal.Count; i++)
                {
                    string[] a = onReal[i].Split(' '), b = onGhost[i].Split(' ');
                    for (int k = 0; k < Math.Min(a.Length, b.Length); k++)
                        if (Apart(a[k], b[k])) problems.Add(what + " on " + a[0] + ": " + a[k] + " / " + b[k]);
                }
            return 1;
        }

        // Rounding may fall to either side.
        private static bool Apart(string a, string b)
        {
            if (a == b) return false;
            string[] x = a.Substring(a.IndexOf('=') + 1).Split(','), y = b.Substring(b.IndexOf('=') + 1).Split(',');
            if (x.Length != y.Length) return true;
            for (int i = 0; i < x.Length; i++)
                if (!float.TryParse(x[i], NumberStyles.Float, IC, out float u) || !float.TryParse(y[i], NumberStyles.Float, IC, out float v)
                    || Mathf.Abs(u - v) > 0.03f)
                    return true;
            return false;
        }

        private static void ComparePictures(Vessel real, GameObject ghostRoot, PartParityCapture camera, List<string> problems)
        {
            Transform tank = real.rootPart.transform;
            Transform ghostTank = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.rootPart.persistentId);
            Transform root = ghostRoot.transform;
            root.SetParent(null, true);
            root.rotation = tank.rotation * Quaternion.Inverse(ghostTank.rotation) * root.rotation;
            root.position += tank.position - ghostTank.position;

            bool Solid(Renderer r) => !(r is ParticleSystemRenderer) && !(r is LineRenderer) && !(r is TrailRenderer);
            List<Renderer> realShip = real.parts.SelectMany(p => p.GetComponentsInChildren<Renderer>(false)).Where(Solid).Distinct().ToList();
            List<Renderer> marked = ghostRoot.GetComponentsInChildren<Renderer>(false).Where(Solid).ToList();
            List<Renderer> clean = marked.Where(r => r.name != GhostNotHull.MarkObjectName).ToList();
            InGameAssert.IsTrue(clean.Count > 0 && clean.Count < marked.Count, "the ghost draws a hull and marks");
            List<Renderer> all = realShip.Concat(marked).ToList();
            int layers = all.Aggregate(1, (mask, r) => mask | 1 << r.gameObject.layer);
            PartParityAabb box = PartParityAabb.FromMinMax(new[] { -0.8, -2.0, -0.8 }, new[] { 0.8, 2.2, 0.8 });
            var rows = new List<byte[][]>();
            foreach (string view in new[] { TestCommandPartParitySweep.ViewSideA, TestCommandPartParitySweep.ViewSideB, TestCommandPartParitySweep.ViewHero })
            {
                PartParityViewShot shot = camera.CaptureSides(tank, box, 2.2, view, all,
                    new IList<Renderer>[] { realShip, marked, clean }, layers);
                InGameAssert.IsTrue(shot.Error == null, view + ": " + shot.Error);
                rows.Add(new[] { shot.Sides[0], shot.Sides[1], shot.Sides[2] });
                int markedPx = 0, missedPx = 0;
                for (int p = 0; p < Tile * Tile; p++)
                {
                    int change = Differ(shot.Sides[1], shot.Sides[2], p), miss = Differ(shot.Sides[0], shot.Sides[1], p);
                    if (change > 40) markedPx++;
                    if (miss > 60) missedPx++;
                }
                string measured = string.Format(IC, "marks picture {0}: markedPx={1} differentPx={2}", view, markedPx, missedPx);
                ParsekLog.Info(Tag, measured);
                if (markedPx < 1000 || missedPx > 0.1 * markedPx) problems.Add(measured);
            }
            byte[] sheet = PartParityImage.BuildAtlas(rows.ToArray(), 3, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, "marks-real-and-replay.png"), Tag);
        }

        private static int Differ(byte[] a, byte[] b, int pixel)
        {
            int at = pixel * 4;
            return Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2]);
        }

        private static uint PidOf(int index) => FirstPid + (uint)index * PidStep;

        // Pairs of tank and decoupler, clean at the start and marked at the end: 50 s hanging still, then
        // 100 s at 2 km/s, at 40 km over Kerbin or, for soot and dust to grow too, 40 m over the ground with
        // an engine burning.
        private static Recording Entry(double t0, int pairs, bool low)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(PartNamed(Tank).partPrefab, t0);
            rec.ExplicitEndUT = t0 + 150.0;
            CelestialBody kerbin = FlightGlobals.GetBodyByName("Kerbin") ?? FlightGlobals.currentMainBody;
            double degreesPerSecond = 2000.0 / (kerbin.Radius + 40000.0) * 180.0 / Math.PI;
            for (int i = 0; i <= 150; i++)
            {
                double longitude = Math.Max(0, i - 50) * degreesPerSecond;
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = t0 + i, longitude = longitude, bodyName = kerbin.bodyName, rotation = Quaternion.identity,
                    altitude = low ? kerbin.TerrainAltitude(0.0, longitude) + 40.0 : 40000.0,
                });
            }
            if (low)
                rec.PartEvents.Add(new PartEvent
                    { ut = t0 + 50.0, partPersistentId = PidOf(0), eventType = PartEventType.EngineIgnited, partName = Tank, value = 1f });
            ConfigNode Ship(bool marked)
            {
                var ship = new ConfigNode("VESSEL");
                ship.AddValue("name", "parsektest-entry");
                for (int i = 0; i < pairs * 2; i++)
                {
                    var attached = On("top", i - 1);
                    if (i + 1 < pairs * 2) attached["bottom"] = i + 1;
                    ConfigNode part = PartNode(i % 2 == 0 ? Tank : Decoupler, (uint)i + 1, Math.Max(0, i - 1), -1.05f * i, attached,
                        marked ? 2e7f : 0f, marked ? 4f : 0f, marked ? 150f : 0f);
                    part.SetValue("persistentId", PidOf(i).ToString(IC), true);
                    ship.AddNode(part);
                }
                return ship;
            }
            rec.GhostVisualSnapshot = Ship(false);
            rec.VesselSnapshot = Ship(true);
            return rec;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "On a replayed entry the scorch grows from nothing to what the ship ended with, starts anew when the replay does, and leaves with its stage")]
        public void ScorchGrowsAlongTheReplayAndLeavesWithItsStage()
        {
            NeedsTheMod();
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Entry(t0, 2, low: false);
            rec.PartEvents.Add(new PartEvent
                { ut = t0 + 140.0, partPersistentId = PidOf(1), eventType = PartEventType.Decoupled, partName = Decoupler });
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                state.partTree = GhostVisualBuilder.BuildPartSubtreeMap(rec.GhostVisualSnapshot);
                state.SetDecoupleSnapshot(rec.GhostVisualSnapshot);
                state.logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(rec.GhostVisualSnapshot);
                state.ghost.SetActive(true);
                float CoverAt(double ut, int part)
                {
                    ModPartModuleGhostTests.Play(rec, state, ut);
                    GhostMarks.Apply(state.ghost, ref state.marks, ut, 0.0);
                    return state.marks[0].TryGetDrawn(PidOf(part), GhostMarkKind.Scorch, out GhostMarkShown shown) ? shown.cover : 0f;
                }
                int Drawn(int part) => state.marks[0].VisibleOverlays()
                    .Count(o => o.enabled && o.gameObject.activeInHierarchy && o.transform.IsChildOf(
                        GhostVisualBuilder.FindGhostPartTransform(state.ghost, PidOf(part))));

                InGameAssert.IsNotNull(state.ghost.GetComponent<GhostMarks>(), "the ghost has marks");
                float before = CoverAt(t0 + 45.0, 0), early = CoverAt(t0 + 70.0, 0), late = CoverAt(t0 + 135.0, 0);
                InGameAssert.AreEqual(0f, before, "clean before the entry");
                InGameAssert.IsTrue(early > 0.05f && late > early + 0.2f, $"grows on the way down: {early} then {late}");
                InGameAssert.IsTrue(Drawn(0) > 0 && Drawn(2) > 0, "both tanks are marked");
                float end = CoverAt(t0 + 150.0, 0);
                InGameAssert.IsTrue(Mathf.Abs(end - 0.632f) < 0.03f, $"ends as the ship did: {end}");
                InGameAssert.IsTrue(Drawn(0) > 0, "the tank that stayed keeps its marks");
                InGameAssert.AreEqual(0, Drawn(2), "the dropped tank took its marks with it");
                GhostPlaybackLogic.ReduceGhostFidelity(state);
                InGameAssert.AreEqual(0, Drawn(0), "a far ghost draws no marks");
                GhostPlaybackLogic.RestoreGhostFidelity(state);
                InGameAssert.IsTrue(Drawn(0) > 0, "and has them back near");
                InGameAssert.AreEqual(0f, CoverAt(t0 + 45.0, 0), "clean when the replay starts again");
                InGameAssert.AreEqual(0, state.marks[0].VisibleOverlays().Count(), "nothing is drawn then");
                ParsekLog.Info(Tag, string.Format(IC, "scorch along the replay: early={0:F3} late={1:F3} end={2:F3}", early, late, end));
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Measures five ghosts of 20 parts each with all three marks: the build with and without them, and the frame without, with still and with growing marks")]
        public IEnumerator MarksStayCheap()
        {
            NeedsTheMod();
            const int ghosts = 5, pairs = 10, off = 0, still = 1, growing = 2;
            Transform camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera.transform : null;
            if (camera == null) InGameAssert.Skip("no flight camera");
            double t0 = Planetarium.GetUniversalTime();
            var roots = new List<GameObject>();
            try
            {
                Recording marked = Entry(t0, pairs, low: true), plain = Entry(t0, pairs, low: true);
                foreach (ConfigNode ship in new[] { plain.GhostVisualSnapshot, plain.VesselSnapshot })
                    foreach (ConfigNode part in ship.GetNodes("PART")) part.RemoveNodes("MODULE");
                // The first builds fill the caches.
                roots.Add(Build(plain, out _));
                roots.Add(Build(marked, out double firstMs));
                roots.Add(Build(plain, out double plainMs));
                foreach (GameObject root in roots) UnityEngine.Object.Destroy(root);
                roots.Clear();
                double markedMs = 0.0;
                var marks = new List<GhostMarks>();
                for (int i = 0; i < ghosts; i++)
                {
                    roots.Add(Build(marked, out double ms));
                    markedMs += ms / ghosts;
                    roots[i].transform.position = camera.position + camera.forward * 25f + camera.right * 3f * (i - ghosts / 2) + camera.up * 10f;
                    roots[i].SetActive(true);
                    marks.Add(roots[i].GetComponent<GhostMarks>());
                    InGameAssert.IsNotNull(marks[i], "ghost " + i.ToString(IC) + " has marks");
                }
                var frameMs = new double[3];
                var ownMs = new double[3];
                int drawn = 0, grown = 0, all = marks.Sum(m => m.MarkCount);
                InGameAssert.IsTrue(all >= ghosts * pairs * 3, "every tank has its three marks: " + all.ToString(IC));
                for (int round = 0; round < 9; round++)
                {
                    int mode = round % 3;
                    double From(int frame) => t0 + (mode == still ? 150.0 : 60.0 + frame * 0.5);
                    for (int settle = 0; settle < 15; settle++)
                    {
                        foreach (GhostMarks m in marks) m.Advance(From(0), mode == off ? double.MaxValue : 0.0);
                        yield return null;
                    }
                    if (mode == still) drawn = marks.Sum(m => m.VisibleOverlays().Count());
                    List<float> before = Covers(marks, pairs * 2);
                    var own = new Stopwatch();
                    float start = Time.realtimeSinceStartup;
                    for (int frame = 0; frame < 60; frame++)
                    {
                        own.Start();
                        foreach (GhostMarks m in marks) m.Advance(From(frame), mode == off ? double.MaxValue : 0.0);
                        own.Stop();
                        yield return null;
                    }
                    frameMs[mode] += (Time.realtimeSinceStartup - start) * 1000.0 / 60.0 / 3.0;
                    ownMs[mode] += own.Elapsed.TotalMilliseconds / 60.0 / 3.0;
                    if (mode == growing) grown = Covers(marks, pairs * 2).Zip(before, (now, then) => now - then).Count(d => d > 0.1f);
                }
                InGameAssert.IsTrue(drawn >= all, "every mark is drawn: " + drawn.ToString(IC));
                InGameAssert.AreEqual(all, grown, "every mark grew while it was timed");
                ParsekLog.Info(Tag, string.Format(IC,
                    "marks cost: ghosts={0} marks={1} drawn={2} grown={11} build plain={3:F1}ms first={4:F1}ms later={5:F1}ms " +
                    "frame off={6:F2}ms still={7:F2}ms growing={8:F2}ms own still={9:F3}ms growing={10:F3}ms",
                    ghosts, all, drawn, plainMs, firstMs, markedMs,
                    frameMs[off], frameMs[still], frameMs[growing], ownMs[still], ownMs[growing], grown));
            }
            finally
            {
                foreach (GameObject root in roots) if (root != null) UnityEngine.Object.Destroy(root);
            }
        }

        // The cover of every mark, 0 for one not drawn.
        private static List<float> Covers(List<GhostMarks> ghosts, int parts)
        {
            var covers = new List<float>();
            foreach (GhostMarks ghost in ghosts)
                for (int part = 0; part < parts; part++)
                    foreach (GhostMarkKind kind in Kinds)
                        covers.Add(ghost.TryGetDrawn(PidOf(part), kind, out GhostMarkShown shown) ? shown.cover : 0f);
            return covers;
        }

        private static GameObject Build(Recording rec, out double ms)
        {
            Stopwatch clock = Stopwatch.StartNew();
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_Marks");
            ms = clock.Elapsed.TotalMilliseconds;
            InGameAssert.IsNotNull(build?.root, "no ghost built");
            return build.root;
        }
    }
}
