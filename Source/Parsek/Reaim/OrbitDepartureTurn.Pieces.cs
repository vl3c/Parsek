using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launch pieces of a unit whose departures turn (plan
    /// docs/dev/plans/plan-reaim-departure-restitch.md, step P4): the launch-side twin of the later
    /// pieces and of the landing riders. The transfer member's window turns only its own orbits; every
    /// other recording with orbits about the launch planet (the ship's ascent and parking rows, a
    /// stage dropped on the way up, a probe left in orbit) turns with it through the same per-window
    /// substitution (<see cref="LaterPieceSet"/>, <see cref="ReaimedPieceTrajectory"/>). Stages take the
    /// node turn too, not the landing riders' planet turn: a stage left in orbit is still drawn after
    /// the ship's exit, where the clock repays the early launch and a turn by the clock would jump back.
    /// </summary>
    internal static partial class OrbitDepartureTurn
    {
        /// <summary>The bodies whose recorded orbits a turned window's launch side turns: the launch
        /// planet and, on a flight that starts at one of its moons, that moon.</summary>
        internal struct LaunchTurnBodies
        {
            public string Planet;
            public string Moon;

            internal bool Covers(string bodyName)
                => !string.IsNullOrEmpty(bodyName)
                    && (string.Equals(bodyName, Planet, StringComparison.Ordinal)
                        || string.Equals(bodyName, Moon, StringComparison.Ordinal));
        }

        /// <summary>The mission never touches the launch planet's ground or air (a selection that
        /// starts in orbit), so the loop draws its burn points where they were in space instead of
        /// over the turned ground, psiD off the turned orbits.</summary>
        internal const string ReasonLaunchOrbitOnly = "launch-orbit-only";

        /// <summary>
        /// Every member that has no window of its own (<paramref name="hasOwnWindow"/>: a Sun leg, so
        /// its window turns it) and every dropped stage holding an orbit about the launch planet the
        /// playback does not already turn (<see cref="HoldsLaunchConic"/>), in committed order. Run on
        /// an eligible unit only: eligibility has already refused whatever cannot turn. A recording
        /// <paramref name="turnedAtTarget"/> names turns with the arrival as well, which one piece
        /// cannot: the set comes back declined, naming it. Pure.
        /// </summary>
        internal static LaterPieceSet IdentifyLaunchPieces(
            in EligibilityInputs i, IReadOnlyList<Recording> committed, Func<Recording, bool> hasOwnWindow,
            Func<string, bool> turnedAtTarget)
        {
            var candidates = new HashSet<Recording>();
            string planet = i.LaunchBody, moon = i.LaunchMoon;
            double from = i.SpanStartUT;
            foreach (IReadOnlyList<Recording> list in new[] { i.Members, i.LoopRiders })
                for (int k = 0; list != null && k < list.Count; k++)
                    if (list[k] != null && !ReferenceEquals(list[k], i.TransferMember)
                        && (HoldsLaunchConic(list[k], planet, from)
                            || (!string.IsNullOrEmpty(moon) && HoldsLaunchConic(list[k], moon, from)))
                        && !hasOwnWindow(list[k]))
                        candidates.Add(list[k]);
            var ids = new List<string>();
            var indices = new List<int>();
            var recordings = new List<Recording>();
            for (int c = 0; committed != null && c < committed.Count; c++)
            {
                if (committed[c] == null || !candidates.Contains(committed[c]))
                    continue;
                ids.Add(committed[c].RecordingId);
                indices.Add(c);
                recordings.Add(committed[c]);
            }
            if (ids.Count == 0)
                return LaterPieceSet.None;
            string both = turnedAtTarget != null ? ids.Find(id => turnedAtTarget(id)) : null;
            if (both != null)
                return new LaterPieceSet(LaterPieceUse.Launch, indices.ToArray(), null, null, null, null, null,
                    ReasonPieceNotTurnable, both, i.LaunchDaySeconds, false, null);
            return new LaterPieceSet(LaterPieceUse.Launch, indices.ToArray(), ids.ToArray(), indices.ToArray(),
                ids.ToArray(), indices.ToArray(), recordings.ToArray(), null, null, i.LaunchDaySeconds,
                IsSwitchOn, IsSwitchOn ? new ulong[ids.Count] : null);
        }

        /// <summary>
        /// True when <paramref name="r"/> holds an orbit about <paramref name="launchBody"/> ending
        /// after <paramref name="fromUT"/> that needs the turn: an orbit segment other than one of a
        /// predicted path ending on the ground, or a section checkpoint. The playback already turns
        /// that path with the planet by the replay offset (owner ruling R4b), which holds the early
        /// launch, so turning its node as well would turn it twice. Pure.
        /// </summary>
        internal static bool HoldsLaunchConic(Recording r, string launchBody, double fromUT)
        {
            if (r == null)
                return false;
            string tailBody = OrbitArrivalTurn.GroundTailBody(r.TerminalStateValue, r.OrbitSegments);
            for (int s = 0; r.OrbitSegments != null && s < r.OrbitSegments.Count; s++)
            {
                OrbitSegment seg = r.OrbitSegments[s];
                if (seg.endUT > fromUT && string.Equals(seg.bodyName, launchBody, StringComparison.Ordinal)
                    && (tailBody == null || !OrbitArrivalTurn.IsGroundTailSegment(seg, tailBody)))
                    return true;
            }
            for (int t = 0; r.TrackSections != null && t < r.TrackSections.Count; t++)
            {
                List<OrbitSegment> checkpoints = r.TrackSections[t].checkpoints;
                for (int c = 0; checkpoints != null && c < checkpoints.Count; c++)
                    if (checkpoints[c].endUT > fromUT
                        && string.Equals(checkpoints[c].bodyName, launchBody, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }
    }
}
