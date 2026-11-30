using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghost lighting against the real vessel (todo GHOST-LIT-IN-PLANET-SHADOW). A ghost of the
    /// active vessel is built from its own snapshot and hung beside it; one camera renders
    /// each of them alone under the scene's own lights and ambient (nothing overridden), in
    /// daylight and again with the sun under the horizon, and the mean brightness of the two
    /// must match in both. KSP has no planet shadow map: a vessel goes dark in a planet's
    /// shadow because <c>Sun.LateUpdate</c> fades the one local sun light at the camera, and
    /// mods (PlanetShine) add their own lights and ambient on top, so the check reads the
    /// scene as it is, whatever is installed.
    ///
    /// <para>The test warps the active vessel itself until the sun is where each phase needs
    /// it: a landed vessel at 1000x through the day (about 10 s of real time per quarter
    /// day), an orbiting one at the fastest rate its altitude allows into the planet's
    /// shadow. It runs last in a batch. Lanes <c>LGT-1-ghost-lighting-night</c> (pad) and
    /// <c>LGT-2-ghost-lighting-orbit-shadow</c> (orbit) pin this category's tally.</para>
    /// </summary>
    public partial class GhostLightingInGameTests
    {
        internal const string Tag = "GhostLighting";
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private const int Tile = 256;
        private const int WarpRateIndex = 5;
        private const double MaxWarpGameSeconds = 30000.0;

        private sealed class PhaseResult
        {
            internal string Phase;
            internal double SunDot;
            internal double NightDot;
            internal double Altitude;
            internal bool Measured;
            internal double RealLuma;
            internal double GhostLuma;
            internal int RealCovered;
            internal int GhostCovered;
            internal string Error;
            internal bool ScreenMeasured;
            internal double ScreenReal;
            internal double ScreenGhost;
            internal int ScreenCovered;
            internal string ScreenError;
        }

        [InGameTest(Category = "GhostLighting", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "Isolated-run only - warps the clock up to half a day and hides renderers while it measures; "
                + "use Run All + Isolated (lanes LGT-1 / LGT-2) or the row play button in a disposable FLIGHT session.",
            Description = "A ghost of the landed or orbiting active vessel is as bright as the vessel in sunlight and as dark in the planet's shadow")]
        public IEnumerator GhostMatchesRealVesselLightingInDaylightAndPlanetShadow()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded || !IsSupportedHost(v))
            {
                InGameAssert.Skip("Needs a loaded active vessel that is landed or in a stable orbit above the atmosphere and the first warp limit "
                    + "(lanes LGT-1 on the b1-pad-craft pad host, LGT-2 on the gs2-orbital-stack orbit).");
                yield break;
            }

            GhostCoOrbitalRig.LiveGhost ghost;
            string reason;
            if (!GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(v, "parsektest-ghostlight-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                "ParsekTest_GhostLighting", out ghost, out reason))
            {
                InGameAssert.Fail("ghost build failed: " + reason);
                yield break;
            }
            GameObject root = ghost.Build.root;
            GhostCoOrbitalRig.NeutralisePhysics(root, out int colliders, out int bodies);
            // Hidden until a measurement places it, so it does not hang in view through the warps.
            root.SetActive(false);
            TimeWarp.Modes warpModeBefore = TimeWarp.fetch != null ? TimeWarp.fetch.Mode : TimeWarp.Modes.HIGH;
            ParsekLog.Info(Tag, $"ghost built vessel='{v.vesselName}' parts={v.parts.Count.ToString(Ic)} " +
                $"collidersDisabled={colliders.ToString(Ic)} rigidbodiesFrozen={bodies.ToString(Ic)}");

            var results = new List<PhaseResult>();
            try
            {
                foreach (string phase in new[] { "day", "night" })
                {
                    bool wantDay = phase == "day";
                    // The shadow line is read once at 1x and the warp stops a little past it, so
                    // the drift of an eccentric orbit cannot leave the measurement on the line.
                    double nightDot = NightDot(v);
                    IEnumerator warp = WarpUntil(v, wantDay, nightDot - WarpPastShadowLine);
                    while (warp.MoveNext()) yield return warp.Current;
                    // Let the vessel unpack and Sun.LateUpdate settle at 1x.
                    for (int i = 0; i < 30; i++) yield return null;
                    if (v == null || !v.loaded)
                    {
                        InGameAssert.Fail("active vessel lost during the warp to " + phase);
                        yield break;
                    }
                    PhaseResult r = Measure(v, root, phase);
                    r.NightDot = nightDot;
                    IEnumerator screen = MeasureScreen(v, root, r);
                    while (screen.MoveNext()) yield return screen.Current;
                    results.Add(r);
                }
            }
            finally
            {
                if (TimeWarp.CurrentRateIndex != 0) TimeWarp.SetRate(0, true);
                if (TimeWarp.fetch != null) TimeWarp.fetch.Mode = warpModeBefore;
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
            }

            var failures = new List<string>();
            foreach (PhaseResult r in results)
            {
                bool dayOk = r.Phase == "day" ? GhostLightingMath.IsDay(r.SunDot) : GhostLightingMath.IsNight(r.SunDot, r.NightDot);
                bool match = r.Measured && GhostLightingMath.Matches(r.RealLuma, r.GhostLuma);
                ParsekLog.Info(Tag, $"verdict phase={r.Phase} sunDot={r.SunDot.ToString("F3", Ic)} nightDot={r.NightDot.ToString("F3", Ic)} altitude={r.Altitude.ToString("F0", Ic)} " +
                    $"real={r.RealLuma.ToString("F1", Ic)} ghost={r.GhostLuma.ToString("F1", Ic)} " +
                    $"realPx={r.RealCovered.ToString(Ic)} ghostPx={r.GhostCovered.ToString(Ic)} " +
                    $"phaseReached={dayOk} result={(match ? "match" : "mismatch")}" +
                    (r.Error != null ? " error=" + r.Error : ""));
                if (!dayOk) failures.Add(r.Phase + ": sun not where the phase needs it (dot=" + r.SunDot.ToString("F3", Ic) + ")");
                else if (!r.Measured) failures.Add(r.Phase + ": not measured (" + (r.Error ?? "?") + ")");
                else if (!match) failures.Add(r.Phase + ": ghost luma " + r.GhostLuma.ToString("F1", Ic)
                    + " vs real " + r.RealLuma.ToString("F1", Ic));
                bool screenMatch = r.ScreenMeasured && GhostLightingMath.Matches(r.ScreenReal, r.ScreenGhost);
                ParsekLog.Info(Tag, $"screen verdict phase={r.Phase} real={r.ScreenReal.ToString("F1", Ic)} " +
                    $"ghost={r.ScreenGhost.ToString("F1", Ic)} px={r.ScreenCovered.ToString(Ic)} " +
                    $"result={(screenMatch ? "match" : "mismatch")}" + (r.ScreenError != null ? " error=" + r.ScreenError : ""));
                if (dayOk && !r.ScreenMeasured)
                    failures.Add(r.Phase + ": screen not measured (" + (r.ScreenError ?? "?") + ")");
                else if (dayOk && !screenMatch)
                    failures.Add(r.Phase + ": on screen the ghost luma " + r.ScreenGhost.ToString("F1", Ic)
                        + " vs real " + r.ScreenReal.ToString("F1", Ic));
            }
            if (results.Count == 2 && results[0].Measured && results[1].Measured)
                InGameAssert.IsTrue(results[1].RealLuma < results[0].RealLuma,
                    "the real vessel is not darker at night than in daylight: the scene did not reach the shadow");
            if (failures.Count > 0)
                InGameAssert.Fail(string.Join("; ", failures.ToArray()));
        }

        private static double SunDot(Vessel v)
        {
            if (Sun.Instance == null || Sun.Instance.sun == null || v.mainBody == null) return double.NaN;
            Vector3d pos = v.transform.position;
            Vector3d up = (pos - v.mainBody.position).normalized;
            Vector3d toSun = (Sun.Instance.sun.position - pos).normalized;
            return Vector3d.Dot(up, toSun);
        }

        private static bool IsSupportedHost(Vessel v)
        {
            if (v.Landed || v.situation == Vessel.Situations.PRELAUNCH) return true;
            if (v.situation != Vessel.Situations.ORBITING || v.orbit == null || v.mainBody == null) return false;
            double floor = v.mainBody.atmosphere ? v.mainBody.atmosphereDepth : 10000.0;
            // Below the body's first warp limit the warp to the shadow would run at 1x for hours.
            return v.orbit.PeA > floor && WarpIndexFor(v) >= 1;
        }

        private static double NightDot(Vessel v)
            => v.mainBody != null ? GhostLightingMath.NightDotFor(v.mainBody.Radius, v.altitude) : GhostLightingMath.NightDot;

        /// <summary>The highest warp index up to <see cref="WarpRateIndex"/> the body allows at
        /// the vessel's altitude (landed vessels may use any).</summary>
        private static int WarpIndexFor(Vessel v)
        {
            if (v.Landed || v.situation == Vessel.Situations.PRELAUNCH) return WarpRateIndex;
            float[] limits = v.mainBody != null ? v.mainBody.timeWarpAltitudeLimits : null;
            if (limits == null) return 1;
            int best = 0;
            // At most 50x in orbit: a faster rate steps the orbit past the shadow between frames.
            for (int i = 1; i <= Math.Min(WarpRateIndex, OrbitWarpRateIndexCap) && i < limits.Length; i++)
                if (v.altitude > limits[i]) best = i;
            return best;
        }

        private const int OrbitWarpRateIndexCap = 3;

        private const double WarpPastShadowLine = 0.05;

        private static IEnumerator WarpUntil(Vessel v, bool day, double nightDot)
        {
            double start = Planetarium.GetUniversalTime();
            double dot = SunDot(v);
            if (day ? GhostLightingMath.IsDay(dot) : GhostLightingMath.IsNight(dot, nightDot))
            {
                ParsekLog.Info(Tag, $"warp skipped: already {(day ? "day" : "night")} sunDot={dot.ToString("F3", Ic)}");
                yield break;
            }
            int index = WarpIndexFor(v);
            TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
            TimeWarp.SetRate(index, true);
            ParsekLog.Info(Tag, $"warp start index={index.ToString(Ic)} altitude={v.altitude.ToString("F0", Ic)} " +
                $"situation={v.situation} nightDot={nightDot.ToString("F3", Ic)}");
            while (true)
            {
                yield return null;
                if (v == null) break;
                dot = SunDot(v);
                if (day ? GhostLightingMath.IsDay(dot) : GhostLightingMath.IsNight(dot, nightDot)) break;
                if (Planetarium.GetUniversalTime() - start > MaxWarpGameSeconds) break;
            }
            TimeWarp.SetRate(0, true);
            double end = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, $"warp to {(day ? "day" : "night")}: ut {start.ToString("F0", Ic)} -> {end.ToString("F0", Ic)} " +
                $"sunDot={dot.ToString("F3", Ic)}");
            // The rate change completes over a few frames.
            for (int i = 0; i < 10 && TimeWarp.CurrentRate > 1.01f; i++) yield return null;
        }

        private static List<Renderer> VisibleMeshRenderers(IEnumerable<Renderer> source)
        {
            var list = new List<Renderer>();
            foreach (Renderer r in source)
            {
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!IsVesselSurface(r)) continue;
                list.Add(r);
            }
            return list;
        }

        /// <summary>
        /// The vessel's lit surface only: layer 0, a vessel-sized bound, and no FX material
        /// (plume, depth mask, mod helper quads). Mods hang their own renderers under parts
        /// (Deferred's forward-compatibility quad carries a 1e18 m bound), and those would
        /// wreck the framing and say nothing about lighting.
        /// </summary>
        private static bool IsVesselSurface(Renderer r)
        {
            if (r.gameObject.layer != 0) return false;
            float extent = r.bounds.extents.magnitude;
            if (!(extent > 0.001f) || extent > 500f) return false;
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) return false;
            foreach (Material m in mats)
            {
                string n = m != null && m.shader != null ? m.shader.name : null;
                if (n == null) return false;
                if (n.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("DepthMask", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Dummy", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Waterfall", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }
            return true;
        }

        private static bool TryBounds(List<Renderer> rs, out Bounds b)
        {
            b = default(Bounds);
            bool any = false;
            foreach (Renderer r in rs)
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any;
        }

        private static PhaseResult Measure(Vessel v, GameObject ghostRoot, string phase)
        {
            var result = new PhaseResult { Phase = phase, SunDot = SunDot(v), NightDot = NightDot(v), Altitude = v.altitude };
            var realRenderers = new List<Renderer>();
            foreach (Part p in v.parts)
                if (p != null) realRenderers.AddRange(p.GetComponentsInChildren<Renderer>(false));
            List<Renderer> real = VisibleMeshRenderers(realRenderers);
            if (!TryBounds(real, out Bounds realBounds))
            {
                result.Error = "no real renderers";
                return result;
            }

            // The ghost stands exactly on the vessel (same pose), and each is drawn alone: both
            // then sit in the same reflection and light probes, the same PlanetShine and the
            // same sun fade, so any difference is the ghost's own.
            Vector3 up = (v.transform.position - (Vector3)v.mainBody.position).normalized;
            ghostRoot.SetActive(true);
            ghostRoot.transform.SetPositionAndRotation(v.transform.position, v.transform.rotation);
            List<Renderer> ghostList = VisibleMeshRenderers(ghostRoot.GetComponentsInChildren<Renderer>(false));
            if (!TryBounds(ghostList, out Bounds ghostBounds))
            {
                result.Error = "no ghost renderers";
                return result;
            }

            LogSceneLighting(phase, v);
            LogRendererFacts(phase, "real", real);
            LogRendererFacts(phase, "ghost", ghostList);
            LogShaderIdentity(phase, real, ghostList);

            int mask = 0;
            foreach (Renderer r in real) mask |= 1 << r.gameObject.layer;
            foreach (Renderer r in ghostList) mask |= 1 << r.gameObject.layer;

            // One view for both: from the sun's side of the vertical, a little above.
            Vector3 sunDir = Sun.Instance != null && Sun.Instance.sun != null
                ? ((Vector3)Sun.Instance.sun.position - v.transform.position).normalized : v.transform.forward;
            Vector3 flat = Vector3.ProjectOnPlane(sunDir, up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(v.transform.forward, up);
            Vector3 viewDir = (flat.normalized + up * 0.3f).normalized;

            // Hide every renderer of the other side, not only its lit surface (a depth mask
            // or a plume of one would cut into the other's render).
            var all = new List<Renderer>(realRenderers);
            all.AddRange(ghostRoot.GetComponentsInChildren<Renderer>(false));
            var saved = new Dictionary<Renderer, bool>();
            foreach (Renderer r in all) if (r != null && !saved.ContainsKey(r)) saved[r] = r.forceRenderingOff;

            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D readback = null;
            RenderTexture activeBefore = RenderTexture.active;
            try
            {
                camGo = new GameObject("ParsekGhostLightingCamera");
                Camera cam = camGo.AddComponent<Camera>();
                Camera main = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
                if (main != null) cam.CopyFrom(main);
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.cullingMask = mask;
                cam.fieldOfView = 30f;
                cam.allowMSAA = false;
                rt = new RenderTexture(Tile, Tile, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
                rt.Create();
                readback = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false);
                cam.targetTexture = rt;

                result.Measured =
                    RenderSide(cam, rt, readback, saved, real, realBounds, viewDir, up, phase, "real",
                        out result.RealLuma, out result.RealCovered)
                    & RenderSide(cam, rt, readback, saved, ghostList, realBounds, viewDir, up, phase, "ghost",
                        out result.GhostLuma, out result.GhostCovered);
                if (!result.Measured) result.Error = "too few covered pixels";
            }
            catch (Exception ex)
            {
                result.Error = ex.GetType().Name + ": " + ex.Message;
                result.Measured = false;
            }
            finally
            {
                foreach (var kv in saved) if (kv.Key != null) kv.Key.forceRenderingOff = kv.Value;
                RenderTexture.active = activeBefore;
                if (camGo != null) UnityEngine.Object.Destroy(camGo);
                if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                if (readback != null) UnityEngine.Object.Destroy(readback);
                ghostRoot.SetActive(false);
            }
            return result;
        }

        private static bool RenderSide(Camera cam, RenderTexture rt, Texture2D readback,
            Dictionary<Renderer, bool> saved, List<Renderer> show, Bounds bounds, Vector3 viewDir, Vector3 up,
            string phase, string side, out double luma, out int covered)
        {
            foreach (var kv in saved) if (kv.Key != null) kv.Key.forceRenderingOff = true;
            foreach (Renderer r in show) if (r != null) r.forceRenderingOff = saved[r];
            float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
            float dist = radius * 1.1f / Mathf.Sin(15f * Mathf.Deg2Rad);
            cam.transform.position = bounds.center + viewDir * dist;
            cam.transform.LookAt(bounds.center, up);
            cam.nearClipPlane = Mathf.Max(0.1f, dist - radius * 1.5f);
            cam.farClipPlane = dist + radius * 1.5f;
            byte[] overBlack = RenderOnce(cam, rt, readback, Color.black);
            byte[] overWhite = RenderOnce(cam, rt, readback, Color.white);
            bool ok = GhostLightingMath.TryMeasure(overBlack, overWhite, out covered, out luma);
            ParsekLog.Info(Tag, $"measure phase={phase} side={side} covered={covered.ToString(Ic)} " +
                $"luma={luma.ToString("F2", Ic)} ok={ok} dist={dist.ToString("F1", Ic)}");
            WritePng("ghostlight-" + phase + "-" + side + ".png", overBlack);
            return ok;
        }

        private static byte[] RenderOnce(Camera cam, RenderTexture rt, Texture2D readback, Color clear)
        {
            Color bg = clear;
            bg.a = 0f;
            cam.backgroundColor = bg;
            cam.Render();
            RenderTexture.active = rt;
            readback.ReadPixels(new Rect(0, 0, Tile, Tile), 0, 0, false);
            Color32[] px = readback.GetPixels32();
            var bytes = new byte[px.Length * 4];
            for (int y = 0; y < Tile; y++)
            {
                int src = (Tile - 1 - y) * Tile;
                for (int x = 0; x < Tile; x++)
                {
                    Color32 p = px[src + x];
                    int o = (y * Tile + x) * 4;
                    bytes[o] = p.r; bytes[o + 1] = p.g; bytes[o + 2] = p.b; bytes[o + 3] = 255;
                }
            }
            return bytes;
        }

        private static void WritePng(string name, byte[] rgba)
        {
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                FileIOUtils.SafeWriteBytes(Parsek.TestCommands.PartParityPng.EncodeRgba(Tile, Tile, rgba),
                    Path.Combine(dir, name), Tag);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "png " + name + ": write failed " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void LogSceneLighting(string phase, Vessel v)
        {
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            int enabled = 0;
            var parts = new List<string>();
            foreach (Light l in lights)
            {
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy) continue;
                enabled++;
                if (parts.Count < 12)
                    parts.Add(l.name + "(" + l.type + " i=" + l.intensity.ToString("F3", Ic)
                        + " mask=0x" + l.cullingMask.ToString("X", Ic) + " mode=" + l.renderMode + ")");
            }
            Color amb = RenderSettings.ambientLight;
            string sun = "sun=none";
            if (Sun.Instance != null)
            {
                // Where the stock fade is evaluated: Sun.target is a scaled-space transform.
                string target = "none";
                if (Sun.Instance.target != null)
                {
                    Vector3d local = ScaledSpace.ScaledToLocalSpace(Sun.Instance.target.position);
                    double toVessel = (local - (Vector3d)v.transform.position).magnitude;
                    double toCam = FlightCamera.fetch != null
                        ? (local - (Vector3d)FlightCamera.fetch.transform.position).magnitude : double.NaN;
                    target = $"{Sun.Instance.target.name} toVesselM={toVessel.ToString("F0", Ic)} toCameraM={toCam.ToString("F0", Ic)}";
                }
                sun = $"sunType={Sun.Instance.GetType().Name} localTime={Sun.Instance.localTime.ToString("F3", Ic)} target={target}";
            }
            ParsekLog.Info(Tag, $"scene phase={phase} ut={Planetarium.GetUniversalTime().ToString("F0", Ic)} {sun} " +
                $"ambientMode={RenderSettings.ambientMode} ambient=({amb.r.ToString("F3", Ic)},{amb.g.ToString("F3", Ic)},{amb.b.ToString("F3", Ic)}) " +
                $"lightingMods=[{LightingModsLoaded()}] " +
                $"lightsOn={enabled.ToString(Ic)} lights=[{string.Join("; ", parts.ToArray())}]");
        }

        private static readonly string[] LightingMods = { "PlanetShine", "Kopernicus", "Scatterer", "Deferred", "TUFX", "EVEManager" };

        private static string LightingModsLoaded()
        {
            var found = new List<string>();
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                if (a != null && Array.IndexOf(LightingMods, a.name) >= 0 && !found.Contains(a.name))
                    found.Add(a.name);
            return found.Count > 0 ? string.Join(",", found.ToArray()) : "none";
        }

        /// <summary>
        /// Same-named shaders can be different objects: a mod that swaps shaders on the
        /// materials that existed when it ran (Deferred) leaves later-built materials on the
        /// original object of the same name. Reports, per shader name both sides use, whether
        /// the two sides share the shader object.
        /// </summary>
        private static void LogShaderIdentity(string phase, List<Renderer> real, List<Renderer> ghost)
        {
            Dictionary<string, HashSet<int>> a = ShaderIds(real), b = ShaderIds(ghost);
            var same = new List<string>();
            var differ = new List<string>();
            foreach (var kv in b)
            {
                if (!a.TryGetValue(kv.Key, out HashSet<int> ids)) continue;
                if (kv.Value.SetEquals(ids)) same.Add(kv.Key);
                else differ.Add(kv.Key + "(real=" + string.Join("/", ids.Select(i => i.ToString(Ic)).ToArray())
                    + " ghost=" + string.Join("/", kv.Value.Select(i => i.ToString(Ic)).ToArray()) + ")");
            }
            ParsekLog.Info(Tag, $"shader identity phase={phase} sameObject={same.Count.ToString(Ic)} " +
                $"differentObject={differ.Count.ToString(Ic)} differing=[{string.Join("; ", differ.ToArray())}]");
        }

        private static Dictionary<string, HashSet<int>> ShaderIds(List<Renderer> rs)
        {
            var d = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            foreach (Renderer r in rs)
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                foreach (Material m in mats)
                {
                    if (m == null || m.shader == null) continue;
                    if (!d.TryGetValue(m.shader.name, out HashSet<int> set)) d[m.shader.name] = set = new HashSet<int>();
                    set.Add(m.shader.GetInstanceID());
                }
            }
            return d;
        }

        private static void LogRendererFacts(string phase, string side, List<Renderer> rs)
        {
            var layers = new SortedDictionary<int, int>();
            var shaders = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int receive = 0, lightProbes = 0, reflProbes = 0;
            foreach (Renderer r in rs)
            {
                int layer = r.gameObject.layer;
                layers[layer] = layers.TryGetValue(layer, out int n) ? n + 1 : 1;
                if (r.receiveShadows) receive++;
                if (r.lightProbeUsage != UnityEngine.Rendering.LightProbeUsage.Off) lightProbes++;
                if (r.reflectionProbeUsage != UnityEngine.Rendering.ReflectionProbeUsage.Off) reflProbes++;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                foreach (Material m in mats)
                {
                    string s = m != null && m.shader != null ? m.shader.name : "(null)";
                    shaders[s] = shaders.TryGetValue(s, out int c) ? c + 1 : 1;
                }
            }
            string layerText = string.Join(",", layers.Select(kv => kv.Key.ToString(Ic) + ":" + kv.Value.ToString(Ic)).ToArray());
            string shaderText = string.Join(",", shaders.Take(10).Select(kv => kv.Key + ":" + kv.Value.ToString(Ic)).ToArray());
            ParsekLog.Info(Tag, $"renderers phase={phase} side={side} count={rs.Count.ToString(Ic)} layers={layerText} " +
                $"receiveShadows={receive.ToString(Ic)} lightProbes={lightProbes.ToString(Ic)} reflectionProbes={reflProbes.ToString(Ic)} " +
                $"shaders=[{shaderText}]");
        }
    }
}
