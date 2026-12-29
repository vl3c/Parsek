using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Decal parts on a ghost (<see cref="GhostDecal"/>): the same picture in the same place as on the
    /// real ship, gone with the part it is on. Every cell skips when no loaded part is a decal.
    /// </summary>
    public class DecalPartGhostTests
    {
        private const string Category = "PartOverlays";
        private const string Tag = "DecalParts";
        private const string Tank = "fuelTank";
        private const string Decoupler = "Decoupler.1";
        private const float TankRadius = 0.625f;
        private const int Tile = 512;
        private const uint FirstPid = 100000u, PidStep = 1111u;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static List<AvailablePart> DecalParts()
        {
            List<AvailablePart> found = PartLoader.LoadedPartsList
                .Where(ap => ap?.partPrefab != null && GhostDecalPlan.FindDecalModule(ap.partConfig) != null).ToList();
            if (found.Count == 0) InGameAssert.Skip("no loaded part is a decal");
            return found;
        }

        private static AvailablePart WithModule(List<AvailablePart> decals, string moduleName)
        {
            AvailablePart found = decals.Find(ap => GhostDecalPlan.FindDecalModule(ap.partConfig).GetValue("name") == moduleName);
            InGameAssert.IsNotNull(found, "no loaded decal carries " + moduleName);
            return found;
        }

        private static List<string> SubtypesOf(AvailablePart decal)
            => (decal.partConfig.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == "ModuleB9PartSwitch")
                ?.GetNodes("SUBTYPE") ?? new ConfigNode[0]).Select(s => s.GetValue("name")).ToList();

        // The one sign that is taller than its part's first one, where the part has it: its size and tiling
        // are its own.
        private static string SignOf(AvailablePart decal)
        {
            List<string> subtypes = SubtypesOf(decal);
            return subtypes.Contains("door-danger") ? "door-danger" : subtypes[2];
        }

        private static PartModule ModuleOf(Part part)
        {
            foreach (PartModule m in part.Modules)
                if (m != null && GhostDecalPlan.IsDecalModule(m.moduleName)) return m;
            return null;
        }

        /// <summary>A saved decal part stuck on the side of an upright tank, its picture centred on the
        /// surface at <paramref name="height"/> towards <paramref name="outward"/>.</summary>
        private static ConfigNode OnTheTank(AvailablePart decal, uint flightId, int tankIndex, Vector3 tankCentre,
            Vector3 outward, float height, float scale, string subtype, params string[] fields)
        {
            const float depth = 0.2f;
            Transform root = decal.partPrefab.transform;
            Transform projector = decal.partPrefab.FindModelTransform("Decal-Projector");
            InGameAssert.IsNotNull(projector, decal.name + " has a projector");
            Quaternion projectorInPart = Quaternion.Inverse(root.rotation) * projector.rotation;
            Vector3 boxCentre = projector.GetComponent<MeshFilter>().sharedMesh.bounds.center;
            Vector3 centreInPart = root.InverseTransformPoint(projector.position)
                + projectorInPart * new Vector3(boxCentre.x * scale, boxCentre.y * scale, boxCentre.z * depth);
            Quaternion rotation = Quaternion.LookRotation(-outward, Vector3.up) * Quaternion.Inverse(projectorInPart);
            Vector3 position = tankCentre + outward * TankRadius + Vector3.up * height - rotation * centreInPart;

            ConfigNode node = GhostCoOrbitalRig.AuthorPartNode(decal, flightId, tankIndex, position, null, null,
                (module, name) =>
                {
                    if (name == "ModuleB9PartSwitch" && subtype != null) module.AddValue("currentSubtype", subtype);
                    if (!GhostDecalPlan.IsDecalModule(name)) return;
                    module.AddValue("scale", scale.ToString("R", IC));
                    module.AddValue("depth", depth.ToString("R", IC));
                    module.AddValue("opacity", "0.9");
                    module.AddValue("cutoff", "0.1");
                    module.AddValue("wear", "80");
                    for (int i = 0; i + 1 < fields.Length; i += 2) module.AddValue(fields[i], fields[i + 1]);
                });
            node.SetValue("rotation", KSPUtil.WriteQuaternion(rotation), true);
            node.SetValue("srfN", "srfAttach, " + tankIndex.ToString(IC), true);
            return node;
        }

        private static ConfigNode ShipNode(string name, Vessel near, List<ConfigNode> parts)
        {
            Orbit src = near.orbit;
            return ProtoVessel.CreateVesselNode(name, VesselType.Probe, new Orbit(src.inclination, src.eccentricity,
                src.semiMajorAxis, src.LAN, src.argumentOfPeriapsis, src.meanAnomalyAtEpoch, src.epoch, src.referenceBody),
                0, parts.ToArray());
        }

        // Through the stock method, not the databaseTexture field: the tests that walk the compiled
        // code cannot resolve a field of GameDatabase against the reference DLLs of CI.
        private static string OtherFlag()
        {
            string ships = HighLogic.CurrentGame?.flagURL;
            GameDatabase.TextureInfo other = GameDatabase.Instance.GetAllTexturesInFolder("Squad/Flags/")
                .Find(t => t.name != ships && t.name != "Squad/Flags/default");
            InGameAssert.IsNotNull(other, "a second stock flag");
            return other.name;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Flags, a text and signs on a real tank and on its ghost: same meshes, same place, same material, no paper card, and the same picture (Screenshots/decals-real-and-replay.png)")]
        public IEnumerator TheGhostOfARealTankWearsItsDecals()
        {
            List<AvailablePart> decals = DecalParts();
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.LandedOrSplashed) InGameAssert.Skip("needs a ship in orbit");

            AvailablePart flag = WithModule(decals, GhostDecalPlan.FlagModuleName);
            AvailablePart text = WithModule(decals, GhostDecalPlan.TextModuleName);
            List<AvailablePart> signs = decals.Where(d => SubtypesOf(d).Count > 2).ToList();
            InGameAssert.IsTrue(signs.Count > 0, "a decal with several signs");
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(4 + signs.Count);
            var parts = new List<ConfigNode>
            {
                GhostCoOrbitalRig.AuthorPartNode(PartLoader.getPartInfoByName(Tank), ids[0], 0, Vector3.zero, null, null, null),
                OnTheTank(flag, ids[1], 0, Vector3.zero, Vector3.back, 0.55f, 0.4f, null,
                    GhostDecalPlan.FlagUrlField, OtherFlag(), GhostDecalPlan.CustomFlagField, "True"),
                OnTheTank(flag, ids[2], 0, Vector3.zero, Vector3.back, 0f, 0.4f, null),
                OnTheTank(text, ids[3], 0, Vector3.zero, Vector3.back, -0.55f, 0.25f, null, "text", "Kerbin+7",
                    "fontName", "Noto Sans", "fillColor", "#D02020FF", "outlineColor", "#FFFFFFFF",
                    "fillEnabled", "True", "outlineEnabled", "True", "outlineWidth", "0.15"),
            };
            for (int i = 0; i < signs.Count; i++)
                parts.Add(OnTheTank(signs[i], ids[4 + i], 0, Vector3.zero, Vector3.right, 0.55f - 0.5f * i, 0.4f,
                    SignOf(signs[i])));

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            PartParityCapture camera = null;
            try
            {
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(ShipNode("parsektest-decals", active, parts), active, 120.0, "decals", Tag);
                InGameAssert.IsTrue(pid != 0, "the tank was spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "decals", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the tank loaded");
                for (float end = Time.time + 2f; Time.time < end;) yield return null;
                InGameAssert.AreEqual(parts.Count, real.parts.Count, "every decal stayed on the tank");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-decals",
                    "ParsekTest_Decals", out ghost, out string failed), "ghost built: " + failed);
                // The builder leaves a ghost switched off; its decals show once it is on.
                ghost.Build.root.SetActive(true);
                foreach (Part part in real.parts.Where(p => ModuleOf(p) != null)) CompareDecal(part, ghost.Build.root);
                camera = PartParityCapture.Create(Tile);
                ComparePictures(real, ghost.Build.root, camera);
            }
            finally
            {
                camera?.Dispose();
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static void CompareDecal(Part real, GameObject ghostRoot)
        {
            string what = real.partInfo.name + " " + real.persistentId.ToString(IC);
            PartModule module = ModuleOf(real);
            Transform ghostPart = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.persistentId);
            GhostDecal decal = ghostPart != null ? ghostPart.GetComponent<GhostDecal>() : null;
            InGameAssert.IsNotNull(decal, what + ": the ghost has the decal");
            InGameAssert.AreEqual(0, ghostPart.GetComponentsInChildren<Renderer>(true).Length, what + ": no paper card or projector");
            InGameAssert.IsTrue(decal.Overlays.Count > 0, what + ": it lies on something");

            var live = new List<(string mesh, MaterialPropertyBlock block)>();
            foreach (object target in (IEnumerable)ProceduralPartCopy.Get(module, "_targets"))
                if (ProceduralPartCopy.Get(target, "_projectionEnabled") is bool on && on)
                    live.Add((((Transform)ProceduralPartCopy.Get(target, "target")).name,
                        (MaterialPropertyBlock)ProceduralPartCopy.Get(target, "_decalMPB")));
            var own = new MaterialPropertyBlock();
            float worst = 0f;
            foreach (MeshRenderer overlay in decal.Overlays)
            {
                overlay.GetPropertyBlock(own);
                string mesh = overlay.transform.parent.name;
                List<float> off = live.Where(l => l.mesh == mesh).Select(l => Apart(l.block, own)).ToList();
                InGameAssert.IsTrue(off.Count > 0, $"{what}: the real decal is not on '{mesh}'");
                worst = Mathf.Max(worst, off.Min());
            }
            InGameAssert.IsTrue(worst < 0.02f, $"{what}: laid {worst.ToString("F4", IC)} of its size away from the real one");
            string looks = MaterialDifference((Material)ProceduralPartCopy.Get(module, "_decalMaterial"), decal.Overlays[0].sharedMaterial);
            InGameAssert.AreEqual("", looks, what + ": material");
            ParsekLog.Info(Tag, string.Format(IC, "real and ghost decal alike: {0} meshes={1} realMeshes={2} worst={3:F5}",
                what, decal.Overlays.Count, live.Count, worst));
        }

        private static float Apart(MaterialPropertyBlock a, MaterialPropertyBlock b)
        {
            Matrix4x4 m = a.GetMatrix("_ProjectionMatrix"), n = b.GetMatrix("_ProjectionMatrix");
            float worst = Mathf.Max((a.GetVector("_DecalNormal") - b.GetVector("_DecalNormal")).magnitude,
                (a.GetVector("_DecalTangent") - b.GetVector("_DecalTangent")).magnitude);
            for (int i = 0; i < 16; i++) worst = Mathf.Max(worst, Mathf.Abs(m[i] - n[i]));
            return worst;
        }

        private static string MaterialDifference(Material real, Material ghost)
        {
            var text = new StringBuilder();
            void Same(string name, object a, object b)
            {
                if (!Equals(a, b)) text.Append(name).Append(": ").Append(a).Append(" / ").Append(b).Append("; ");
            }
            Same("shader", real.shader.name, ghost.shader.name);
            Same("keywords", string.Join(" ", real.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal)),
                string.Join(" ", ghost.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal)));
            foreach (string t in real.GetTexturePropertyNames())
            {
                Same(t, real.GetTexture(t), ghost.GetTexture(t));
                Same(t + " scale", real.GetTextureScale(t).ToString("F4"), ghost.GetTextureScale(t).ToString("F4"));
                Same(t + " offset", real.GetTextureOffset(t).ToString("F4"), ghost.GetTextureOffset(t).ToString("F4"));
            }
            foreach (string f in new[] { "_Cutoff", "_DecalOpacity", "_EdgeWearStrength", "_OutlineWidth", "_Shininess", "_Cull", "_ZWrite" })
                if (real.HasProperty(f)) Same(f, real.GetFloat(f).ToString("F4", IC), ghost.GetFloat(f).ToString("F4", IC));
            foreach (string c in new[] { "_Color", "_DecalColor", "_OutlineColor", "_SpecColor" })
                if (real.HasProperty(c)) Same(c, real.GetColor(c), ghost.GetColor(c));
            InGameAssert.IsNotNull(ghost.GetTexture("_Decal"), "the ghost's decal has a picture");
            return text.ToString();
        }

        // The mod draws a decal into every camera, so the real ones are switched off while the ghost is
        // photographed in their place.
        private static void ComparePictures(Vessel real, GameObject ghostRoot, PartParityCapture camera)
        {
            Transform tank = real.rootPart.transform;
            Transform ghostTank = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.rootPart.persistentId);
            Transform root = ghostRoot.transform;
            root.SetParent(null, true);
            root.rotation = tank.rotation * Quaternion.Inverse(ghostTank.rotation) * root.rotation;
            root.position += tank.position - ghostTank.position;

            List<Renderer> realShip = real.parts.SelectMany(p => p.GetComponentsInChildren<Renderer>(false)).Distinct().ToList();
            List<Renderer> withDecals = ghostRoot.GetComponentsInChildren<Renderer>(false).Where(r => !(r is ParticleSystemRenderer)).ToList();
            List<Renderer> bare = withDecals.Where(r => r.name != GhostNotHull.DecalObjectName).ToList();
            InGameAssert.IsTrue(bare.Count > 0 && bare.Count < withDecals.Count, "the ghost draws a hull and decals");
            List<Renderer> all = realShip.Concat(withDecals).ToList();
            int layers = all.Aggregate(1, (mask, r) => mask | 1 << r.gameObject.layer);
            List<PartModule> modules = real.parts.Select(ModuleOf).Where(m => m != null).ToList();
            PartParityAabb box = PartParityAabb.FromMinMax(new[] { -0.7, -1.0, -0.7 }, new[] { 0.7, 1.0, 0.7 });

            var rows = new List<byte[][]>();
            var problems = new List<string>();
            foreach (string view in new[] { TestCommandPartParitySweep.ViewSideA, TestCommandPartParitySweep.ViewSideB, TestCommandPartParitySweep.ViewHero })
            {
                PartParityViewShot shown = camera.CaptureSides(tank, box, 1.1, view, all, new IList<Renderer>[] { realShip }, layers);
                PartParityViewShot off;
                foreach (PartModule m in modules) ProceduralPartCopy.Set(m, "_isAttached", false);
                try
                {
                    off = camera.CaptureSides(tank, box, 1.1, view, all, new IList<Renderer>[] { realShip, withDecals, bare }, layers);
                }
                finally
                {
                    foreach (PartModule m in modules) ProceduralPartCopy.Set(m, "_isAttached", true);
                }
                InGameAssert.IsTrue(shown.Error == null && off.Error == null, view + ": " + shown.Error + off.Error);
                byte[] realPicture = shown.Sides[0], ghostPicture = off.Sides[1];
                rows.Add(new[] { realPicture, ghostPicture, off.Sides[2] });

                int realPx = 0, ghostPx = 0, either = 0, oneOnly = 0, otherColour = 0;
                for (int p = 0; p < Tile * Tile; p++)
                {
                    bool onReal = Differ(realPicture, off.Sides[0], p) > 40, onGhost = Differ(ghostPicture, off.Sides[2], p) > 40;
                    if (onReal) realPx++;
                    if (onGhost) ghostPx++;
                    if (!onReal && !onGhost) continue;
                    either++;
                    if (onReal != onGhost) oneOnly++;
                    if (Differ(realPicture, ghostPicture, p) > 120) otherColour++;
                }
                string measured = string.Format(IC, "decal picture {0}: realPx={1} ghostPx={2} oneOnly={3} otherColour={4}",
                    view, realPx, ghostPx, oneOnly, otherColour);
                ParsekLog.Info(Tag, measured);
                if (realPx < 1000 || oneOnly > 0.1 * either || otherColour > 0.05 * either) problems.Add(measured);
            }
            byte[] sheet = PartParityImage.BuildAtlas(rows.ToArray(), 3, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, "decals-real-and-replay.png"), Tag);
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems));
        }

        private static int Differ(byte[] a, byte[] b, int pixel)
        {
            int at = pixel * 4;
            return Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2]);
        }

        // A tank, a decoupler and a second tank, with decals on both tanks: pids 0, 1, 2, then the decals.
        private static Recording TwoStages(AvailablePart decal, double t0, int decalsPerTank)
        {
            AvailablePart tank = PartLoader.getPartInfoByName(Tank), decoupler = PartLoader.getPartInfoByName(Decoupler);
            InGameAssert.IsTrue(tank != null && decoupler != null, "the stock tank and decoupler");
            Vector3 below = Vector3.down * 2.1f;
            var parts = new List<ConfigNode>
            {
                GhostCoOrbitalRig.AuthorPartNode(tank, 1, 0, Vector3.zero, new Dictionary<string, int> { { "bottom", 1 } }, null, null),
                GhostCoOrbitalRig.AuthorPartNode(decoupler, 2, 0, below * 0.5f,
                    new Dictionary<string, int> { { "top", 0 }, { "bottom", 2 } }, null, null),
                GhostCoOrbitalRig.AuthorPartNode(tank, 3, 1, below, new Dictionary<string, int> { { "top", 1 } }, null, null),
            };
            for (int stage = 0; stage < 2; stage++)
                for (int i = 0; i < decalsPerTank; i++)
                    parts.Add(OnTheTank(decal, (uint)(parts.Count + 1), stage * 2, below * stage,
                        Quaternion.Euler(0f, 360f * i / decalsPerTank, 0f) * Vector3.back, 0f, 0.3f, null));
            Recording rec = ModPartModuleGhostTests.Fixture(tank.partPrefab, t0);
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("name", "parsektest-decal-stages");
            for (int i = 0; i < parts.Count; i++)
            {
                parts[i].SetValue("persistentId", PidOf(i).ToString(IC), true);
                ship.AddNode(parts[i]);
            }
            rec.GhostVisualSnapshot = ship;
            rec.VesselSnapshot = ship.CreateCopy();
            return rec;
        }

        private static uint PidOf(int index) => FirstPid + (uint)index * PidStep;

        private static bool IsDrawn(GhostPlaybackState state, int decalIndex)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, PidOf(decalIndex));
            GhostDecal decal = part != null ? part.GetComponent<GhostDecal>() : null;
            InGameAssert.IsNotNull(decal, "the ghost has decal " + decalIndex.ToString(IC));
            InGameAssert.IsTrue(decal.Overlays.Count > 0, "decal " + decalIndex.ToString(IC) + " lies on something");
            return decal.Overlays.Any(o => o != null && o.enabled && !o.forceRenderingOff && o.gameObject.activeInHierarchy);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A decal leaves the replay with the stage it is on or with its own part, stays on the other stage, and a far ghost's reduced look brings back only what was there")]
        public void ADecalGoesWithThePartItIsOn()
        {
            AvailablePart flag = WithModule(DecalParts(), GhostDecalPlan.FlagModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = TwoStages(flag, t0, 2);
            rec.PartEvents.Add(new PartEvent
                { ut = t0 + 100.0, partPersistentId = PidOf(1), eventType = PartEventType.Decoupled, partName = Decoupler });
            rec.PartEvents.Add(new PartEvent
                { ut = t0 + 200.0, partPersistentId = PidOf(3), eventType = PartEventType.Destroyed, partName = flag.name });
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                state.partTree = GhostVisualBuilder.BuildPartSubtreeMap(rec.GhostVisualSnapshot);
                state.SetDecoupleSnapshot(rec.GhostVisualSnapshot);
                state.logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(rec.GhostVisualSnapshot);
                state.ghost.SetActive(true);
                string Drawn() => string.Join(",", new[] { 3, 4, 5, 6 }.Select(i => IsDrawn(state, i) ? "on" : "off"));

                ModPartModuleGhostTests.Play(rec, state, t0 + 50.0);
                InGameAssert.AreEqual("on,on,on,on", Drawn(), "both stages wear their decals");
                ModPartModuleGhostTests.Play(rec, state, t0 + 101.0);
                InGameAssert.AreEqual("on,on,off,off", Drawn(), "the dropped stage took its decals with it");
                GhostPlaybackLogic.ReduceGhostFidelity(state);
                InGameAssert.AreEqual("off,off,off,off", Drawn(), "a far ghost draws no decals");
                ModPartModuleGhostTests.Play(rec, state, t0 + 201.0);
                GhostPlaybackLogic.RestoreGhostFidelity(state);
                InGameAssert.AreEqual("off,on,off,off", Drawn(), "back near, all but the decal that was destroyed meanwhile");
                ParsekLog.Info(Tag, "decals follow their parts");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every decal part, in every sign it offers, gives a ghost a picture")]
        public IEnumerator EveryDecalHasAPictureForAGhost()
        {
            int looks = 0;
            double worstMs = 0.0;
            foreach (AvailablePart decal in DecalParts())
            {
                List<string> subtypes = SubtypesOf(decal);
                if (subtypes.Count == 0) subtypes.Add(null);
                foreach (string subtype in subtypes)
                {
                    ConfigNode node = OnTheTank(decal, 1, 0, Vector3.zero, Vector3.back, 0f, 0.3f, subtype);
                    Stopwatch clock = Stopwatch.StartNew();
                    GhostDecalLook look = GhostDecalCopies.Resolve(decal.partPrefab, node, decal.name, 1);
                    worstMs = Math.Max(worstMs, clock.Elapsed.TotalMilliseconds);
                    string what = decal.name + " " + subtype;
                    InGameAssert.IsTrue(look != null && !look.Failed, what + ": no look");
                    InGameAssert.IsNotNull(look.material.GetTexture("_Decal"), what + ": no picture");
                    looks++;
                }
                yield return null;
            }
            ParsekLog.Info(Tag, string.Format(IC, "every decal has a picture: looks={0} slowest={1:F1}ms", looks, worstMs));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Measures five ghosts of 40 decals each: the build with and without decals, and the frame with and without them drawn")]
        public IEnumerator ManyDecalsStayCheap()
        {
            const int ghosts = 5, perTank = 20;
            AvailablePart flag = WithModule(DecalParts(), GhostDecalPlan.FlagModuleName);
            Transform camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera.transform : null;
            if (camera == null) InGameAssert.Skip("no flight camera");
            double t0 = Planetarium.GetUniversalTime();
            var roots = new List<GameObject>();
            try
            {
                Recording plain = TwoStages(flag, t0, 0), decorated = TwoStages(flag, t0, perTank);
                // The first builds fill the caches.
                roots.Add(Build(plain, out _));
                roots.Add(Build(decorated, out double firstMs));
                roots.Add(Build(plain, out double plainMs));
                foreach (GameObject root in roots) UnityEngine.Object.Destroy(root);
                roots.Clear();
                double decoratedMs = 0.0;
                for (int i = 0; i < ghosts; i++)
                {
                    roots.Add(Build(decorated, out double ms));
                    decoratedMs += ms / ghosts;
                    roots[i].transform.position = camera.position + camera.forward * 25f + camera.right * 3f * (i - ghosts / 2);
                    roots[i].SetActive(true);
                }
                List<Renderer> decals = roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(true))
                    .Where(r => r.name == GhostNotHull.DecalObjectName).ToList();
                InGameAssert.IsTrue(decals.Count >= ghosts * 2 * perTank, "every decal lies on its tank: " + decals.Count.ToString(IC));
                var frameMs = new double[2];
                for (int round = 0; round < 6; round++)
                {
                    foreach (Renderer r in decals) r.enabled = round % 2 == 1;
                    for (int settle = 0; settle < 5; settle++) yield return null;
                    float start = Time.realtimeSinceStartup;
                    for (int frame = 0; frame < 60; frame++) yield return null;
                    frameMs[round % 2] += (Time.realtimeSinceStartup - start) * 1000.0 / 60.0 / 3.0;
                }
                ParsekLog.Info(Tag, string.Format(IC,
                    "many decals: ghosts={0} drawn={1} build plain={2:F1}ms first={3:F1}ms later={4:F1}ms frame off={5:F2}ms on={6:F2}ms",
                    ghosts, decals.Count, plainMs, firstMs, decoratedMs, frameMs[0], frameMs[1]));
            }
            finally
            {
                foreach (GameObject root in roots) if (root != null) UnityEngine.Object.Destroy(root);
            }
        }

        private static GameObject Build(Recording rec, out double ms)
        {
            Stopwatch clock = Stopwatch.StartNew();
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_ManyDecals");
            ms = clock.Elapsed.TotalMilliseconds;
            InGameAssert.IsNotNull(build?.root, "no ghost built");
            return build.root;
        }
    }
}
