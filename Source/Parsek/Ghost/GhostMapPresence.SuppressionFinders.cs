using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// Pure: is every map / Tracking-Station render surface of this recording hidden by
        /// the player's per-recording playback tick box (Recordings tab, column 0)?
        ///
        /// <para>GUI-P1 (operator ruling 2026-09-14): unticked means "no ghost appears
        /// ANYWHERE" - the flight-scene ghost (already honoured by
        /// <c>GhostPlaybackEngine</c> / <c>ParsekKSC.ShouldShowInKSC</c>), the map icon, the
        /// orbit line, the Tracking Station row, the non-proto atmospheric marker and the
        /// trajectory polyline. Before this gate existed, `GhostMapPresence*` and
        /// `ParsekTrackingStation` never read the flag, so an unticked recording kept three
        /// of its four surfaces.</para>
        ///
        /// <para>This is a VISIBILITY predicate only. The recording's career effect is
        /// deliberately untouched: the Space Center terminal-vessel spawn still fires for a
        /// hidden recording (Bug #433, <c>ParsekKSC.cs</c>'s visibility-only reject) and
        /// <c>GhostPlaybackLogic.ShouldFireHiddenPastEndCompletion</c> still completes it. Do
        /// NOT fold this predicate into the <c>suppressedIds</c> set that
        /// <see cref="FindTrackingStationSuppressedRecordingIds(IReadOnlyList{Recording},double)"/>
        /// builds: that set also gates the Tracking Station spawn handoff, so folding it in
        /// would silently suppress the career effect.</para>
        /// </summary>
        internal static bool IsMapPresenceHiddenByPlaybackToggle(IPlaybackTrajectory traj)
        {
            return traj != null && !traj.PlaybackEnabled;
        }

        /// <summary>
        /// One log line per (surface, recording) whenever the playback-toggle suppression
        /// STARTS applying, not once per frame: every producer below runs on a per-frame or
        /// per-lifecycle-tick poll. Restoration is witnessed by the producer's own existing
        /// create lines (<c>create-dispatch</c> / "Deferred ghost creation for #N"), which
        /// reappear on the very next tick after the box is re-ticked.
        /// </summary>
        internal static void LogMapPresencePlaybackSuppressedOnChange(
            string surface, string recordingId, string vesselName)
        {
            ParsekLog.VerboseOnChange(
                Tag,
                "map-presence-playback-disabled-" + (surface ?? "(none)")
                    + "-" + (recordingId ?? "(null)"),
                "hidden",
                "Map presence hidden by the playback tick box: surface=" + (surface ?? "(none)")
                    + " rec=" + (recordingId ?? "(null)")
                    + " vessel=\"" + (vesselName ?? "(null)") + "\""
                    + " reason=" + TrackingStationGhostSkipPlaybackDisabled);
        }

        /// <summary>
        /// Tracking Station visibility suppression is time-aware: a recording is hidden only
        /// after one of its child recordings has actually started by the current UT. This keeps
        /// the current atmospheric continuation visible even when a later future leg already
        /// exists in the committed chain. A kerbal who left a ship is no continuation of it
        /// (<see cref="IsKerbalOutOfParent"/>): the ship stays visible beside him.
        /// </summary>
        internal static HashSet<string> FindTrackingStationSuppressedRecordingIds(
            IReadOnlyList<Recording> recordings, double currentUT)
        {
            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario)
                ? null
                : scenario.RecordingSupersedes;
            var retirements = object.ReferenceEquals(null, scenario)
                ? null
                : scenario.RecordingRewindRetirements;
            return FindTrackingStationSuppressedRecordingIds(recordings, currentUT, supersedes, retirements);
        }

        internal static HashSet<string> FindTrackingStationSuppressedRecordingIds(
            IReadOnlyList<Recording> recordings, double currentUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            return FindTrackingStationSuppressedRecordingIds(
                recordings,
                currentUT,
                supersedes,
                retirements: null);
        }

        internal static HashSet<string> FindTrackingStationSuppressedRecordingIds(
            IReadOnlyList<Recording> recordings, double currentUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            var suppressed = new HashSet<string>();
            if (recordings == null)
                return suppressed;

            for (int i = 0; i < recordings.Count; i++)
            {
                Recording child = recordings[i];
                string parentId = child?.ParentRecordingId;
                if (string.IsNullOrEmpty(parentId))
                    continue;

                if (HasTrackingStationChildStarted(child, currentUT)
                    && !IsKerbalOutOfParent(child, recordings))
                    suppressed.Add(parentId);
            }

            AddSupersedeRelationSuppressedRecordingIds(suppressed, recordings, supersedes);
            AddRewindRetiredSuppressedRecordingIds(suppressed, recordings, retirements);
            return suppressed;
        }

        /// <summary>
        /// Pure: is this child an EVA kerbal whose parent is the ship he left? The EVA branch links
        /// him to the ship's own recording from the same instant (<c>ParsekFlight.SplitBranching</c>),
        /// so both fly on side by side and his start does not end the ship's line or icon (todo
        /// TS-EVA-HIDES-SHIP). A child of a recording of the same kerbal continues him, and hides it.
        /// </summary>
        internal static bool IsKerbalOutOfParent(Recording child, IReadOnlyList<Recording> recordings)
        {
            if (child == null || string.IsNullOrEmpty(child.EvaCrewName) || recordings == null)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording parent = recordings[i];
                if (parent != null && string.Equals(parent.RecordingId, child.ParentRecordingId, StringComparison.Ordinal))
                    return !string.Equals(parent.EvaCrewName, child.EvaCrewName, StringComparison.Ordinal);
            }
            return false;
        }

        private static void AddSupersedeRelationSuppressedRecordingIds(
            HashSet<string> suppressed,
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (suppressed == null || recordings == null || supersedes == null || supersedes.Count == 0)
                return;

            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (!EffectiveState.IsSupersededByRelation(rec, supersedes))
                    continue;
                suppressed.Add(rec.RecordingId);
            }
        }

        private static void AddRewindRetiredSuppressedRecordingIds(
            HashSet<string> suppressed,
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            if (suppressed == null || recordings == null || retirements == null || retirements.Count == 0)
                return;

            // Cascade overload: parent-anchored debris of a retired recording
            // inherits the retirement so the orphan debris ghost does not
            // render at the tracking station alongside the restored parent's
            // own debris.
            var retiredIds = EffectiveState.ComputeRewindRetiredRecordingIds(recordings, retirements);
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                if (!retiredIds.Contains(rec.RecordingId))
                    continue;
                suppressed.Add(rec.RecordingId);
            }
        }

        /// <summary>
        /// The whole map suppression set at <paramref name="currentUT"/>: the Tracking Station
        /// finder (a parent whose continuation started, superseded and rewind-retired recordings) plus
        /// the recordings the active Re-Fly session suppresses. The Tracking Station lifecycle
        /// caches it; the flight scene's polyline walk computes its own from the same call.
        /// </summary>
        internal static HashSet<string> ComputeMapSuppressedRecordingIds(
            IReadOnlyList<Recording> committed, double currentUT)
        {
            var suppressed = committed != null && committed.Count > 0
                ? FindTrackingStationSuppressedRecordingIds(committed, currentUT)
                : new HashSet<string>();
            AddActiveSessionSuppressedRecordingIds(suppressed, committed);
            return suppressed;
        }

        /// <summary>
        /// The flight map's suppression set: exactly the recordings the flight engine's playback
        /// flags skip by list membership (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL): superseded and
        /// rewind-retired recordings (<see cref="EffectiveState.ComputeTimelineInactiveRecordingIds"/>,
        /// the engine's own call) and, while a Re-Fly session is active, its suppressed recordings
        /// except the origin's companion debris the engine still renders. It never holds a parent
        /// whose child started: that hide is the Tracking Station's alone (in flight the parent's
        /// ghost replays past its children). The per-recording
        /// ghost gates (historical, external vessel, predicted tail) are the walk's own decision.
        /// </summary>
        internal static HashSet<string> ComputeFlightMapSuppressedRecordingIds(
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements,
            ReFlySessionMarker activeReFlyMarker,
            Func<int, bool> isSessionSuppressedIndex)
        {
            var suppressed = new HashSet<string>();
            if (committed == null || committed.Count == 0)
                return suppressed;
            var inactive = EffectiveState.ComputeTimelineInactiveRecordingIds(
                committed, supersedes, retirements);
            if (inactive != null)
            {
                foreach (var kv in inactive)
                {
                    if (kv.Value == TimelineInactiveReason.SupersededByRelation
                        || kv.Value == TimelineInactiveReason.RewindRetired)
                        suppressed.Add(kv.Key);
                }
            }
            if (activeReFlyMarker == null || isSessionSuppressedIndex == null)
                return suppressed;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || !isSessionSuppressedIndex(i))
                    continue;
                var flags = new TrajectoryPlaybackFlags
                {
                    recordingId = rec.RecordingId,
                    sessionSuppressed = true,
                    sessionSuppressedRenderCarveOutEligible =
                        GhostPlaybackLogic.IsSessionSuppressedRenderCarveOutEligible(rec),
                };
                if (!GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(rec, activeReFlyMarker, flags))
                    suppressed.Add(rec.RecordingId);
            }
            return suppressed;
        }

        /// <summary>
        /// <see cref="ComputeFlightMapSuppressedRecordingIds(IReadOnlyList{Recording}, IReadOnlyList{RecordingSupersedeRelation}, IReadOnlyList{RecordingRewindRetirement}, ReFlySessionMarker, Func{int, bool})"/>
        /// over the scenario's rows and the live Re-Fly session.
        /// </summary>
        internal static HashSet<string> ComputeFlightMapSuppressedRecordingIds(
            IReadOnlyList<Recording> committed)
        {
            var scenario = ParsekScenario.Instance;
            return ComputeFlightMapSuppressedRecordingIds(
                committed,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingRewindRetirements,
                SessionSuppressionState.ActiveMarker,
                IsSuppressedByActiveSession);
        }

        private static void AddActiveSessionSuppressedRecordingIds(
            HashSet<string> suppressed, IReadOnlyList<Recording> recordings)
        {
            if (suppressed == null || recordings == null)
                return;

            for (int i = 0; i < recordings.Count; i++)
            {
                if (!IsSuppressedByActiveSession(i))
                    continue;

                string recordingId = recordings[i]?.RecordingId;
                if (!string.IsNullOrEmpty(recordingId))
                    suppressed.Add(recordingId);
            }
        }
    }
}
