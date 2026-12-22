using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch follows the copy the player watches, not the newest launch of its row, when the
    /// player's ship changes under it and in the Watching box (todo WATCH-CAMERA-ON-NEWEST-COPY).
    /// </summary>
    [Collection("Sequential")]
    public class WatchVesselSwitchRetargetTests : IDisposable
    {
        private const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.watch-switch-retarget." + Guid.NewGuid().ToString("N"));
        private static GhostPlaybackState tiedTo;

        public WatchVesselSwitchRetargetTests() => Reset();

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            tiedTo = null;
        }

        internal static bool NoteTarget(GhostPlaybackState __0, ref bool __result)
        {
            tiedTo = __0;
            __result = true;
            return false;
        }

        private static GhostPlaybackState Launch(long cycle) => new GhostPlaybackState
        {
            ghost = LoopCycleColourResetTests.Alive<GameObject>(),
            cameraPivot = LoopCycleColourResetTests.Alive<Transform>(),
            loopCycleIndex = cycle,
        };

        // Row 0 looped so that launches 2 and 3 fly at once; 3 is the row's primary.
        private WatchModeController Watching(long watchedCycle, out GhostPlaybackState newest, out GhostPlaybackState older)
        {
            harmony.Patch(typeof(WatchModeController).GetMethods(I).First(m =>
                    m.Name == "TryRetargetWatchCameraPreservingState"
                    && m.GetParameters()[0].ParameterType == typeof(GhostPlaybackState)),
                prefix: new HarmonyMethod(typeof(WatchVesselSwitchRetargetTests).GetMethod(nameof(NoteTarget), S)));
            var rec = new Recording { RecordingId = "r", VesselName = "V", LoopPlayback = true };
            rec.Points.Add(new TrajectoryPoint { ut = 0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            RecordingStore.AddCommittedInternal(rec);
            ParsekFlight host = LoopCycleColourResetTests.Alive<ParsekFlight>();
            var engine = new GhostPlaybackEngine(null);
            host.engine = engine;
            newest = Launch(3);
            older = Launch(2);
            engine.ghostStates[0] = newest;
            engine.overlapGhosts[0] = new List<GhostPlaybackState> { older };
            var watch = new WatchModeController(host);
            Set(watch, "watchedRecordingIndex", 0);
            Set(watch, "watchedOverlapCycleIndex", watchedCycle);
            return watch;
        }

        private static void Set(WatchModeController watch, string field, object value)
            => typeof(WatchModeController).GetField(field, I).SetValue(watch, value);

        [UnityEntryFact]
        public void ShipChange_TiesTheCameraToTheWatchedLaunch()
        {
            WatchModeController watch = Watching(2L, out _, out GhostPlaybackState older);

            Record.Exception(() => watch.OnVesselSwitchComplete()); // the log line reads the live camera

            Assert.Same(older, tiedTo);
        }

        [UnityEntryFact]
        public void ShipChange_WatchingTheNewestLaunch_StaysOnIt()
        {
            WatchModeController watch = Watching(3L, out GhostPlaybackState newest, out _);

            Record.Exception(() => watch.OnVesselSwitchComplete());

            Assert.Same(newest, tiedTo);
        }

        [UnityEntryFact]
        public void ShipChange_DuringTheHoldAtACrash_DoesNotJumpToTheNewestLaunch() => AssertNoJump(-2L);

        [UnityEntryFact]
        public void ShipChange_WhileTheNextLaunchLoads_DoesNotJumpToIt() => AssertNoJump(-1L);

        private void AssertNoJump(long waiting)
        {
            WatchModeController watch = Watching(waiting, out _, out _);
            Set(watch, "overlapCameraAnchor", LoopCycleColourResetTests.Alive<GameObject>());

            Record.Exception(() => watch.OnVesselSwitchComplete());

            Assert.Null(tiedTo);
        }

        // OnGUI cannot run headless, so the box's own read is checked in the source.
        [Fact]
        public void WatchingBox_ReadsTheDistanceOfTheWatchedLaunch()
        {
            string body = FarWatchSource.Body(
                Regex.Replace(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs")), @"\s+", " "),
                "internal void DrawWatchModeOverlay()");
            Assert.Contains("GhostPlaybackState watchState = ResolveWatchedStateReadOnly();", body);
            Assert.DoesNotContain("ghostStates", body);
        }
    }
}
