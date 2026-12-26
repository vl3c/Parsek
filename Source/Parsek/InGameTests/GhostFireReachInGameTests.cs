using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The <c>GhostFireReach</c> in-game category (lane GFR-1, todo REENTRY-FIRE-300M-REACH): what the
    /// full reentry fire costs per frame at 300 m and at the near ghost range, with 1 and with 4
    /// burning ghosts. The ghosts are copies of the active vessel's own part meshes, repeated to a
    /// spent stage's draw count, held at a fixed place on the screen and driven by the production
    /// <see cref="GhostPlaybackEngine.UpdateReentryFx"/> at a full scalar. The same ghosts are timed
    /// with no fire, with the old 300 m reach and with a trial reach per distance (350 to 2300 m, so
    /// one flight prices shorter reaches too), uncapped, in an order that
    /// cancels drift; on minus off is the fire's share. It measures and checks what was drawn; the
    /// milliseconds belong to the machine and are asserted nowhere.
    /// </summary>
    public class GhostFireReachInGameTests
    {
        private const string Category = "GhostFireReach";
        private const string Tag = "GhostFireReach";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // The stage of the played log of 2026-12-16 wore 94 sheath meshes in 94 draw calls.
        private const int MeshesPerGhost = 94;
        private const int FirstGhostIndex = 9100;
        private const float SpreadDegrees = 7f;
        private const float RaiseDegrees = 18f;
        private const int WarmUpFrames = 90;

        private readonly InGameTestRunner runner;

        public GhostFireReachInGameTests(InGameTestRunner runner)
        {
            this.runner = runner;
        }

        internal sealed class Burner
        {
            public GameObject Root;
            public ReentryFxInfo Info;
            public GhostPlaybackState State;
            public int Index;
            public string Name;
        }

        private sealed class ModeSamples
        {
            public readonly List<double> FrameMs = new List<double>(1024);
            public readonly List<double> CpuMs = new List<double>(1024);
            public int Drawn = -1, Glows = -1, Submeshes;
            public float FarClip;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Frame time of the full ghost reentry fire at the old 300 m reach and at trial reaches of 350 to 2300 m, with 1 and 4 burning ghosts at 250, 550, 1150, 1650 and 2200 m, against the same ghosts with no fire (lane GFR-1)")]
        public IEnumerator FireReachFrameTime()
        {
            Vessel vessel = FlightGlobals.ActiveVessel;
            InGameAssert.IsNotNull(vessel, "Active vessel required");
            if (!vessel.mainBody.atmosphere)
                InGameAssert.Skip("needs a body with an atmosphere, the active vessel is at " + vessel.mainBody.name);
            AerodynamicsFX stockFx = UnityEngine.Object.FindObjectOfType<AerodynamicsFX>();
            if (stockFx == null)
                InGameAssert.Skip("No stock AerodynamicsFX in this flight scene");
            if (FlightCamera.fetch == null || FlightCamera.fetch.mainCamera == null)
                InGameAssert.Skip("No flight camera");

            float shipped = GhostAeroFx.FullFireReachMeters;
            float speed = FindFullFireSpeed(vessel.mainBody, out float altitude);

            bool? replacedBefore = GhostAeroFxRenderer.StockFxReplacedOverrideForTesting;
            float? reachBefore = GhostAeroFxRenderer.FullFireReachOverrideForTesting;
            int vSyncBefore = QualitySettings.vSyncCount;
            int capBefore = Application.targetFrameRate;
            int stockDetailBefore = stockFx.detailLevel;
            try
            {
                // Full detail whatever this install's aero FX quality is, and no frame cap: a capped
                // frame hides any cost that still fits under the cap.
                GhostAeroFxRenderer.StockFxReplacedOverrideForTesting = true;
                stockFx.detailLevel = 0;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                var engine = new GhostPlaybackEngine(positioner: null);
                var burners = new List<Burner>();
                int most = 0;
                foreach (int n in GhostFireReachTiming.BurningCounts) most = Math.Max(most, n);
                for (int g = 0; g < most; g++)
                    burners.Add(BuildBurner(runner, vessel, g, altitude));
                ParsekLog.Info(Tag, string.Format(IC,
                    "Fire reach rig: body={0} speed={1:F0}m/s altitude={2:F0}m meshesPerGhost={3} " +
                    "shippedReach={4:F0}m oldReach={5:F0}m screen={6}x{7} quality={8}",
                    vessel.mainBody.name, speed, altitude, burners[0].Info.fireShellMeshes.Count, shipped,
                    GhostFireReachTiming.OldReach, Screen.width, Screen.height, QualitySettings.GetQualityLevel()));

                // Let the renderer resolve stock's pieces and the scalar climb to full.
                GhostAeroFxRenderer.FullFireReachOverrideForTesting = null;
                for (int f = 0; f < WarmUpFrames; f++)
                {
                    Pose(burners, most, GhostFireReachTiming.Distances[0], speed);
                    Burn(engine, burners, most);
                    yield return null;
                }
                InGameAssert.IsGreaterThan(burners[0].Info.lastIntensity, 0.9f,
                    "The ghosts should burn at a full scalar before anything is timed");
                InGameAssert.IsTrue(burners[0].Info.lastSheathDecision == GhostAeroSheathDecision.Draw,
                    "A ghost at 250 m should draw its fire, got " + burners[0].Info.lastSheathDecision);

                int cases = 0;
                foreach (int burning in GhostFireReachTiming.BurningCounts)
                {
                    foreach (float distance in GhostFireReachTiming.Distances)
                    {
                        var samples = new[] { new ModeSamples(), new ModeSamples(), new ModeSamples() };
                        for (int g = 0; g < burners.Count; g++) burners[g].Root.SetActive(g < burning);
                        foreach (GhostFireReachTiming.Mode mode in GhostFireReachTiming.Order)
                        {
                            GhostAeroFxRenderer.FullFireReachOverrideForTesting =
                                mode == GhostFireReachTiming.Mode.Reach300 ? GhostFireReachTiming.OldReach
                                    : GhostFireReachTiming.TrialReach(distance);
                            ModeSamples s = samples[(int)mode];
                            for (int f = 0; f < GhostFireReachTiming.SettleFrames + GhostFireReachTiming.TimedFrames; f++)
                            {
                                Pose(burners, burning, distance, speed);
                                if (mode != GhostFireReachTiming.Mode.Off) Burn(engine, burners, burning);
                                int posed = Time.frameCount;
                                yield return null;
                                if (f < GhostFireReachTiming.SettleFrames) continue;
                                // The step from the posed frame to this one is the posed frame's time.
                                s.FrameMs.Add(Time.unscaledDeltaTime * 1000.0);
                                GhostAeroFxFrameCost cost = GhostAeroFxRenderer.LastFrameCostForTesting;
                                if (mode == GhostFireReachTiming.Mode.Off || cost.Frame != posed) continue;
                                s.CpuMs.Add(cost.CpuMs);
                                s.Drawn = cost.Drawn;
                                s.Glows = cost.Glows;
                                s.Submeshes = cost.Submeshes;
                                s.FarClip = cost.FarClip;
                            }
                        }
                        Report(burning, distance, samples);
                        cases++;
                    }
                }
                ParsekLog.Info(Tag, string.Format(IC, "Fire reach measured: cases={0} shippedReach={1:F0}m", cases, shipped));
            }
            finally
            {
                GhostAeroFxRenderer.FullFireReachOverrideForTesting = reachBefore;
                GhostAeroFxRenderer.StockFxReplacedOverrideForTesting = replacedBefore;
                if (stockFx != null) stockFx.detailLevel = stockDetailBefore;
                QualitySettings.vSyncCount = vSyncBefore;
                Application.targetFrameRate = capBefore;
            }
        }

        private static void Report(int burning, float distance, ModeSamples[] s)
        {
            ModeSamples off = s[(int)GhostFireReachTiming.Mode.Off];
            ModeSamples old = s[(int)GhostFireReachTiming.Mode.Reach300];
            ModeSamples full = s[(int)GhostFireReachTiming.Mode.ReachFull];
            var r = new GhostFireReachTiming.CaseResult
            {
                Burning = burning, Distance = distance, Reach = GhostFireReachTiming.TrialReach(distance),
                OffMs = GhostFireReachTiming.Quantile(off.FrameMs, 0.5),
                Reach300Ms = GhostFireReachTiming.Quantile(old.FrameMs, 0.5),
                ReachFullMs = GhostFireReachTiming.Quantile(full.FrameMs, 0.5),
                OffP95 = GhostFireReachTiming.Quantile(off.FrameMs, 0.95),
                Reach300P95 = GhostFireReachTiming.Quantile(old.FrameMs, 0.95),
                ReachFullP95 = GhostFireReachTiming.Quantile(full.FrameMs, 0.95),
                Cpu300Ms = GhostFireReachTiming.Mean(old.CpuMs),
                CpuFullMs = GhostFireReachTiming.Mean(full.CpuMs),
                Drawn300 = old.Drawn, Glows300 = old.Glows, DrawnFull = full.Drawn, GlowsFull = full.Glows,
                Submeshes = full.Submeshes, FarClipFull = full.FarClip,
            };
            ParsekLog.Info(Tag, GhostFireReachTiming.FormatCase(r));
            bool oldReaches = distance <= GhostFireReachTiming.OldReach;
            InGameAssert.AreEqual(burning, r.DrawnFull,
                string.Format(IC, "Every burning ghost at {0:F0} m should draw its full fire at the trial reach", distance));
            InGameAssert.AreEqual(0, r.GlowsFull, "No ghost should glow in its place");
            InGameAssert.AreEqual(oldReaches ? burning : 0, r.Drawn300,
                string.Format(IC, "Full fires at {0:F0} m under the old 300 m reach", distance));
            InGameAssert.AreEqual(oldReaches ? 0 : burning, r.Glows300,
                string.Format(IC, "Glows at {0:F0} m under the old 300 m reach", distance));
        }

        /// <summary>Holds the ghosts side by side above the horizon at one distance, flying across the view.</summary>
        internal static void Pose(List<Burner> burners, int count, float distance, float speed)
        {
            Transform cam = FlightCamera.fetch.mainCamera.transform;
            Vector3 velocity = cam.right * speed;
            for (int g = 0; g < count; g++)
            {
                float yaw = (g - (count - 1) * 0.5f) * SpreadDegrees;
                Vector3 direction = Quaternion.AngleAxis(yaw, cam.up)
                    * (Quaternion.AngleAxis(-RaiseDegrees, cam.right) * cam.forward);
                burners[g].Root.transform.position = cam.position + direction * distance;
                burners[g].State.lastInterpolatedVelocity = velocity;
                burners[g].State.lastInterpolatedSurfaceVelocity = velocity;
            }
        }

        internal static void Burn(GhostPlaybackEngine engine, List<Burner> burners, int count)
        {
            for (int g = 0; g < count; g++)
                engine.UpdateReentryFx(recIdx: burners[g].Index, burners[g].State,
                    vesselName: burners[g].Name, warpRate: 1f);
        }

        internal static Burner BuildBurner(InGameTestRunner runner, Vessel vessel, int slot, float altitude)
        {
            string name = "FireReach" + slot.ToString(IC);
            var root = new GameObject("ParsekTestGhost_" + (FirstGhostIndex + slot).ToString(IC));
            runner.TrackForCleanup(root);
            var sources = new List<MeshFilter>();
            foreach (Part part in vessel.parts)
            {
                foreach (MeshFilter filter in part.GetComponentsInChildren<MeshFilter>(false))
                {
                    var r = filter.GetComponent<MeshRenderer>();
                    if (filter.sharedMesh != null && r != null && r.enabled && filter.gameObject.layer == 0)
                        sources.Add(filter);
                }
            }
            InGameAssert.IsGreaterThan(sources.Count, 0, "The active vessel should have part meshes to copy");
            Transform origin = vessel.transform;
            for (int m = 0; m < MeshesPerGhost; m++)
            {
                MeshFilter source = sources[m % sources.Count];
                var copy = new GameObject("m" + m.ToString(IC));
                copy.transform.SetParent(root.transform, false);
                copy.transform.localPosition = origin.InverseTransformPoint(source.transform.position)
                    + Vector3.right * (2f * (m / sources.Count));
                copy.transform.localRotation = Quaternion.Inverse(origin.rotation) * source.transform.rotation;
                copy.transform.localScale = source.transform.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                copy.AddComponent<MeshRenderer>().sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
            }
            ReentryFxInfo info = GhostVisualBuilder.TryBuildReentryFx(root, new Dictionary<uint, HeatGhostInfo>(),
                ghostIndex: FirstGhostIndex + slot, vesselName: name);
            InGameAssert.IsNotNull(info, "TryBuildReentryFx should return the ghost's fire");
            InGameAssert.IsGreaterThan(info.fireShellMeshes != null ? info.fireShellMeshes.Count : 0, 0,
                "TryBuildReentryFx should collect the copied meshes");
            return new Burner
            {
                Root = root, Info = info, Index = FirstGhostIndex + slot, Name = name,
                State = new GhostPlaybackState
                {
                    ghost = root,
                    reentryFxInfo = info,
                    lastInterpolatedBodyName = vessel.mainBody.name,
                    lastInterpolatedAltitude = altitude,
                    lastInterpolatedSurfaceVelocitySource = GhostSurfaceVelocitySource.Positions,
                },
            };
        }

        /// <summary>The surface speed that saturates stock's scalar at a quarter of the atmosphere's depth.</summary>
        internal static float FindFullFireSpeed(CelestialBody body, out float altitude)
        {
            altitude = (float)(body.atmosphereDepth * 0.25);
            double pressure = body.GetPressure(altitude);
            double density = body.GetDensity(pressure, body.GetTemperature(altitude));
            double sound = body.GetSpeedOfSound(pressure, density);
            float intensity = 0f;
            for (float speed = 1500f; speed <= 10000f; speed += 500f)
            {
                intensity = GhostVisualBuilder.ComputeReentryIntensity(speed, (float)density,
                    (float)(speed / sound), GhostAeroFxRenderer.Constants, out _);
                if (intensity >= 0.999f) return speed;
            }
            InGameAssert.Fail("No speed up to 10 km/s saturates the fire, last scalar "
                + intensity.ToString("F3", IC));
            return 0f;
        }
    }
}
