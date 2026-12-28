using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The view through the eyes of a ghost kerbal outside a ship (docs/dev/design-far-watch.md 7.11), on
    /// ghosts built through the real pipeline from a one-part snapshot of each loaded kerbal suit.
    /// </summary>
    public class KerbalEyesInGameTests
    {
        private const string Category = "KerbalEyes";
        private const string Tag = "KerbalEyes";
        private const int Tile = 256;
        /// <summary>Up from the vessel the test runs on, which would stand in the picture.</summary>
        private const float SheetHeight = 60f;
        private static readonly string[] Looks = { "ahead", "down", "left", "right", "up" };
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        private static List<AvailablePart> Suits()
        {
            List<AvailablePart> suits = PartLoader.LoadedPartsList
                .Where(p => p?.partPrefab != null && p.partPrefab.FindModuleImplementing<KerbalEVA>() != null)
                .ToList();
            if (suits.Count == 0) InGameAssert.Skip("no loaded part carries KerbalEVA");
            return suits;
        }

        private static bool Drawn(Renderer r)
            => r.enabled && !r.forceRenderingOff && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "On every suit the view takes the head, helmet and neck ring out of the picture and nothing else, keeps their shadow, and gives all of it back")]
        public void EverySuitsHeadLeavesThePictureAndComesBack()
        {
            double t0 = Planetarium.GetUniversalTime();
            foreach (AvailablePart suit in Suits())
                ModPartModuleGhostTests.WithGhost(ModPartModuleGhostTests.Fixture(suit.name, t0), state =>
                {
                    if (!state.ghost.activeSelf) state.ghost.SetActive(true);
                    GhostKerbalRig rig = state.ghost.GetComponentInChildren<GhostKerbalRig>(true);
                    InGameAssert.IsNotNull(rig, suit.name + ": the ghost has no kerbal rig");
                    Transform part = rig.transform;
                    Renderer[] all = part.GetComponentsInChildren<Renderer>(true);
                    List<bool> drawnBefore = all.Select(Drawn).ToList();
                    List<ShadowCastingMode> shadowsBefore = all.Select(r => r.shadowCastingMode).ToList();
                    Renderer body = rig.DrawnFor(rig.prefab.bodyMesh.transform)?.GetComponent<Renderer>();
                    InGameAssert.IsTrue(body != null && Drawn(body), suit.name + ": the ghost has no body mesh");

                    var view = new WatchKerbalView();
                    InGameAssert.IsTrue(view.Ensure(part), suit.name + ": no eyes found");
                    List<Renderer> gone = all.Where((r, i) => drawnBefore[i] && !Drawn(r)).ToList();
                    InGameAssert.IsTrue(view.Place(part, out Vector3 eyes, out Quaternion turn), suit.name + ": no view");
                    Vector3 inBody = part.InverseTransformPoint(eyes);
                    ParsekLog.Info(Tag, string.Format(Ic, "head: part={0} meshes={1} hidden={2} eyes=({3:F3},{4:F3},{5:F3}) left={6}",
                        suit.name, all.Length, gone.Count, inBody.x, inBody.y, inBody.z,
                        string.Join(",", all.Where(Drawn).Select(r => r.name).Distinct().ToArray())));

                    InGameAssert.IsTrue(Drawn(body), suit.name + ": his body is gone too");
                    Transform helmet = rig.DrawnFor(rig.prefab.helmetTransform);
                    InGameAssert.IsTrue(helmet != null && !helmet.GetComponentsInChildren<Renderer>(false).Any(Drawn),
                        suit.name + ": his helmet is in the picture");
                    // Eyes, pupils, teeth and head: seven or eight meshes in stock's suits.
                    InGameAssert.IsTrue(gone.OfType<SkinnedMeshRenderer>().Count() >= 8, suit.name + ": only " + gone.Count + " meshes hidden");
                    InGameAssert.IsTrue(all.Where((r, i) => gone.Contains(r) && shadowsBefore[i] != ShadowCastingMode.Off)
                            .All(r => r.enabled && !r.forceRenderingOff && r.shadowCastingMode == ShadowCastingMode.ShadowsOnly),
                        suit.name + ": his shadow loses its head");
                    InGameAssert.IsTrue(Mathf.Abs(inBody.x) < 0.03f && inBody.y > 0.1f && inBody.y < 0.6f && inBody.z > 0f,
                        suit.name + ": his eyes are at " + inBody.ToString("F3"));
                    InGameAssert.IsTrue(Quaternion.Angle(turn, part.rotation) < 0.1f, suit.name + ": he does not look ahead");

                    view.ShowHead();
                    for (int i = 0; i < all.Length; i++)
                        InGameAssert.IsTrue(Drawn(all[i]) == drawnBefore[i] && all[i].shadowCastingMode == shadowsBefore[i],
                            suit.name + ": " + all[i].name + " did not come back as it was");
                });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Draws what a kerbal in every suit sees of himself to Screenshots/kerbal-eyes.png: nothing straight ahead, his own suit when he looks down")]
        public IEnumerator WhatHeSeesOfHimselfIsDrawnToASheet()
        {
            double t0 = Planetarium.GetUniversalTime();
            List<AvailablePart> suits = Suits();
            var rows = new byte[suits.Count][][];
            var faults = new List<string>();
            for (int s = 0; s < suits.Count; s++)
            {
                AvailablePart suit = suits[s];
                rows[s] = new byte[Looks.Length][];
                Recording rec = ModPartModuleGhostTests.Fixture(suit.name, t0);
                rec.ExplicitEndUT = t0 + 60.0;
                ModPartModuleGhostTests.AddEvent(rec, t0, PartEventType.EvaMotionChanged, (float)(int)EvaMotion.Idle);
                GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_KerbalEyes");
                InGameAssert.IsNotNull(build?.root, suit.name + ": no ghost built");
                var view = new WatchKerbalView();
                var holder = new GameObject("ParsekTest_KerbalEyesCamera");
                var target = new RenderTexture(Tile, Tile, 24, RenderTextureFormat.ARGB32);
                try
                {
                    var state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName };
                    GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
                    if (!build.root.activeSelf) build.root.SetActive(true);
                    Transform vessel = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.transform : null;
                    if (vessel != null) build.root.transform.position = vessel.position + vessel.up * SheetHeight;
                    GhostKerbalRig rig = build.root.GetComponentInChildren<GhostKerbalRig>(true);
                    InGameAssert.IsNotNull(rig, suit.name + ": the ghost has no kerbal rig");
                    Transform part = rig.transform;
                    GhostKerbalAnimator.Apply(state, rec, t0 + 2.0, GhostPlaybackLogic.ReplayWouldPlant);
                    InGameAssert.IsTrue(view.Ensure(part), suit.name + ": no eyes found");
                    // A skinned mesh takes its bones' new places once a frame.
                    yield return new WaitForEndOfFrame();
                    Camera camera = holder.AddComponent<Camera>();
                    camera.enabled = false;
                    camera.targetTexture = target;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.magenta;
                    camera.cullingMask = 1 << build.root.layer | 1 << part.gameObject.layer;
                    camera.fieldOfView = 60f;
                    camera.nearClipPlane = 0.08f;
                    camera.farClipPlane = 5f;
                    var seen = new string[Looks.Length];
                    for (int l = 0; l < Looks.Length; l++)
                    {
                        view.ResetLook();
                        InGameAssert.IsTrue(view.TryTurnHeadToLimit(Looks[l], out _, out _), "look " + Looks[l]);
                        InGameAssert.IsTrue(view.Place(part, out Vector3 eyes, out Quaternion turn), suit.name + ": no view");
                        holder.transform.SetPositionAndRotation(eyes, turn);
                        camera.Render();
                        rows[s][l] = ReadPicture(target, out float whole, out float middle);
                        seen[l] = string.Format(Ic, "{0}={1:F3}/{2:F3}", Looks[l], whole, middle);
                        if (Looks[l] == "ahead" && middle > 0.01f) faults.Add(suit.name + " sees himself ahead " + seen[l]);
                        if (Looks[l] == "down" && whole < 0.05f) faults.Add(suit.name + " sees nothing of himself below " + seen[l]);
                    }
                    // Share of the whole picture and of its middle third that his own suit fills.
                    ParsekLog.Info(Tag, "sees himself: part=" + suit.name + " " + string.Join(" ", seen));
                }
                finally
                {
                    view.ShowHead();
                    Object.Destroy(holder);
                    target.Release();
                    Object.Destroy(target);
                    Object.Destroy(build.root);
                }
            }
            byte[] sheet = PartParityImage.BuildAtlas(rows, Looks.Length, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, "kerbal-eyes.png"), Tag);
            ParsekLog.Info(Tag, "sheet drawn: suits=" + suits.Count.ToString(Ic) + " looks=" + string.Join(",", Looks));
            InGameAssert.IsTrue(faults.Count == 0, string.Join("; ", faults.ToArray()));
        }

        // Top row first as BuildAtlas takes it, and the shares of the picture and of its middle third that are not background.
        private static byte[] ReadPicture(RenderTexture target, out float whole, out float middle)
        {
            RenderTexture before = RenderTexture.active;
            var copy = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, Tile, Tile), 0, 0);
            copy.Apply();
            RenderTexture.active = before;
            byte[] raw = copy.GetRawTextureData();
            Object.Destroy(copy);
            var pixels = new byte[raw.Length];
            for (int y = 0; y < Tile; y++)
                System.Buffer.BlockCopy(raw, (Tile - 1 - y) * Tile * 4, pixels, y * Tile * 4, Tile * 4);
            int all = 0, inMiddle = 0;
            for (int y = 0; y < Tile; y++)
                for (int x = 0; x < Tile; x++)
                {
                    int i = 4 * (y * Tile + x);
                    if (pixels[i] > 250 && pixels[i + 1] < 5 && pixels[i + 2] > 250) continue;
                    all++;
                    if (x >= Tile / 3 && x < 2 * Tile / 3 && y >= Tile / 3 && y < 2 * Tile / 3) inMiddle++;
                }
            whole = all / (float)(Tile * Tile);
            middle = inMiddle * 9f / (Tile * Tile);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return pixels;
        }
    }
}
