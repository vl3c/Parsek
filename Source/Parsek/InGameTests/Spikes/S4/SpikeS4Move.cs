using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. Spike S4b: move the working KSC to a site and put it back.
    // Armed by PARSEK_SPIKE=S4b; unarmed, nothing here runs.
    //
    // How the move works (every claim read in the decompiled KSP 1.12.5 bodies):
    //  - PQSCity.OnPostSetup orientates the city from its authored fields on every PQS start,
    //    and PQSMod_MapDecalTangent.OnSetup derives its frame from its fields on every
    //    PQS.SetupMods. Both run again at each Space Center (PSystemSetup.SetSpaceCentre ->
    //    SetPQSActive -> ForceStart) and each launch (FlightDriver.setStartupNewVessel ->
    //    SetPQSActive). So fields changed at onGameSceneLoadRequested reach the next scene
    //    with no explicit terrain rebuild.
    //  - The caches that stay behind: SpaceCenter latitude / longitude / srfNVector (read once
    //    in Start), the spawn points' lat / lon (SetSpawnPointLatLonAlt), CommNetHome's lat /
    //    lon / alt (CreateNode), and SpaceCenterCamera2, whose pivot height adds the ground
    //    height above sea level to altitudeInitial, so a higher site lifts the camera.
    //
    // The host holds a WANTED site. Arming tests set it; the next scene request applies it.
    // Everything lives in this process: nothing is written to a save.
    internal sealed class SpikeS4Move : MonoBehaviour
    {
        internal const string Id = "S4b";
        internal static string Tag => SpikeArming.SpikeTag(Id);
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static SpikeSite[] Sites = SpikeS4Math.ProvisionalSites;
        internal static SpikeSite Wanted = SpikeS4Math.Stock;
        internal static SpikeSite Applied = SpikeS4Math.Stock;
        internal static double LastApplyMs = double.NaN;
        internal static string LastApplyReason = "never";
        internal static StockState Stock;
        internal static bool EverMoved;

        /// <summary>Camera pose relative to the city, taken at scene ready before the height fix.</summary>
        internal static Vector3 CameraBeforeFix;
        internal static bool CameraFixApplied;
        internal static bool CameraMeasured;

        /// <summary>Largest cache error (metres) found at scene ready, before the refresh.</summary>
        internal static double StaleSpawnMetres, StaleSpaceCenterMetres, StaleCommNetMetres;

        internal static int ExceptionCount;
        internal static readonly List<string> ExceptionTexts = new List<string>();
        private static int exceptionsAtApply;

        private static SpikeS4Move instance;
        private static int cityUpdateFrame = -1, cityUpdatesThisFrame;
        internal static int MaxCityUpdatesPerFrame;

        internal static readonly Dictionary<string, float> StockRecoveryFactor = new Dictionary<string, float>();
        internal static readonly Dictionary<string, double> StockRecoveryFunds = new Dictionary<string, double>();
        private static string recoveredAt;

        internal sealed class DecalState
        {
            internal PQSMod_MapDecalTangent Mod;
            internal Vector3 Position;
            internal float Angle;
            internal double AbsoluteOffset;
        }

        /// <summary>The authored fields before the first move, kept as they were (restore writes them back).</summary>
        internal sealed class StockState
        {
            internal PQS Sphere;
            internal CelestialBody Body;
            internal PQSCity City;
            internal Vector3 Radial;
            internal double RadiusOffset;
            internal float FinalAngle;
            internal readonly List<DecalState> Decals = new List<DecalState>();
            internal bool SpaceCenterRidesCity;
            internal Vector3 SpaceCenterLocalPosition;
            internal Quaternion SpaceCenterLocalRotation;
            internal readonly List<string> Problems = new List<string>();
        }

        internal static void Apply(Harmony harmony)
        {
            Sites = SpikeS4Math.ParseSites(Environment.GetEnvironmentVariable(SpikeS4Math.SitesEnvVar));
            foreach (SpikeSite s in Sites)
                ParsekLog.Info(Tag, SpikeCheck.F("site {0} lat={1} lon={2} ground={3}", s.Label, s.Latitude,
                    s.Longitude, s.GroundHeight));
            MethodInfo update = AccessTools.Method(typeof(PQSCity), "OnUpdateFinished", Type.EmptyTypes);
            if (update != null)
                harmony.Patch(update, postfix: new HarmonyMethod(
                    typeof(SpikeS4Move).GetMethod(nameof(CityUpdatePostfix), BindingFlags.Static | BindingFlags.NonPublic)));
            else
                ParsekLog.Warn(Tag, "hook missing: PQSCity.OnUpdateFinished");
            var go = new GameObject("ParsekSpikeS4bMove");
            DontDestroyOnLoad(go);
            go.AddComponent<SpikeS4Move>();
        }

        // Counts how often the KSC city is ticked in one frame. PQS.ResetSphere stops UpdateSphere
        // by name, which does not stop a coroutine started from an enumerator, so a rebuild inside
        // a loaded scene can leave two update loops running (a permanent frame cost).
        private static void CityUpdatePostfix(PQSCity __instance)
        {
            if (Stock == null || __instance != Stock.City) return;
            int f = Time.frameCount;
            if (f != cityUpdateFrame) { cityUpdateFrame = f; cityUpdatesThisFrame = 0; }
            cityUpdatesThisFrame++;
            if (cityUpdatesThisFrame > MaxCityUpdatesPerFrame) MaxCityUpdatesPerFrame = cityUpdatesThisFrame;
        }

        void Awake()
        {
            if (instance != null) { Destroy(gameObject); return; }
            instance = this;
            GameEvents.onGameSceneLoadRequested.Add(OnSceneRequested);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneReady);
            GameEvents.onVesselRecoveryProcessing.Add(OnRecoveryProcessing);
            GameEvents.OnFundsChanged.Add(OnFundsChanged);
            Application.logMessageReceived += OnUnityLog;
        }

        void OnDestroy()
        {
            if (instance != this) return;
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequested);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnSceneReady);
            GameEvents.onVesselRecoveryProcessing.Remove(OnRecoveryProcessing);
            GameEvents.OnFundsChanged.Remove(OnFundsChanged);
            Application.logMessageReceived -= OnUnityLog;
            instance = null;
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception) return;
            ExceptionCount++;
            if (ExceptionTexts.Count < 40)
                ExceptionTexts.Add(condition + " | " + (stackTrace ?? "").Split('\n')[0]);
        }

        internal static int ExceptionsSinceApply => ExceptionCount - exceptionsAtApply;

        // ---- the hook ----

        private void OnSceneRequested(GameScenes scene)
        {
            MaxCityUpdatesPerFrame = 0;
            CameraMeasured = false;
            if (ReferenceEquals(Wanted, Applied)) return;
            MoveTo(Wanted, "request:" + HighLogic.LoadedScene + "->" + scene);
        }

        private void OnSceneReady(GameScenes scene)
        {
            if (Stock == null) return;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION)
                StartCoroutine(SettleScene(scene));
        }

        private IEnumerator SettleScene(GameScenes scene)
        {
            for (int i = 0; i < 5; i++) yield return null;
            if (HighLogic.LoadedScene != scene) yield break;
            RefreshCaches("ready:" + scene);
            if (scene != GameScenes.SPACECENTER) yield break;
            // The camera runs its own Start and first Update in the same frames.
            for (int i = 0; i < 10; i++) yield return null;
            FixCamera();
        }

        private static SpaceCenterCamera2 loweredCamera;
        private static float loweredBy;

        internal static SpaceCenterCamera2 FindCamera() => FindObjectOfType<SpaceCenterCamera2>();

        internal static void FixCamera()
        {
            SpaceCenterCamera2 cam = FindCamera();
            if (cam == null || Stock == null) return;
            CameraBeforeFix = CameraRelativeToCity(cam);
            CameraMeasured = true;
            CameraFixApplied = Applied.Index != 0;
            // The camera is a scene object, so a scene change undoes this by itself; a live move
            // changes the same camera twice.
            if (cam != loweredCamera) { loweredCamera = cam; loweredBy = 0f; }
            float dh = (float)(Applied.GroundHeight - SpikeS4Math.Stock.GroundHeight);
            if (dh == loweredBy) return;
            cam.altitudeInitial -= dh - loweredBy;
            loweredBy = dh;
            cam.ResetCamera();
            ParsekLog.Info(Tag, SpikeCheck.F("camera altitudeInitial lowered by {0} m to {1}", dh, cam.altitudeInitial));
        }

        internal static Vector3 CameraRelativeToCity(SpaceCenterCamera2 cam)
        {
            Transform view = cam.GetCameraTransform();
            Vector3 world = view != null ? view.position : cam.transform.position;
            Transform city = Stock.City.transform;
            return Quaternion.Inverse(city.rotation) * (world - city.position);
        }

        // ---- capture, move, restore ----

        internal static CelestialBody Home() => FlightGlobals.GetHomeBody();

        internal static StockState Capture()
        {
            if (Stock != null) return Stock;
            CelestialBody home = Home();
            PQS pqs = home != null ? home.pqsController : null;
            if (pqs == null) return null;
            var s = new StockState { Sphere = pqs, Body = home };
            foreach (PQSCity c in pqs.GetComponentsInChildren<PQSCity>(true))
                if (c.name == "KSC") { s.City = c; break; }
            if (s.City == null) { ParsekLog.Warn(Tag, "capture: no PQSCity named KSC"); return null; }
            s.Radial = s.City.repositionRadial;
            s.RadiusOffset = s.City.repositionRadiusOffset;
            s.FinalAngle = s.City.reorientFinalAngle;
            if (!s.City.repositionToSphere && !s.City.repositionToSphereSurface) s.Problems.Add("city is not repositioned from repositionRadial");
            if (!s.City.reorientToSphere) s.Problems.Add("city does not reorient to the sphere");
            if (s.City.randomizeOnSphere) s.Problems.Add("city randomizes on the sphere");

            Vector3d dir = SpikeS4Math.Unit(s.Radial);
            foreach (PQSMod_MapDecalTangent d in pqs.GetComponentsInChildren<PQSMod_MapDecalTangent>(true))
            {
                double metres = AngleBetween(dir, d.position) * pqs.radius;
                ParsekLog.Info(Tag, SpikeCheck.F(
                    "decal {0} order={1} enabled={2} distance={3:F0} m radius={4} absolute={5} offset={6} deformity={7}",
                    d.name, d.order, d.modEnabled, metres, d.radius, d.absolute, d.absoluteOffset, d.heightMapDeformity));
                if (metres > KscDecalReachMetres) continue;
                s.Decals.Add(new DecalState { Mod = d, Position = d.position, Angle = d.angle, AbsoluteOffset = d.absoluteOffset });
                if (!d.absolute) s.Problems.Add("decal " + d.name + " is not absolute, its height cannot be set");
            }
            foreach (PQSMod_MapDecal d in pqs.GetComponentsInChildren<PQSMod_MapDecal>(true))
                if (AngleBetween(dir, d.position) * pqs.radius <= KscDecalReachMetres)
                    s.Problems.Add("PQSMod_MapDecal " + d.name + " is also at the KSC and is not moved");
            if (s.Decals.Count == 0) s.Problems.Add("no PQSMod_MapDecalTangent at the KSC");

            SpaceCenter sc = SpaceCenter.Instance;
            if (sc != null)
            {
                s.SpaceCenterRidesCity = sc.transform.IsChildOf(s.City.transform);
                s.SpaceCenterLocalPosition = sc.transform.localPosition;
                s.SpaceCenterLocalRotation = sc.transform.localRotation;
                if (!s.SpaceCenterRidesCity && sc.transform.parent != pqs.transform)
                    s.Problems.Add("SpaceCenter hangs under " + SpikeS4Probe.PathOf(sc.transform.parent) + ", neither city nor PQS");
            }
            else s.Problems.Add("no SpaceCenter instance");

            Stock = s;
            ParsekLog.Info(Tag, SpikeCheck.F("captured city radial={0} radiusOffset={1} finalAngle={2} decals={3} spaceCenterRidesCity={4} problems={5}",
                SpikeS4Format.FormatValue(s.Radial), s.RadiusOffset, s.FinalAngle, s.Decals.Count, s.SpaceCenterRidesCity,
                s.Problems.Count == 0 ? "none" : string.Join("; ", s.Problems.ToArray())));
            return s;
        }

        // The stock KSC's own decal is centred within a few hundred metres of the city; the island
        // airfield's is about 28 km away.
        private const double KscDecalReachMetres = 10000.0;

        private static double AngleBetween(Vector3d unitA, Vector3 b)
        {
            Vector3d v = SpikeS4Math.Unit(b);
            return Math.Atan2(SpikeS4Math.Length(SpikeS4Math.CrossOf(unitA, v)), SpikeS4Math.Dot(unitA, v));
        }

        internal static Vector3 ToFloat(Vector3d v) => new Vector3((float)v.x, (float)v.y, (float)v.z);

        /// <summary>
        /// Writes the authored fields for a site (site 0 = the captured stock values) and brings
        /// the transforms, the decal frame and the caches along. No terrain rebuild.
        /// </summary>
        internal static bool MoveTo(SpikeSite site, string reason)
        {
            StockState s = Capture();
            if (s == null)
            {
                ParsekLog.Warn(Tag, "move to " + site.Label + " skipped: KSC not found (" + reason + ")");
                return false;
            }
            exceptionsAtApply = ExceptionCount;
            var watch = Stopwatch.StartNew();
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            double dh = site.GroundHeight - SpikeS4Math.Stock.GroundHeight;

            if (site.Index == 0)
            {
                s.City.repositionRadial = s.Radial;
                s.City.repositionRadiusOffset = s.RadiusOffset;
                s.City.reorientFinalAngle = s.FinalAngle;
            }
            else
            {
                // A city that snaps to the terrain takes its height from the moved decal.
                double cityDh = s.City.repositionToSphereSurface ? 0.0 : dh;
                SpikePlacement p = SpikeS4Math.PlaceCity(q, cityDh, s.Radial, s.RadiusOffset, s.FinalAngle,
                    s.City.reorientInitialUp);
                s.City.repositionRadial = ToFloat(p.CityRadial);
                s.City.repositionRadiusOffset = p.CityRadiusOffset;
                s.City.reorientFinalAngle = (float)p.CityFinalAngle;
                ParsekLog.Info(Tag, SpikeCheck.F("city fields radial={0} radiusOffset={1} finalAngle={2} tilt={3}",
                    SpikeS4Format.FormatValue(s.City.repositionRadial), p.CityRadiusOffset, p.CityFinalAngle, p.CityTilt));
            }

            foreach (DecalState d in s.Decals)
            {
                if (site.Index == 0)
                {
                    d.Mod.position = d.Position;
                    d.Mod.angle = d.Angle;
                    d.Mod.absoluteOffset = d.AbsoluteOffset;
                }
                else
                {
                    SpikeDecalPlacement p = SpikeS4Math.PlaceDecal(q, dh, d.Position, d.Angle, d.AbsoluteOffset);
                    d.Mod.position = ToFloat(p.Position);
                    d.Mod.angle = (float)p.Angle;
                    d.Mod.absoluteOffset = p.AbsoluteOffset;
                    ParsekLog.Info(Tag, SpikeCheck.F("decal {0} position={1} angle={2} offset={3} tilt={4}", d.Mod.name,
                        SpikeS4Format.FormatValue(d.Mod.position), p.Angle, p.AbsoluteOffset, p.Tilt));
                }
                // Until OnSetup runs, height queries still use the old frame (the Tracking Station
                // never starts the PQS, so it would keep it for that whole scene).
                if (d.Mod.sphere != null) d.Mod.OnSetup();
            }
            double fieldsMs = watch.Elapsed.TotalMilliseconds;

            if (s.City.sphere != null) s.City.Orientate();
            double orientMs = watch.Elapsed.TotalMilliseconds;

            SpaceCenter sc = SpaceCenter.Instance;
            if (sc != null && !s.SpaceCenterRidesCity)
            {
                if (site.Index == 0)
                {
                    sc.transform.localPosition = s.SpaceCenterLocalPosition;
                    sc.transform.localRotation = s.SpaceCenterLocalRotation;
                }
                else
                {
                    Vector3d p = q.Mul(s.SpaceCenterLocalPosition);
                    double[] r = q.ToQuaternion();
                    sc.transform.localPosition = ToFloat(p + SpikeS4Math.Unit(p) * dh);
                    sc.transform.localRotation = new Quaternion((float)r[0], (float)r[1], (float)r[2], (float)r[3])
                                                 * s.SpaceCenterLocalRotation;
                }
            }
            Applied = site;
            if (site.Index != 0) EverMoved = true;
            RefreshCaches(reason);
            LastApplyMs = watch.Elapsed.TotalMilliseconds;
            LastApplyReason = reason;
            ParsekLog.Info(Tag, SpikeCheck.F(
                "moved to {0} reason={1} fields={2:F2} ms orientate={3:F2} ms total={4:F2} ms", site.Label, reason,
                fieldsMs, orientMs - fieldsMs, LastApplyMs));
            return true;
        }

        /// <summary>
        /// Measures how far each stock cache is from its live transform, then rereads it. The
        /// spawn transforms do not exist between a scene request and the facility respawn, so a
        /// refresh at the request alone is not enough.
        /// </summary>
        internal static void RefreshCaches(string reason)
        {
            StockState s = Stock;
            if (s == null) return;
            double r = s.Body.Radius;
            StaleSpawnMetres = 0.0;
            StaleSpaceCenterMetres = double.NaN;
            StaleCommNetMetres = double.NaN;
            int spawns = 0, missing = 0;
            var setup = PSystemSetup.Instance;
            if (setup != null && setup.SpaceCenterFacilityLaunchSites != null)
                foreach (PSystemSetup.SpaceCenterFacility f in setup.SpaceCenterFacilityLaunchSites)
                {
                    if (f == null || f.facilityTransform == null || f.spawnPoints == null) { missing++; continue; }
                    foreach (var sp in f.spawnPoints)
                    {
                        Transform t = f.facilityTransform.Find(sp.spawnTransformURL);
                        if (t == null) { missing++; continue; }
                        spawns++;
                        s.Body.GetLatLonAlt(t.position, out double la, out double lo, out double _);
                        double d = SpikeS4Math.SurfaceDistance(la, lo, sp.latitude, sp.longitude, r);
                        if (d > StaleSpawnMetres) StaleSpawnMetres = d;
                    }
                    f.SetSpawnPointsLatLonAlt();
                }
            if (spawns == 0) StaleSpawnMetres = double.NaN;

            SpaceCenter sc = SpaceCenter.Instance;
            if (sc != null && sc.cb != null)
            {
                s.Body.GetLatLonAlt(sc.transform.position, out double la, out double lo, out double _);
                StaleSpaceCenterMetres = SpikeS4Math.SurfaceDistance(la, lo, sc.Latitude, sc.Longitude, r);
                sc.Start();
            }

            foreach (CommNet.CommNetHome home in KscHomes())
            {
                s.Body.GetLatLonAlt(home.transform.position, out double la, out double lo, out double al);
                double d = SpikeS4Math.SurfaceDistance(la, lo, ReadDouble(home, "lat"), ReadDouble(home, "lon"), r);
                if (double.IsNaN(StaleCommNetMetres) || d > StaleCommNetMetres) StaleCommNetMetres = d;
                WriteDouble(home, "lat", la);
                WriteDouble(home, "lon", lo);
                WriteDouble(home, "alt", al);
            }
            ParsekLog.Info(Tag, SpikeCheck.F(
                "caches reread reason={0} spawnPoints={1} missing={2} staleSpawn={3:F1} m staleSpaceCenter={4:F1} m staleCommNet={5:F1} m",
                reason, spawns, missing, StaleSpawnMetres, StaleSpaceCenterMetres, StaleCommNetMetres));
        }

        /// <summary>The ground stations that ride the KSC city (the working KSC's own antenna).</summary>
        internal static List<CommNet.CommNetHome> KscHomes()
        {
            var homes = new List<CommNet.CommNetHome>();
            if (Stock == null) return homes;
            foreach (CommNet.CommNetHome h in Stock.City.GetComponentsInChildren<CommNet.CommNetHome>(true)) homes.Add(h);
            return homes;
        }

        internal static double ReadDouble(object o, string field)
        {
            FieldInfo f = typeof(CommNet.CommNetHome).GetField(field, AnyInstance);
            return f != null ? (double)f.GetValue(o) : double.NaN;
        }

        private static void WriteDouble(object o, string field, double v)
        {
            FieldInfo f = typeof(CommNet.CommNetHome).GetField(field, AnyInstance);
            if (f != null) f.SetValue(o, v);
        }

        /// <summary>
        /// The move inside a loaded Space Center: the same steps, then what
        /// PSystemSetup.SetSpaceCentre does (restart the home PQS, recentre on the KSC).
        /// </summary>
        internal static bool MoveLive(SpikeSite site)
        {
            Wanted = site;
            if (!MoveTo(site, "live:" + HighLogic.LoadedScene)) return false;
            var watch = Stopwatch.StartNew();
            PSystemSetup.Instance.SetPQSActive(Stock.Sphere);
            FloatingOrigin.SetOffset(PSystemSetup.Instance.SCTransform.position);
            Stock.City.Orientate();
            RefreshCaches("live-after-rebuild");
            ParsekLog.Info(Tag, SpikeCheck.F("live terrain restart={0:F1} ms", watch.Elapsed.TotalMilliseconds));
            LastApplyMs += watch.Elapsed.TotalMilliseconds;
            FixCamera();
            return true;
        }

        // ---- recovery, compared with the same recovery at the stock site ----

        private void OnRecoveryProcessing(ProtoVessel pv, KSP.UI.Screens.MissionRecoveryDialog dialog, float factor)
        {
            string at = pv != null ? pv.landedAt ?? "" : "";
            recoveredAt = at;
            if (Applied.Index == 0)
            {
                StockRecoveryFactor[at] = factor;
                SpikeCheck.Info(Id, Applied.Label, "s4b.recovery-factor-stock", SpikeCheck.N(factor, "0.0000"), "landedAt=" + at);
                return;
            }
            float stock;
            bool known = StockRecoveryFactor.TryGetValue(at, out stock);
            if (!known) stock = 1f;
            SpikeCheck.That(Id, Applied.Label, "s4b.recovery-factor", Math.Abs(factor - stock) <= 0.01f * stock,
                SpikeCheck.N(factor, "0.0000"), "within 1% of " + SpikeCheck.N(stock, "0.0000"),
                "landedAt=" + at + (known ? "" : " (no stock recovery from this place in this process; 1.0 assumed)"));
        }

        private static double lastFunds = double.NaN;

        private void OnFundsChanged(double funds, TransactionReasons reason)
        {
            double delta = funds - lastFunds;
            lastFunds = funds;
            if (reason != TransactionReasons.VesselRecovery || double.IsNaN(delta)) return;
            string at = recoveredAt ?? "";
            if (Applied.Index == 0)
            {
                StockRecoveryFunds[at] = delta;
                SpikeCheck.Info(Id, Applied.Label, "s4b.recovery-funds-stock", SpikeCheck.N(delta), "landedAt=" + at);
                return;
            }
            if (!StockRecoveryFunds.TryGetValue(at, out double stock))
            {
                SpikeCheck.Info(Id, Applied.Label, "s4b.recovery-funds", SpikeCheck.N(delta), "no stock recovery to compare, landedAt=" + at);
                return;
            }
            SpikeCheck.That(Id, Applied.Label, "s4b.recovery-funds", Math.Abs(delta - stock) <= 0.01 * Math.Abs(stock),
                SpikeCheck.N(delta), "within 1% of " + SpikeCheck.N(stock), "landedAt=" + at);
        }
    }
}
