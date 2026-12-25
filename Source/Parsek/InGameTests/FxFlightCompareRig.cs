using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Parsek.TestCommands;
using UnityEngine;
using Plan = Parsek.InGameTests.FxFlightComparePlan;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The FXC flight rig (part parity P9 X8, design-part-ghost-parity.md G.2.3 and "X8 as
    /// built"), the committed form of the X0 spike's reentry rig. Driven by two MissionMark
    /// labels of lane FXC-1:
    /// - <c>fxc1-real</c>: spawns a probe + heat shield + chute over a staged TD-12 / FL-T400 /
    ///   LV-T45 booster beside the pad host, makes it active, puts it on a steep Kerbin entry
    ///   west of KSC, records it with the real recorder, drops the booster at 45 km, and at each
    ///   mark (75 km, Mach 6, 3.75, 3, 2.5, 2, 1.5, the splash) grabs the composited flight
    ///   camera frame from poses fixed to the vessel, with isolation frames; it commits the tree
    ///   a few seconds after the splash.
    /// - <c>fxc1-ghost</c> (after the rewind, the pad host active and at rest): watches the
    ///   probe's ghost and grabs it at the same UTs from the same poses, then writes the index
    ///   the reference page reads.
    /// Every decision is in <see cref="FxFlightComparePlan"/>; this class samples, poses,
    /// grabs and logs (<c>[FxFlightCompare]</c> lines, <c>Screenshots/fxc1-*</c>). Test-only:
    /// nothing reaches it outside an armed command seam.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    internal sealed class FxFlightCompareRig : MonoBehaviour
    {
        internal const string Tag = "FxFlightCompare";
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>AERO_FX_QUALITY 0 (every harness profile's low-detail pin) is stock aero FX
        /// off; the rig raises it to stock's default 3 for each leg and puts it back.</summary>
        private const int AeroFxQualityMax = 3;

        private sealed class RealShot
        {
            public FxFlightComparePlan.ShotPlan Shot;
            public string Mark;
            public double Ut;
            public FxFlightComparePlan.PxRect Probe, Booster;
            public string Label => FxFlightComparePlan.ShotLabel(Mark, Shot.Kind);
        }

        // Carried from the real leg across the rewind load to the ghost leg (same process);
        // reset when a real leg starts.
        private static List<RealShot> realShots = new List<RealShot>();
        private static readonly Dictionary<string, Color32[]> realPx = new Dictionary<string, Color32[]>();
        private static readonly List<Plan.MarkRecord> markRecords = new List<Plan.MarkRecord>();
        private static readonly List<Plan.ShotRecord> shotRecords = new List<Plan.ShotRecord>();
        private static readonly List<Plan.ControlRecord> controlRecords = new List<Plan.ControlRecord>();
        private static readonly HashSet<string> mainRecIds = new HashSet<string>();
        private static readonly HashSet<string> boosterRecIds = new HashSet<string>();
        private static uint rootPartPid, boosterPartPid;
        private static int frameW, frameH;
        private static FxFlightCompareRig live;

        private static bool aeroQualitySaved;
        private static int aeroQualityBefore;

        // Pose state, applied in LateUpdate and again right before the flight camera culls.
        private Transform poseFrame;
        private Plan.PoseSpec pose;
        private CelestialBody poseBody;

        private bool camFxSaved;
        private float camFxExternal, camFxInternal;
        private AerodynamicsFX aero;
        private int files;

        // Real isolation state (Plan.RealIsolation), undone by SetRealIsolation(None).
        private bool isolationActive;
        private int detailLevelBefore;
        private bool lightOff;
        private bool frameStepLocked;
        private float frameStepSaved;
        private readonly Dictionary<Part, float> blackbodySaved = new Dictionary<Part, float>();

        internal static void OnMark(string label)
        {
            if (label == null || !label.StartsWith(Plan.LabelPrefix, StringComparison.Ordinal)) return;
            if (live != null) Destroy(live.gameObject);
            var go = new GameObject("FxFlightCompareRig");
            live = go.AddComponent<FxFlightCompareRig>();
            GameEvents.onHideUI.Fire();
            ParsekLog.Info(Tag, "mark " + label + " ut=" + Planetarium.GetUniversalTime().ToString("0.00", Ic));
            if (label == Plan.RealLabel) live.StartCoroutine(live.Real());
            else if (label == Plan.GhostLabel) live.StartCoroutine(live.Ghost());
            else ParsekLog.Info(Tag, "unknown mark " + label + " (known: " + Plan.RealLabel + ", " + Plan.GhostLabel + ")");
        }

        // ===================================================================================
        // camera pose
        // ===================================================================================

        private void LateUpdate()
        {
            ApplyPose();
            if (poseFrame != null && FlightCamera.fetch != null && FlightCamera.fetch.transform.parent != null)
            {
                // FXCamera reads FlightCamera.Distance for its far clip and occlusion size.
                float d = (FlightCamera.fetch.GetCameraTransform().position - FlightCamera.fetch.transform.parent.position).magnitude;
                FlightCamera.fetch.SetDistance(d);
            }
        }

        private void OnEnable() { Camera.onPreCull += PreCull; }
        private void OnDisable() { Camera.onPreCull -= PreCull; }

        private void PreCull(Camera c)
        {
            if (FlightCamera.fetch == null || c != FlightCamera.fetch.mainCamera) return;
            ApplyPose();
            // AerodynamicsFX.LateUpdate re-enables its light every frame while FxScalar > 0,
            // whatever the detail level; this runs after it, before the main camera culls.
            if (lightOff)
            {
                AerodynamicsFX a = Aero();
                if (a != null && a.fxLight != null) a.fxLight.enabled = false;
            }
        }

        private void OnDestroy()
        {
            UnlockFrameStep("rig destroyed");
            SetRealIsolation(Plan.RealIsolation.None, "rig destroyed");
            RestoreAeroQuality("rig destroyed");
            RestoreCameraFx();
            if (FlightCamera.fetch != null) FlightCamera.fetch.ActivateUpdate();
            if (live == this) live = null;
        }

        private void ApplyPose()
        {
            if (poseFrame == null || pose == null || FlightCamera.fetch == null) return;
            CelestialBody body = poseBody != null ? poseBody : FlightGlobals.currentMainBody;
            Vector3d bodyCenter = body != null ? body.position : Vector3d.zero;
            Vector3d north = body != null ? (Vector3d)body.transform.up : new Vector3d(0, 1, 0);
            Plan.CameraPlacement p = Plan.PlacePose(pose, poseFrame.position, poseFrame.right, poseFrame.up, poseFrame.forward,
                bodyCenter, north);
            FlightCamera.fetch.GetCameraTransform().SetPositionAndRotation((Vector3)p.Position,
                Quaternion.LookRotation((Vector3)p.Forward, (Vector3)p.Up));
        }

        private void SetPose(Transform frame, Plan.PoseSpec spec, CelestialBody body)
        {
            poseFrame = frame; pose = spec; poseBody = body;
            ApplyPose();
        }

        private void DisableCameraFx()
        {
            if (!camFxSaved)
            {
                camFxExternal = GameSettings.CAMERA_FX_EXTERNAL;
                camFxInternal = GameSettings.CAMERA_FX_INTERNAL;
                camFxSaved = true;
            }
            GameSettings.CAMERA_FX_EXTERNAL = 0f;
            GameSettings.CAMERA_FX_INTERNAL = 0f;
            ParsekLog.Info(Tag, $"camera shake off: CAMERA_FX_EXTERNAL {camFxExternal.ToString("0.00", Ic)} -> 0, CAMERA_FX_INTERNAL {camFxInternal.ToString("0.00", Ic)} -> 0");
        }

        private void RestoreCameraFx()
        {
            if (!camFxSaved) return;
            GameSettings.CAMERA_FX_EXTERNAL = camFxExternal;
            GameSettings.CAMERA_FX_INTERNAL = camFxInternal;
            camFxSaved = false;
            ParsekLog.Info(Tag, $"camera shake restored: CAMERA_FX_EXTERNAL={camFxExternal.ToString("0.00", Ic)} CAMERA_FX_INTERNAL={camFxInternal.ToString("0.00", Ic)}");
        }

        // ===================================================================================
        // stock aero FX
        // ===================================================================================

        private AerodynamicsFX Aero()
        {
            if (aero == null) aero = FindObjectOfType<AerodynamicsFX>();
            return aero;
        }

        private static int DetailLevel(AerodynamicsFX a) => a != null ? a.detailLevel : -1;

        /// <summary>Re-runs the private OnSettingsUpdate of AerodynamicsFX and FXCamera (what
        /// GameEvents.OnGameSettingsApplied does, without waking every other subscriber); fires
        /// that event when the reflection lookup fails.</summary>
        private string ReapplyAeroSettings()
        {
            var sb = new StringBuilder();
            bool ok = true;
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            AerodynamicsFX a = Aero();
            MethodInfo ma = typeof(AerodynamicsFX).GetMethod("OnSettingsUpdate", F, null, Type.EmptyTypes, null);
            if (a != null && ma != null) { ma.Invoke(a, null); sb.Append("aero.OnSettingsUpdate "); }
            else { ok = false; sb.Append($"aero.OnSettingsUpdate unavailable(aero={(a != null)} method={(ma != null)}) "); }
            MethodInfo mc = typeof(FXCamera).GetMethod("OnSettingsUpdate", F, null, Type.EmptyTypes, null);
            if (FXCamera.Instance != null && mc != null) { mc.Invoke(FXCamera.Instance, null); sb.Append("fxCamera.OnSettingsUpdate "); }
            else { ok = false; sb.Append($"fxCamera.OnSettingsUpdate unavailable(fxCam={(FXCamera.Instance != null)} method={(mc != null)}) "); }
            if (!ok) { GameEvents.OnGameSettingsApplied.Fire(); sb.Append("fallback GameEvents.OnGameSettingsApplied.Fire "); }
            return sb.ToString();
        }

        /// <summary>Firefly draws the real ship's fire instead of stock and keeps stock's at 0
        /// (lane PP-74). Raising it would draw both, and the rig's isolation frames, which switch
        /// stock's off, then show the real ship's fire still on.</summary>
        private static bool FireflyInstalled() => GhostAeroFxRenderer.FindFireflyAssembly() != null;

        private void RaiseAeroQuality(string leg)
        {
            if (FireflyInstalled())
            {
                ParsekLog.Info(Tag, $"{leg} aero fx quality left at {GameSettings.AERO_FX_QUALITY.ToString(Ic)}: Firefly draws the fire | {AeroLine()}");
                return;
            }
            AerodynamicsFX a = Aero();
            int detailBefore = DetailLevel(a);
            if (!aeroQualitySaved) { aeroQualityBefore = GameSettings.AERO_FX_QUALITY; aeroQualitySaved = true; }
            int settingBefore = GameSettings.AERO_FX_QUALITY;
            GameSettings.AERO_FX_QUALITY = AeroFxQualityMax;
            string how = ReapplyAeroSettings();
            ParsekLog.Info(Tag, $"{leg} aero fx quality: AERO_FX_QUALITY {settingBefore.ToString(Ic)} -> {GameSettings.AERO_FX_QUALITY.ToString(Ic)} " +
                $"detailLevel {detailBefore.ToString(Ic)} -> {DetailLevel(a).ToString(Ic)} saved={aeroQualityBefore.ToString(Ic)} via {how}| {AeroLine()}");
        }

        /// <summary>An early-abort leg ends here: OnMark hid the UI and a leg may have raised the
        /// aero quality, so both come back before the coroutine stops.</summary>
        private void AbortLeg(string why)
        {
            ParsekLog.Warn(Tag, why);
            UnlockFrameStep("leg aborted");
            RestoreAeroQuality("leg aborted");
            GameEvents.onShowUI.Fire();
        }

        /// <summary>
        /// One physics step per rendered frame while the ghost leg shoots a mark: Unity's
        /// <c>Time.maximumDeltaTime</c> set to the fixed step. The real leg takes its burst on
        /// consecutive frames one step apart; the ghost leg's frames take longer (its isolation
        /// and capture work), so a frame ran two steps and the burst drifted 0.02 s a shot, past
        /// the 0.1 s late line by A8 (FXC-1's first flight: 10 ghost shots LATE, every one 0.12 s,
        /// and every mark's ghost layers read -1). Capped, the game clock waits for the frame.
        /// Re-asserted every shot (a settings apply resets it); restored when the mark is done.
        /// </summary>
        private void LockFrameStep(string mark)
        {
            if (!frameStepLocked)
            {
                frameStepSaved = Time.maximumDeltaTime;
                frameStepLocked = true;
                ParsekLog.Info(Tag, $"ghost frame step locked (mark {mark}): maximumDeltaTime {frameStepSaved.ToString("0.000", Ic)} -> " +
                    $"{Time.fixedDeltaTime.ToString("0.000", Ic)}");
            }
            if (Time.maximumDeltaTime != Time.fixedDeltaTime) Time.maximumDeltaTime = Time.fixedDeltaTime;
        }

        private void UnlockFrameStep(string why)
        {
            if (!frameStepLocked) return;
            Time.maximumDeltaTime = frameStepSaved;
            frameStepLocked = false;
            ParsekLog.Info(Tag, $"ghost frame step restored ({why}): maximumDeltaTime={frameStepSaved.ToString("0.000", Ic)}");
        }

        private void RestoreAeroQuality(string why)
        {
            if (!aeroQualitySaved) return;
            AerodynamicsFX a = Aero();
            int detailBefore = DetailLevel(a);
            int settingBefore = GameSettings.AERO_FX_QUALITY;
            GameSettings.AERO_FX_QUALITY = aeroQualityBefore;
            aeroQualitySaved = false;
            string how = ReapplyAeroSettings();
            ParsekLog.Info(Tag, $"aero fx quality restored ({why}): AERO_FX_QUALITY {settingBefore.ToString(Ic)} -> {GameSettings.AERO_FX_QUALITY.ToString(Ic)} " +
                $"detailLevel {detailBefore.ToString(Ic)} -> {DetailLevel(a).ToString(Ic)} via {how}| {AeroLine()}");
        }

        private string AeroLine()
        {
            AerodynamicsFX a = Aero();
            var sb = new StringBuilder();
            if (a == null) sb.Append("aero=none ");
            else
            {
                sb.Append($"detailLevel={a.detailLevel.ToString(Ic)} FxScalar={a.FxScalar.ToString("0.000", Ic)} state={a.state.ToString("0.000", Ic)} " +
                    $"mach={a.machNumber.ToString("0.00", Ic)} airDensity={a.airDensity.ToString("0.00000", Ic)} ");
                if (a.fxLight != null)
                    sb.Append($"fxLight={a.fxLight.enabled}/{a.fxLight.intensity.ToString("0.00", Ic)} ");
            }
            Camera fx = FXCamera.Instance != null ? FXCamera.Instance.GetComponent<Camera>() : null;
            sb.Append(fx != null ? $"fxCam enabled={fx.enabled} " : "fxCam=none ");
            sb.Append("warpRate=" + TimeWarp.CurrentRate.ToString("0.##", Ic));
            return sb.ToString();
        }

        /// <summary>Puts the real side in one isolation mode. AeroOff sets AerodynamicsFX's
        /// detailLevel to 0, so its own LateUpdate turns the FX cameras off and keeps them off
        /// (the X0 camera switch was undone by that LateUpdate before the render), and turns
        /// its light off in PreCull; AeroAndBlackbodyOff also zeroes every loaded part's
        /// blackbody glow; None restores everything.</summary>
        private void SetRealIsolation(Plan.RealIsolation mode, string why)
        {
            AerodynamicsFX a = Aero();
            if (mode == Plan.RealIsolation.None)
            {
                if (isolationActive && a != null) a.detailLevel = detailLevelBefore;
                isolationActive = false;
                lightOff = false;
                foreach (var kv in blackbodySaved) if (kv.Key != null) kv.Key.blackBodyRadiationAlphaMult = kv.Value;
                if (blackbodySaved.Count > 0) ParsekLog.Verbose(Tag, $"isolation restored ({why}): blackbody parts={blackbodySaved.Count.ToString(Ic)}");
                blackbodySaved.Clear();
                return;
            }
            if (!isolationActive && a != null) { detailLevelBefore = a.detailLevel; a.detailLevel = 0; isolationActive = true; }
            lightOff = true;
            if (mode == Plan.RealIsolation.AeroAndBlackbodyOff && blackbodySaved.Count == 0)
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                {
                    if (v == null || v.parts == null) continue;
                    foreach (Part p in v.parts)
                        if (p != null) { blackbodySaved[p] = p.blackBodyRadiationAlphaMult; p.blackBodyRadiationAlphaMult = 0f; }
                }
        }

        // ===================================================================================
        // frames
        // ===================================================================================

        private static IEnumerator Grab(Action<Color32[], int, int> got)
        {
            yield return new WaitForEndOfFrame();
            Texture2D t = ScreenCapture.CaptureScreenshotAsTexture();
            Color32[] px = t.GetPixels32();
            int w = t.width, h = t.height;
            Destroy(t);
            got(px, w, h);
        }

        private static List<Renderer> RenderersOf(GameObject root)
        {
            var list = new List<Renderer>();
            if (root == null) return list;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                if (r != null && r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)) list.Add(r);
            return list;
        }

        private static List<Renderer> RenderersOf(Vessel v)
        {
            var list = new List<Renderer>();
            if (v == null || v.parts == null) return list;
            foreach (Part p in v.parts) if (p != null) list.AddRange(RenderersOf(p.gameObject));
            return list;
        }

        private static Plan.PxRect ScreenRect(List<Renderer> rs, int w, int h)
        {
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            if (cam == null || rs.Count == 0) return new Plan.PxRect(0, 0, 0, 0);
            var pts = new List<Vector3d>();
            foreach (Renderer r in rs)
            {
                Bounds b = r.bounds;
                foreach (Vector3d c in Plan.BoxCorners(b.center, b.extents))
                    pts.Add(cam.WorldToScreenPoint((Vector3)c));
            }
            return Plan.RectFromScreenPoints(pts, w, h);
        }

        private Plan.PxRect OverlayMask(int w, int h) => Plan.WatchOverlayMaskPx(w, h, ParsekUiScale.CurrentSettingScale(),
            WatchOverlayBox.ReadTimeWidgetScale());

        private void Png(string name, Color32[] bottomUp, int w, int h)
        {
            if (bottomUp == null || w <= 0 || h <= 0 || bottomUp.Length != w * h) return;
            try
            {
                var bytes = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                {
                    int src = (h - 1 - y) * w;
                    for (int x = 0; x < w; x++)
                    {
                        Color32 c = bottomUp[src + x];
                        int o = (y * w + x) * 4;
                        bytes[o] = c.r; bytes[o + 1] = c.g; bytes[o + 2] = c.b; bytes[o + 3] = 255;
                    }
                }
                string dir = ScreenshotsDir();
                FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(w, h, bytes), Path.Combine(dir, name), Tag);
                files++;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "png " + name + ": write failed " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static string ScreenshotsDir()
        {
            string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private void WriteIndex(bool ghostLegDone)
        {
            string name = Plan.IndexFileName(ghostLegDone);
            try
            {
                string json = Plan.BuildIndexJson(frameW, frameH, markRecords, shotRecords, controlRecords);
                FileIOUtils.SafeWriteBytes(Encoding.UTF8.GetBytes(json), Path.Combine(ScreenshotsDir(), name), Tag);
                ParsekLog.Info(Tag, $"index written: Screenshots/{name} marks={markRecords.Count.ToString(Ic)} shots={shotRecords.Count.ToString(Ic)} " +
                    $"controls={controlRecords.Count.ToString(Ic)} bytes={json.Length.ToString(Ic)}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "index " + name + ": write failed " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ===================================================================================
        // the reentry vessel
        // ===================================================================================

        private static Vector3 Node(AvailablePart a, string id)
        {
            AttachNode n = a?.partPrefab != null ? a.partPrefab.FindAttachNode(id) : null;
            return n != null ? n.position : Vector3.zero;
        }

        /// <summary>Top to bottom: chute, probe (root), heat shield, TD-12, FL-T400, LV-T45.</summary>
        private static ConfigNode AuthorStack(Vessel host, out string desc)
        {
            AvailablePart chute = PartLoader.getPartInfoByName("parachuteSingle");
            AvailablePart probe = PartLoader.getPartInfoByName("probeStackSmall") ?? PartLoader.getPartInfoByName("probeCoreOcto.v2");
            AvailablePart shield = PartLoader.getPartInfoByName("HeatShield1");
            AvailablePart dec = PartLoader.getPartInfoByName("Decoupler.1");
            AvailablePart tank = PartLoader.getPartInfoByName("fuelTank");
            AvailablePart eng = PartLoader.getPartInfoByName("liquidEngine2.v2");
            desc = $"chute={chute?.name} probe={probe?.name} shield={shield?.name} dec={dec?.name} tank={tank?.name} eng={eng?.name}";
            if (chute == null || probe == null || shield == null || dec == null || tank == null) return null;
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(6);
            var parts = new List<ConfigNode>();
            const int iChute = 1, iShield = 2, iDec = 3, iTank = 4;
            int iEng = eng != null ? 5 : -1;
            parts.Add(GhostCoOrbitalRig.AuthorPartNode(probe, ids[0], 0, Vector3.zero,
                new Dictionary<string, int> { { "bottom", iShield }, { "top", iChute } }, null, null));
            parts.Add(GhostCoOrbitalRig.AuthorPartNode(chute, ids[1], 0, Node(probe, "top") - Node(chute, "bottom"),
                new Dictionary<string, int> { { "bottom", 0 } }, null, null));
            Vector3 shieldPos = Node(probe, "bottom") - Node(shield, "top");
            parts.Add(GhostCoOrbitalRig.AuthorPartNode(shield, ids[2], 0, shieldPos,
                new Dictionary<string, int> { { "top", 0 }, { "bottom", iDec } }, null, null));
            Vector3 decPos = shieldPos + Node(shield, "bottom") - Node(dec, "top");
            parts.Add(GhostCoOrbitalRig.AuthorPartNode(dec, ids[3], iShield, decPos,
                new Dictionary<string, int> { { "top", iShield }, { "bottom", iTank } }, null, null));
            Vector3 tankPos = decPos + Node(dec, "bottom") - Node(tank, "top");
            var tankAtt = new Dictionary<string, int> { { "top", iDec } };
            if (iEng > 0) tankAtt["bottom"] = iEng;
            parts.Add(GhostCoOrbitalRig.AuthorPartNode(tank, ids[4], iDec, tankPos, tankAtt, null, null));
            if (eng != null)
                parts.Add(GhostCoOrbitalRig.AuthorPartNode(eng, ids[5], iTank, tankPos + Node(tank, "bottom") - Node(eng, "top"),
                    new Dictionary<string, int> { { "top", iTank } }, null, null));
            Orbit o = host.orbit;
            return ProtoVessel.CreateVesselNode("FXC Probe", VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, o.referenceBody),
                0, parts.ToArray());
        }

        private static IEnumerator WaitLive(uint pid, Action<Vessel> found)
        {
            float end = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < end)
            {
                Vessel v = FlightRecorder.FindVesselByPid(pid);
                if (v != null && v.loaded && !v.packed && v.parts.Count > 0) { found(v); yield break; }
                yield return null;
            }
            found(null);
        }

        private static string Teleport(Vessel v, CelestialBody body)
        {
            double mpd = 2.0 * Math.PI * body.Radius / 360.0;
            double lat = PartParityAirPlan.PadLatitudeDeg, lon = PartParityAirPlan.PadLongitudeDeg - Plan.EntryWestOfPadM / mpd;
            Vector3d worldPos = body.GetWorldSurfacePosition(lat, lon, Plan.EntryAltitudeM);
            Vector3d up = (worldPos - body.position).normalized;
            Vector3d eastPos = body.GetWorldSurfacePosition(lat, lon + 0.001, Plan.EntryAltitudeM);
            Vector3d east = Vector3d.Exclude(up, eastPos - worldPos).normalized;
            double fpa = Plan.EntryFlightPathDeg * Math.PI / 180.0;
            Vector3d srfVel = (east * Math.Cos(fpa) - up * Math.Sin(fpa)) * Plan.EntrySurfaceSpeedMps;
            Vector3d obtVel = srfVel + body.getRFrmVel(worldPos);
            // Booster first: the stack's +Y (chute end) points against the airflow.
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, -((Vector3)srfVel).normalized);
            if (!v.packed) v.GoOnRails();
            double ut = Planetarium.GetUniversalTime();
            v.SetRotation(rot);
            v.orbit.UpdateFromStateVectors((worldPos - body.position).xzy, obtVel.xzy, body, ut);
            v.orbitDriver.updateFromParameters();
            FloatingOrigin.SetOffset(v.transform.position);
            OrbitPhysicsManager.CheckReferenceFrame();
            OrbitPhysicsManager.HoldVesselUnpack(10);
            v.UpdatePosVel();
            return $"lat={lat.ToString("0.0000", Ic)} lon={lon.ToString("0.0000", Ic)} alt={Plan.EntryAltitudeM.ToString("0", Ic)} " +
                $"srfSpeed={Plan.EntrySurfaceSpeedMps.ToString("0", Ic)} fpa=-{Plan.EntryFlightPathDeg.ToString("0", Ic)}deg " +
                $"obtSpeed={obtVel.magnitude.ToString("0.0", Ic)} pe={v.orbit.PeA.ToString("0", Ic)} ap={v.orbit.ApA.ToString("0", Ic)}";
        }

        private static Part FindPart(Vessel v, uint pid)
        {
            if (v == null || v.parts == null) return null;
            foreach (Part p in v.parts) if (p != null && p.persistentId == pid) return p;
            return null;
        }

        private static Vessel FindLoadedVesselWithPart(uint pid, Vessel except)
        {
            if (pid == 0) return null;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null && v != except && FindPart(v, pid) != null) return v;
            return null;
        }

        private static bool AnyPartInWater(Vessel v)
        {
            if (v == null || v.parts == null) return false;
            foreach (Part p in v.parts) if (p != null && p.WaterContact) return true;
            return false;
        }

        private string Trace(Vessel v)
        {
            double maxSkin = 0; string hot = "-";
            foreach (Part p in v.parts)
                if (p != null && p.skinTemperature > maxSkin) { maxSkin = p.skinTemperature; hot = p.partInfo.name; }
            Vessel booster = FindLoadedVesselWithPart(boosterPartPid, v);
            return $"ut={Planetarium.GetUniversalTime().ToString("0.00", Ic)} alt={v.altitude.ToString("0", Ic)} mach={v.mach.ToString("0.00", Ic)} " +
                $"rho={v.atmDensity.ToString("0.00000", Ic)} srfSpeed={v.srfSpeed.ToString("0.0", Ic)} vSpeed={v.verticalSpeed.ToString("0.0", Ic)} " +
                $"parts={v.parts.Count.ToString(Ic)} hottest={hot}@{maxSkin.ToString("0", Ic)}K " +
                $"booster={(booster != null ? (booster.transform.position - v.transform.position).magnitude.ToString("0", Ic) + "m" : "none")} " +
                $"sit={v.situation} {AeroLine()}";
        }

        // ===================================================================================
        // real leg
        // ===================================================================================

        private static void ResetCarriedState()
        {
            realShots = new List<RealShot>();
            realPx.Clear(); markRecords.Clear(); shotRecords.Clear(); controlRecords.Clear();
            mainRecIds.Clear(); boosterRecIds.Clear();
            rootPartPid = 0; boosterPartPid = 0; frameW = 0; frameH = 0;
        }

        private IEnumerator Real()
        {
            ResetCarriedState();
            Vessel host = FlightGlobals.ActiveVessel;
            ParsekFlight flight = ParsekFlight.Instance;
            if (host == null || flight == null) { AbortLeg("real: ABORT no host / flight"); yield break; }
            CelestialBody body = host.mainBody;
            ParsekLog.Info(Tag, $"real env: host={host.vesselName} sit={host.situation} screen={Screen.width.ToString(Ic)}x{Screen.height.ToString(Ic)} " +
                $"aeroFxQuality={GameSettings.AERO_FX_QUALITY.ToString(Ic)} uiScale={ParsekUiScale.CurrentSettingScale().ToString("0.00", Ic)} " +
                $"watchCutoffKm={DistanceThresholds.GhostFlight.DefaultWatchCameraCutoffKm.ToString("0", Ic)} " +
                $"ghostVisualRangeM={DistanceThresholds.GhostVisualRangeMeters.ToString("0", Ic)} {AeroLine()}");
            RaiseAeroQuality("real");
            ConfigNode node = AuthorStack(host, out string partsDesc);
            ParsekLog.Info(Tag, "real author: " + partsDesc);
            if (node == null) { AbortLeg("real: ABORT parts missing"); yield break; }
            PartParityAirPlan.SlotLatLon(0, 1, body.Radius, out double lat, out double lon);
            uint pid = GhostCoOrbitalRig.SpawnInAir(node, body, lat, lon, PartParityStateRules.AirSpawnAltitudeM, 0.0, "fxc1-probe", Tag);
            Vessel v = null;
            yield return WaitLive(pid, x => v = x);
            if (v == null) { AbortLeg("real: ABORT never live pid=" + pid.ToString(Ic)); yield break; }
            FlightGlobals.ForceSetActiveVessel(v);
            float sw = Time.realtimeSinceStartup + 5f;
            while (FlightGlobals.ActiveVessel != v && Time.realtimeSinceStartup < sw) yield return null;
            yield return null; yield return null;
            ParsekLog.Info(Tag, "real teleport: " + Teleport(v, body));
            float uw = Time.realtimeSinceStartup + 6f;
            while (v.packed && Time.realtimeSinceStartup < uw) yield return null;
            if (v.packed) { ParsekLog.Info(Tag, "real: still packed after the hold, GoOffRails"); v.GoOffRails(); yield return null; }
            yield return new WaitForSeconds(0.5f);
            v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            yield return null;
            bool sas = v.Autopilot != null && v.Autopilot.SetMode(VesselAutopilot.AutopilotMode.Retrograde);
            ParsekLog.Info(Tag, $"real unpacked={!v.packed} sasRetrograde={sas} " + Trace(v));
            DisableCameraFx();

            rootPartPid = v.rootPart.persistentId;
            foreach (Part p in v.parts) if (p.partInfo.name == "fuelTank") boosterPartPid = p.persistentId;
            uint probeVesselPid = v.persistentId;

            flight.StartRecording();
            ParsekLog.Info(Tag, $"real recording started ut={Planetarium.GetUniversalTime().ToString("R", Ic)} rootPart={rootPartPid.ToString(Ic)} " +
                $"boosterPart={boosterPartPid.ToString(Ic)} vesselPid={probeVesselPid.ToString(Ic)}");
            if (FlightCamera.fetch != null) FlightCamera.fetch.DeactivateUpdate();
            SetPose(v.rootPart.transform, Plan.MainPose, body);

            var done = new HashSet<string>();
            var missed = new List<string>();
            double maxMach = 0, nextTrace = 0, splashUt = double.NaN;
            bool staged = false, chuteArmed = false, preposed = false;
            uint boosterVesselPid = 0;
            Plan.RealLegEnd end;
            while (true)
            {
                yield return null;
                bool lost = v == null || v.state == Vessel.State.DEAD || v.rootPart == null;
                double ut = Planetarium.GetUniversalTime();
                end = Plan.DecideRealLegEnd(lost, ut, splashUt, Plan.RealLegTimeoutUt);
                if (end != Plan.RealLegEnd.Continue) break;
                if (ut >= nextTrace) { nextTrace = ut + 1.0; ParsekLog.Info(Tag, "trace " + Trace(v)); }
                if (v.altitude < 70000.0) maxMach = Math.Max(maxMach, v.mach);
                if (Plan.ShouldStage(staged, v.altitude))
                {
                    staged = true;
                    boosterVesselPid = Stage(v);
                    continue;
                }
                if (Plan.ShouldArmChute(chuteArmed, done, v.altitude))
                {
                    chuteArmed = true;
                    ModuleParachute chute = v.FindPartModuleImplementing<ModuleParachute>();
                    if (chute != null) chute.Deploy();
                    ParsekLog.Info(Tag, $"real chute armed={(chute != null)} " + Trace(v));
                }
                if (!preposed && Plan.ShouldPreposeSplash(done, v.altitude))
                {
                    preposed = true;
                    SetPose(v.rootPart.transform, Plan.SplashSidePose, body);
                    ParsekLog.Info(Tag, "real splash pose set " + Trace(v));
                }
                var sample = new Plan.FlightSample
                {
                    AltitudeM = v.altitude, Mach = v.mach, MaxMach = maxMach,
                    Splashed = v.Splashed || v.situation == Vessel.Situations.SPLASHED || AnyPartInWater(v),
                };
                missed.Clear();
                string mark = Plan.SelectMark(done, sample, missed);
                if (mark == null) continue;
                foreach (string m in missed)
                {
                    done.Add(m);
                    markRecords.Add(new Plan.MarkRecord { Mark = m, Status = "missed", Ut = ut, AltitudeM = v.altitude, Mach = v.mach });
                    ParsekLog.Info(Tag, "real mark " + m + " missed " + Trace(v));
                }
                done.Add(mark);
                if (mark == Plan.MarkSplash)
                {
                    splashUt = ut;
                    yield return SplashSequence(v, body);
                }
                else yield return AeroSequence(mark, v, body);
            }

            ParsekLog.Info(Tag, $"real end: reason={end} maxMach={maxMach.ToString("0.00", Ic)} splashUt={(double.IsNaN(splashUt) ? "none" : splashUt.ToString("0.00", Ic))} " +
                (v != null && v.rootPart != null ? Trace(v) : "probe gone"));
            foreach (string m in Plan.MarkOrder)
                if (!done.Contains(m))
                {
                    markRecords.Add(new Plan.MarkRecord { Mark = m, Status = "not-reached", Ut = double.NaN, AltitudeM = double.NaN, Mach = double.NaN });
                    ParsekLog.Info(Tag, "real mark " + m + " not reached (" + end + ")");
                }
            poseFrame = null; pose = null;
            if (FlightCamera.fetch != null) FlightCamera.fetch.ActivateUpdate();
            CommitAndPrepareReplay(flight, probeVesselPid, boosterVesselPid);
            RestoreCameraFx();
            RestoreAeroQuality("real leg done");
            WriteIndex(false);
            GameEvents.onShowUI.Fire();
            ParsekLog.Info(Tag, $"REAL DONE shots={realShots.Count.ToString(Ic)} storedFrames={realPx.Count.ToString(Ic)} files={files.ToString(Ic)} " +
                $"marksShot={(done.Count - CountStatus("missed")).ToString(Ic)} splash={(!double.IsNaN(splashUt))} end={end} ut={Planetarium.GetUniversalTime().ToString("0.0", Ic)}");
        }

        private static int CountStatus(string status)
        {
            int n = 0;
            foreach (Plan.MarkRecord m in markRecords) if (m.Status == status) n++;
            return n;
        }

        private uint Stage(Vessel v)
        {
            Part decPart = null;
            foreach (Part p in v.parts) if (p.FindModuleImplementing<ModuleDecouplerBase>() != null) decPart = p;
            ModuleDecouplerBase dm = decPart != null ? decPart.FindModuleImplementing<ModuleDecouplerBase>() : null;
            BaseEvent de = dm != null ? dm.Events["Decouple"] : null;
            if (de != null) de.Invoke(); else if (dm != null) dm.Decouple();
            Vessel bv = FindLoadedVesselWithPart(boosterPartPid, v);
            uint bpid = bv != null ? bv.persistentId : 0;
            ParsekLog.Info(Tag, $"real staged decoupler={(dm != null)} boosterVessel={bpid.ToString(Ic)} " + Trace(v));
            return bpid;
        }

        /// <summary>Commits the tree, then ends the replay quietly: the probe's recordings end
        /// Recovered and the booster's Destroyed, all without a snapshot, so no vessel spawns
        /// and no end blast plays beside the splash mark (test data the rig just recorded).</summary>
        private void CommitAndPrepareReplay(ParsekFlight flight, uint probeVesselPid, uint boosterVesselPid)
        {
            string treeId = flight.ActiveTreeForDisplay != null ? flight.ActiveTreeForDisplay.Id : null;
            flight.StopRecording();
            flight.CommitTreeFlight();
            flight.StopRecording();
            if (flight.HasActiveTree) flight.AutoDiscardActiveTreeWithMessage("fxc1-rig", "fxc1 rig", "fxc1-rig", false);
            flight.SuppressCommittedSpawnedRestoreForActiveVessel("fxc1-rig");
            var recDesc = new StringBuilder();
            foreach (RecordingTree t in RecordingStore.CommittedTrees)
            {
                if (t.Id != treeId) continue;
                foreach (Recording r in t.Recordings.Values)
                {
                    bool isMain = !r.IsDebris && r.VesselPersistentId == probeVesselPid;
                    bool isBooster = boosterVesselPid != 0 && r.VesselPersistentId == boosterVesselPid;
                    TerminalState? before = r.TerminalStateValue;
                    r.TerminalStateValue = isMain ? TerminalState.Recovered : TerminalState.Destroyed;
                    r.VesselSnapshot = null;
                    if (isMain) mainRecIds.Add(r.RecordingId);
                    else boosterRecIds.Add(r.RecordingId);
                    recDesc.Append($"{r.RecordingId}:{r.VesselName}:pid={r.VesselPersistentId.ToString(Ic)}:debris={r.IsDebris}:" +
                        $"{(isMain ? "main" : isBooster ? "booster" : "other")}:ut={r.StartUT.ToString("0.0", Ic)}..{r.EndUT.ToString("0.0", Ic)}:" +
                        $"terminal={(before.HasValue ? before.Value.ToString() : "none")}->{r.TerminalStateValue}; ");
                }
            }
            ParsekLog.Info(Tag, $"real committed tree={treeId ?? "none"} main={mainRecIds.Count.ToString(Ic)} booster={boosterRecIds.Count.ToString(Ic)} recs=[{recDesc}]");
        }

        private Plan.MarkRecord RecordMark(string mark, Vessel v)
        {
            AerodynamicsFX a = Aero();
            var rec = new Plan.MarkRecord
            {
                Mark = mark, Status = "shot", Ut = Planetarium.GetUniversalTime(), AltitudeM = v.altitude, Mach = v.mach,
                Density = v.atmDensity, FxScalar = a != null ? a.FxScalar : double.NaN,
            };
            markRecords.Add(rec);
            return rec;
        }

        private RealShot TakeRealShot(Plan.ShotPlan plan, string mark, Vessel v, Vessel booster, Color32[] px, int w, int h,
            Dictionary<string, Color32[]> frames)
        {
            frameW = w; frameH = h;
            var s = new RealShot
            {
                Shot = plan, Mark = mark, Ut = Planetarium.GetUniversalTime(),
                Probe = ScreenRect(RenderersOf(v), w, h), Booster = ScreenRect(RenderersOf(booster), w, h),
            };
            realShots.Add(s);
            frames[plan.Kind] = px;
            if (plan.KeepForDiff && plan.OnGhost) realPx[s.Label] = px;
            shotRecords.Add(new Plan.ShotRecord
            {
                Side = Plan.SideReal, Mark = mark, Kind = plan.Kind, File = Plan.ShotFileName(Plan.SideReal, mark, plan.Kind),
                Pose = plan.Pose.Name, Isolation = plan.Real.ToString(), Ut = s.Ut, WantUt = s.Ut, Probe = s.Probe, Booster = s.Booster,
                Note = "warpRate=" + TimeWarp.CurrentRate.ToString("0.##", Ic),
            });
            return s;
        }

        /// <summary>The real side of one aero mark (Plan.AeroMarkShots): the poses settle two
        /// frames after a change; every frame after the first is one frame after the one before.</summary>
        private IEnumerator AeroSequence(string mark, Vessel v, CelestialBody body)
        {
            ParsekLog.Info(Tag, $"mark {mark} begin " + Trace(v));
            RecordMark(mark, v);
            Vessel booster = FindLoadedVesselWithPart(boosterPartPid, v);
            Part boosterPart = booster != null ? FindPart(booster, boosterPartPid) : null;
            List<Plan.ShotPlan> plan = Plan.AeroMarkShots(boosterPart != null, FireflyInstalled());
            var frames = new Dictionary<string, Color32[]>();
            Plan.PoseSpec current = null;
            int w = 0, h = 0;
            foreach (Plan.ShotPlan shot in plan)
            {
                if (shot.Pose != current)
                {
                    current = shot.Pose;
                    SetPose(shot.Pose.OnBooster && boosterPart != null ? boosterPart.transform : v.rootPart.transform, shot.Pose, body);
                    yield return null; yield return null;
                }
                else yield return null;
                SetRealIsolation(shot.Real, mark + "-" + shot.Kind);
                if (shot.Real != Plan.RealIsolation.None) yield return null;
                Color32[] got = null;
                yield return Grab((px, ww, hh) => { got = px; w = ww; h = hh; });
                TakeRealShot(shot, mark, v, booster, got, w, h, frames);
                if (shot.Real != Plan.RealIsolation.None)
                    ParsekLog.Info(Tag, $"mark {mark} shot {shot.Kind} isolation={shot.Real} {AeroLine()}");
                // A plain shot after an isolation frame restores first (D is the restored check).
                if (shot.Real == Plan.RealIsolation.None) SetRealIsolation(Plan.RealIsolation.None, mark + "-" + shot.Kind);
            }
            SetRealIsolation(Plan.RealIsolation.None, mark + " end");
            SetPose(v.rootPart.transform, Plan.MainPose, body);
            ReportAeroLayers(mark, frames, w, h);
            WriteFrames(Plan.SideReal, mark, frames, w, h);
            ParsekLog.Info(Tag, $"mark {mark} end " + Trace(v));
        }

        private void ReportAeroLayers(string mark, Dictionary<string, Color32[]> frames, int w, int h)
        {
            frames.TryGetValue("A1", out Color32[] a1);
            frames.TryGetValue("B", out Color32[] b);
            frames.TryGetValue("C", out Color32[] c);
            frames.TryGetValue("D", out Color32[] d);
            RealShot a1Shot = realShots.Find(x => x.Mark == mark && x.Shot.Kind == "A1");
            Plan.PxRect probe = a1Shot != null ? Plan.Dilate(a1Shot.Probe, Plan.MaskDilatePx, w, h) : new Plan.PxRect(0, 0, 0, 0);
            frames.TryGetValue("A" + Plan.ConsecutiveFrames.ToString(Ic), out Color32[] a8);
            int aero = Plan.DiffAll(a1, b), glow = Plan.DiffAll(b, c), restore = Plan.DiffAll(a1, d);
            int near = Plan.DiffAll(a8, b), noise2 = Plan.TwoFrameNoise(frames);
            int noiseMax = -1;
            var noise = new StringBuilder();
            for (int i = 2; i <= Plan.ConsecutiveFrames; i++)
            {
                frames.TryGetValue("A" + i.ToString(Ic), out Color32[] ai);
                int n = Plan.DiffAll(a1, ai);
                noiseMax = Math.Max(noiseMax, n);
                noise.Append(n.ToString(Ic)).Append(i < Plan.ConsecutiveFrames ? "," : "");
            }
            ParsekLog.Info(Tag, $"mark {mark} real layers: aero(A1-B) all={aero.ToString(Ic)} probe={Plan.DiffIn(a1, b, w, probe).ToString(Ic)} | " +
                $"glow(B-C) all={glow.ToString(Ic)} probe={Plan.DiffIn(b, c, w, probe).ToString(Ic)} | restore(A1-D) all={restore.ToString(Ic)} | " +
                $"noise(A1-A2..A8) all=[{noise}] max={noiseMax.ToString(Ic)} | near(A8-B) all={near.ToString(Ic)} " +
                $"noise2(Ak-Ak+2) max={noise2.ToString(Ic)} | probeRect={(a1Shot != null ? a1Shot.Probe.Format() : "none")}");
            LogFlameMean(Plan.SideReal, mark, frames, w, h, a1Shot != null ? a1Shot.Probe : new Plan.PxRect(0, 0, 0, 0));
            if (a1 != null && b != null) Png(Plan.LayerFileName(Plan.SideReal, mark, "aero"), Plan.DiffImage(a1, b), w, h);
            if (b != null && c != null) Png(Plan.LayerFileName(Plan.SideReal, mark, "glow"), Plan.DiffImage(b, c), w, h);
            string control = mark == Plan.ControlAeroColdMark ? Plan.ControlAeroCold : mark == Plan.ControlAeroHotMark ? Plan.ControlAeroHot : null;
            if (control == null) return;
            bool cold = control == Plan.ControlAeroCold;
            string verdict = cold ? Plan.AeroColdVerdict(near, noise2) : Plan.AeroHotVerdict(near, noise2);
            int controlAero = near, controlNoise = noise2;
            controlRecords.Add(new Plan.ControlRecord { Name = control, Mark = mark, Verdict = verdict, Aero = controlAero, Noise = controlNoise });
            ParsekLog.Info(Tag, $"control {control} mark={mark} verdict={verdict} aero={controlAero.ToString(Ic)} noiseMax={controlNoise.ToString(Ic)}" +
                " (A8-B against Ak-Ak+2) (report-only)");
        }

        /// <summary>The mark's flame over its eight plain frames (<see cref="Plan.FlameMean"/>), one
        /// line per side; the sheet's A1 alone is one frame of a flicker.</summary>
        private static void LogFlameMean(string side, string mark, Dictionary<string, Color32[]> frames, int w, int h, Plan.PxRect probe)
        {
            Plan.PxRect rect = Plan.Dilate(probe, Plan.FlameRectPadPx, w, h);
            var m = Plan.FlameMean(frames, w, rect);
            ParsekLog.Info(Tag, $"mark {mark} {side} flame mean(A1..A{Plan.ConsecutiveFrames.ToString(Ic)}) frames={m.Frames.ToString(Ic)} " +
                $"luminance={m.Luminance.ToString("0", Ic)} lit={m.Lit.ToString("0", Ic)} rect={rect.Format()}");
        }

        private void WriteFrames(string side, string mark, Dictionary<string, Color32[]> frames, int w, int h)
        {
            foreach (var kv in frames) Png(Plan.ShotFileName(side, mark, kv.Key), kv.Value, w, h);
        }

        /// <summary>The real splash: eight consecutive frames from the frame the splash is seen,
        /// then the timed frames (Plan.SplashShots), all from the surface poses.</summary>
        private IEnumerator SplashSequence(Vessel v, CelestialBody body)
        {
            double splashUt = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, $"mark splash begin waterContact={AnyPartInWater(v)} splashed={v.Splashed} " + Trace(v));
            RecordMark(Plan.MarkSplash, v);
            var frames = new Dictionary<string, Color32[]>();
            int w = 0, h = 0;
            bool first = true;
            foreach (Plan.ShotPlan shot in Plan.SplashShots())
            {
                SetPose(v.rootPart.transform, shot.Pose, body);
                if (shot.DelaySeconds > 0)
                    while (Planetarium.GetUniversalTime() < splashUt + shot.DelaySeconds) yield return null;
                else if (!first) yield return null;
                first = false;
                Color32[] got = null;
                yield return Grab((px, ww, hh) => { got = px; w = ww; h = hh; });
                TakeRealShot(shot, Plan.MarkSplash, v, null, got, w, h, frames);
            }
            WriteFrames(Plan.SideReal, Plan.MarkSplash, frames, w, h);
            ParsekLog.Info(Tag, $"mark splash end frames={frames.Count.ToString(Ic)} splashUt={splashUt.ToString("0.000", Ic)} " + Trace(v));
        }

        // ===================================================================================
        // ghost leg
        // ===================================================================================

        private static Transform FindGhostPart(GameObject ghost, uint pid)
        {
            if (ghost == null) return null;
            string want = "ghost_part_" + pid.ToString(Ic);
            foreach (Transform t in ghost.GetComponentsInChildren<Transform>(false))
                if (t.name == want) return t;
            return null;
        }

        private static bool FindGhost(HashSet<string> ids, uint partPid, out int index, out GhostPlaybackState state, out Transform part)
        {
            index = -1; state = null; part = null;
            ParsekFlight f = ParsekFlight.Instance;
            if (f == null || ids.Count == 0) return false;
            foreach (var kv in f.ghostStates)
            {
                GhostPlaybackState s = kv.Value;
                if (s == null || s.ghost == null || !s.ghost.activeInHierarchy || !ids.Contains(s.recordingId)) continue;
                Transform t = FindGhostPart(s.ghost, partPid);
                if (t == null) continue;
                index = kv.Key; state = s; part = t;
                return true;
            }
            return false;
        }

        private float lastWatchTry = -10f, lastWatchWhyLog = -10f;

        private void EnsureWatch(int index)
        {
            ParsekFlight f = ParsekFlight.Instance;
            if (f == null || index < 0) return;
            if (f.IsWatchingGhost && f.WatchedRecordingIndex == index) return;
            if (Time.realtimeSinceStartup - lastWatchTry < 1f) return;
            lastWatchTry = Time.realtimeSinceStartup;
            f.EnterWatchMode(index);
            ParsekLog.Info(Tag, $"ghost watch enter index={index.ToString(Ic)} watching={f.IsWatchingGhost} watchedIndex={f.WatchedRecordingIndex.ToString(Ic)}");
        }

        /// <summary>An unwatched ghost 50 km or more from the host is hidden by the distance LOD,
        /// so the 75 km mark would find no ghost (X0's first flight); the main recording that
        /// covers this UT is watched by its committed index, which forces full fidelity.</summary>
        private string WatchMainByRecording(double ut)
        {
            ParsekFlight f = ParsekFlight.Instance;
            if (f == null) return "no flight";
            var sb = new StringBuilder();
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            int pick = -1;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r == null || !mainRecIds.Contains(r.RecordingId)) continue;
                f.ghostStates.TryGetValue(i, out GhostPlaybackState st);
                bool covers = r.StartUT <= ut && ut <= r.EndUT;
                sb.Append($"[#{i.ToString(Ic)} {r.RecordingId} ut={r.StartUT.ToString("0.0", Ic)}..{r.EndUT.ToString("0.0", Ic)} covers={covers} " +
                    $"state={(st != null)} ghost={(st != null && st.ghost != null)} dist={(st != null ? st.lastDistance : -1).ToString("0", Ic)}m] ");
                if (covers && st != null && pick < 0) pick = i;
            }
            if (pick >= 0) EnsureWatch(pick);
            sb.Append($"pick={pick.ToString(Ic)} watching={f.IsWatchingGhost} watchedIndex={f.WatchedRecordingIndex.ToString(Ic)}");
            return sb.ToString();
        }

        private static string GhostFlags(GhostPlaybackState s)
        {
            if (s == null) return "none";
            ReentryFxInfo r = s.reentryFxInfo;
            return $"rec={s.recordingId} fxSuppressed={s.visualFxSuppressed} lod={s.distanceLodReduced} fidelityReduced={s.fidelityReduced} " +
                $"reentryFx={(r != null)} pendingBuild={s.reentryFxPendingBuild} intensity={(r != null ? r.lastIntensity : -1f).ToString("0.000", Ic)} " +
                $"sheath={(r != null && r.lastSheathDecision.HasValue ? r.lastSheathDecision.Value.ToString() : "none")}";
        }

        private static ReentryIsolation ToEngineIsolation(Plan.GhostIsolation g)
            => g == Plan.GhostIsolation.FireAndShell ? ReentryIsolation.FireAndShell
             : g == Plan.GhostIsolation.FireShellAndGlow ? ReentryIsolation.FireShellAndGlow
             : ReentryIsolation.None;

        private IEnumerator Ghost()
        {
            if (realShots == null || realShots.Count == 0) { AbortLeg("ghost: ABORT no real shots in this process"); yield break; }
            Vessel active = FlightGlobals.ActiveVessel;
            CelestialBody body = active != null ? active.mainBody : FlightGlobals.currentMainBody;
            ParsekLog.Info(Tag, $"ghost env: active={(active != null ? active.vesselName : "none")} sit={(active != null ? active.situation.ToString() : "-")} " +
                $"srfSpeed={(active != null ? active.srfSpeed : -1).ToString("0.0", Ic)} ut={Planetarium.GetUniversalTime().ToString("0.00", Ic)} " +
                $"mainRecs={mainRecIds.Count.ToString(Ic)} boosterRecs={boosterRecIds.Count.ToString(Ic)} {AeroLine()}");
            DisableCameraFx();
            RaiseAeroQuality("ghost");
            if (FlightCamera.fetch != null) FlightCamera.fetch.DeactivateUpdate();
            int captured = 0, late = 0, missing = 0;
            var ordered = new List<RealShot>(realShots);
            ordered.RemoveAll(s => !s.Shot.OnGhost);
            ordered.Sort((a, b) => a.Ut.CompareTo(b.Ut));
            var markFrames = new Dictionary<string, Color32[]>();
            string prevMark = null;
            int w = 0, h = 0;
            foreach (RealShot s in ordered)
            {
                if (prevMark != null && s.Mark != prevMark)
                {
                    FlushGhostMark(prevMark, markFrames, w, h);
                    UnlockFrameStep("mark " + prevMark + " done");
                }
                prevMark = s.Mark;
                // Only a shot still ahead waits: a nested enumerator costs the frame it ends in
                // even when it yields nothing, and inside a burst every shot is due at once, so
                // an empty wait put each ghost shot one frame (0.02 s) behind the last (FXC-1
                // 2026-12-01_2004: the burst still drifted to 0.12 s by A8 with one step a frame).
                if (ShotStillAhead(s)) yield return WaitForShot(s, body);
                LockFrameStep(s.Mark);
                if (Planetarium.GetUniversalTime() > s.Ut + 0.1)
                {
                    late++;
                    ParsekLog.Info(Tag, $"ghost shot {s.Label} LATE ut={Planetarium.GetUniversalTime().ToString("0.000", Ic)} want={s.Ut.ToString("0.000", Ic)}");
                    continue;
                }
                int idx; GhostPlaybackState st; Transform frame;
                bool found = s.Shot.Pose.OnBooster
                    ? FindGhost(boosterRecIds, boosterPartPid, out idx, out st, out frame)
                    : FindGhost(mainRecIds, rootPartPid, out idx, out st, out frame);
                if (!found)
                {
                    missing++;
                    ParsekLog.Info(Tag, $"ghost shot {s.Label} MISSING ghost ut={Planetarium.GetUniversalTime().ToString("0.000", Ic)} why: " +
                        WatchMainByRecording(Planetarium.GetUniversalTime()));
                    continue;
                }
                SetPose(frame, s.Shot.Pose, body);
                bool armed = s.Shot.Ghost != Plan.GhostIsolation.None
                    && GhostPlaybackEngine.ArmReentryIsolationForOneFrame(st, ToEngineIsolation(s.Shot.Ghost));
                if (s.Shot.Ghost != Plan.GhostIsolation.None && !armed)
                    ParsekLog.Info(Tag, $"ghost shot {s.Label} isolation {s.Shot.Ghost} not armed (no reentry FX built)");
                yield return null;
                Color32[] px = null;
                yield return Grab((p, ww, hh) => { px = p; w = ww; h = hh; });
                captured++;
                markFrames[s.Shot.Kind] = px;
                RecordGhostShot(s, idx, st, frame, armed, px, w, h);
            }
            if (prevMark != null) FlushGhostMark(prevMark, markFrames, w, h);
            UnlockFrameStep("ghost leg done");
            poseFrame = null; pose = null;
            if (FlightCamera.fetch != null) FlightCamera.fetch.ActivateUpdate();
            RestoreCameraFx();
            RestoreAeroQuality("ghost leg done");
            WriteIndex(true);
            GameEvents.onShowUI.Fire();
            ParsekLog.Info(Tag, $"GHOST DONE captured={captured.ToString(Ic)} late={late.ToString(Ic)} missing={missing.ToString(Ic)} " +
                $"files={files.ToString(Ic)} ut={Planetarium.GetUniversalTime().ToString("0.0", Ic)}");
        }

        private static bool ShotStillAhead(RealShot s) => Planetarium.GetUniversalTime() + 1.5 * Time.deltaTime < s.Ut;

        /// <summary>Waits until one frame before the shot's UT, keeping the ghost watched and
        /// the camera on its pose.</summary>
        private IEnumerator WaitForShot(RealShot s, CelestialBody body)
        {
            while (ShotStillAhead(s))
            {
                if (FindGhost(mainRecIds, rootPartPid, out int mi, out GhostPlaybackState _, out Transform mt))
                {
                    EnsureWatch(mi);
                    if (!s.Shot.Pose.OnBooster) SetPose(mt, s.Shot.Pose, body);
                }
                else if (Time.realtimeSinceStartup - lastWatchWhyLog >= 1f)
                {
                    lastWatchWhyLog = Time.realtimeSinceStartup;
                    ParsekLog.Info(Tag, "ghost watch-by-recording ut=" + Planetarium.GetUniversalTime().ToString("0.00", Ic) + " " +
                        WatchMainByRecording(Planetarium.GetUniversalTime()));
                }
                if (s.Shot.Pose.OnBooster && FindGhost(boosterRecIds, boosterPartPid, out int _, out GhostPlaybackState _, out Transform bt))
                    SetPose(bt, s.Shot.Pose, body);
                yield return null;
            }
        }

        private void RecordGhostShot(RealShot s, int idx, GhostPlaybackState st, Transform frame, bool armed, Color32[] px, int w, int h)
        {
            double ut = Planetarium.GetUniversalTime();
            Vessel av = FlightGlobals.ActiveVessel;
            double dist = av != null ? (frame.position - av.transform.position).magnitude : -1;
            FindGhost(mainRecIds, rootPartPid, out int _, out GhostPlaybackState mainSt, out Transform _);
            FindGhost(boosterRecIds, boosterPartPid, out int _, out GhostPlaybackState bSt, out Transform _);
            Plan.PxRect rm = ScreenRect(mainSt != null ? RenderersOf(mainSt.ghost) : new List<Renderer>(), w, h);
            Plan.PxRect rb = ScreenRect(bSt != null ? RenderersOf(bSt.ghost) : new List<Renderer>(), w, h);
            int framing = s.Shot.Pose.OnBooster ? Plan.FramingDeltaPx(s.Booster, rb) : Plan.FramingDeltaPx(s.Probe, rm);
            string cmp = "no real frame kept";
            if (realPx.TryGetValue(s.Label, out Color32[] real) && real != null && px != null && real.Length == px.Length)
            {
                var masks = new List<Plan.PxRect> { s.Probe, s.Booster, rm, rb, OverlayMask(w, h) };
                cmp = "real-vs-ghost outside masks: " + Plan.DiffOutside(real, px, w, h, masks).Format() +
                    $" | inside probe rect diff={Plan.DiffIn(real, px, w, s.Probe).ToString(Ic)} ghostRect diff={Plan.DiffIn(real, px, w, rm).ToString(Ic)}";
                Png(Plan.DiffFileName(s.Mark, s.Shot.Kind), Plan.DiffImage(real, px), w, h);
                realPx.Remove(s.Label);
            }
            if (s.Shot.Kind == "A1" || s.Shot.Kind == "S1")
                foreach (Plan.MarkRecord m in markRecords) if (m.Mark == s.Mark) m.GhostToHostM = dist;
            shotRecords.Add(new Plan.ShotRecord
            {
                Side = Plan.SideGhost, Mark = s.Mark, Kind = s.Shot.Kind, File = Plan.ShotFileName(Plan.SideGhost, s.Mark, s.Shot.Kind),
                Pose = s.Shot.Pose.Name, Isolation = s.Shot.Ghost.ToString() + (armed ? "" : s.Shot.Ghost != Plan.GhostIsolation.None ? ":not-armed" : ""),
                Ut = ut, WantUt = s.Ut, Probe = rm, Booster = rb, FramingDeltaPx = framing,
                Note = $"index={idx.ToString(Ic)} ghostToHost={dist.ToString("0", Ic)}m warpRate={TimeWarp.CurrentRate.ToString("0.##", Ic)}",
            });
            ParsekFlight f = ParsekFlight.Instance;
            ParsekLog.Info(Tag, $"ghost shot {s.Label} ut={ut.ToString("0.000", Ic)} dUt={(ut - s.Ut).ToString("0.000", Ic)} isolation={s.Shot.Ghost} armed={armed} " +
                $"index={idx.ToString(Ic)} watching={(f != null && f.IsWatchingGhost)} ghostToHost={dist.ToString("0", Ic)}m " +
                $"withinWatchCutoff={(dist >= 0 && dist <= DistanceThresholds.GhostFlight.GetWatchCameraCutoffMeters())} " +
                $"rects real={s.Probe.Format()} ghost={rm.Format()} framingDeltaPx={framing.ToString(Ic)} flags[{GhostFlags(st)}] {cmp} | {AeroLine()}");
        }

        private void FlushGhostMark(string mark, Dictionary<string, Color32[]> frames, int w, int h)
        {
            if (Plan.IsAeroMark(mark))
            {
                frames.TryGetValue("A1", out Color32[] a1);
                frames.TryGetValue("B", out Color32[] b);
                frames.TryGetValue("C", out Color32[] c);
                frames.TryGetValue("A" + Plan.ConsecutiveFrames.ToString(Ic), out Color32[] a8);
                ParsekLog.Info(Tag, $"mark {mark} ghost layers: aero(A1-B) all={Plan.DiffAll(a1, b).ToString(Ic)} | glow(B-C) all={Plan.DiffAll(b, c).ToString(Ic)} | " +
                    $"near(A8-B) all={Plan.DiffAll(a8, b).ToString(Ic)} noise2(Ak-Ak+2) max={Plan.TwoFrameNoise(frames).ToString(Ic)}");
                RealShot a1Shot = realShots.Find(x => x.Mark == mark && x.Shot.Kind == "A1");
                LogFlameMean(Plan.SideGhost, mark, frames, w, h, a1Shot != null ? a1Shot.Probe : new Plan.PxRect(0, 0, 0, 0));
                if (a1 != null && b != null) Png(Plan.LayerFileName(Plan.SideGhost, mark, "aero"), Plan.DiffImage(a1, b), w, h);
                if (b != null && c != null) Png(Plan.LayerFileName(Plan.SideGhost, mark, "glow"), Plan.DiffImage(b, c), w, h);
            }
            WriteFrames(Plan.SideGhost, mark, frames, w, h);
            frames.Clear();
        }
    }
}
