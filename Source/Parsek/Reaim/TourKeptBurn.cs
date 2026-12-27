using System;
using System.Collections.Generic;
using UnityEngine;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// A big burn made round the common parent far from any planet, on the way from one to the next
    /// (docs/dev/plans/plan-slingshot-missions.md section 1). Every launch makes it once, as strong as recorded, between the same
    /// two arcs: both are aimed anew, and where they meet is a place each launch chooses. Immutable.
    /// </summary>
    internal sealed class TourKeptBurn
    {
        /// <summary>A burn this strong is no correction that the aim of an arc makes up for, m/s: the corrections of recorded
        /// flights go up to 484, their big burns begin at 840.</summary>
        internal const double LeastSpeed = 700.0;

        /// <summary>Two burns with less than this share of the arc between them are one.</summary>
        private const double OneBurnShare = 0.02;
        /// <summary>The share of its arc's time there has to be on both sides of it.</summary>
        private const double LeastShare = 0.02;

        /// <summary>When the ship left the orbit before the burn, and when it was on the one after it.</summary>
        internal double FromUT { get; private set; }
        internal double UT { get; private set; }
        /// <summary>How much it changed the speed, m/s, and by how much it turned the path, degrees.</summary>
        internal double Speed { get; private set; }
        internal double TurnDeg { get; private set; }
        /// <summary>Where round the parent.</summary>
        internal Vector3d Position { get; private set; }
        private Vector3d velocityBefore, velocityAfter;
        /// <summary>The two sides of it, up to and from <see cref="UT"/>, each with a coast of its own to cut or wait in.</summary>
        internal TourArc Before { get; private set; }
        internal TourArc After { get; private set; }

        internal double PartTurnSeconds => Before.PartTurnSeconds + After.PartTurnSeconds;
        internal double Share => Before.PartTurnSeconds / PartTurnSeconds;

        /// <summary>A launch keeps the burn on its way: each side of it takes at least half the share of the time it took.</summary>
        internal double LeastShareBefore => 0.5 * Share;
        internal double MostShareBefore => 0.5 + 0.5 * Share;

        /// <summary>
        /// The strongest burn on an arc of these orbits, one per orbit flown, when it is a big one; else null. Other big ones on
        /// the same arc go to <paramref name="notKept"/>, each with the reason. Pure.
        /// </summary>
        internal static TourKeptBurn Read(IReadOnlyList<OrbitSegment> orbits, double endUT, double mu,
            Func<List<OrbitSegment>, double, TourArc> arcOf, List<string> notKept)
        {
            TourKeptBurn strongest = null;
            void NotKept(TourKeptBurn burn, string why) => notKept?.Add(burn + ": " + why);
            double shortest = OneBurnShare * (endUT - orbits[0].startUT);
            for (int first = 1; first < orbits.Count; first++)
            {
                int last = first;
                while (last + 1 < orbits.Count && orbits[last + 1].startUT - orbits[last].startUT < shortest)
                    last++;
                TourKeptBurn burn = Between(orbits, first - 1, last, mu);
                if (burn != null && burn.Speed >= LeastSpeed)
                {
                    burn.Before = arcOf(Range(orbits, 0, first), burn.UT);
                    burn.After = arcOf(Range(orbits, last, orbits.Count - last), endUT);
                    if (!(burn.Share > LeastShare && burn.Share < 1.0 - LeastShare))
                        NotKept(burn, "at the end of its arc");
                    else if (strongest == null || burn.Speed > strongest.Speed)
                    {
                        if (strongest != null)
                            NotKept(strongest, "a stronger one is on the same arc");
                        strongest = burn;
                    }
                    else
                        NotKept(burn, "a stronger one is on the same arc");
                }
                first = last;
            }
            return strongest;
        }

        private static TourKeptBurn Between(IReadOnlyList<OrbitSegment> orbits, int before, int after, double mu)
        {
            if (!TourBurns.TryBurn(new[] { orbits[before], orbits[after] }, 1, mu, out Vector3d at, out Vector3d burn)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbits[after], mu, out TwoBodyOrbit next))
                return null;
            next.GetStateAtUT(orbits[after].startUT, out _, out Vector3d velocity);
            return new TourKeptBurn
            {
                FromUT = Math.Min(orbits[before].endUT, orbits[after].startUT), UT = orbits[after].startUT, Position = at, velocityBefore = velocity - burn, velocityAfter = velocity,
                Speed = burn.magnitude, TurnDeg = KeptFirstLeg.BendDegrees(velocity - burn, velocity),
            };
        }

        private static List<OrbitSegment> Range(IReadOnlyList<OrbitSegment> orbits, int from, int count)
        {
            var some = new List<OrbitSegment>(count);
            for (int i = 0; i < count; i++)
                some.Add(orbits[from + i]);
            return some;
        }

        /// <summary>What turns the ship drawn through the burn so that its engines push the way this launch bends there
        /// (<see cref="KeptFirstLeg.ThrustTurn"/>).</summary>
        internal Quaternion ThrustTurn(Vector3d position, Vector3d before, Vector3d after)
            => KeptFirstLeg.ThrustTurn(Position, velocityBefore, velocityAfter, position, before, after);

        /// <summary>For the log.</summary>
        public override string ToString() => FormattableString.Invariant($"{Speed:F0}m/s@{UT:F0}");

        internal ulong Mix(ulong digest) => ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, UT), Speed);
    }

    /// <summary>Where and when a launch makes a <see cref="TourKeptBurn"/>. Said against the planet the arc leaves: its place as the
    /// ship leaves it is (1, 0, 0), the way it goes round lies towards y, and the pole of its orbit is z.</summary>
    internal struct BurnPlace
    {
        /// <summary>The share of the arc's time before the burn; 0 on an arc without one.</summary>
        internal double Share;
        internal Vector3d Place;
    }
}
