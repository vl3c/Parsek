// [ERS-exempt] The far-watch in-game tests pick their ghost by COMMITTED-LIST index, the index
// the playback engine keys its ghost slots by and FarWatchController.TryStart takes (the
// FarWatch seam verb's rationale; see scripts/ers-els-audit-allowlist.txt).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Shared set-up for the <c>FarWatch</c> in-game category (docs/dev/design-far-watch.md
    /// 17.3): find a ghost the live scene offers, start a far watch on it through the
    /// controller (the path the seam and the Watch buttons take), wait for its states, and end
    /// it again. Every precondition the scene cannot meet becomes an
    /// <see cref="InGameAssert.Skip"/> naming the context the test needs.
    /// </summary>
    internal sealed class FarWatchInGameFixture
    {
        internal const string Tag = "FarWatchTest";
        internal const float StartTimeoutSeconds = 20f;
        internal const float StopTimeoutSeconds = 60f;
        internal const float AdmissionWaitSeconds = 8f;
        // The watched ghost must be past the 30 km hand-back distance, and past 50 km so that the start is a far one, or the
        // follow hands straight back (design 8.4 hysteresis).
        internal const double FarGhostMinMeters = 60_000.0;

        internal static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal ParsekFlight Flight;
        internal FarWatchController Watch;
        internal Vessel Ship;
        internal int GhostIndex = -1;
        internal bool Follow;

        /// <summary>The scene preconditions every test of the category shares; skips otherwise.</summary>
        internal static FarWatchInGameFixture RequireScene()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT)
                InGameAssert.Skip("needs the FLIGHT scene");
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.FarWatch == null || flight.Engine == null)
                InGameAssert.Skip("needs ParsekFlight with its far-watch controller and playback engine");
            if (flight.FarWatch.IsRunning || CameraDroneIdentity.Exists)
                InGameAssert.Skip("needs no far watch running at test start (state=" + flight.FarWatch.State + ")");
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.isEVA)
                InGameAssert.Skip("needs an active vessel that is not an EVA kerbal");
            if (ParsekScenario.Instance != null && ParsekScenario.Instance.ActiveReFlySessionMarker != null)
                InGameAssert.Skip("needs no Re-Fly session (a far watch refuses during one)");
            return new FarWatchInGameFixture { Flight = flight, Watch = flight.FarWatch, Ship = active };
        }

        /// <summary>A committed index with a live ghost slot, non-debris first; -1 when none.</summary>
        internal int FindAnyGhost()
        {
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            int fallback = -1;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] == null || !Flight.Engine.ghostStates.ContainsKey(i))
                    continue;
                if (!committed[i].IsDebris)
                    return i;
                if (fallback < 0)
                    fallback = i;
            }
            return fallback;
        }

        /// <summary>
        /// A non-debris ghost a follow watch can stay on: at another body, or on the ship's body
        /// past <see cref="FarGhostMinMeters"/>. <paramref name="accept"/> narrows it further
        /// (null accepts any). -1 when none.
        /// </summary>
        internal int FindFarGhost(Func<int, bool> accept)
        {
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] == null || committed[i].IsDebris || !Flight.HasActiveGhost(i))
                    continue;
                if (!IsFar(i))
                    continue;
                if (accept == null || accept(i))
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Waits (up to <see cref="AdmissionWaitSeconds"/>) for <see cref="FindFarGhost"/> and leaves
        /// the answer in <see cref="GhostIndex"/> (-1 when none). A ghost built again after a warp
        /// reads distance 0 until the playback has measured it once.
        /// </summary>
        internal IEnumerator WaitForFarGhost()
        {
            float started = Time.realtimeSinceStartup;
            int frames = 0;
            while ((GhostIndex = FindFarGhost(null)) < 0
                && Time.realtimeSinceStartup < started + AdmissionWaitSeconds)
            {
                frames++;
                yield return null;
            }
            ParsekLog.Info(Tag, string.Format(ic, "far ghost rec=#{0} waitedFrames={1} waitedS={2:F2}",
                GhostIndex, frames, Time.realtimeSinceStartup - started));
        }

        private bool IsFar(int index)
        {
            if (!Flight.IsGhostOnShipBody(index))
                return true;
            if (Flight.IsGhostWithinVisualRange(index))
                return false;
            double d = Flight.GhostDistanceToShipForFarWatch(index);
            return !double.IsNaN(d) && d > FarGhostMinMeters;
        }

        /// <summary>The ghost's world position at its own playback UT this frame, or false.</summary>
        internal bool TryGhostWorld(int index, out Vector3d world)
        {
            world = Vector3d.zero;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            if (index < 0 || index >= committed.Count || committed[index] == null)
                return false;
            Recording rec = committed[index];
            double ut = Planetarium.GetUniversalTime();
            double playbackUT = Flight.ResolveGhostPlaybackUTForFarWatch(index, rec, ut);
            return Flight.Positioner.TryResolvePlaybackWorldPosition(index, rec, null, playbackUT, out world);
        }

        /// <summary>
        /// Waits (up to <see cref="AdmissionWaitSeconds"/>) for the far start on
        /// <paramref name="index"/> to be allowed, then starts it. Skips with the refusal when the
        /// ship stays unsafe or a pending window stays open.
        /// </summary>
        internal IEnumerator Start(int index, bool follow)
        {
            GhostIndex = index;
            Follow = follow;
            float deadline = Time.realtimeSinceStartup + AdmissionWaitSeconds;
            string refusal = Watch.EvaluateFarStart(index, follow, "ingame-test", useCache: false).Refusal;
            while (refusal != null && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                refusal = Watch.EvaluateFarStart(index, follow, "ingame-test", useCache: false).Refusal;
            }
            if (refusal != null)
                InGameAssert.Skip("needs a ship the far watch admits; start refused: " + refusal);
            bool direct = FarWatchDecisions.IsDirectFarStart(follow, Flight.IsGhostOnShipBody(index),
                Flight.IsGhostWithinVisualRange(index));
            string why;
            if (!Watch.TryStart(index, follow, direct, out why))
                InGameAssert.Fail("TryStart refused after the admission allowed it: " + (why ?? "(none)"));
            ParsekLog.Info(Tag, string.Format(ic, "far watch started rec=#{0} follow={1} direct={2} shipPid={3}",
                index, follow, direct, Ship.persistentId));
        }

        /// <summary>Waits until the watch is Following (and, for a follow, watch mode is on the ghost).</summary>
        internal IEnumerator WaitFollowing()
        {
            float deadline = Time.realtimeSinceStartup + StartTimeoutSeconds;
            while (!IsSettledFollowing())
            {
                if (Watch.State == FarWatchState.Idle)
                    InGameAssert.Fail("the far watch ended before Following reason=" + Watch.LastEndReason);
                if (Time.realtimeSinceStartup > deadline)
                    InGameAssert.Fail("the far watch did not reach Following in " + StartTimeoutSeconds + " s state=" + Watch.State);
                yield return null;
            }
        }

        private bool IsSettledFollowing()
        {
            if (Watch.State != FarWatchState.Following)
                return false;
            return !Follow || (Flight.IsWatchingGhost && Flight.WatchedRecordingIndex == Watch.GhostIndex);
        }

        /// <summary>
        /// A follow watch that ended on its own mid-test (the loop brought the ghost back near the
        /// ship, or its recording ended) is the scene's doing, not a defect: skip.
        /// </summary>
        internal void SkipIfFollowEndedByTheScene()
        {
            if (Watch.State == FarWatchState.Following)
                return;
            FarWatchEndReason r = Watch.LastEndReason;
            if (r == FarWatchEndReason.GhostNearShip || r == FarWatchEndReason.GhostGone)
                InGameAssert.Skip("the followed ghost left the far range mid-test (reason=" + r + "); needs a ghost that stays far");
            InGameAssert.Fail("the far watch left Following mid-test state=" + Watch.State + " reason=" + r);
        }

        /// <summary>Ends the watch through the one end entry and waits for Idle.</summary>
        internal IEnumerator Stop()
        {
            if (!Watch.IsRunning)
                yield break;
            Watch.RequestEnd(FarWatchEndReason.TestRunnerReset);
            yield return WaitIdle();
        }

        internal IEnumerator WaitIdle()
        {
            float deadline = Time.realtimeSinceStartup + StopTimeoutSeconds;
            while (Watch.IsRunning)
            {
                if (Time.realtimeSinceStartup > deadline)
                    InGameAssert.Fail("the far watch did not reach Idle in " + StopTimeoutSeconds + " s state=" + Watch.State);
                yield return null;
            }
        }

        /// <summary>The finally-block net: a watch a failed test left is ended at once.</summary>
        internal void EndNow(string context)
        {
            try
            {
                if (Watch != null && Watch.IsRunning)
                {
                    bool ended = Watch.EndForTestRunnerReset("ingame-test-" + (context ?? "cleanup"));
                    ParsekLog.Info(Tag, "cleanup ended the far watch context=" + (context ?? "(none)") + " ended=" + ended);
                }
                if (TimeWarp.CurrentRateIndex != 0)
                    TimeWarp.SetRate(0, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "cleanup threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>The live drone vessel, or null.</summary>
        internal static Vessel FindDrone()
        {
            if (!CameraDroneIdentity.Exists)
                return null;
            List<Vessel> list = FlightGlobals.Vessels;
            for (int i = 0; list != null && i < list.Count; i++)
                if (list[i] != null && CameraDrone.Is(list[i]))
                    return list[i];
            return null;
        }

        /// <summary>Vessels in the flight list with the drone's pid (a destroyed drone must leave none).</summary>
        internal static int CountVesselsWithPid(uint pid)
        {
            int n = 0;
            List<Vessel> list = FlightGlobals.Vessels;
            for (int i = 0; list != null && i < list.Count; i++)
                if (list[i] != null && list[i].persistentId == pid)
                    n++;
            return n;
        }

        /// <summary>The vessel the flight camera targets in Vessel mode, or null.</summary>
        internal static Vessel CameraVessel()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || cam.targetMode != FlightCamera.TargetMode.Vessel)
                return null;
            return cam.vesselTarget;
        }

        /// <summary>True when the flight camera's target transform sits under a ghost's object.</summary>
        internal bool CameraUnderAnyGhost(out int ghostIndex)
        {
            ghostIndex = -1;
            FlightCamera cam = FlightCamera.fetch;
            Transform target = cam != null ? cam.Target : null;
            if (target == null)
                return false;
            foreach (KeyValuePair<int, GhostPlaybackState> kv in Flight.Engine.ghostStates)
            {
                if (kv.Value == null || kv.Value.ghost == null)
                    continue;
                if (target.IsChildOf(kv.Value.ghost.transform))
                {
                    ghostIndex = kv.Key;
                    return true;
                }
            }
            return false;
        }

        internal static string Describe(Vessel v)
        {
            if (v == null)
                return "(none)";
            return string.Format(ic, "pid={0} name='{1}' packed={2} loaded={3}", v.persistentId, v.vesselName, v.packed, v.loaded);
        }
    }
}
