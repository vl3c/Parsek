using System;
using System.Collections.Generic;

namespace Parsek
{
    // Which low stretches over a body without air belong to its ground (todo ROUTE-LOW-STATION-READS-AS-GROUND). The
    // scheduler (MissionPeriodicity) and the playback (LoopTurnBackBodies) read the same answer through
    // CollectSurfaceCoupledBodies.
    internal static partial class GhostPlaybackLogic
    {
        // The two halves of a cut share its instant.
        private const double CutInstantToleranceSeconds = 1e-3;

        /// <summary>
        /// True when a stretch recorded in <paramref name="env"/> belongs to the ground under it. Approach only names a
        /// height over a body without air, where an orbit is an orbit: it is a part of the ground only on the way up
        /// from it or down to it (<paramref name="fromOrToGround"/>, <see cref="ReadGroundEnds"/>). One recording that
        /// meets the ground couples the body for its whole mission. Pure.
        /// </summary>
        internal static bool MeetsTheGround(SegmentEnvironment env, bool fromOrToGround)
            => env == SegmentEnvironment.Approach ? fromOrToGround : IsSurfaceCoupledEnvironment(env);

        /// <summary>
        /// The low stretches <paramref name="traj"/> rises from the ground in (its sections before
        /// <paramref name="risesTo"/>) and comes down in (from <paramref name="fallsFrom"/> on). A flight that leaves
        /// high ground on a body without air has no section on the surface, only how it began; a piece of a cut flight
        /// has not even that, and the piece before or after it in <paramref name="among"/> tells. Pure.
        /// </summary>
        private static void ReadGroundEnds(
            IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> among, out int risesTo, out int fallsFrom)
        {
            List<TrackSection> sections = traj.TrackSections;
            int count = sections.Count;
            risesTo = 0;
            while (risesTo < count && sections[risesTo].environment == SegmentEnvironment.Approach)
                risesTo++;
            if (risesTo > 0 && !BeganBelowOrbit(traj.StartSituation)
                && !(string.IsNullOrEmpty(traj.StartSituation) && IsCutFromTheGround(traj, among, atStart: true)))
                risesTo = 0;

            fallsFrom = EndsFalling(traj.TerminalStateValue) ? 0 : count;
            if (count > 0 && !traj.TerminalStateValue.HasValue
                && sections[count - 1].environment == SegmentEnvironment.Approach
                && IsCutFromTheGround(traj, among, atStart: false))
                fallsFrom = count - 1;
        }

        /// <summary>A recording that was coming down when it ended, or came down. Pure.</summary>
        private static bool EndsFalling(TerminalState? terminal)
            => terminal == TerminalState.SubOrbital || terminal == TerminalState.Landed
                || terminal == TerminalState.Splashed || terminal == TerminalState.Destroyed;

        // The situations of LiveVesselSnapshot.HumanizeSituation that are not an orbit.
        private static bool BeganBelowOrbit(string startSituation)
            => startSituation == "Prelaunch" || startSituation == "Landed" || startSituation == "Splashed"
                || startSituation == "Flying" || startSituation == "Sub-orbital";

        // True when the piece of the same ship that ends where traj starts (atStart), or starts where it ends, has the
        // ship on the surface at the cut.
        private static bool IsCutFromTheGround(
            IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> among, bool atStart)
        {
            if (among == null || string.IsNullOrEmpty(traj.RecordedVesselGuid))
                return false;
            double cutUT = atStart ? traj.StartUT : traj.EndUT;
            for (int i = 0; i < among.Count; i++)
            {
                IPlaybackTrajectory other = UnwrapForTurnBack(among[i]);
                if (other?.TrackSections == null || other.TrackSections.Count == 0 || ReferenceEquals(other, traj)
                    || !string.Equals(other.RecordedVesselGuid, traj.RecordedVesselGuid, StringComparison.OrdinalIgnoreCase)
                    || !(Math.Abs((atStart ? other.EndUT : other.StartUT) - cutUT) <= CutInstantToleranceSeconds))
                    continue;
                SegmentEnvironment env = other.TrackSections[atStart ? other.TrackSections.Count - 1 : 0].environment;
                if (env == SegmentEnvironment.SurfaceMobile || env == SegmentEnvironment.SurfaceStationary)
                    return true;
            }
            return false;
        }
    }
}
