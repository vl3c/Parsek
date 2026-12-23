using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KSP.UI.Screens.Flight.Dialogs;
using Parsek.TestCommands;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Spike S7: can a rival's flag be drawn as a copy of the stock flag that is no vessel, and be read in
    /// stock's plaque dialog. Branch mp/spike-s7 only, never merged.
    /// </summary>
    public sealed class SpikeS7FlagReplica
    {
        private const string Tag = "SpikeS7";
        private const string LockId = "FlagPlaqueDialog";
        private const string OtherFlag = "Squad/Flags/orbs";
        private static readonly float[] Distances = { 2f, 10f, 50f, 100f };

        private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

        [InGameTest(Category = "SpikeS7", Scene = GameScenes.FLIGHT, AllowBatchExecution = true,
            Description = "Copies of the stock flag beside a planted one: look, dialog, click range, origin shifts")]
        public IEnumerator PlaceReplicaNearActive()
        {
            Vessel real = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.loaded && v.vesselType == VesselType.Flag);
            if (real == null)
            {
                InGameAssert.Skip("Needs a loaded planted flag");
                yield break;
            }
            Part realPart = real.rootPart;
            var made = new List<GameObject>();
            var spot = new GameObject("ParsekSpikeS7Spot");
            made.Add(spot);
            Transform cameraTarget = FlightCamera.fetch.Target;
            float cameraDistance = FlightCamera.fetch.Distance;
            float pitch = FlightCamera.fetch.camPitch, heading = FlightCamera.fetch.camHdg;
            FlagPlaqueDialog dialog = null;
            int vesselsBefore = FlightGlobals.Vessels.Count;
            int savedBefore = SavedVessels();
            try
            {
                LogPrefab();
                LogRenderers("real", realPart.transform);
                string url = realPart.flagURL;
                ParsekLog.Info(Tag, F("real flag url={0} site={1} lat={2:R} lon={3:R} alt={4:R}", url, real.vesselName,
                    real.latitude, real.longitude, real.altitude));

                // A: the ordinary ghost of the flag part. B: the part's model alone, posed by stock's own clip.
                GameObject ghost = BuildGhost(url);
                GameObject model = BuildModel(url);
                GameObject other = BuildModel(OtherFlag);
                foreach (GameObject g in new[] { ghost, model, other })
                    if (g != null)
                        made.Add(g);
                InGameAssert.IsNotNull(model, "The flag's model must be copied");
                Vector3 up = (real.transform.position - real.mainBody.position).normalized;
                Vector3 side = Vector3.Cross(up, FlightCamera.fetch.mainCamera.transform.forward).normalized;
                Quaternion rotation = realPart.transform.rotation;
                Vector3 at = realPart.transform.position;
                var copies = new[] { ghost, model, other };
                for (int i = 0; i < copies.Length; i++)
                {
                    if (copies[i] == null)
                        continue;
                    copies[i].transform.SetPositionAndRotation(at + side * (1.5f * (i + 1)), rotation);
                    copies[i].SetActive(true);
                }
                yield return null;
                if (ghost != null)
                {
                    LogRenderers("ghost", ghost.transform);
                    ParsekLog.Info(Tag, "ghost against real: " + Compare(realPart.transform, ghost.transform));
                }
                LogRenderers("model", model.transform);
                string modelDifference = Compare(realPart.transform, model.transform);
                ParsekLog.Info(Tag, "model against real: " + modelDifference);
                ParsekLog.Info(Tag, F("colliders ghost={0} model={1} rigidbodies={2} behaviours={3}",
                    ghost == null ? -1 : ghost.GetComponentsInChildren<Collider>(true).Length,
                    model.GetComponentsInChildren<Collider>(true).Length, model.GetComponentsInChildren<Rigidbody>(true).Length,
                    string.Join(",", model.GetComponentsInChildren<MonoBehaviour>(true).Select(m => m.GetType().Name).ToArray())));

                spot.transform.SetPositionAndRotation(at + side * 2.2f + up * 1.2f, rotation);
                FlightCamera.fetch.SetTargetTransform(spot.transform);
                FlightCamera.fetch.SetDistanceImmediate(7f);
                FlightCamera.fetch.camPitch = 0.1f;
                foreach (float turn in new[] { 0f, Mathf.PI / 2f, Mathf.PI })
                {
                    FlightCamera.fetch.camHdg = heading + turn;
                    for (int f = 0; f < 90; f++)
                        yield return null;
                    IEnumerator shot = Shot("s7-flags-" + Mathf.RoundToInt(turn * Mathf.Rad2Deg).ToString(CultureInfo.InvariantCulture));
                    while (shot.MoveNext())
                        yield return shot.Current;
                }

                ParsekLog.Info(Tag, F("vessels before={0} after={1} savedBefore={2} savedAfter={3}", vesselsBefore,
                    FlightGlobals.Vessels.Count, savedBefore, SavedVessels()));
                InGameAssert.AreEqual(vesselsBefore, FlightGlobals.Vessels.Count, "No copy may be a vessel");
                InGameAssert.AreEqual(savedBefore, SavedVessels(), "No copy may be in the save");

                MeasureClicks(model, up);
                model.transform.SetPositionAndRotation(at + side * 3f, rotation);

                // The dialog, opened and closed as stock's ReadPlaque does (decompiled).
                bool closed = false;
                ulong locksBefore = (ulong)InputLockManager.lockMask;
                InputLockManager.SetControlLock(~(ControlTypes.UI | ControlTypes.CAMERACONTROLS), LockId);
                dialog = FlagPlaqueDialog.Spawn("Rival Site S7", "First line of the rival's plaque.\nSecond line, with <b>marks</b>.", () =>
                {
                    closed = true;
                    InputLockManager.RemoveControlLock(LockId);
                });
                for (int f = 0; f < 10; f++)
                    yield return null;
                IEnumerator dialogShot = Shot("s7-dialog");
                while (dialogShot.MoveNext())
                    yield return dialogShot.Current;
                string texts = string.Join(" | ", dialog.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Select(t => t.text).ToArray());
                ParsekLog.Info(Tag, "dialog texts: " + texts.Replace("\n", "\\n"));
                InGameAssert.IsTrue(texts.Contains("Rival Site S7") && texts.Contains("First line of the rival's plaque."),
                    "The dialog must show the given name and text");
                Button close = dialog.GetComponentsInChildren<Button>(true).First();
                close.onClick.Invoke();
                yield return null;
                yield return null;
                ParsekLog.Info(Tag, F("dialog closed={0} gone={1} locksBefore={2} locksAfter={3}", closed, dialog == null,
                    locksBefore, (ulong)InputLockManager.lockMask));
                InGameAssert.IsTrue(closed && dialog == null, "The close button must close the dialog");
                InGameAssert.AreEqual(locksBefore, (ulong)InputLockManager.lockMask, "The controls must answer again");

                IEnumerator shifts = Shifts(real, model, made);
                while (shifts.MoveNext())
                    yield return shifts.Current;

                ParsekLog.Info(Tag, "flag copy OK: " + modelDifference);
            }
            finally
            {
                InputLockManager.RemoveControlLock(LockId);
                if (dialog != null)
                    dialog.Terminate();
                FlightCamera.fetch.SetTargetTransform(cameraTarget);
                FlightCamera.fetch.SetDistanceImmediate(cameraDistance);
                FlightCamera.fetch.camPitch = pitch;
                FlightCamera.fetch.camHdg = heading;
                foreach (GameObject g in made)
                    UnityEngine.Object.Destroy(g);
            }
        }

        private static int SavedVessels()
        {
            return HighLogic.CurrentGame.Updated().flightState.protoVessels.Count;
        }

        private static GameObject BuildGhost(string url)
        {
            var snapshot = new ConfigNode("VESSEL");
            ConfigNode part = snapshot.AddNode("PART");
            part.AddValue("name", "flag");
            part.AddValue("uid", "100000");
            part.AddValue("persistentId", "100000");
            part.AddValue("parent", "0");
            part.AddValue("position", "0,0,0");
            part.AddValue("rotation", "0,0,0,1");
            part.AddValue("flag", url);
            ConfigNode site = part.AddNode("MODULE");
            site.AddValue("name", "FlagSite");
            site.AddValue("state", "Placed");
            var rec = new Recording { RecordingId = "spike-s7", VesselName = "Spike S7 flag", GhostVisualSnapshot = snapshot };
            GhostBuildResult built = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekSpikeS7Ghost");
            ParsekLog.Info(Tag, "ghost built=" + (built?.root != null));
            return built?.root;
        }

        private static GameObject BuildModel(string url)
        {
            Part prefab = PartLoader.getPartInfoByName("flag")?.partPrefab;
            FlagSite site = prefab == null ? null : prefab.FindModuleImplementing<FlagSite>();
            if (site == null || site.animationRoot == null)
                return null;
            // Under an inactive holder no Awake runs, so no part or module of the copy ever starts.
            var root = new GameObject("ParsekSpikeS7Model");
            root.SetActive(false);
            foreach (Transform child in prefab.transform)
            {
                GameObject copy = UnityEngine.Object.Instantiate(child.gameObject, root.transform, false);
                copy.name = child.name;
                copy.SetActive(child.gameObject.activeSelf);
            }
            foreach (GameObject hidden in site.visibilityNodes)
            {
                Transform t = FindByPath(prefab.transform, hidden.transform, root.transform);
                if (t != null)
                    t.gameObject.SetActive(true);
            }
            Transform animated = site.animationRoot.transform == prefab.transform
                ? root.transform : FindByPath(prefab.transform, site.animationRoot.transform, root.transform);
            ParsekLog.Info(Tag, F("clip={0} length={1:F2} animated={2}", site.flagDeployAnimation.name, site.flagDeployAnimation.length,
                animated == null ? "(none)" : animated.name));
            if (animated != null)
                site.flagDeployAnimation.SampleAnimation(animated.gameObject, site.flagDeployAnimation.length);
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
                if (!(c is Transform) && !(c is Renderer) && !(c is MeshFilter))
                    UnityEngine.Object.DestroyImmediate(c);
            FlagDecal decal = prefab.FindModuleImplementing<FlagDecal>();
            Texture2D texture = GameDatabase.Instance.GetTexture(url, false);
            int painted = 0;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                if (decal != null && r.name == decal.textureQuadName)
                {
                    r.material.mainTexture = texture;
                    painted++;
                }
            ParsekLog.Info(Tag, F("model url={0} quad={1} painted={2} texture={3}", url, decal == null ? "(none)" : decal.textureQuadName,
                painted, texture == null ? "(none)" : texture.name));
            return root;
        }

        private static Transform FindByPath(Transform from, Transform target, Transform to)
        {
            string path = PathOf(from, target);
            return path == null ? null : to.Find(path);
        }

        private static string PathOf(Transform root, Transform t)
        {
            var names = new List<string>();
            for (; t != null && t != root; t = t.parent)
                names.Insert(0, t.name);
            return t == null ? null : string.Join("/", names.ToArray());
        }

        private static void LogPrefab()
        {
            Part prefab = PartLoader.getPartInfoByName("flag").partPrefab;
            foreach (Component c in prefab.GetComponentsInChildren<Component>(true))
                if (!(c is Transform))
                    ParsekLog.Info(Tag, F("prefab {0} on '{1}' layer={2} active={3}", c.GetType().Name,
                        PathOf(prefab.transform, c.transform), c.gameObject.layer, c.gameObject.activeSelf));
        }

        private static List<Renderer> Shown(Transform root) =>
            root.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && r.gameObject.activeInHierarchy
                && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToList();

        private static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;

        private static void LogRenderers(string who, Transform root)
        {
            foreach (Renderer r in Shown(root))
            {
                Vector3 p = root.InverseTransformPoint(r.transform.position);
                ParsekLog.Info(Tag, F("{0} renderer '{1}' {2} mesh={3} at=({4:F3},{5:F3},{6:F3}) scale={7} shader={8} texture={9} layer={10}",
                    who, r.name, r.GetType().Name, MeshOf(r)?.name, p.x, p.y, p.z, r.transform.lossyScale, r.sharedMaterial?.shader.name,
                    r.sharedMaterial?.mainTexture?.name, r.gameObject.layer));
            }
        }

        /// <summary>Each shown mesh of the real flag against the copy's mesh of the same name: place, turn and texture.</summary>
        private static string Compare(Transform real, Transform copy)
        {
            List<Renderer> a = Shown(real), b = Shown(copy);
            int missing = 0, texture = 0;
            float worstMove = 0f, worstTurn = 0f;
            foreach (Renderer r in a)
            {
                Renderer m = b.FirstOrDefault(x => x.name == r.name && MeshOf(x) == MeshOf(r)) ?? b.FirstOrDefault(x => x.name == r.name);
                if (m == null)
                {
                    missing++;
                    continue;
                }
                worstMove = Mathf.Max(worstMove, Vector3.Distance(real.InverseTransformPoint(r.transform.position),
                    copy.InverseTransformPoint(m.transform.position)));
                worstTurn = Mathf.Max(worstTurn, Quaternion.Angle(Quaternion.Inverse(real.rotation) * r.transform.rotation,
                    Quaternion.Inverse(copy.rotation) * m.transform.rotation));
                if (r.sharedMaterial?.mainTexture != m.sharedMaterial?.mainTexture)
                    texture++;
            }
            return F("shown real={0} copy={1} missing={2} worstMove={3:F4}m worstTurn={4:F2}deg otherTexture={5}", a.Count, b.Count,
                missing, worstMove, worstTurn, texture);
        }

        /// <summary>How big the copy is on the screen from each distance, and whether the pointer over it finds it.</summary>
        private static void MeasureClicks(GameObject copy, Vector3 up)
        {
            Camera cam = FlightCamera.fetch.mainCamera;
            ParsekLog.Info(Tag, F("camera={0} eventMask={1} cullingMask={2} triggers={3} screen={4}x{5} fov={6:F1}", cam.name,
                cam.eventMask, cam.cullingMask, Physics.queriesHitTriggers, Screen.width, Screen.height, cam.fieldOfView));
            foreach (float d in Distances)
            {
                Vector3 ahead = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
                copy.transform.position = cam.transform.position + ahead * d - up * 1.2f;
                Bounds b = BoundsOf(copy);
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 s = cam.WorldToScreenPoint(b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    min = Vector3.Min(min, s);
                    max = Vector3.Max(max, s);
                }
                Ray over = cam.ScreenPointToRay(cam.WorldToScreenPoint(b.center));
                Ray beside = cam.ScreenPointToRay(new Vector3(max.x + 20f, min.y));
                ParsekLog.Info(Tag, F("click distance={0:F0}m width={1:F0}px height={2:F0}px over={3} beside={4}", d, max.x - min.x,
                    max.y - min.y, b.IntersectRay(over), b.IntersectRay(beside)));
                InGameAssert.IsTrue(b.IntersectRay(over) && !b.IntersectRay(beside), "The pointer must find the flag and only the flag");
            }
        }

        private static Bounds BoundsOf(GameObject g)
        {
            List<Renderer> shown = Shown(g.transform);
            Bounds b = shown[0].bounds;
            foreach (Renderer r in shown)
                b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Two ways to keep a copy in place while the game moves its origin: child of the planet, or placed each frame.</summary>
        private static IEnumerator Shifts(Vessel real, GameObject placed, List<GameObject> made)
        {
            CelestialBody body = real.mainBody;
            Vector3d start = placed.transform.position;
            double lat = body.GetLatitude(start), lon = body.GetLongitude(start), alt = body.GetAltitude(start);
            var child = new GameObject("ParsekSpikeS7Child");
            made.Add(child);
            child.transform.position = start;
            child.transform.SetParent(body.bodyTransform, true);
            string path = Path.Combine(KSPUtil.ApplicationRootPath, "spike-s7-shifts.csv");
            var rows = new List<string> { "shift,frame,childMeters,placedMeters,untouchedMeters" };
            double worstChild = 0.0, worstPlaced = 0.0;
            Vector3 away = real.transform.right;
            foreach (double shift in new[] { 0.0, 400.0, 2000.0, 10000.0 })
            {
                Vector3d untouched = placed.transform.position;
                if (shift > 0.0)
                    FloatingOrigin.SetOffset((Vector3d)FlightGlobals.ActiveVessel.transform.position + (Vector3d)away * shift);
                for (int f = 0; f < 60; f++)
                {
                    yield return new WaitForEndOfFrame();
                    Vector3d truth = body.GetWorldSurfacePosition(lat, lon, alt);
                    double c = ((Vector3d)child.transform.position - truth).magnitude;
                    placed.transform.position = truth;
                    double p = ((Vector3d)placed.transform.position - truth).magnitude;
                    double u = (untouched - truth).magnitude;
                    worstChild = Math.Max(worstChild, c);
                    worstPlaced = Math.Max(worstPlaced, p);
                    rows.Add(F("{0:F0},{1},{2:F4},{3:F4},{4:F2}", shift, f, c, p, u));
                }
                ParsekLog.Info(Tag, F("shift={0:F0} worstChild={1:F4}m worstPlaced={2:F4}m untouched={3:F2}m ship={4:F0}m from origin", shift,
                    worstChild, worstPlaced, (untouched - body.GetWorldSurfacePosition(lat, lon, alt)).magnitude,
                    FlightGlobals.ActiveVessel.transform.position.magnitude));
            }
            File.WriteAllLines(path, rows.ToArray());
            InGameAssert.IsTrue(worstPlaced < 0.1, "The copy must stay in place");
        }

        // The folder and names of the CaptureScreenshot seam verb, so run.py collects the pictures.
        private static IEnumerator Shot(string label)
        {
            string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? "", TestCommandCaptureScreenshot.ScreenshotsDirName);
            string path = Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label));
            Directory.CreateDirectory(dir);
            if (File.Exists(path))
                File.Delete(path);
            ScreenCapture.CaptureScreenshot(path, 1);
            float deadline = Time.realtimeSinceStartup + 10f;
            long previous = -1L;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                var file = new FileInfo(path);
                long bytes = file.Exists ? file.Length : -1L;
                if (bytes > 0 && bytes == previous)
                    break;
                previous = bytes;
            }
            ParsekLog.Info(Tag, F("picture {0} bytes={1}", label, previous));
        }
    }
}
