using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The end of a Re-Fly session whose world stays: the other ships of the mission keep replaying.
    public partial class ParsekScenario
    {
        /// <summary>
        /// Test seam: the world's vessels as (persistentId, launch guid); null answers an
        /// unreadable world. When unset the live world is read.
        /// </summary>
        internal static Func<List<(uint pid, string guid)>> SessionEndWorldForTesting;

        /// <summary>
        /// Latches into replay scope the recordings of the session's tree that were under way at
        /// the rewind point and whose ship the Re-Fly start took out of the world
        /// (<see cref="RewindSpawnScope.ResolveSessionTreeReplays"/>, todo
        /// REFLY-MERGE-LOSES-A-SHIP). Every end of a session after which the player goes on in
        /// the world the session was flown in calls it, before the save that follows: a merge
        /// (live, resumed by the journal finisher, given up after Finalize, or concluded with
        /// nothing to replace), the merge dialog's Discard, a session the load closes, and a
        /// Retry or Esc-menu Discard that ended the session and then could not load. The ends
        /// that load another world (the Esc-menu Discard, Retry, a plain rewind) do not: that
        /// world holds the ships itself. <paramref name="mergedAttempt"/> is the attempt of a
        /// merge, null when the old flight stays. <paramref name="duringLoad"/> reads the loaded
        /// save's vessels instead of the scene's. The latch is part of the save, so it outlives a
        /// restart. Returns how many were latched; never throws.
        /// </summary>
        internal static int KeepSessionTreeReplaying(
            ReFlySessionMarker marker, Recording mergedAttempt, bool duringLoad, string sessionEnd)
        {
            if (marker == null)
                return 0;
            return KeepSessionTreeReplaying(
                marker.TreeId,
                RewindSpawnScope.ResolveSessionLandingUT(marker.RewindPointUT, marker.InvokedUT),
                mergedAttempt, duringLoad, sessionEnd);
        }

        internal static int KeepSessionTreeReplaying(
            string sessionTreeId, double landingUT, Recording mergedAttempt, bool duringLoad, string sessionEnd)
        {
            try
            {
                if (string.IsNullOrEmpty(sessionTreeId) || double.IsNaN(landingUT))
                {
                    ParsekLog.Warn("Rewind", string.Format(CultureInfo.InvariantCulture,
                        "Re-Fly session end ({0}): tree={1} landingUT={2}: unknown, no ship of the mission is kept in " +
                        "replay scope", sessionEnd, sessionTreeId ?? "<none>", landingUT));
                    return 0;
                }
                List<Recording> recordings = RecordingStore.CollectAllCommittedRecordings();
                List<(uint pid, string guid)> world = SessionEndWorldForTesting != null
                    ? SessionEndWorldForTesting()
                    : ReadSessionEndWorld(duringLoad);
                RewindSpawnScope.SessionTreeReplayPlan plan = RewindSpawnScope.ResolveSessionTreeReplays(
                    recordings, sessionTreeId, landingUT,
                    EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys,
                    world, mergedAttempt, PlaybackScopeTracker.IsInReplayScope);
                var ids = new List<string>(plan.Replaying.Count);
                for (int i = 0; i < plan.Replaying.Count; i++)
                    ids.Add(plan.Replaying[i].RecordingId);
                int latched = PlaybackScopeTracker.LatchForRewindMaterialize(ids);
                RewindSpawnScope.LogSessionTreeReplays(
                    plan, sessionTreeId, landingUT, world != null ? world.Count : -1, sessionEnd);
                return latched;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Rewind",
                    $"Re-Fly session end ({sessionEnd}): keeping the mission's ships in replay scope threw " +
                    $"{ex.GetType().Name}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// The world's vessels. In a running scene the live list: the flight state still holds
        /// the ships the strip removed until the next save rebuilds it. During a load, or when
        /// the live list is empty, the flight state. Null when neither can be read.
        /// </summary>
        private static List<(uint pid, string guid)> ReadSessionEndWorld(bool duringLoad)
        {
            if (!duringLoad)
            {
                try
                {
                    List<(uint pid, string guid)> live = ReadLiveVesselIdentitiesCore();
                    if (live != null && live.Count > 0)
                        return live;
                }
                catch (Exception ex)
                {
                    ParsekLog.Verbose("Rewind",
                        $"Re-Fly session end: live vessels unreadable ({ex.GetType().Name}); reading the flight state");
                }
            }
            try
            {
                return ReadFlightStateVesselIdentitiesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("Rewind",
                    $"Re-Fly session end: flight state unreadable ({ex.GetType().Name})");
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<(uint pid, string guid)> ReadLiveVesselIdentitiesCore()
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return null;
            var list = new List<(uint pid, string guid)>(vessels.Count);
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                list.Add((v.persistentId,
                    v.id != Guid.Empty ? v.id.ToString("N", CultureInfo.InvariantCulture) : null));
            }
            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<(uint pid, string guid)> ReadFlightStateVesselIdentitiesCore()
        {
            List<ProtoVessel> protoVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
            return protoVessels != null ? CollectSurvivingVesselIdentities(protoVessels) : null;
        }
    }
}
