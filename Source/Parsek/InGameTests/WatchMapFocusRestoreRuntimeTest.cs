using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check of the watch-mode map focus restore (todo WATCH-MAP-FOCUS-GHOST-LOOKUP):
    /// while the flight camera watches a ghost, opening the map view must centre the
    /// planetarium camera on that ghost's map ProtoVessel. The restore
    /// (<c>WatchModeController.UpdateMapFocusRestore</c>) reads the ghost map vessel pid
    /// from <see cref="GhostMapPresence.GetGhostVesselPidForRecording"/> and must resolve
    /// the Vessel from the ghost map presence's own stores: a lookup that refuses ghost
    /// vessels (<c>FlightRecorder.FindVesselByPid</c>) leaves the map on the active vessel
    /// and logs <c>reason=ghost-vessel-missing</c> on every attempt.
    ///
    /// <para>Needs a live ghost on the active vessel's body, inside the watch range, that
    /// holds a ghost map vessel: an orbiting ghost near the active vessel (lane CN-2's
    /// shadow relay and control point, 54 km and 90 km from DD1 on its own Duna orbit).
    /// A scene without one skips with the reason.</para>
    /// </summary>
    public class WatchMapFocusRestoreRuntimeTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Real-time bounds. The batch-start cleanup destroys every timeline ghost and every
        // ghost map vessel, so the candidate wait covers their respawn on the next playback
        // frames; the restore wait covers the map transition and the one renderer pass.
        private const float CandidateWaitSeconds = 15f;
        private const float RestoreWaitSeconds = 5f;
        private const int HoldFrames = 15;

        private const string RestoredLinePrefix = "Restored map focus to watched ghost '";

        [InGameTest(Category = "Watch", Scene = GameScenes.FLIGHT,
            Description = "Opening the map while watching an orbiting ghost centres the planetarium camera on that ghost's map vessel")]
        public IEnumerator MapViewWhileWatching_FocusesWatchedGhostMapVessel()
        {
            var flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null)
                InGameAssert.Skip("no ParsekFlight.Instance or playback engine (needs the FLIGHT scene)");
            if (FlightGlobals.ActiveVessel == null || FlightCamera.fetch == null)
                InGameAssert.Skip("no active vessel or FlightCamera");
            if (MapView.fetch == null || PlanetariumCamera.fetch == null)
                InGameAssert.Skip("no MapView or PlanetariumCamera in this scene");
            if (flight.IsWatchingGhost)
                flight.ExitWatchMode();
            if (MapView.MapIsEnabled)
            {
                MapView.ExitMapView();
                yield return null;
                yield return null;
            }

            int index = -1;
            uint ghostPid = 0;
            string ghostName = null;
            double distance = double.NaN;
            float waitStart = Time.realtimeSinceStartup;
            while (true)
            {
                if (TryFindWatchableGhostWithMapVessel(flight, out index, out ghostPid,
                        out ghostName, out distance))
                    break;
                if (Time.realtimeSinceStartup - waitStart > CandidateWaitSeconds)
                    break;
                yield return null;
            }
            if (index < 0)
            {
                InGameAssert.Skip(string.Format(IC,
                    "no live ghost on the active vessel's body inside the watch range that holds a " +
                    "ghost map vessel within {0:F0} s (map vessel pids registered={1}); needs an " +
                    "orbiting ghost near the active vessel, such as lane CN-2's relays on DD1's orbit",
                    CandidateWaitSeconds, GhostMapPresence.ghostMapVesselPids.Count));
            }

            ParsekLog.Info("WatchTest", string.Format(IC,
                "WatchMapFocusRestore: candidate #{0} '{1}' ghostPid={2} dist={3:F0}m body={4}",
                index, ghostName, ghostPid, distance, FlightGlobals.ActiveVessel.mainBody?.name ?? "(null)"));

            var captured = new List<string>();
            Action<string> priorObserver = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line =>
            {
                captured.Add(line);
                priorObserver?.Invoke(line);
            };
            bool enteredMap = false;
            FlightUIMode? uiModeBefore = null;
            try
            {
                flight.EnterWatchMode(index);
                yield return null;
                InGameAssert.IsTrue(flight.IsWatchingGhost && flight.WatchedRecordingIndex == index,
                    string.Format(IC,
                        "EnterWatchMode(#{0}) did not start a watch on a candidate that passed the " +
                        "same-body and range checks (watching={1} index={2})",
                        index, flight.IsWatchingGhost, flight.WatchedRecordingIndex));

                MapView.EnterMapView();
                enteredMap = true;

                Vessel ghostVessel = null;
                bool restoredLogged = false;
                bool targetOnGhost = false;
                float restoreStart = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - restoreStart < RestoreWaitSeconds)
                {
                    yield return null;
                    ghostVessel = ResolveWatchedGhostMapVessel(index);
                    restoredLogged = HasRestoredLine(captured, index);
                    targetOnGhost = IsPlanetariumTargetOn(ghostVessel);
                    if (restoredLogged && targetOnGhost)
                        break;
                }

                InGameAssert.IsTrue(flight.IsWatchingGhost && flight.WatchedRecordingIndex == index,
                    string.Format(IC, "the watch on #{0} ended while the map opened", index));
                InGameAssert.IsTrue(MapView.MapIsEnabled, "MapView.EnterMapView did not open the map");
                InGameAssert.IsTrue(restoredLogged, string.Format(IC,
                    "no '[GhostMap] {0}...' (recIndex={1}) line within {2:F0} s of opening the map; " +
                    "restore decisions seen: {3}",
                    RestoredLinePrefix, index, RestoreWaitSeconds, DescribeRestoreDecisions(captured)));
                InGameAssert.IsTrue(targetOnGhost, string.Format(IC,
                    "PlanetariumCamera.target is '{0}', not the watched ghost's map object " +
                    "(ghost vessel={1} mapObject={2})",
                    DescribeTarget(), ghostVessel != null ? ghostVessel.vesselName : "(none)",
                    ghostVessel != null && ghostVessel.mapObject != null));

                // The restore runs once per map opening; the target must still be the ghost
                // after the frames that follow it, not overwritten by a later stock retarget.
                for (int i = 0; i < HoldFrames; i++)
                    yield return null;
                ghostVessel = ResolveWatchedGhostMapVessel(index);
                InGameAssert.IsTrue(IsPlanetariumTargetOn(ghostVessel), string.Format(IC,
                    "PlanetariumCamera.target moved off the watched ghost within {0} frames of the " +
                    "restore; it is now '{1}'", HoldFrames, DescribeTarget()));

                ParsekLog.Info("WatchTest", string.Format(IC,
                    "WatchMapFocusRestore: map focus held on watched ghost #{0} '{1}' ghostPid={2} " +
                    "after {3} frames",
                    index, ghostVessel.vesselName, ghostVessel.persistentId, HoldFrames));

                // Stock clears every control lock when docking mode is picked on the map (the
                // mode button and its key). The watch goes on, so its lock has to come back.
                FlightUIModeController modes = FlightUIModeController.Instance;
                if (modes != null)
                {
                    uiModeBefore = modes.Mode;
                    modes.SetMode(FlightUIMode.DOCKING);
                    bool heldRightAfter = WatchLockHeld();
                    for (int i = 0; i < 3; i++)
                        yield return null;
                    ParsekLog.Info("WatchTest", string.Format(IC,
                        "WatchMapFocusRestore: docking mode on the map: mode={0} watchLockRightAfter={1} " +
                        "watchLockAfterFrames={2}", modes.Mode, heldRightAfter, WatchLockHeld()));
                    InGameAssert.IsTrue(WatchLockHeld(),
                        "docking mode on the map left the watched flight's controls unlocked");
                }
            }
            finally
            {
                if (uiModeBefore.HasValue && FlightUIModeController.Instance != null)
                    FlightUIModeController.Instance.SetMode(uiModeBefore.Value);
                ParsekLog.TestObserverForTesting = priorObserver;
                try
                {
                    if (flight.IsWatchingGhost)
                        flight.ExitWatchMode();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("WatchTest",
                        $"WatchMapFocusRestore cleanup: ExitWatchMode threw {ex.GetType().Name}: {ex.Message}");
                }
                try
                {
                    if (enteredMap && MapView.MapIsEnabled)
                        MapView.ExitMapView();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("WatchTest",
                        $"WatchMapFocusRestore cleanup: ExitMapView threw {ex.GetType().Name}: {ex.Message}");
                }
            }

            yield return null;
            yield return null;
            InGameAssert.IsFalse(flight.IsWatchingGhost, "watch mode should have exited at cleanup");
        }

        /// <summary>
        /// The closest committed index the seam's auto-select would accept (live ghost, same
        /// body, inside the watch range, not a loop cycle watch entry would drop) whose ghost
        /// map vessel the presence holds.
        /// </summary>
        private static bool TryFindWatchableGhostWithMapVessel(
            ParsekFlight flight, out int index, out uint ghostPid, out string ghostName,
            out double distance)
        {
            index = -1;
            ghostPid = 0;
            ghostName = null;
            distance = double.NaN;
            var committed = RecordingStore.CommittedRecordings;
            var engine = flight.Engine;
            for (int i = 0; i < committed.Count; i++)
            {
                if (!flight.HasActiveGhost(i) || !flight.IsGhostOnSameBody(i)
                    || !flight.IsGhostWithinVisualRange(i))
                    continue;
                if (!engine.ghostStates.TryGetValue(i, out GhostPlaybackState gs) || gs == null
                    || gs.ghost == null || gs.lastDistance <= 0.0)
                    continue;
                if (gs.loopCycleIndex >= 0 && !engine.IsLoopUnitMember(i))
                    continue;
                uint pid = GhostMapPresence.GetGhostVesselPidForRecording(i);
                if (pid == 0)
                    continue;
                Vessel mapVessel = GhostMapPresence.FindGhostMapVesselByPid(pid);
                if (mapVessel == null)
                    continue;
                if (index >= 0 && gs.lastDistance >= distance)
                    continue;
                index = i;
                ghostPid = pid;
                ghostName = mapVessel.vesselName;
                distance = gs.lastDistance;
            }
            return index >= 0;
        }

        private static bool WatchLockHeld()
            => InputLockManager.lockStack.ContainsKey(WatchModeController.WatchModeLockId);

        private static Vessel ResolveWatchedGhostMapVessel(int index)
        {
            uint pid = GhostMapPresence.GetGhostVesselPidForRecording(index);
            return pid == 0 ? null : GhostMapPresence.FindGhostMapVesselByPid(pid);
        }

        private static bool IsPlanetariumTargetOn(Vessel ghostVessel)
        {
            return ghostVessel != null
                && ghostVessel.mapObject != null
                && PlanetariumCamera.fetch != null
                && ReferenceEquals(PlanetariumCamera.fetch.target, ghostVessel.mapObject);
        }

        private static bool HasRestoredLine(List<string> captured, int index)
        {
            string suffix = string.Format(IC, "(recIndex={0})", index);
            for (int i = 0; i < captured.Count; i++)
            {
                string line = captured[i];
                if (line != null && line.Contains("[GhostMap]") && line.Contains(RestoredLinePrefix)
                    && line.Contains(suffix))
                    return true;
            }
            return false;
        }

        private static string DescribeRestoreDecisions(List<string> captured)
        {
            var reasons = new List<string>();
            for (int i = 0; i < captured.Count; i++)
            {
                string line = captured[i];
                if (line == null || !line.Contains("Map focus restore decision:"))
                    continue;
                int at = line.IndexOf("reason=", StringComparison.Ordinal);
                string reason = at >= 0 ? line.Substring(at) : line;
                if (!reasons.Contains(reason))
                    reasons.Add(reason);
            }
            return reasons.Count == 0 ? "(none)" : string.Join(", ", reasons.ToArray());
        }

        private static string DescribeTarget()
        {
            MapObject target = PlanetariumCamera.fetch != null ? PlanetariumCamera.fetch.target : null;
            if (target == null)
                return "(null)";
            return string.IsNullOrEmpty(target.GetName()) ? target.name : target.GetName();
        }
    }
}
