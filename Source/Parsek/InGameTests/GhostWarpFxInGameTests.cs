using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The <c>GhostWarpFx</c> in-game category (owner ruling 2026-12-02, lane GWF-1): a watched
    /// ghost that is burning keeps its engine plume lit while the game warps on rails. The cell
    /// watches a ghost with a burning engine, then holds 1x, 50x and 100x for a few frames each,
    /// and at every rate counts the watched ghost's burning engines and how many of them have a
    /// playing plume, with one picture per rate in <c>Screenshots/gwf-&lt;rate&gt;x.png</c>.
    /// Before the ruling every ghost effect stopped above 10x, so the 50x and 100x samples read
    /// lit=0 on an older build.
    /// </summary>
    public class GhostWarpFxInGameTests
    {
        private const string Category = "GhostWarpFx";
        private const string Tag = "GhostWarpFx";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const float GhostWaitSeconds = 30f;
        private const int WatchWaitFrames = 120;
        private const int RateSettleFrames = 60;
        private const int SampleFrames = 8;
        private const int ShotFrame = 4;
        private const int ShotSettleFrames = 4;
        private const float WatchDistance = 60f;
        private const float WatchPitchDegrees = 8f;

        private static readonly float[] Rates = { 1f, 50f, 100f };

        private sealed class RateSample
        {
            public float Asked;
            public float Granted;
            public int Frames, Watched, Shown, Burning, Lit, FxSuppressed;
            public double UtStart, UtEnd;
            public string Shot;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A watched ghost with a burning engine keeps its plume lit at 1x, 50x and 100x rails warp (owner ruling 2026-12-02), one picture per rate in Screenshots/gwf-<rate>x.png")]
        public IEnumerator WatchedGhostPlumeShowsUnderRailsWarp()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null)
                InGameAssert.Skip("no flight playback engine");
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
                InGameAssert.Skip("TimeWarp.fetch is null");

            int idx = -1;
            float started = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - started < GhostWaitSeconds)
            {
                idx = FindBurningGhost(flight.Engine);
                if (idx >= 0) break;
                yield return null;
            }
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost with a burning engine (a replayed launch inside its burn)");

            var samples = new List<RateSample>();
            try
            {
                flight.EnterWatchMode(idx);
                for (int f = 0; f < WatchWaitFrames && !(flight.IsWatchingGhost && flight.WatchedRecordingIndex == idx); f++)
                    yield return null;
                InGameAssert.IsTrue(flight.IsWatchingGhost && flight.WatchedRecordingIndex == idx,
                    "the watch on ghost #" + idx.ToString(IC) + " did not start; watching="
                    + flight.IsWatchingGhost + " watchedIndex=" + flight.WatchedRecordingIndex.ToString(IC));
                FrameCamera();
                for (int f = 0; f < 10; f++) yield return null;

                tw.Mode = TimeWarp.Modes.HIGH;
                for (int r = 0; r < Rates.Length; r++)
                {
                    float asked = Rates[r];
                    int rateIndex = RateIndex(tw, asked);
                    InGameAssert.IsTrue(rateIndex >= 0, "no HIGH warp rate of " + asked.ToString("0.##", IC) + "x");
                    TimeWarp.SetRate(rateIndex, true, false);
                    for (int f = 0; f < RateSettleFrames && !RateReached(asked); f++)
                        yield return null;

                    var s = new RateSample { Asked = asked, Granted = TimeWarp.CurrentRate,
                        UtStart = Planetarium.GetUniversalTime() };
                    for (int f = 0; f < SampleFrames; f++)
                    {
                        yield return null;
                        SampleWatched(flight, s);
                        if (f == ShotFrame)
                        {
                            s.Shot = Capture(Label(asked));
                            for (int k = 0; k < ShotSettleFrames; k++)
                            {
                                yield return null;
                                SampleWatched(flight, s);
                            }
                        }
                    }
                    s.UtEnd = Planetarium.GetUniversalTime();
                    samples.Add(s);
                    ParsekLog.Info(Tag, Describe(s));
                }
            }
            finally
            {
                if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex != 0)
                    TimeWarp.SetRate(0, true, false);
                if (flight != null && flight.IsWatchingGhost)
                    flight.ExitWatchMode();
            }

            var failures = new List<string>();
            for (int i = 0; i < samples.Count; i++)
            {
                RateSample s = samples[i];
                string why = GhostWarpFxVerdict(s);
                if (why != null) failures.Add(Describe(s) + " -> " + why);
            }
            ParsekLog.Info(Tag, "WatchedGhostPlumeShowsUnderRailsWarp rates=" + samples.Count.ToString(IC)
                + " failures=" + failures.Count.ToString(IC) + " ghost=#" + idx.ToString(IC));
            if (failures.Count > 0)
                InGameAssert.Fail(string.Join(" | ", failures.ToArray()));
        }

        /// <summary>Why a rate's sample fails, or null. Every sampled frame must still watch the
        /// ghost and show it, never with its FX suppressed, the rate must have been granted, the
        /// engine must still be burning, and a burning engine must have a playing plume.</summary>
        private static string GhostWarpFxVerdict(RateSample s)
        {
            if (s.Granted < s.Asked * 0.9f) return "the asked rate was not granted";
            if (s.Watched < s.Frames) return "the watch ended during the sample";
            if (s.Shown < s.Frames) return "the watched ghost was hidden";
            if (s.FxSuppressed > 0) return "the watched ghost's effects were suppressed";
            if (s.Burning == 0) return "no engine was burning (the burn ended before the sample; a lane timing fault)";
            if (s.Lit == 0) return "a burning engine drew no plume";
            if (s.Lit * 2 < s.Burning) return "most burning frames drew no plume";
            return null;
        }

        private static int FindBurningGhost(GhostPlaybackEngine engine)
        {
            foreach (var kv in engine.ghostStates)
            {
                GhostPlaybackState state = kv.Value;
                if (state == null || state.ghost == null || !state.ghost.activeInHierarchy
                    || state.deferVisibilityUntilPlaybackSync || state.engineInfos == null)
                    continue;
                foreach (var e in state.engineInfos)
                    if (e.Value != null && e.Value.currentPower > 0f)
                        return kv.Key;
            }
            return -1;
        }

        /// <summary>One frame of the watched ghost: watched, shown, FX suppressed, and whether
        /// any engine is burning and any burning engine's plume plays.</summary>
        private static void SampleWatched(ParsekFlight flight, RateSample s)
        {
            s.Frames++;
            if (flight == null || !flight.IsWatchingGhost || flight.Engine == null) return;
            GhostPlaybackState state;
            if (!flight.Engine.ghostStates.TryGetValue(flight.WatchedRecordingIndex, out state)
                || state == null || state.ghost == null)
                return;
            s.Watched++;
            bool shown = state.ghost.activeInHierarchy && !state.pauseHidden
                && !state.deferVisibilityUntilPlaybackSync;
            if (shown) s.Shown++;
            if (state.visualFxSuppressed) s.FxSuppressed++;
            if (state.engineInfos == null) return;
            bool burning = false, lit = false;
            foreach (var e in state.engineInfos)
            {
                EngineGhostInfo info = e.Value;
                if (info == null || info.currentPower <= 0f) continue;
                burning = true;
                Transform partT = GhostVisualBuilder.FindGhostPartTransform(state.ghost, info.partPersistentId);
                if (partT == null || !partT.gameObject.activeInHierarchy) continue;
                int systems, playing;
                GhostFxIntegrityInGameTests.CountPlume(info, out systems, out playing);
                if (playing > 0) lit = true;
            }
            if (burning) s.Burning++;
            if (burning && lit) s.Lit++;
        }

        private static void FrameCamera()
        {
            FlightCamera camera = FlightCamera.fetch;
            if (camera == null) return;
            camera.SetDistance(WatchDistance);
            camera.camPitch = WatchPitchDegrees * Mathf.Deg2Rad;
        }

        private static int RateIndex(TimeWarp tw, float rate)
        {
            if (rate <= 1f) return 0;
            for (int i = 0; tw.warpRates != null && i < tw.warpRates.Length; i++)
                if (Mathf.Abs(tw.warpRates[i] - rate) < 0.5f) return i;
            return -1;
        }

        private static bool RateReached(float asked)
            => asked <= 1f ? TimeWarp.CurrentRate <= 1.01f : TimeWarp.CurrentRate >= asked * 0.9f;

        private static string Label(float rate) => "gwf-" + rate.ToString("0", IC) + "x";

        /// <summary>Writes <c>Screenshots/&lt;label&gt;.png</c> under the KSP root (the directory
        /// run.py harvests); returns the label, or a note when the capture could not start.</summary>
        private static string Capture(string label)
        {
            if (!TestCommandCaptureScreenshot.IsValidLabel(label)) return "invalid-label";
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty,
                    TestCommandCaptureScreenshot.ScreenshotsDirName);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label));
                if (File.Exists(path)) File.Delete(path);
                ScreenCapture.CaptureScreenshot(path, TestCommandCaptureScreenshot.DefaultSuperSize);
                return label;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "screenshot " + label + " failed: " + ex.GetType().Name + ": " + ex.Message);
                return "failed";
            }
        }

        private static string Describe(RateSample s)
            => "rate=" + s.Asked.ToString("0", IC) + "x granted=" + s.Granted.ToString("0.##", IC)
                + " frames=" + s.Frames.ToString(IC) + " watched=" + s.Watched.ToString(IC)
                + " shown=" + s.Shown.ToString(IC) + " burning=" + s.Burning.ToString(IC)
                + " lit=" + s.Lit.ToString(IC) + " fxSuppressed=" + s.FxSuppressed.ToString(IC)
                + " ut=" + s.UtStart.ToString("F1", IC) + "->" + s.UtEnd.ToString("F1", IC)
                + " shot=" + (s.Shot ?? "none");
    }
}
