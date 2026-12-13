using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The verdict on a closed terminal orbit spawned later than its epoch
    /// (<see cref="ClosedTerminalOrbitCarry.Decide"/>).
    /// </summary>
    internal struct ClosedTerminalOrbitCarryDecision
    {
        /// <summary>True when the orbit is carried through patched conics instead of two-body.</summary>
        internal bool Carry;

        /// <summary>Why the two-body path applies (null when carried).</summary>
        internal string SkipReason;

        /// <summary>The first child body whose sphere the conic can reach (null when none).</summary>
        internal string ReachableChildName;

        /// <summary>The patched-conic carry to the spawn UT (meaningful only when carried).</summary>
        internal EscapeSpawnConicResolution Resolution;
    }

    /// <summary>
    /// A closed terminal orbit spawned later than its epoch is two-body propagated to the spawn
    /// UT, which is right only while nothing else pulls on the vessel. A conic whose radius range
    /// [periapsis, apoapsis] overlaps a child body's orbit band widened by that child's sphere of
    /// influence can meet the child on the way (an eccentric Kerbin orbit whose apoapsis reaches
    /// the Mun's orbit): two-body propagation then puts the vessel inside the child's sphere on a
    /// parent conic, and stock hands it to the child on a path it never flew. Such an orbit is
    /// carried through the same patched-conic resolution as an escape trajectory
    /// (<see cref="EscapeTrajectoryTerminal.ResolveAtUT"/>): an encounter spawns it in the body
    /// its path is in at the spawn UT, and a path that ends at a surface or in an atmosphere
    /// first (or cannot be followed) is refused. A conic that cannot reach any child sphere keeps
    /// the two-body path unchanged.
    /// </summary>
    internal static class ClosedTerminalOrbitCarry
    {
        internal const string SkipNotClosedConic = "not-a-closed-conic";
        internal const string SkipNoTimeToCarry = "spawn-not-after-terminal-orbit";
        internal const string SkipMissingBody = "missing-body";
        internal const string SkipNoChildInReach = "no-child-sphere-in-reach";

        /// <summary>
        /// Pure: the segment names a body and is a closed conic the Kepler propagation can
        /// follow (finite, 0 &lt;= e &lt; 1, positive semi-major axis).
        /// </summary>
        internal static bool IsClosedPropagatableConic(OrbitSegment seg)
        {
            return EscapeTrajectoryTerminal.IsPropagatableTerminalOrbit(seg)
                && seg.semiMajorAxis > 0.0
                && seg.eccentricity >= 0.0
                && seg.eccentricity < 1.0;
        }

        /// <summary>
        /// Pure: the UT a carry starts at, the terminal orbit's epoch or the recording's end
        /// when later (<see cref="EscapeTrajectoryTerminal.ResolveAtUT"/>'s own rule).
        /// </summary>
        internal static double ResolveCarryStartUT(OrbitSegment seg, double captureUT)
        {
            double startUT = seg.epoch;
            if (!double.IsNaN(captureUT) && !double.IsInfinity(captureUT) && captureUT > startUT)
                startUT = captureUT;
            return startUT;
        }

        /// <summary>Pure: is the spawn UT later than the carry's start (beyond the no-propagation epsilon)?</summary>
        internal static bool HasTimeToCarry(OrbitSegment seg, double spawnUT, double captureUT)
        {
            if (double.IsNaN(spawnUT) || double.IsInfinity(spawnUT))
                return false;
            return spawnUT - ResolveCarryStartUT(seg, captureUT)
                > EscapeTrajectoryTerminal.NoPropagationEpsilonSeconds;
        }

        /// <summary>
        /// Pure: does a radius range [<paramref name="periapsisRadius"/>,
        /// <paramref name="apoapsisRadius"/>] overlap a child's band [child periapsis - SOI,
        /// child apoapsis + SOI]? Non-finite inputs count as reaching (the carry then decides).
        /// </summary>
        internal static bool RadiusRangeReachesChildBand(
            double periapsisRadius,
            double apoapsisRadius,
            double childPeriapsisRadius,
            double childApoapsisRadius,
            double childSphereOfInfluence)
        {
            if (!IsFinite(periapsisRadius) || !IsFinite(apoapsisRadius)
                || !IsFinite(childPeriapsisRadius) || !IsFinite(childApoapsisRadius)
                || !IsFinite(childSphereOfInfluence))
            {
                return true;
            }

            if (childSphereOfInfluence <= 0.0)
                return false;

            double bandLow = Math.Max(0.0, childPeriapsisRadius - childSphereOfInfluence);
            double bandHigh = childApoapsisRadius + childSphereOfInfluence;
            return periapsisRadius <= bandHigh && apoapsisRadius >= bandLow;
        }

        /// <summary>
        /// Pure: the first child of the segment's body (children with a sphere of influence and
        /// a parent-frame state) whose band the segment's radius range reaches, the child's own
        /// conic read from its parent-frame state at <paramref name="ut"/>. A child whose conic
        /// cannot be built counts as reachable.
        /// </summary>
        internal static bool TryFindChildSphereInReach(
            OrbitSegment seg,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double ut,
            out string childName)
        {
            childName = null;
            if (bodies == null
                || string.IsNullOrEmpty(seg.bodyName)
                || !bodies.TryGetValue(seg.bodyName, out ExtrapolationBody parent)
                || parent == null)
            {
                return false;
            }

            double periapsisRadius = seg.semiMajorAxis * (1.0 - seg.eccentricity);
            double apoapsisRadius = seg.semiMajorAxis * (1.0 + seg.eccentricity);
            var names = new List<string>();
            foreach (ExtrapolationBody child in bodies.Values)
            {
                if (child == null
                    || child.SphereOfInfluence <= 0.0
                    || child.ParentFrameState == null
                    || !string.Equals(child.ParentBodyName, parent.Name, StringComparison.Ordinal))
                {
                    continue;
                }
                names.Add(child.Name);
            }

            // Deterministic order: the dictionary's enumeration order is not part of the contract.
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                ExtrapolationBody child = bodies[names[i]];
                double childPeriapsis = double.NaN;
                double childApoapsis = double.NaN;
                child.ParentFrameState(ut, out Vector3d childPosition, out Vector3d childVelocity);
                if (BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                        childPosition,
                        childVelocity,
                        parent.GravitationalParameter,
                        ut,
                        out BallisticExtrapolator.TwoBodyOrbit childOrbit)
                    && childOrbit.IsElliptic)
                {
                    childPeriapsis = childOrbit.PeriapsisRadius;
                    childApoapsis = childOrbit.ApoapsisRadius;
                }

                if (RadiusRangeReachesChildBand(
                        periapsisRadius, apoapsisRadius, childPeriapsis, childApoapsis,
                        child.SphereOfInfluence))
                {
                    childName = child.Name;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Pure: carry <paramref name="seg"/> to <paramref name="spawnUT"/> through patched
        /// conics when it is a closed conic, the spawn UT is later than the carry start and a
        /// child sphere is in reach; otherwise name why the two-body path applies.
        /// </summary>
        internal static ClosedTerminalOrbitCarryDecision Decide(
            OrbitSegment seg,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double spawnUT,
            double captureUT)
        {
            var decision = new ClosedTerminalOrbitCarryDecision { Carry = false };
            if (!IsClosedPropagatableConic(seg))
            {
                decision.SkipReason = SkipNotClosedConic;
                return decision;
            }

            if (!HasTimeToCarry(seg, spawnUT, captureUT))
            {
                decision.SkipReason = SkipNoTimeToCarry;
                return decision;
            }

            if (bodies == null || string.IsNullOrEmpty(seg.bodyName) || !bodies.ContainsKey(seg.bodyName))
            {
                decision.SkipReason = SkipMissingBody;
                return decision;
            }

            if (!TryFindChildSphereInReach(seg, bodies, ResolveCarryStartUT(seg, captureUT), out string child))
            {
                decision.SkipReason = SkipNoChildInReach;
                return decision;
            }

            decision.Carry = true;
            decision.ReachableChildName = child;
            decision.Resolution = EscapeTrajectoryTerminal.ResolveAtUT(seg, bodies, spawnUT, captureUT);
            return decision;
        }

        /// <summary>Formats a decision for a log line (InvariantCulture).</summary>
        internal static string Describe(ClosedTerminalOrbitCarryDecision decision, double spawnUT)
        {
            if (!decision.Carry)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "carried=False skip={0} spawnUT={1:F2}",
                    decision.SkipReason ?? "(none)",
                    spawnUT);
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "carried=True child={0} {1}",
                decision.ReachableChildName ?? "(null)",
                EscapeTrajectoryTerminal.Describe(decision.Resolution, spawnUT));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
