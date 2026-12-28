using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// The other ships of the re-flown mission that must go on replaying when a Re-Fly
        /// session ends in the world it was flown in (<see cref="ResolveSessionTreeReplays"/>),
        /// and why the rest were left alone.
        /// </summary>
        internal sealed class SessionTreeReplayPlan
        {
            internal readonly List<Recording> Replaying = new List<Recording>();
            internal int Examined;
            internal int AlreadyInScope;
            internal int NotUnderWay;
            internal int Inactive;
            internal int OwnShip;
            internal int InWorld;
        }

        /// <summary>
        /// Pure: the recordings of the session's tree that need the replay-scope latch when the
        /// session ends and its world stays. The Re-Fly start took every ship of the separation
        /// out of the world and left the tree to the session, whose exemption
        /// (<see cref="GhostPlaybackLogic.IsInReFlySessionTree"/>) let them replay; the
        /// exemption dies with the session. A recording that starts at or after
        /// <paramref name="landingUT"/> latched itself when the clock stood before it; one under
        /// way at the landing never does, so without this its ghost and its end vessel are lost
        /// (todo REFLY-MERGE-LOSES-A-SHIP).
        ///
        /// <para>Left alone: a superseded or retired recording; one that ended by the landing;
        /// one whose vessel is in <paramref name="worldVessels"/> (null = world unreadable, which
        /// counts as absent: a ship is never given up on a failed read); and, for a merged
        /// attempt (<paramref name="mergedAttempt"/>, else null), the re-flown ship's own old
        /// pieces, which the new flight replaces.</para>
        /// </summary>
        internal static SessionTreeReplayPlan ResolveSessionTreeReplays(
            IReadOnlyList<Recording> recordings,
            string sessionTreeId,
            double landingUT,
            ICollection<string> timelineInactiveIds,
            IReadOnlyList<(uint pid, string guid)> worldVessels,
            Recording mergedAttempt,
            Func<string, bool> isInReplayScope)
        {
            var plan = new SessionTreeReplayPlan();
            if (recordings == null || string.IsNullOrEmpty(sessionTreeId)
                || double.IsNaN(landingUT) || double.IsInfinity(landingUT) || landingUT <= 0.0)
                return plan;

            var world = new RewindSaveInventory();
            for (int i = 0; worldVessels != null && i < worldVessels.Count; i++)
                world.Vessels.Add(worldVessels[i]);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                    || !string.Equals(rec.TreeId, sessionTreeId, StringComparison.Ordinal)
                    || !seen.Add(rec.RecordingId))
                    continue;
                plan.Examined++;
                if (isInReplayScope != null && isInReplayScope(rec.RecordingId))
                    plan.AlreadyInScope++;
                else if (rec.EndUT <= landingUT
                    || PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec) > landingUT)
                    plan.NotUnderWay++;
                else if (IsInSet(timelineInactiveIds, rec.RecordingId))
                    plan.Inactive++;
                else if (mergedAttempt != null
                    && (string.Equals(rec.RecordingId, mergedAttempt.RecordingId, StringComparison.Ordinal)
                        || VesselLaunchIdentity.RecordingsShareLaunch(rec, mergedAttempt)))
                    plan.OwnShip++;
                else if (SaveHoldsVesselOf(world, rec))
                    plan.InWorld++;
                else
                    plan.Replaying.Add(rec);
            }
            return plan;
        }

        /// <summary>
        /// Pure: the UT a session's world was wound back to: the rewind point's, or the
        /// invocation's for a marker without one. NaN when neither is usable.
        /// </summary>
        internal static double ResolveSessionLandingUT(double rewindPointUT, double invokedUT)
        {
            if (!double.IsNaN(rewindPointUT) && !double.IsInfinity(rewindPointUT) && rewindPointUT > 0.0)
                return rewindPointUT;
            return !double.IsNaN(invokedUT) && !double.IsInfinity(invokedUT) && invokedUT > 0.0
                ? invokedUT : double.NaN;
        }

        /// <summary>One line for each ship kept, one summary.</summary>
        internal static void LogSessionTreeReplays(
            SessionTreeReplayPlan plan, string sessionTreeId, double landingUT, int worldVesselCount,
            string sessionEnd)
        {
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < plan.Replaying.Count; i++)
            {
                Recording rec = plan.Replaying[i];
                ParsekLog.Info("Rewind", string.Format(ic,
                    "Re-Fly session end ({0}): '{1}' (id={2}) startUT={3:F1} endUT={4:F1} was under way at " +
                    "landingUT={5:F1} and is not in the world; it stays in replay scope",
                    sessionEnd, rec.VesselName ?? "<unnamed>", rec.RecordingId, rec.StartUT, rec.EndUT, landingUT));
            }
            ParsekLog.Info("Rewind", string.Format(ic,
                "Re-Fly session end ({0}): tree={1} landingUT={2:F1} examined={3} latched={4} alreadyInScope={5} " +
                "notUnderWay={6} inactive={7} ownShip={8} inWorld={9} worldVessels={10}",
                sessionEnd, sessionTreeId, landingUT, plan.Examined, plan.Replaying.Count, plan.AlreadyInScope,
                plan.NotUnderWay, plan.Inactive, plan.OwnShip, plan.InWorld,
                worldVesselCount < 0 ? "unreadable" : worldVesselCount.ToString(ic)));
        }
    }
}
