using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The replayed lines and cables (design docs/parsek-flight-recorder-design.md section 4.17), drawn
    /// between two ghosts built through the real pipeline.
    /// </summary>
    public class GhostCableInGameTests
    {
        private const string Category = "GhostCables";
        private const string KasCategory = "GhostKasLinks";
        private const string Tag = "GhostCableTest";
        private const string CableObject = "Parsek_GhostCable";
        private const string PartName = "probeCoreOcto2.v2";
        /// <summary>Up from the vessel the test runs on, which would stand in the picture.</summary>
        private const float HeightMeters = 60f;
        private const float ApartMeters = 6f;
        private const int Tile = 512;
        private const uint FarPart = 200000u;
        private static readonly string FarGuid = Guid.NewGuid().ToString("N");
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        private static List<GameObject> CablesInScene()
            => UnityEngine.Object.FindObjectsOfType<MeshRenderer>().Select(r => r.gameObject)
                .Where(o => o.name == CableObject && o.activeInHierarchy).ToList();

        private static SegmentEvent Held(double ut, bool line, float length, bool hangs)
        {
            var state = new CableState
            {
                mod = CableTrack.KspTethers, line = line, length = length, hangs = hangs, isNew = true,
                near = new CableEnd { partPid = 100000u, pos = new Vector3(0.3f, 0f, 0f), normal = Vector3.right },
                farShipPid = FarPart, farShipGuid = FarGuid,
                far = new CableEnd { partPid = FarPart, pos = new Vector3(-0.3f, 0f, 0f), normal = Vector3.left },
            };
            return new SegmentEvent { ut = ut, type = SegmentEventType.CableHeld, details = CableTrack.Format(state) };
        }

        /// <summary>Two one-part flights of one mission; the far one has its own part id and launch guid.</summary>
        private static void TwoShips(string nearPart, string farPart, double t0, out Recording near, out Recording far)
        {
            near = ModPartModuleGhostTests.Fixture(nearPart, t0);
            far = ModPartModuleGhostTests.Fixture(farPart, t0);
            near.TreeId = far.TreeId = "parsektest-cables";
            near.RecordedVesselGuid = Guid.NewGuid().ToString("N");
            far.RecordedVesselGuid = FarGuid;
            far.VesselPersistentId = FarPart;
            foreach (ConfigNode snapshot in new[] { far.GhostVisualSnapshot, far.VesselSnapshot })
                snapshot.GetNode("PART").SetValue("persistentId", FarPart.ToString(Ic));
        }

        private static void WriteSheet(byte[][][] tiles, string file)
        {
            byte[] sheet = PartParityImage.BuildAtlas(tiles, tiles[0].Length, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, file), Tag);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A recorded cable is drawn from ghost to ghost while it hangs, not before, not after, and not when the far ship is at another moment; pictures in Screenshots/ghost-cables.png")]
        public IEnumerator ACableIsDrawnBetweenTwoGhosts()
        {
            if (MapView.MapIsEnabled) InGameAssert.Skip("the map is open");
            double t0 = Planetarium.GetUniversalTime();
            TwoShips(PartName, PartName, t0, out Recording near, out Recording far);
            // Floating with slack, taut, hanging.
            near.SegmentEvents.Add(Held(t0 + 10.0, true, 8f, false));
            near.SegmentEvents.Add(Held(t0 + 20.0, true, 5.4f, false));
            near.SegmentEvents.Add(Held(t0 + 30.0, true, 8f, true));
            string key = CableTrack.KeyOf(CableTrack.Read(near.SegmentEvents, out _)[0].state);
            near.SegmentEvents.Add(new SegmentEvent { ut = t0 + 40.0, type = SegmentEventType.CableReleased, details = CableTrack.FormatRelease(key) });

            GhostBuildResult a = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(near, "ParsekTest_CableNear");
            GhostBuildResult b = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(far, "ParsekTest_CableFar");
            InGameAssert.IsTrue(a?.root != null && b?.root != null, "no ghosts built");
            var cables = new GhostCables(GhostVisualBuilder.FindGhostPartTransform);
            PartParityCapture camera = PartParityCapture.Create(Tile);
            var tiles = new byte[1][][] { new byte[3][] };
            try
            {
                Vessel here = FlightGlobals.ActiveVessel;
                Vector3 at = here.transform.position + here.transform.up * HeightMeters;
                a.root.transform.SetPositionAndRotation(at, here.transform.rotation);
                b.root.transform.SetPositionAndRotation(at + here.transform.right * ApartMeters, here.transform.rotation);
                a.root.SetActive(true);
                b.root.SetActive(true);
                var stateA = new GhostPlaybackState { ghost = a.root, recordingId = near.RecordingId };
                var stateB = new GhostPlaybackState { ghost = b.root, recordingId = far.RecordingId };
                var ghosts = new Dictionary<int, GhostPlaybackState> { { 0, stateA }, { 1, stateB } };
                var more = new Dictionary<int, List<GhostPlaybackState>>();
                var rows = new List<Recording> { near, far };
                int before = CablesInScene().Count;
                // As far into a game as a real one: an undrawn cable must not be built again each frame.
                int frame = 100000;
                int DrawAt(double ut, double farUT)
                {
                    stateA.drawnUT = ut;
                    stateB.drawnUT = farUT;
                    cables.Draw(ghosts, more, rows, null, ++frame);
                    return CablesInScene().Count - before;
                }

                InGameAssert.AreEqual(0, DrawAt(t0 + 5.0, t0 + 5.0), "drawn before it is clipped on");
                double[] moments = { t0 + 15.0, t0 + 25.0, t0 + 35.0 };
                for (int i = 0; i < moments.Length; i++)
                {
                    InGameAssert.AreEqual(1, DrawAt(moments[i], moments[i]), "one cable at moment " + i);
                    GameObject drawn = CablesInScene().First(o => (o.transform.position - at).magnitude < 5f);
                    Mesh mesh = drawn.GetComponent<MeshFilter>().sharedMesh;
                    Bounds seen = drawn.GetComponent<MeshRenderer>().bounds;
                    InGameAssert.IsTrue(seen.size.magnitude > 5f && seen.size.magnitude < 16f, "its size is " + seen.size.ToString("F2"));
                    InGameAssert.IsTrue(drawn.GetComponentsInChildren<Collider>(true).Length == 0, "it has a collider");
                    ParsekLog.Info(Tag, string.Format(Ic, "cable at moment {0}: vertices={1} size={2}", i, mesh.vertexCount, seen.size.ToString("F2")));
                    yield return new WaitForEndOfFrame();
                    DrawAt(moments[i], moments[i]);
                    List<Renderer> all = a.root.GetComponentsInChildren<Renderer>(false).Concat(b.root.GetComponentsInChildren<Renderer>(false))
                        .Where(r => r is MeshRenderer).Concat(new Renderer[] { drawn.GetComponent<MeshRenderer>() }).ToList();
                    PartParityAabb box = PartParityAabb.FromMinMax(new[] { 0.0, -4.0, -4.0 }, new[] { (double)ApartMeters, 4.0, 4.0 });
                    PartParityViewShot shot = camera.CaptureSides(a.root.transform, box, 4.0, TestCommandPartParitySweep.ViewSideC,
                        all, new IList<Renderer>[] { all }, 1 << a.root.layer | 1);
                    InGameAssert.IsTrue(shot.Error == null, shot.Error);
                    tiles[0][i] = shot.Sides[0];
                }
                InGameAssert.AreEqual(0, DrawAt(t0 + 41.0, t0 + 41.0), "still drawn after it was let go");
                InGameAssert.AreEqual(0, DrawAt(t0 + 15.0, t0 + 100.0), "drawn to a ship at another moment of the flight");
                int built = cables.CountForTesting;
                b.root.SetActive(false);
                InGameAssert.AreEqual(0, DrawAt(t0 + 15.0, t0 + 15.0), "drawn to a ship that is gone");
                InGameAssert.IsTrue(built == 1 && cables.CountForTesting == 1, "an undrawn cable keeps its one object: " + built);
            }
            finally
            {
                cables.Clear();
                camera.Dispose();
                UnityEngine.Object.Destroy(a.root);
                UnityEngine.Object.Destroy(b.root);
            }
            WriteSheet(tiles, "ghost-cables.png");
            ParsekLog.Info(Tag, "sheet drawn: moments=3");
        }

        [InGameTest(Category = KasCategory, Scene = GameScenes.FLIGHT,
            Description = "A recorded KAS pipe joins two ghosts, whichever of the two recordings has it; the ghost's own parked pipe is hidden meanwhile and back after; pictures in Screenshots/ghost-kas-pipe.png")]
        public IEnumerator AKasPipeJoinsTwoGhosts()
        {
            const string source = "KAS.TJ1", target = "KAS.JS1";
            if (PartLoader.getPartInfoByName(source) == null || PartLoader.getPartInfoByName(target) == null)
                InGameAssert.Skip("KAS is not installed");
            if (MapView.MapIsEnabled) InGameAssert.Skip("the map is open");
            double t0 = Planetarium.GetUniversalTime();
            var tiles = new byte[1][][] { new byte[2][] };
            for (int side = 0; side < 2; side++)
            {
                // First the pipe's own ship says so, then, when that one was not the recorded one, the other.
                bool lookIsFar = side == 1;
                TwoShips(lookIsFar ? target : source, lookIsFar ? source : target, t0, out Recording near, out Recording far);
                var state = new CableState
                {
                    mod = CableTrack.Kas, length = 2.164f, isNew = true, look = source + "/telescopicPipe", lookIsFar = lookIsFar,
                    near = new CableEnd { partPid = 100000u, pos = new Vector3(0f, 0.0362f, 0f), normal = Vector3.up },
                    farShipPid = FarPart, farShipGuid = FarGuid,
                    far = new CableEnd { partPid = FarPart, pos = new Vector3(0f, 0.0362f, 0f), normal = Vector3.up },
                };
                near.SegmentEvents.Add(new SegmentEvent { ut = t0 + 10.0, type = SegmentEventType.CableHeld, details = CableTrack.Format(state) });
                // At 20 s it goes over to another place in the same moment, and ends at 30 s.
                CableState next = state;
                next.far.pos.x = 0.05f;
                near.SegmentEvents.Add(new SegmentEvent { ut = t0 + 20.0, type = SegmentEventType.CableHeld, details = CableTrack.Format(next) });
                near.SegmentEvents.Add(new SegmentEvent { ut = t0 + 20.0, type = SegmentEventType.CableReleased, details = CableTrack.FormatRelease(CableTrack.KeyOf(state)) });
                near.SegmentEvents.Add(new SegmentEvent { ut = t0 + 30.0, type = SegmentEventType.CableReleased, details = CableTrack.FormatRelease(CableTrack.KeyOf(next)) });

                GhostBuildResult a = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(near, "ParsekTest_KasNear");
                GhostBuildResult b = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(far, "ParsekTest_KasFar");
                InGameAssert.IsTrue(a?.root != null && b?.root != null, "no ghosts built");
                var cables = new GhostCables(GhostVisualBuilder.FindGhostPartTransform);
                PartParityCapture camera = PartParityCapture.Create(Tile);
                try
                {
                    Vessel here = FlightGlobals.ActiveVessel;
                    Transform frame = here.transform;
                    Vector3 at = frame.position + frame.up * HeightMeters;
                    a.root.transform.SetPositionAndRotation(at, frame.rotation);
                    // Upside down above the other, and a little aside, so every joint of the pipe turns.
                    b.root.transform.SetPositionAndRotation(at + frame.up * 1.8f + frame.right * 0.5f,
                        frame.rotation * Quaternion.AngleAxis(180f, Vector3.forward));
                    a.root.SetActive(true);
                    b.root.SetActive(true);
                    var stateA = new GhostPlaybackState { ghost = a.root, recordingId = near.RecordingId };
                    var stateB = new GhostPlaybackState { ghost = b.root, recordingId = far.RecordingId };
                    var ghosts = new Dictionary<int, GhostPlaybackState> { { 0, stateA }, { 1, stateB } };
                    var more = new Dictionary<int, List<GhostPlaybackState>>();
                    var rows = new List<Recording> { near, far };
                    Transform parked = GhostKerbalRig.FindBelow(lookIsFar ? b.root.transform : a.root.transform, "srcPartJoint");
                    InGameAssert.IsNotNull(parked, "the ghost has no parked pipe");
                    int draws = 100000;
                    List<GameObject> DrawAt(double ut)
                    {
                        stateA.drawnUT = stateB.drawnUT = ut;
                        cables.Draw(ghosts, more, rows, null, ++draws);
                        return UnityEngine.Object.FindObjectsOfType<Transform>().Where(t => t.name == "Parsek_GhostKasLink"
                            && (t.position - at).magnitude < 5f).Select(t => t.gameObject).ToList();
                    }

                    InGameAssert.IsTrue(DrawAt(t0 + 5.0).Count == 0 && parked.gameObject.activeSelf, "drawn before it is linked");
                    List<GameObject> drawn = DrawAt(t0 + 15.0);
                    InGameAssert.AreEqual(1, drawn.Count, "one pipe");
                    InGameAssert.IsFalse(parked.gameObject.activeSelf, "the parked pipe is still there");
                    InGameAssert.AreEqual(0, drawn[0].GetComponentsInChildren<Collider>(true).Length, "it has a collider");
                    Transform farJoint = GhostKerbalRig.FindBelow(drawn[0].transform, "tgtPartJoint");
                    Transform end = lookIsFar ? a.root.transform : b.root.transform;
                    Transform endPart = GhostVisualBuilder.FindGhostPartTransform(end.gameObject, lookIsFar ? 100000u : FarPart);
                    float off = (farJoint.position - endPart.TransformPoint(new Vector3(0f, 0.0362f, 0f))).magnitude;
                    ParsekLog.Info(Tag, string.Format(Ic, "kas pipe: lookIsFar={0} off={1:F4}", lookIsFar, off));
                    InGameAssert.IsTrue(off < 0.02f, "the pipe ends " + off.ToString("F3", Ic) + " m off the far part");

                    yield return new WaitForEndOfFrame();
                    DrawAt(t0 + 15.0);
                    List<Renderer> all = new[] { a.root, b.root, drawn[0] }
                        .SelectMany(o => o.GetComponentsInChildren<Renderer>(false)).Where(r => r is MeshRenderer).ToList();
                    PartParityAabb box = PartParityAabb.FromMinMax(new[] { -0.4, -0.2, -0.4 }, new[] { 0.9, 2.0, 0.4 });
                    PartParityViewShot shot = camera.CaptureSides(a.root.transform, box, 4.0, TestCommandPartParitySweep.ViewSideC,
                        all, new IList<Renderer>[] { all }, 1 << a.root.layer | 1);
                    InGameAssert.IsTrue(shot.Error == null, shot.Error);
                    tiles[0][side] = shot.Sides[0];

                    InGameAssert.IsTrue(DrawAt(t0 + 21.0).Count == 1 && !parked.gameObject.activeSelf, "the parked pipe shows beside the next link");
                    InGameAssert.IsTrue(DrawAt(t0 + 22.0).Count == 1 && !parked.gameObject.activeSelf, "the parked pipe came back beside the next link");
                    InGameAssert.IsTrue(DrawAt(t0 + 31.0).Count == 0 && parked.gameObject.activeSelf, "the parked pipe is not back");
                }
                finally
                {
                    cables.Clear();
                    camera.Dispose();
                    UnityEngine.Object.Destroy(a.root);
                    UnityEngine.Object.Destroy(b.root);
                }
                yield return null;
            }
            WriteSheet(tiles, "ghost-kas-pipe.png");
            ParsekLog.Info(Tag, "kas sheet drawn: sides=2");
        }
    }
}
