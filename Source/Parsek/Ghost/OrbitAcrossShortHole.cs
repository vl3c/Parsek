using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A recording can leave a moment out where it goes over from samples to a recorded orbit or back: the
    /// recorder closes the one with its last physics frame and opens the other a few frames later. No section
    /// and no orbit holds that moment, and the flat points would hold the ship on its last sample over it, then
    /// let it jump by what it flew meanwhile (307 m in 0.18 s). The orbit beside the hole is flown on across it.
    /// A hole of more than <see cref="DebrisRelativePlaybackPolicy.SectionSeamMaxGapSeconds"/> is missing coverage
    /// and none of this rule's, and the orbit of a ship on the ground is a path through it. Pure.
    /// <para>A launch can wait where the orbit ends, and flies on after it over other ground than the orbit was drawn over.
    /// The moment after the wait belongs to what follows: <see cref="LoopTurnBack.ConicTurn"/> turns the orbit there by the
    /// drawn time, <see cref="OnTheMap"/> hands the map the piece flown then, and a way down that begins beside the recorded
    /// place is flown on from there (<see cref="LeftOnOf"/>).</para>
    /// <para>A recording that holds nothing for its first moments and then a coast is flown on that coast from its start
    /// (<see cref="PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT"/>), longer than a short hole.</para>
    /// </summary>
    internal static class OrbitAcrossShortHole
    {
        /// <summary>The recorded orbit that carries <paramref name="traj"/> over the short hole at
        /// <paramref name="ut"/>, its span stretched over the hole, its index in the
        /// list it is from, and the section that holds it.</summary>
        internal static bool TryFind(IPlaybackTrajectory traj, double ut, out OrbitSegment orbit, out int orbitIndex, out int orbitSection)
            => TryFind(traj?.TrackSections, traj?.OrbitSegments, ut, out orbit, out orbitIndex, out orbitSection, LeftOnOf(traj),
                PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT(traj));

        /// <summary>The orbits the ship begins its ways down on where those are not the recorded ones
        /// (<see cref="IAimedLaunch.OrbitLeftOn"/>): what <paramref name="traj"/> was made with; null for every other one.</summary>
        internal static List<OrbitSegment> LeftOnOf(IPlaybackTrajectory traj)
            => traj is Reaim.ReaimedPieceTrajectory piece ? piece.LeftOn : (traj as Recording)?.ViewLeftOn;

        /// <summary><paramref name="orbit"/>, the answer at <paramref name="ut"/>, as the map asks for it: an orbit there turns
        /// by the time it begins at (<see cref="LoopTurnBack.For(in OrbitSegment)"/>), so past the end of the recorded one it
        /// begins at that end. Only a place is read from it; the line of the orbit keeps its own span.</summary>
        internal static OrbitSegment OnTheMap(OrbitSegment orbit, List<TrackSection> sections, int orbitSection, double ut)
        {
            // A launch that waits at that very end is on the orbit it came on, and its clock says the end to the last bit or two.
            if (ut > sections[orbitSection].endUT + DebrisRelativeCoveragePrimitives.UtEpsilon)
                orbit.startUT = sections[orbitSection].endUT;
            return orbit;
        }

        /// <summary>The same over the recorded <paramref name="sections"/> with the <paramref name="orbits"/> the ship is
        /// drawn on: a launch that is turned or aimed again has its own, and the recorded one beside the hole can be a
        /// thousand km from them. <paramref name="leftOn"/>: <see cref="LeftOnOf"/> of that launch. <paramref name="leadInStartUT"/>: where the recording
        /// starts when that is before its first orbit, else NaN.</summary>
        internal static bool TryFind(List<TrackSection> sections, List<OrbitSegment> orbits, double ut,
            out OrbitSegment orbit, out int orbitIndex, out int orbitSection, List<OrbitSegment> leftOn = null,
            double leadInStartUT = double.NaN)
        {
            orbit = default(OrbitSegment);
            orbitIndex = orbitSection = -1;
            if (sections == null || orbits == null || orbits.Count == 0 || TrajectoryMath.FindTrackSectionForUT(sections, ut) >= 0)
                return false;
            if (ut >= leadInStartUT && ut < sections[0].startUT)
            {
                int first = TrajectoryMath.FindOrbitSegmentIndex(orbits, sections[0].startUT);
                if (first < 0 || !TrajectoryMath.HasUsableOrbitSegmentElements(orbits[first]))
                    return false;
                orbit = orbits[first];
                orbit.startUT = leadInStartUT;
                orbitIndex = first;
                orbitSection = 0;
                return true;
            }
            for (int i = 0; i + 1 < sections.Count; i++)
            {
                double from = sections[i].endUT, to = sections[i + 1].startUT;
                if (!(ut >= from && ut < to)
                    || to - from > DebrisRelativePlaybackPolicy.SectionSeamMaxGapSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon)
                    continue;
                bool leaves = sections[i].referenceFrame == ReferenceFrame.OrbitalCheckpoint;
                if (!leaves && sections[i + 1].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                    || IsOnSurface(sections[i]) || IsOnSurface(sections[i + 1]))
                    return false;

                int beside = leaves ? LastEndingAt(orbits, from) : TrajectoryMath.FindOrbitSegmentIndex(orbits, to);
                int here = TrajectoryMath.FindOrbitSegmentIndex(orbits, ut);
                if (beside < 0 || here >= 0 && here != beside || !TrajectoryMath.HasUsableOrbitSegmentElements(orbits[beside]))
                    return false;
                orbit = orbits[beside];
                orbitIndex = beside;
                orbitSection = leaves ? i : i + 1;
                if (leaves)
                {
                    orbit = AsLeft(orbit, leftOn);
                    orbit.endUT = to;
                }
                else
                    orbit.startUT = from;
                return true;
            }
            return false;
        }

        // A wait may stand a hair before the end of its orbit (LandingWait.HoldBeforeEndSeconds).
        private const double SameInstantSeconds = 1e-3;

        // The span and the attitude are the recorded orbit's.
        private static OrbitSegment AsLeft(OrbitSegment recorded, List<OrbitSegment> leftOn)
        {
            for (int i = 0; i < (leftOn?.Count ?? 0); i++)
            {
                OrbitSegment left = leftOn[i];
                if (System.Math.Abs(left.startUT - recorded.endUT) > SameInstantSeconds)
                    continue;
                left.startUT = recorded.startUT;
                left.endUT = recorded.endUT;
                left.isPredicted = recorded.isPredicted;
                left.orbitalFrameRotation = recorded.orbitalFrameRotation;
                left.angularVelocity = recorded.angularVelocity;
                return left;
            }
            return recorded;
        }

        /// <summary>Says that <paramref name="recordingId"/> is drawn over a hole, for one of the views (the log's subsystem):
        /// the answer of <see cref="TryFind(List{TrackSection}, List{OrbitSegment}, double, out OrbitSegment, out int, out int, List{OrbitSegment}, double)"/>.
        /// A method of its own: a line put together later allocates where its method starts, for every ghost in every frame.</summary>
        internal static void LogDrawn(
            string subsystem, string recordingId, List<TrackSection> sections, int orbitSection, OrbitSegment orbit, double ut)
            => ParsekLog.VerboseRateLimited(subsystem, "across-short-hole|" + recordingId + "|" + orbitSection + (ut >= sections[orbitSection].endUT ? "|before" : "|after"), () =>
            {
                CultureInfo ic = CultureInfo.InvariantCulture;
                bool leaves = ut >= sections[orbitSection].endUT;
                double from = leaves ? sections[orbitSection].endUT : orbitSection > 0 ? sections[orbitSection - 1].endUT : orbit.startUT;
                double to = sections[leaves ? orbitSection + 1 : orbitSection].startUT;
                return "Short hole flown along the orbit beside it: rec=" + recordingId
                    + " hole=" + from.ToString("F2", ic) + ".." + to.ToString("F2", ic)
                    + " orbit=" + (leaves ? "before" : "after") + " body=" + orbit.bodyName
                    + " sma=" + orbit.semiMajorAxis.ToString("F0", ic) + " ecc=" + orbit.eccentricity.ToString("F4", ic)
                    + " ut=" + ut.ToString("F2", ic);
            });

        private static int LastEndingAt(List<OrbitSegment> orbits, double ut)
        {
            for (int i = orbits.Count - 1; i >= 0; i--)
                if (System.Math.Abs(orbits[i].endUT - ut) <= DebrisRelativeCoveragePrimitives.UtEpsilon)
                    return i;
            return -1;
        }

        private static bool IsOnSurface(TrackSection section)
            => section.environment == SegmentEnvironment.SurfaceMobile
                || section.environment == SegmentEnvironment.SurfaceStationary;
    }
}
