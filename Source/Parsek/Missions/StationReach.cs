using System;
using System.Collections.Generic;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>How far a ship can follow a station that left its recorded orbit, as the meeting point carries it.</summary>
    internal interface IStationReach
    {
        /// <summary>
        /// Whether the ship of <paramref name="meeting"/> still reaches the station on <paramref name="live"/>'s orbit
        /// (<paramref name="orbit"/>), which passes nearest to the meeting point at <paramref name="passUT"/>.
        /// <paramref name="costMetersPerSecond"/>: what it changes of the ship's speed, not a number when no coast does it.
        /// </summary>
        bool Follows(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT, out double costMetersPerSecond);

        /// <summary>How far off its recorded place the ship can follow the station the way it went, as a share of how far
        /// off it is now: 1 and more when it still reaches it. 0 when there is no coast to change.</summary>
        double FarthestShare(in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT);
    }

    /// <summary>
    /// How far the ship of one recorded meeting can follow a station that is not on its recorded orbit any more: as far as
    /// its last coast before the meeting still ends at the station when it changes the ship's speed by at most 100 m/s
    /// (<see cref="SpeedLimits.Aiming"/>), or by a tenth of the station's speed where that is less (owner, 2026-12-29;
    /// docs/dev/route-and-loop-rules.md, "When a station counts as moved"). At a station the flight begins at it is the
    /// first coast after the undock, the other way round. Judged on the recorded flight, not on a launch, so that the
    /// answer does not change from one to the next.
    ///
    /// Carried by the meeting point (<see cref="StationMeetingPoint.Reach"/>) and only worked out for a station that is
    /// farther off than a push may bring it. Same stored element frame. Pure.
    /// </summary>
    internal sealed class StationReach : IStationReach
    {
        /// <summary>The most the coast may change the ship's speed by, as a share of the station's.</summary>
        internal const double MostSpeedShare = 0.1;

        // How finely the farthest place is looked for, as a share of how far the station is off.
        private const int FarthestSteps = 10;
        // Farther than so many times the way to the station of now is not asked for.
        private const double FarthestAsked = 8.0;

        private readonly Recording ship;
        private readonly RecordingTree tree;
        private readonly double fromUT;
        private readonly bool leaves;
        private readonly SpeedLimits limits;
        private List<ShipCoast> coasts;
        private double partsUT = double.NaN, untilUT;

        // The last station that was asked for.
        private OrbitSegment asked;
        private bool hasAsked;
        private Answer answer;

        private struct Answer
        {
            internal double Cost;
            internal double Farthest;
        }

        private StationReach(Recording ship, RecordingTree tree, double fromUT, bool leaves, in SpeedLimits limits)
        {
            this.ship = ship;
            this.tree = tree;
            this.fromUT = fromUT;
            this.leaves = leaves;
            this.limits = limits;
        }

        /// <summary>The reach of the ship that meets the station at <paramref name="candidate"/>, null when no recording of
        /// that ship is known. Reads nothing yet.</summary>
        internal static StationReach Of(
            in StationMeetingCandidate candidate, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            in SpeedLimits limits)
        {
            bool leaves = candidate.Origin == StationMeetingOrigin.OriginUndock;
            Recording ship = leaves ? ShipThatLeaves(candidate, tree) : candidate.OwnerIsStation ? null : candidate.Carrier;
            if (ship?.OrbitSegments == null)
                return null;
            double from = ship.StartUT;
            if (windows != null && committed != null)
                foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> w in windows)
                    if (w.Key >= 0 && w.Key < committed.Count && ReferenceEquals(committed[w.Key], ship))
                        from = Math.Max(from, w.Value.StartUT);
            // A recording that begins beside the station has nothing before it to change either.
            leaves |= !(candidate.UT - from >= StationApproachCoast.ShortestCoastSeconds);
            return new StationReach(ship, tree, from, leaves, limits);
        }

        /// <summary>Two builds of one mission read the same ship over the same stretch: the same answer to every question.</summary>
        public override bool Equals(object obj)
            => obj is StationReach other && ReferenceEquals(ship, other.ship) && ReferenceEquals(tree, other.tree)
                && fromUT.Equals(other.fromUT) && leaves == other.leaves && limits.Aiming == other.limits.Aiming;

        public override int GetHashCode() => (ship?.GetHashCode() ?? 0) ^ fromUT.GetHashCode();

        // The child of the undock that is not the station.
        private static Recording ShipThatLeaves(in StationMeetingCandidate candidate, RecordingTree tree)
        {
            string id = candidate.BranchPointId;
            BranchPoint undock = string.IsNullOrEmpty(id) ? null : tree?.BranchPoints?.Find(b => b != null && b.Id == id);
            Recording ship = null;
            for (int c = 0; undock?.ChildRecordingIds != null && c < undock.ChildRecordingIds.Count; c++)
                if (tree.Recordings.TryGetValue(undock.ChildRecordingIds[c] ?? "", out Recording rec) && rec != null && !rec.IsDebris
                    && !MissionPeriodicity.IsSameAnchorIdentity(
                        candidate.StationPid, candidate.StationGuid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    ship = rec;
            return ship;
        }

        public bool Follows(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT, out double costMetersPerSecond)
        {
            Answer a = Ask(meeting, live, orbit, passUT);
            costMetersPerSecond = a.Cost;
            return !double.IsNaN(a.Cost);
        }

        public double FarthestShare(in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT)
        {
            Ask(meeting, live, orbit, passUT);
            if (double.IsNaN(answer.Farthest))
                answer.Farthest = Farthest(meeting, live, orbit, passUT);
            return answer.Farthest;
        }

        private Answer Ask(in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT)
        {
            OrbitSegment e = live.Elements;
            if (hasAsked && e.semiMajorAxis == asked.semiMajorAxis && e.eccentricity == asked.eccentricity
                && e.inclination == asked.inclination && e.longitudeOfAscendingNode == asked.longitudeOfAscendingNode
                && e.argumentOfPeriapsis == asked.argumentOfPeriapsis && e.meanAnomalyAtEpoch == asked.meanAnomalyAtEpoch && e.epoch == asked.epoch)
                return answer;
            asked = e;
            hasAsked = true;
            answer = new Answer { Cost = Cost(meeting, live, orbit, passUT, 1.0), Farthest = double.NaN };
            return answer;
        }

        private double Farthest(in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT)
        {
            double lo = 0.0, hi = 1.0;
            while (hi <= FarthestAsked && !double.IsNaN(Cost(meeting, live, orbit, passUT, hi)))
            {
                lo = hi;
                hi *= 2.0;
            }
            if (hi > FarthestAsked)
                return lo;
            for (int i = 0; i < FarthestSteps; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (double.IsNaN(Cost(meeting, live, orbit, passUT, mid)))
                    hi = mid;
                else
                    lo = mid;
            }
            return lo;
        }

        // What it costs to meet a station that went `share` of the way from its recorded place and speed to those of now;
        // not a number when it is more than the ship may change.
        private double Cost(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double passUT, double share)
        {
            double mu = live.BodyGravParameter, at = meeting.UT;
            orbit.GetStateAtUT(passUT, out Vector3d place, out Vector3d velocity);
            Vector3d placeThen = meeting.Inertial;
            Vector3d velocityThen = !meeting.HasVelocity ? velocity : meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity;
            if (!TwoBodyOrbit.TryCreate(placeThen, velocityThen, mu, at, out TwoBodyOrbit then) || !(then.Eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreate(
                    placeThen + (place - placeThen) * share, velocityThen + (velocity - velocityThen) * share, mu, at, out TwoBodyOrbit now)
                || !(now.Eccentricity < 1.0))
                return double.NaN;
            double most = Math.Min(limits.Aiming, MostSpeedShare * velocityThen.magnitude);
            double lowest = live.BodyRadius + (live.BodyHasAtmosphere ? live.BodyAtmosphereDepth : 0.0);
            return leaves ? CostToLeave(meeting, live, then, now, lowest, most) : CostToArrive(meeting, then, now, mu, lowest, most);
        }

        private double CostToArrive(
            in StationMeetingPoint meeting, TwoBodyOrbit then, TwoBodyOrbit now, double mu, double lowest, double most)
        {
            if (coasts == null)
                coasts = StationApproachCoast.CoastsBefore(ship, meeting.BodyName, mu, fromUT, meeting.UT, tree);
            StationApproachCoast.Aim(
                coasts, ut => now.GetPositionAtUT(ut) - then.GetPositionAtUT(ut), v => v, mu, most, lowest, meeting.BodyName,
                out _, out double cost);
            return cost;
        }

        private double CostToLeave(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit then, in TwoBodyOrbit now, double lowest, double most)
        {
            if (double.IsNaN(partsUT))
                ReadLeave(meeting.UT);
            StationLeaveCoast coast = StationLeaveCoast.TrySolve(new StationLeaveCoast.LeaveAsk
            {
                Ship = ship, Orbits = ship.OrbitSegments,
                Body = new BodyRotation { BodyName = meeting.BodyName, Radius = live.BodyRadius, GravParameter = live.BodyGravParameter },
                LowestRadius = lowest, StartUT = meeting.UT, EndUT = partsUT, UntilUT = untilUT, Now = now, Then = then, Limits = limits, PlainSearchOnly = true,
            }, out _);
            return coast != null && coast.CostMetersPerSecond <= most ? coast.CostMetersPerSecond : double.NaN;
        }

        // The end of the stretch flown beside the station, and the first instant after it at which the ship is not alone.
        private void ReadLeave(double undockUT)
        {
            partsUT = undockUT;
            untilUT = ship.EndUT;
            for (int i = 0; ship.TrackSections != null && i < ship.TrackSections.Count; i++)
            {
                TrackSection s = ship.TrackSections[i];
                if (s.referenceFrame != ReferenceFrame.Relative)
                    continue;
                if (s.startUT <= partsUT + LoopStationAnchor.RunGapToleranceSeconds)
                    partsUT = Math.Max(partsUT, s.endUT);
                else
                    untilUT = Math.Min(untilUT, s.startUT);
            }
            for (int i = 0; tree?.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                BranchPoint b = tree.BranchPoints[i];
                if (b != null && b.UT > partsUT && b.ParentRecordingIds != null && b.ParentRecordingIds.Contains(ship.RecordingId))
                    untilUT = Math.Min(untilUT, b.UT);
            }
        }
    }
}
