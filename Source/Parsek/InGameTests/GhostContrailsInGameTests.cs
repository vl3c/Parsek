using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The trails of the mod Contrails behind replayed jets (design-part-ghost-parity.md "Contrails
    /// behind replayed jets", lane PP-164), on an install that has the mod: every cell skips without it.
    /// One cell watches the replay the lane loops, one drives stand-in jets for the rules no single
    /// flight shows, one times the frames. Each restores the mod's settings.
    /// </summary>
    public class GhostContrailsInGameTests
    {
        private const string Category = "GhostContrails";
        private const string Tag = "Contrails";
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly InGameTestRunner runner;

        public GhostContrailsInGameTests(InGameTestRunner runner)
        {
            this.runner = runner;
        }

        /// <summary>The installed mod: Parsek's own reading of it, and the parts only a test touches.</summary>
        private sealed class Mod
        {
            internal readonly ContrailsBinding binding;
            internal readonly MonoBehaviour manager;
            internal readonly IList trails;
            private readonly object settings;
            private readonly Dictionary<string, object> before = new Dictionary<string, object>();

            internal Mod()
            {
                Assembly assembly = LoadedMods.Find(ContrailsBinding.AssemblyName)?.assembly;
                if (assembly == null) InGameAssert.Skip("Contrails is not installed");
                binding = new ContrailsBinding(assembly);
                InGameAssert.IsNull(binding.Missing, "this version of Contrails has no " + binding.Missing);
                InGameAssert.IsTrue(binding.TryRead(out trails, out _), "Contrails has no manager in this flight");
                Type type = assembly.GetType(ContrailsBinding.ManagerTypeName);
                manager = (MonoBehaviour)type.GetField("Instance", Any).GetValue(null);
                settings = type.GetField("S", Any).GetValue(null);
            }

            internal void Set(string name, object value)
            {
                FieldInfo field = settings.GetType().GetField(name, Any);
                if (!before.ContainsKey(name)) before[name] = field.GetValue(settings);
                field.SetValue(settings, value);
            }

            internal void Restore()
            {
                foreach (KeyValuePair<string, object> kv in before)
                    settings.GetType().GetField(kv.Key, Any).SetValue(settings, kv.Value);
            }

            internal float Lifetime()
            {
                object look = settings.GetType().GetProperty("Cur", Any).GetValue(settings, null);
                return (float)look.GetType().GetField("lifetime", Any).GetValue(look);
            }

            /// <summary>The mod's own nozzles of a real part: transform and width by its own rule.</summary>
            internal static List<KeyValuePair<Transform, float>> RealNozzles(Part part)
            {
                var read = new List<KeyValuePair<Transform, float>>();
                PartModule module = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.moduleName == ContrailsBinding.ModuleName);
                if (module?.GetType().GetField("nozzles", Any).GetValue(module) is IEnumerable nozzles)
                    foreach (object nozzle in nozzles)
                        read.Add(new KeyValuePair<Transform, float>(
                            (Transform)nozzle.GetType().GetField("t", Any).GetValue(nozzle),
                            (float)nozzle.GetType().GetField("d", Any).GetValue(nozzle)));
                return read;
            }
        }

        // =====================================================================================
        // the watched replay
        // =====================================================================================

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The watched replay of a jet leaves the mod's trail behind each of its engines: none outside the mod's height band, and inside it from the place and with the width the mod gives the same engines of the real plane, growing as it flies and still growing at the third warp rate; skips without Contrails or without a jet flying on a replay")]
        public IEnumerator TheWatchedJetLeavesTrails()
        {
            var mod = new Mod();
            ParsekFlight flight = ParsekFlight.Instance;
            // The start of a batch ends any watch and clears the ghosts, so the cell enters its own.
            int index = -1;
            for (float until = Time.realtimeSinceStartup + 20f; index < 0 && Time.realtimeSinceStartup < until;)
            {
                index = FlyingJet(flight);
                yield return null;
            }
            if (index < 0) InGameAssert.Skip("needs a replayed jet in the air with its engines on");
            Vessel real = FlightGlobals.ActiveVessel;
            try
            {
                flight.EnterWatchMode(index);
                for (int f = 0; f < 300 && !(flight.IsWatchingGhost && flight.WatchedRecordingIndex == index); f++) yield return null;
                InGameAssert.IsTrue(flight.IsWatchingGhost && flight.WatchedRecordingIndex == index, "the watch did not start");
                FlightCamera.fetch.SetDistance(120f);
                FlightCamera.fetch.camPitch = 10f * Mathf.Deg2Rad;
                yield return Frames(10);
                float altitude = (float)FlightGlobals.currentMainBody.GetAltitude(FlightCamera.fetch.GetCameraTransform().position);
                InGameAssert.IsTrue(altitude < 5000f, "the watched plane must fly below the mod's band, camera at " + altitude.ToString("F0", IC));
                yield return Frames(30);
                InGameAssert.AreEqual(0, GhostContrails.LastFrameForTesting.nozzles, "a trail below the mod's band");
                InGameAssert.AreEqual(0, mod.trails.Cast<object>().Count(t => mod.binding.SourceOf(t) != null), "a trail of any ship below the mod's band");

                mod.Set("minAltitude", 300f);
                yield return Frames(30);
                List<GhostContrailNozzle> growing = GhostContrails.GrowingForTesting();
                ParsekLog.Info(Tag, string.Format(IC, "watched: nozzles={0} [{1}]", growing.Count,
                    string.Join("; ", growing.Select(Describe).ToArray())));
                InGameAssert.IsTrue(growing.Count >= 2, "the two engines of the plane, got " + growing.Count.ToString(IC));

                int matched = 0;
                foreach (GhostContrailNozzle nozzle in growing.Take(2))
                {
                    InGameAssert.IsTrue(ReferenceEquals(mod.binding.SourceOf(nozzle.trail), nozzle.source), "the trail grows from the engine");
                    Part part = real.parts.Find(p => p.persistentId == nozzle.engine.partPersistentId);
                    if (part == null) continue;
                    KeyValuePair<Transform, float> own = Mod.RealNozzles(part).FirstOrDefault(n => n.Key != null && n.Key.name == nozzle.source.name);
                    InGameAssert.IsNotNull(own.Key, "the mod has no nozzle on the real " + part.partInfo.name);
                    Transform ghostPart = nozzle.source;
                    while (ghostPart != null && !ghostPart.name.StartsWith("ghost_part_", StringComparison.Ordinal)) ghostPart = ghostPart.parent;
                    InGameAssert.IsNotNull(ghostPart, "the nozzle is on a ghost part");
                    float off = Vector3.Distance(part.transform.InverseTransformPoint(own.Key.position),
                        ghostPart.InverseTransformPoint(nozzle.source.position));
                    ParsekLog.Info(Tag, string.Format(IC, "real beside replay: part={0} pid={1} nozzle='{2}' width real={3:F3} replay={4:F3} place off={5:F4} m",
                        part.partInfo.name, part.persistentId, own.Key.name, own.Value, nozzle.width, off));
                    InGameAssert.ApproxEqual(own.Value, nozzle.width, 0.01f, "the width of the trail");
                    InGameAssert.IsTrue(off < 0.02f, "the place of the nozzle");
                    matched++;
                }
                InGameAssert.AreEqual(2, matched, "engines compared with the real plane's");

                GhostContrailNozzle first = growing[0];
                object trail = first.trail;
                int points = first.points.Count;
                double ut = Planetarium.GetUniversalTime();
                yield return new WaitForSeconds(6f);
                InGameAssert.IsTrue(ReferenceEquals(trail, first.trail), "one unbroken trail over six seconds");
                double seconds = Planetarium.GetUniversalTime() - ut;
                InGameAssert.IsTrue(first.points.Count - points > seconds * 5.0,
                    string.Format(IC, "{0} new points in {1:F1} s", first.points.Count - points, seconds));
                Picture("contrails-watched");
                yield return Frames(2);

                TimeWarp.SetRate(2, true, false);
                yield return new WaitForSecondsRealtime(4f);
                bool unbroken = ReferenceEquals(trail, first.trail);
                float rate = TimeWarp.CurrentRate;
                Picture("contrails-warp");
                yield return Frames(2);
                ParsekLog.Info(Tag, string.Format(IC, "watched: rate={0:F0} unbroken={1} points={2} ships={3} nozzles={4}", rate, unbroken,
                    first.points?.Count ?? 0, GhostContrails.LastFrameForTesting.ships, GhostContrails.LastFrameForTesting.nozzles));
                InGameAssert.IsTrue(rate > 5f && unbroken, "the trail runs on at a warp of " + rate.ToString("F0", IC));

                mod.Set("minAltitude", 8000f);
                yield return Frames(5);
                InGameAssert.AreEqual(0, GhostContrails.LastFrameForTesting.nozzles, "a trail that grows on outside the band");
                InGameAssert.IsTrue(mod.trails.Contains(trail) && mod.binding.SourceOf(trail) == null, "the trail left behind fades by itself");
            }
            finally
            {
                TimeWarp.SetRate(0, true, false);
                mod.Restore();
                if (flight != null && flight.IsWatchingGhost) flight.ExitWatchMode();
            }
        }

        /// <summary>The row of a drawn ghost with two running nozzles or more, over 400 m up; -1 for none.</summary>
        private static int FlyingJet(ParsekFlight flight)
        {
            if (flight?.Engine == null) return -1;
            foreach (KeyValuePair<int, GhostPlaybackState> kv in flight.Engine.ghostStates)
            {
                GhostPlaybackState state = kv.Value;
                if (state?.contrails == null || state.ghost == null || !state.ghost.activeInHierarchy
                    || state.deferVisibilityUntilPlaybackSync) continue;
                if (state.contrails.nozzles.Count(n => n.engine.currentPower > 0f && n.source != null
                        && FlightGlobals.currentMainBody.GetAltitude(n.source.position) > 400.0) >= 2) return kv.Key;
            }
            return -1;
        }

        private static string Describe(GhostContrailNozzle n) => string.Format(IC, "pid={0} '{1}' width={2:F2} power={3:F2} points={4}",
            n.engine.partPersistentId, n.source != null ? n.source.name : "gone", n.width, n.engine.currentPower, n.points.Count);

        // =====================================================================================
        // stand-in jets
        // =====================================================================================

        /// <summary>A jet of two nozzles flying level at 10 km, offered as the engine offers a ghost.</summary>
        private sealed class StandIn
        {
            internal GhostContrailSet set;
            internal GameObject root;
            internal double clock;
            internal bool watched, shown = true;
            private double east;
            private readonly double north;

            internal StandIn(double north, InGameTestRunner runner)
            {
                this.north = north;
                root = new GameObject("ParsekTest contrail jet");
                runner.TrackForCleanup(root);
                var nozzles = new List<GhostContrailNozzle>();
                for (int i = 0; i < 2; i++)
                {
                    Transform t = new GameObject("nozzle" + i.ToString(IC)).transform;
                    t.SetParent(root.transform, false);
                    t.localPosition = new Vector3(i * 6f - 3f, 0f, 0f);
                    nozzles.Add(new GhostContrailNozzle
                    {
                        source = t, width = 1.25f, engine = new EngineGhostInfo { partPersistentId = (uint)(900000 + i), currentPower = 1f },
                    });
                }
                set = new GhostContrailSet(nozzles);
                clock = 1000.0;
            }

            /// <summary>One frame: on by the seconds that passed, then offered.</summary>
            internal void Fly(double seconds)
            {
                clock += seconds;
                east += 250.0 * seconds;
                CelestialBody body = FlightGlobals.currentMainBody;
                Vector3d camera = FlightCamera.fetch.GetCameraTransform().position;
                double degrees = 180.0 / (Math.PI * body.Radius);
                root.transform.position = body.GetWorldSurfacePosition(body.GetLatitude(camera) + north * degrees,
                    startLongitude + east * degrees, 10000.0);
                GhostContrails.Offer(set, clock, body.name, shown, watched, 9300);
            }

            internal double startLongitude;
        }

        /// <summary>Drives the jets every frame for a while.</summary>
        private static IEnumerator Fly(List<StandIn> jets, float seconds)
        {
            double last = Planetarium.GetUniversalTime();
            for (float until = Time.time + seconds; Time.time < until;)
            {
                double now = Planetarium.GetUniversalTime();
                foreach (StandIn jet in jets) jet.Fly(now - last);
                last = now;
                yield return null;
            }
        }

        private List<StandIn> Jets(int count)
        {
            double longitude = FlightGlobals.currentMainBody.GetLongitude(FlightCamera.fetch.GetCameraTransform().position);
            var jets = new List<StandIn>();
            for (int i = 0; i < count; i++) jets.Add(new StandIn(500.0 * (i + 1), runner) { startLongitude = longitude });
            return jets;
        }

        private static int Growing(StandIn jet) => jet.set.nozzles.Count(n => n.trail != null);

        private static string Places(List<StandIn> jets) => string.Join("", jets.Select(j => Growing(j).ToString(IC)).ToArray());

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Six stand-in jets inside the mod's band: the two nearest leave all of their trails and no other a part of them, a watched one takes a place wherever it flies and in the look realistic the only one, a jump of the replay's clock ends its trail and starts another, a jet that is hidden or no longer drawn lets go of its trail, and one switched off too; skips without Contrails")]
        public IEnumerator PlacesJumpsAndHiddenJets()
        {
            var mod = new Mod();
            InGameAssert.AreEqual(0, GhostContrails.LastFrameForTesting.wanting, "a real replay is inside the band and takes a place");
            try
            {
                mod.Set("mode", "arcade");
                yield return PlacesOf(mod, Jets(6));
            }
            finally
            {
                mod.Restore();
            }
        }

        private static IEnumerator PlacesOf(Mod mod, List<StandIn> jets)
        {
            yield return Fly(jets, 2f);
            GhostContrailFrame frame = GhostContrails.LastFrameForTesting;
            ParsekLog.Info(Tag, string.Format(IC, "places: wanting={0} ships={1} nozzles={2} by distance={3} ms={4:F3}",
                frame.wanting, frame.ships, frame.nozzles, Places(jets), frame.milliseconds));
            InGameAssert.AreEqual(6, frame.wanting, "jets that want a trail");
            InGameAssert.AreEqual("220000", Places(jets), "the two nearest");

            object lost = jets[1].set.nozzles[0].trail;
            jets[5].watched = true;
            yield return Fly(jets, 0.5f);
            ParsekLog.Info(Tag, "places: with the farthest watched, by distance=" + Places(jets));
            InGameAssert.AreEqual("200002", Places(jets), "the watched one and the nearest");
            InGameAssert.IsTrue(mod.trails.Contains(lost) && mod.binding.SourceOf(lost) == null, "the loser's trail stays and fades");

            mod.Set("mode", "realistic");
            yield return Fly(jets, 0.5f);
            ParsekLog.Info(Tag, "places: in the look realistic, by distance=" + Places(jets));
            InGameAssert.AreEqual("000002", Places(jets), "only the watched one, with all of its trails");
            mod.Set("mode", "arcade");
            yield return Fly(jets, 0.5f);

            object old = jets[5].set.nozzles[0].trail;
            jets[5].clock -= 300.0;
            yield return Fly(jets, 0.5f);
            object fresh = jets[5].set.nozzles[0].trail;
            ParsekLog.Info(Tag, string.Format(IC, "clock jump: new trail={0} old let go={1}", fresh != null && !ReferenceEquals(fresh, old),
                mod.binding.SourceOf(old) == null));
            InGameAssert.IsTrue(fresh != null && !ReferenceEquals(fresh, old) && mod.binding.SourceOf(old) == null,
                "a loop restart ends the trail and starts another");
            InGameAssert.AreEqual("200002", Places(jets), "the same jets have the places again");

            jets[0].shown = false;
            jets[1].set.nozzles[0].engine.currentPower = 0f;
            yield return Fly(jets, 0.5f);
            ParsekLog.Info(Tag, "hidden and one engine off, by distance=" + Places(jets));
            InGameAssert.AreEqual("010002", Places(jets), "the hidden jet and the stopped engine leave none, and no jet a half");

            // The driver sees no offer in the next frame that moves the clock.
            yield return new WaitForSeconds(0.2f);
            InGameAssert.AreEqual(0, jets.Sum(Growing), "jets no longer drawn");
        }

        // =====================================================================================
        // the cost
        // =====================================================================================

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The time one frame takes with the most jets Parsek gives a trail: its own step, and the mod's redraw of 1, 2, 4 and 8 full-length trails in each of the mod's looks; skips without Contrails")]
        public IEnumerator TheCostOfAFrame()
        {
            var mod = new Mod();
            MethodInfo build = mod.manager.GetType().GetMethod("Build", Any, null, new[] { typeof(Camera) }, null);
            InGameAssert.IsNotNull(build, "the mod's redraw");
            try
            {
                mod.Set("mode", "arcade");
                yield return CostOf(mod, build, Jets(4));
            }
            finally
            {
                mod.Restore();
            }
        }

        private IEnumerator CostOf(Mod mod, MethodInfo build, List<StandIn> jets)
        {
            yield return Fly(jets, 1f);
            float total = 0f, worst = 0f;
            int frames = 0;
            double last = Planetarium.GetUniversalTime();
            for (float until = Time.time + 3f; Time.time < until;)
            {
                double now = Planetarium.GetUniversalTime();
                foreach (StandIn jet in jets) jet.Fly(now - last);
                last = now;
                yield return new WaitForEndOfFrame();
                GhostContrailFrame frame = GhostContrails.LastFrameForTesting;
                if (frame.nozzles == GhostContrails.MaxNozzles)
                {
                    total += frame.milliseconds;
                    worst = Mathf.Max(worst, frame.milliseconds);
                    frames++;
                }
                yield return null;
            }
            InGameAssert.IsTrue(frames > 20, "frames with every place taken: " + frames.ToString(IC));
            ParsekLog.Info(Tag, string.Format(IC, "cost own: nozzles={0} frames={1} mean={2:F3} ms worst={3:F3} ms", GhostContrails.MaxNozzles, frames, total / frames, worst));

            // The jets' own trails out of the way, so each measure holds only what it made.
            yield return new WaitForSeconds(0.2f);
            var kept = new ArrayList(mod.trails);
            mod.trails.Clear();
            try
            {
                foreach (string look in new[] { "arcade", "realistic" })
                {
                    mod.Set("mode", look);
                    foreach (int nozzles in new[] { 1, 2, 4, 8 })
                    {
                        mod.trails.Clear();
                        int points = Fill(mod, nozzles);
                        yield return null;
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        const int redraws = 20;
                        for (int i = 0; i < redraws; i++) build.Invoke(mod.manager, new object[] { FlightCamera.fetch.mainCamera });
                        ParsekLog.Info(Tag, string.Format(IC, "cost mod: look={0} nozzles={1} points={2} redraw={3:F2} ms",
                            look, nozzles, points, watch.Elapsed.TotalMilliseconds / redraws));
                        yield return null;
                    }
                }
                InGameAssert.IsTrue(total / frames < 1f, string.Format(IC, "Parsek's own step takes {0:F3} ms", total / frames));
            }
            finally
            {
                mod.trails.Clear();
                foreach (object trail in kept) mod.trails.Add(trail);
            }
        }

        /// <summary>Full-length trails side by side in front of the camera, each a straight flight of the
        /// look's whole lifetime.</summary>
        private int Fill(Mod mod, int nozzles)
        {
            CelestialBody body = FlightGlobals.currentMainBody;
            Transform camera = FlightCamera.fetch.GetCameraTransform();
            double now = Planetarium.GetUniversalTime();
            float lifetime = mod.Lifetime();
            var mover = new GameObject("ParsekTest contrail pen");
            runner.TrackForCleanup(mover);
            int points = 0;
            for (int n = 0; n < nozzles; n++)
            {
                object trail = mod.binding.NewTrail(body, mover.transform, 1.25f);
                for (double age = lifetime - 1.0; age > 0.0; age -= 0.1)
                {
                    mover.transform.position = camera.position + camera.forward * (float)(100.0 + age * 200.0)
                        + camera.right * (n * 20f - 70f);
                    mod.binding.Emit(trail, now - age, 1f, castShadow: n == 0);
                }
                points += mod.binding.PointsOf(trail).Count;
                mod.binding.LetGo(trail);
                mod.trails.Add(trail);
            }
            return points;
        }

        private static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static void Picture(string label)
        {
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, TestCommandCaptureScreenshot.ScreenshotsDirName);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, TestCommandCaptureScreenshot.FileNameFor(label));
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
        }
    }
}
