using System;
using System.Collections.Generic;
using AxisTurn = Parsek.TrajectoryMath.AxisTurn;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The orbits round the common parent that a launch flies as they were recorded, each later burn as strong and as late as
    /// flown: past the last planet for good, before the first one, and between a planet's edge and a big burn close to it.
    /// </summary>
    internal static class TourBurns
    {
        /// <summary>A burn is as big as this where no path without it may stand for the recorded one: a quarter of what a
        /// clean launch may lack.</summary>
        private const double BigBurnShare = 0.25;

        /// <summary>How far round the parent the planet may have gone, degrees, for a burn past its edge to count as flown at
        /// that planet: until then the way out turns with the rest of what was flown there.</summary>
        private const double BesideThePlanetDeg = 10.0;

        /// <summary>
        /// How many of <paramref name="orbits"/>, one per orbit flown from a planet's edge on, come before the last big burn
        /// beside that planet; 0 without one. Pure.
        /// </summary>
        internal static int CountBeforeABigBurn(IReadOnlyList<OrbitSegment> orbits, double planetLapSeconds, double mu, in SpeedLimits limits)
        {
            int count = 0;
            for (int k = 1; k < orbits.Count; k++)
                if (orbits[k].startUT - orbits[0].startUT <= BesideThePlanetDeg / 360.0 * planetLapSeconds
                    && TryBurn(orbits, k, mu, out _, out Vector3d burn) && burn.magnitude >= BigBurnShare * limits.CleanLaunch)
                    count = k;
            return count;
        }

        /// <summary>Where orbit <paramref name="k"/> of a way round the parent was burned onto, and the burn.</summary>
        internal static bool TryBurn(IReadOnlyList<OrbitSegment> way, int k, double mu, out Vector3d at, out Vector3d burn)
        {
            at = burn = Vector3d.zero;
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way[k - 1], mu, out TwoBodyOrbit before)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way[k], mu, out TwoBodyOrbit after))
                return false;
            before.GetStateAtUT(way[k].startUT, out at, out Vector3d slower);
            after.GetStateAtUT(way[k].startUT, out _, out Vector3d faster);
            burn = faster - slower;
            return true;
        }

        /// <summary>The orbit after a burn at <paramref name="liveUT"/>, turned by as much as the ship is further round than it
        /// was at <paramref name="recordedAt"/>.</summary>
        internal static TwoBodyOrbit AfterBurn(in TwoBodyOrbit orbit, double mu, double liveUT, Vector3d recordedAt, Vector3d burn)
        {
            orbit.GetStateAtUT(liveUT, out Vector3d position, out _);
            return Burned(orbit, mu, liveUT, TourAimer.RotateZ(burn, TourAimer.BearingDeg(position) - TourAimer.BearingDeg(recordedAt)));
        }

        internal static TwoBodyOrbit Burned(in TwoBodyOrbit orbit, double mu, double liveUT, Vector3d burn)
        {
            orbit.GetStateAtUT(liveUT, out Vector3d position, out Vector3d velocity);
            TwoBodyOrbit.TryCreate(position, velocity + burn, mu, liveUT, out TwoBodyOrbit next);
            return next;
        }
    }

    /// <summary>What was flown between a planet's edge and the big burn close to it (<see cref="TourBurns"/>). A launch flies it
    /// turned with the planet's piece, whose way out then ends with that burn. Immutable.</summary>
    internal sealed class TourLeadOut
    {
        /// <summary>The orbits from the edge on; the last is the one burned onto, and ends where it starts.</summary>
        private readonly IReadOnlyList<OrbitSegment> orbits;
        private readonly Vector3d[] burns;
        private readonly double mu;
        private readonly Vector3d edgePos, edgeVel; // against the planet

        internal double EdgeUT => orbits[0].startUT;
        internal double EndUT => orbits[orbits.Count - 1].startUT;

        private TourLeadOut(IReadOnlyList<OrbitSegment> orbits, double mu, Vector3d edgePos, Vector3d edgeVel)
        {
            this.orbits = orbits;
            this.mu = mu;
            this.edgePos = edgePos;
            this.edgeVel = edgeVel;
            burns = new Vector3d[orbits.Count];
            for (int k = 1; k < burns.Length; k++)
                TourBurns.TryBurn(orbits, k, mu, out _, out burns[k]);
        }

        /// <summary>Takes such a way off the front of <paramref name="run"/>, the orbits round the parent after
        /// <paramref name="piece"/>; the piece then ends with its burn. False when there is none. Pure.</summary>
        internal static bool TryTake(TourPiece piece, TourBody planet, List<OrbitSegment> run, List<OrbitSegment> onePerOrbit, double mu,
            in SpeedLimits limits)
        {
            int count = TourBurns.CountBeforeABigBurn(onePerOrbit, planet.LapSeconds, mu, limits);
            if (count == 0)
                return false;
            var way = new TourLeadOut(onePerOrbit.GetRange(0, count + 1), mu, piece.ExitPos, piece.ExitVel);
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(onePerOrbit[count], mu, out TwoBodyOrbit after);
            after.GetStateAtUT(way.EndUT, out Vector3d position, out Vector3d velocity);
            planet.StateAt(way.EndUT, out Vector3d at, out Vector3d goes);
            piece.LeadOut = way;
            piece.UntilUT = piece.ExitUT = way.EndUT;
            piece.ExitPos = position - at;
            piece.ExitVel = velocity - goes;
            run.RemoveAll(s => s.startUT < way.EndUT);
            return true;
        }

        /// <summary>The orbit right after the burn of a launch that ends it at <paramref name="endsLiveUT"/>, and with
        /// <paramref name="drawn"/> all it flies from the edge to there, in recorded time.</summary>
        internal TwoBodyOrbit Fly(TourBody planet, in AxisTurn turn, double endsLiveUT, string root = null, List<OrbitSegment> drawn = null)
        {
            double liveMinusRecorded = endsLiveUT - EndUT;
            planet.StateAt(EdgeUT + liveMinusRecorded, out Vector3d at, out Vector3d goes);
            TwoBodyOrbit.TryCreate(at + turn.Rotate(edgePos), goes + turn.Rotate(edgeVel), mu, EdgeUT + liveMinusRecorded, out TwoBodyOrbit orbit);
            for (int k = 1; k < orbits.Count; k++)
            {
                drawn?.Add(TourLaunch.InRecordedTime(orbit, root, liveMinusRecorded, orbits[k - 1].startUT, orbits[k].startUT));
                orbit = TourBurns.Burned(orbit, mu, orbits[k].startUT + liveMinusRecorded, turn.Rotate(burns[k]));
            }
            return orbit;
        }
    }
}
