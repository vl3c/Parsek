using System;
using System.Collections.Generic;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>
    /// The player-state half of the restore from the loaded save's own route copy: whether the
    /// route runs (status, pre-missing baseline, the Send and pause-after-run arms) and which
    /// vessels its endpoints name. Called per kept route by <see cref="RestoreLoopPositionFromSave"/>
    /// on every exit that goes back in time.
    ///
    /// <para>The kept pause / resume rows alone cannot answer either question: a route is created
    /// Paused without a row, a kept resume with no kept pause before it is not trusted
    /// (<see cref="RouteRewindClassifier.DeriveTimelineStatus"/>), and an endpoint takeover writes
    /// no identity to undo. The save's copy holds all of it, so it wins and the row derivation
    /// stands only for a route the save does not hold.</para>
    /// </summary>
    internal static partial class RouteLoadReconcile
    {
        /// <summary>Transition reason of a status taken back from the loaded save's route copy.</summary>
        internal const string StatusFromSaveReason = "back-to-save";

        /// <summary>Transition reason of a status set by a kept pause / resume row newer than the save.</summary>
        internal const string StatusFromNewerRowReason = "back-to-save-newer-row";

        /// <summary>
        /// Per route, the latest pause / resume the PLAYER PRESSED that is newer than the loaded save: kept
        /// at the cutoff, stamped after the save's own clock (<paramref name="saveClockUT"/>, before
        /// any floor raise) and not held by the save's own <c>ROUTE_EVENT_LOG</c>
        /// (<paramref name="savedEvents"/>; null counts every such row as not held). A row the save
        /// holds is already in the status the save's copy carries, whatever its UT. Every other
        /// pause / resume row is the result of something the loaded world does not hold (an armed
        /// run that ended in a pause, a source that went missing, an endpoint found by a re-scan)
        /// and is skipped (<see cref="IsPlayerPressRow"/>). Empty when the cutoff is not above the
        /// save clock. Pure.
        /// </summary>
        internal static Dictionary<string, RouteEvent> SelectPlayerStateRowsNewerThanTheSave(
            IReadOnlyList<RouteEvent> keptEvents, double saveClockUT, double cutoffUT,
            IReadOnlyList<RouteEvent> savedEvents)
        {
            var newest = new Dictionary<string, RouteEvent>(StringComparer.Ordinal);
            List<RouteEvent> unheld = RouteEventRetire.SelectUnheldWindowRows(
                keptEvents, saveClockUT, cutoffUT, savedEvents);
            for (int i = 0; i < unheld.Count; i++)
            {
                RouteEvent e = unheld[i];
                if (e.Type != RouteEventType.RoutePaused && e.Type != RouteEventType.RouteResumed)
                    continue;
                if (!IsPlayerPressRow(e))
                    continue;
                if (newest.TryGetValue(e.RouteId, out RouteEvent best)
                    && (e.UT < best.UT || (e.UT == best.UT && e.Sequence < best.Sequence)))
                    continue;
                newest[e.RouteId] = e;
            }
            return newest;
        }

        /// <summary>
        /// True for a pause / resume row written by the player's own Pause or Activate press. A
        /// row with no reason counts as a press, as in the row derivation. A pause armed for the
        /// end of a run writes no row at its press, so its later "...-then-paused" row is not one.
        /// </summary>
        private static bool IsPlayerPressRow(RouteEvent e)
        {
            string reason = e.RouteEndpointReason;
            return string.IsNullOrEmpty(reason)
                || string.Equals(reason, RouteOrchestrator.PlayerPauseReason, StringComparison.Ordinal)
                || string.Equals(reason, RouteOrchestrator.PlayerActivateReason, StringComparison.Ordinal);
        }

        /// <summary>
        /// Gives <paramref name="kept"/> the status, pre-missing baseline and one-shot arms of
        /// <paramref name="saved"/>, or those of <paramref name="newerRow"/> when a pause / resume
        /// newer than the save was kept. Appends each change to <paramref name="changes"/>.
        ///
        /// <para>The arms come back with the status, as on a cold load: an armed Send is stored as
        /// a running status plus the arms, so the status alone would turn one ordered run into a
        /// route that never stops. A pause or resume press clears both arms.</para>
        ///
        /// <para>Source problems describe the recordings, which a load back in time keeps in
        /// memory, so they stay with the live route (<see cref="RouteStore.RevalidateSources"/>
        /// owns them): a live source-problem status is kept and the save's answer becomes the
        /// baseline it recovers to, and a source problem only the save has gives the baseline it
        /// would have recovered to. A lost endpoint describes the world, which IS the save's, so
        /// it comes back like any other status.</para>
        ///
        /// <para>The self-timer's in-flight stamps come back with the status when
        /// <paramref name="clockMatches"/>, so a run in transit at the save still arrives; on
        /// another clock definition such a route is running with no run in transit.</para>
        /// </summary>
        internal static void RestorePlayerStateFromSave(
            Route kept, Route saved, RouteEvent newerRow, bool clockMatches, StringBuilder changes)
        {
            RouteStatus status;
            RouteStatus preMissing = RouteStatus.Active;
            bool pauseAfterRun = false;
            bool sendOnce = false;
            if (newerRow != null)
            {
                status = newerRow.Type == RouteEventType.RoutePaused ? RouteStatus.Paused : RouteStatus.Active;
            }
            else
            {
                status = saved.Status;
                preMissing = saved.PreMissingStatus;
                pauseAfterRun = saved.PauseAfterCurrentCycle;
                sendOnce = saved.SendOnceArmed;
                if (RouteStore.IsSourceProblemStatus(status))
                {
                    status = RouteStore.IsSourceProblemStatus(preMissing) ? RouteStatus.Active : preMissing;
                    preMissing = RouteStatus.Active;
                }
                if (clockMatches)
                {
                    kept.CurrentCycleStartUT = saved.CurrentCycleStartUT;
                    kept.CurrentSegmentIndex = saved.CurrentSegmentIndex;
                    kept.PendingDeliveryUT = saved.PendingDeliveryUT;
                    kept.PendingStopIndex = saved.PendingStopIndex;
                }
                else if (status == RouteStatus.InTransit)
                {
                    status = RouteStatus.Active;
                    kept.PendingDeliveryUT = null;
                    kept.PendingStopIndex = -1;
                }
            }

            if (RouteStore.IsSourceProblemStatus(kept.Status))
            {
                preMissing = status;
                status = kept.Status;
            }

            if (kept.Status != status)
            {
                AppendChange(changes, "status", kept.Status.ToString(), status.ToString());
                kept.TransitionTo(status, newerRow != null ? StatusFromNewerRowReason : StatusFromSaveReason);
            }
            if (kept.PreMissingStatus != preMissing)
            {
                AppendChange(changes, "preMissingStatus", kept.PreMissingStatus.ToString(), preMissing.ToString());
                kept.PreMissingStatus = preMissing;
            }
            if (kept.SendOnceArmed != sendOnce)
            {
                AppendChange(changes, "sendOnceArmed", kept.SendOnceArmed ? "1" : "0", sendOnce ? "1" : "0");
                kept.SendOnceArmed = sendOnce;
            }
            if (kept.PauseAfterCurrentCycle != pauseAfterRun)
            {
                AppendChange(changes, "pauseAfterRun", kept.PauseAfterCurrentCycle ? "1" : "0", pauseAfterRun ? "1" : "0");
                kept.PauseAfterCurrentCycle = pauseAfterRun;
            }
        }

        /// <summary>
        /// Gives <paramref name="kept"/>'s origin and stops the vessel identity
        /// (<see cref="RouteEndpoint.VesselPersistentId"/>, <see cref="RouteEndpoint.RootPartUId"/>,
        /// <see cref="RouteEndpoint.LaunchGuid"/>) the save's copy names, undoing an endpoint
        /// takeover (<see cref="RouteEndpointTransfer"/>) made after the save: the recorded vessel
        /// is back in the loaded world. An endpoint is touched only while it is the same recorded
        /// place, which a takeover never moves; the stops only when their count and recorded dock
        /// UTs match too, so a route trimmed after the save keeps its own endpoints. Adopted parts
        /// are not touched: an adoption survives going back by design
        /// (<see cref="RouteEndpointPartAdoption"/>). Appends each change to
        /// <paramref name="changes"/>.
        /// </summary>
        internal static void RestoreEndpointIdentitiesFromSave(Route kept, Route saved, StringBuilder changes)
        {
            if (kept.IsKscOrigin == saved.IsKscOrigin)
                RestoreEndpointIdentity(ref kept.Origin, saved.Origin, "origin", changes);

            if (!StopsMatch(kept, saved))
                return;
            int stops = kept.Stops?.Count ?? 0;
            for (int i = 0; i < stops; i++)
            {
                if (kept.Stops[i] != null)
                    RestoreEndpointIdentity(
                        ref kept.Stops[i].Endpoint, saved.Stops[i].Endpoint, "stop" + i.ToString(IC), changes);
            }
        }

        private static void RestoreEndpointIdentity(
            ref RouteEndpoint live, RouteEndpoint saved, string label, StringBuilder changes)
        {
            bool samePlace = string.Equals(live.BodyName, saved.BodyName, StringComparison.Ordinal)
                && live.Latitude.Equals(saved.Latitude)
                && live.Longitude.Equals(saved.Longitude)
                && live.Altitude.Equals(saved.Altitude)
                && live.IsSurface == saved.IsSurface;
            if (!samePlace || RouteEndpointTransfer.SameEndpoint(live, saved))
                return;
            AppendChange(changes, label + "Vessel", DescribeIdentity(live), DescribeIdentity(saved));
            live.VesselPersistentId = saved.VesselPersistentId;
            live.RootPartUId = saved.RootPartUId;
            live.LaunchGuid = saved.LaunchGuid;
        }

        private static string DescribeIdentity(RouteEndpoint e)
        {
            return "pid:" + e.VesselPersistentId.ToString(IC)
                + "/root:" + e.RootPartUId.ToString(IC)
                + "/guid:" + (string.IsNullOrEmpty(e.LaunchGuid) ? "none" : e.LaunchGuid);
        }

        private static void AppendChange(StringBuilder changes, string field, string from, string to)
        {
            changes.Append(' ').Append(field).Append('=').Append(from).Append("->").Append(to);
        }
    }
}
