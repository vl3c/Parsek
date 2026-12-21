using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Split rule version 4, the measured tier (design-split-rule-v4.md 3.1 ORBIT FACTS, 7.3
    /// step 2; design-mission-profile.md 4.8.1): FROZEN copies of the Mission Profile's measured
    /// orbit (`MeasuredCopy` = MeasuredOrbit, `LambertCopy` = UvLambert, with
    /// TrajectoryMath.BoundaryFrame.BodyFixedCartesian inlined), of the way the Profile feeds it
    /// (MissionPhaseAnalyzer.MeasureCoast: flown physics points of the coast's body, engine and
    /// RCS events within 60 s) and of its margin reading (MissionPhaseAnalyzer.FromMeasured).
    /// Generated from those sources on 2026-12-05 and never edited with them: the Profile keeps
    /// improving its readers, a version-4 row is judged by these. A later change is version 5.
    /// SplitRuleV4MeasuredTierTests pins every result equal to the Profile's on every fixture
    /// coast and on synthetic pairs, so a divergence is a visible, deliberate change.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        /// <summary>Frozen copy of MeasuredOrbit (2026-12-05).</summary>
        internal static class MeasuredCopy
        {
            /// <summary>The pair's two points are at least this far apart in time.</summary>
            internal const double MinBaselineSeconds = 60.0;
            /// <summary>... and at most this far.</summary>
            internal const double MaxBaselineSeconds = 300.0;
            /// <summary>A coast whose usable points span more than this gets a second pair from its
            /// start (the orbit the previous maneuver left).</summary>
            internal const double SecondPairSpanSeconds = 600.0;
            /// <summary>A usable point keeps this far from the coast's ends and from any engine or
            /// RCS part event.</summary>
            internal const double EdgeClearanceSeconds = 2.0;
            /// <summary>The consistency midpoint keeps this far from both ends of the pair.</summary>
            internal const double MidpointClearanceSeconds = 20.0;
            /// <summary>The time-stamp skew the frame-speed guard allows for (a few physics frames).</summary>
            internal const double TimeStampSkewSeconds = 0.1;
            /// <summary>The frame-speed guard: the skewed shift over the baseline, as a fraction of the
            /// circular speed at that radius, above which the pair is refused.</summary>
            internal const double FrameSpeedFraction = 0.001;
            /// <summary>The two half arcs must agree in 1 / a within this relative difference.</summary>
            internal const double HalfArcRelInvSmaTolerance = 0.005;
            /// <summary>Every threshold a rule tests on a measured value must hold with the value
            /// moved this fraction either way.</summary>
            internal const double MarginFraction = 0.01;
            /// <summary>A measured radius is moved at least this far either way (metres): a low orbit's
            /// 1 % is less than the accuracy gate's 2 km floor.</summary>
            internal const double MarginFloorMeters = 2000.0;

            // Refusal reasons (stable strings: the caller logs them, tests pin them).
            internal const string RefuseBodyUnknown = "body-unknown";
            internal const string RefuseRotationUnknown = "rotation-period-unknown";
            internal const string RefuseNoUsablePoints = "no-usable-points";
            internal const string RefuseSpanTooShort = "span-too-short";
            internal const string RefuseSpanTooLong = "span-too-long";
            internal const string RefuseNotFinite = "not-finite";
            internal const string RefuseUnderSurface = "under-surface";
            internal const string RefuseFrameSpeed = "frame-speed";
            internal const string RefuseTransferAngle = "transfer-angle";
            internal const string RefuseNoConvergence = "no-convergence";
            internal const string RefuseHalfArcNoConvergence = "half-arc-no-convergence";
            internal const string RefuseHalfArcsDisagree = "half-arcs-disagree";

            /// <summary>One recorded position: body-fixed latitude / longitude (degrees) and
            /// altitude above the body's radius (metres) at a UT.</summary>
            internal struct Sample
            {
                public double UT;
                public double LatDeg;
                public double LonDeg;
                public double AltM;

                public Sample(double ut, double latDeg, double lonDeg, double altM)
                {
                    UT = ut;
                    LatDeg = latDeg;
                    LonDeg = lonDeg;
                    AltM = altM;
                }
            }

            /// <summary>The body constants the measurement needs. <see cref="RotationPeriod"/> is
            /// stock's sidereal <c>CelestialBody.rotationPeriod</c> (seconds; a tidally locked body's
            /// is its orbital period).</summary>
            internal struct BodyConstants
            {
                public double Radius;
                public double GravParameter;
                public double RotationPeriod;

                public BodyConstants(double radius, double gravParameter, double rotationPeriod)
                {
                    Radius = radius;
                    GravParameter = gravParameter;
                    RotationPeriod = rotationPeriod;
                }
            }

            /// <summary>A measured orbit: the facts the analyzer's tiers read. Radii are from the
            /// body's centre; <see cref="ApoapsisRadius"/> is +infinity for an open orbit.</summary>
            internal struct Elements
            {
                public double StartUT;
                public double EndUT;
                public double SemiMajorAxis;
                public double Eccentricity;
                public double InclinationDeg;
                public double PeriapsisRadius;
                public double ApoapsisRadius;
                /// <summary>Closed (e &lt; 1). Bound in the analyzer's sense also needs the apoapsis
                /// inside the SOI, which the caller tests with <see cref="CompareRadius"/>.</summary>
                public bool Closed;
                /// <summary>The relative 1 / a difference of the two half arcs, NaN when no point lay
                /// far enough from both ends of the pair to split it.</summary>
                public double HalfArcRelInvSma;
                public double MidUT;
            }

            /// <summary>What one coast gives: the orbit near its start and near its end. With one
            /// pair (usable span up to <see cref="SecondPairSpanSeconds"/>) both slots hold the same
            /// measurement. A slot that is not <c>Has*</c> carries its refusal reason.</summary>
            internal struct CoastMeasurement
            {
                public bool HasFirst;
                public Elements First;
                public string FirstRefusal;
                public bool HasLast;
                public Elements Last;
                public string LastRefusal;
                public bool TwoPairs;
                public int UsablePoints;
            }

            /// <summary>A three-way reading of a measured value against a threshold with the
            /// margin applied: Unknown when moving the value by the margin either way changes the
            /// answer.</summary>
            internal enum MarginReading { Unknown = 0, Above, Below }

            // ------------------------------------------------------------------ the coast

            /// <summary>
            /// Measures a coast from its recorded positions. <paramref name="points"/> are the
            /// coast's Absolute-frame (or body-fixed shadow) physics points on one body, outside the
            /// atmosphere and the low band, in any order; equal UTs are de-duplicated, the later
            /// entry winning. <paramref name="eventUTs"/> are the engine and RCS part events (may be
            /// null). The pair rules of 4.8.1 pick one or two pairs; each is solved and checked.
            /// Returns true when at least one slot was measured.
            /// </summary>
            internal static bool TryMeasureCoast(
                IList<Sample> points, double coastStartUT, double coastEndUT, IList<double> eventUTs,
                BodyConstants body, out CoastMeasurement result)
            {
                result = default(CoastMeasurement);
                string bodyRefusal = CheckBody(body);
                if (bodyRefusal != null)
                {
                    result.FirstRefusal = result.LastRefusal = bodyRefusal;
                    return false;
                }

                List<Sample> usable = SelectUsable(points, coastStartUT, coastEndUT, eventUTs);
                result.UsablePoints = usable.Count;
                if (usable.Count < 2)
                {
                    result.FirstRefusal = result.LastRefusal = RefuseNoUsablePoints;
                    return false;
                }

                if (!TrySelectPairs(usable, out int lastFrom, out int lastTo,
                        out bool twoPairs, out int firstFrom, out int firstTo, out string pairRefusal))
                {
                    result.FirstRefusal = result.LastRefusal = pairRefusal;
                    return false;
                }

                result.TwoPairs = twoPairs;
                if (lastFrom >= 0)
                    result.HasLast = TryMeasurePair(usable, lastFrom, lastTo, body, out result.Last, out result.LastRefusal);
                else
                    result.LastRefusal = RefuseSpanTooShort;
                if (twoPairs)
                {
                    if (firstFrom >= 0)
                        result.HasFirst = TryMeasurePair(usable, firstFrom, firstTo, body, out result.First, out result.FirstRefusal);
                    else
                        result.FirstRefusal = RefuseSpanTooShort;
                }
                else
                {
                    result.HasFirst = result.HasLast;
                    result.First = result.Last;
                    result.FirstRefusal = result.LastRefusal;
                }
                return result.HasFirst || result.HasLast;
            }

            /// <summary>
            /// The usable points: finite, at least <see cref="EdgeClearanceSeconds"/> inside the
            /// coast's ends and from every event, sorted by UT, equal UTs de-duplicated (the later
            /// entry in <paramref name="points"/> wins, as the line's piece de-duplication does).
            /// </summary>
            internal static List<Sample> SelectUsable(
                IList<Sample> points, double coastStartUT, double coastEndUT, IList<double> eventUTs)
            {
                if (points == null) return new List<Sample>();
                double[] events = SortedEvents(eventUTs);
                // Sorted input (the analyzer's line walk) takes one linear pass; anything else is
                // sorted first. Equal UTs keep the later entry either way.
                var kept = new List<Sample>(points.Count);
                bool sorted = true;
                for (int i = 0; i < points.Count; i++)
                {
                    Sample s = points[i];
                    if (!IsFinite(s.UT) || !IsFinite(s.LatDeg) || !IsFinite(s.LonDeg) || !IsFinite(s.AltM))
                        continue;
                    if (s.UT < coastStartUT + EdgeClearanceSeconds || s.UT > coastEndUT - EdgeClearanceSeconds)
                        continue;
                    if (NearEvent(s.UT, events)) continue;
                    if (kept.Count > 0)
                    {
                        double prev = kept[kept.Count - 1].UT;
                        if (s.UT == prev)
                        {
                            kept[kept.Count - 1] = s;
                            continue;
                        }
                        if (s.UT < prev) sorted = false;
                    }
                    kept.Add(s);
                }
                if (sorted) return kept;
                var byUT = new SortedDictionary<double, Sample>();
                for (int i = 0; i < kept.Count; i++) byUT[kept[i].UT] = kept[i];
                return new List<Sample>(byUT.Values);
            }

            /// <summary>
            /// The pair rules over sorted usable points. The last pair: the last point and the
            /// earliest one within <see cref="MaxBaselineSeconds"/> before it. When the usable span
            /// is over <see cref="SecondPairSpanSeconds"/>, a first pair the same way from the start:
            /// the first point and the latest one within <see cref="MaxBaselineSeconds"/> after it.
            /// A pair under <see cref="MinBaselineSeconds"/> is dropped (its indexes are -1): with two
            /// pairs the other is still tried. False (span-too-short) when no pair is left.
            /// </summary>
            internal static bool TrySelectPairs(
                IList<Sample> usable, out int lastFrom, out int lastTo,
                out bool twoPairs, out int firstFrom, out int firstTo, out string refusal)
            {
                lastFrom = lastTo = firstFrom = firstTo = -1;
                twoPairs = false;
                refusal = null;
                if (usable == null || usable.Count < 2)
                {
                    refusal = RefuseNoUsablePoints;
                    return false;
                }
                int n = usable.Count;
                lastTo = n - 1;
                lastFrom = lastTo;
                for (int i = lastTo - 1; i >= 0; i--)
                {
                    if (usable[lastTo].UT - usable[i].UT > MaxBaselineSeconds) break;
                    lastFrom = i;
                }
                if (usable[lastTo].UT - usable[lastFrom].UT < MinBaselineSeconds)
                    lastFrom = lastTo = -1;
                if (usable[n - 1].UT - usable[0].UT > SecondPairSpanSeconds)
                {
                    twoPairs = true;
                    firstFrom = 0;
                    firstTo = 0;
                    for (int i = 1; i < n; i++)
                    {
                        if (usable[i].UT - usable[0].UT > MaxBaselineSeconds) break;
                        firstTo = i;
                    }
                    if (usable[firstTo].UT - usable[firstFrom].UT < MinBaselineSeconds)
                        firstFrom = firstTo = -1;
                }
                if (lastFrom < 0 && firstFrom < 0)
                {
                    refusal = RefuseSpanTooShort;
                    return false;
                }
                return true;
            }

            // ------------------------------------------------------------------ one pair

            /// <summary>
            /// Solves the pair <paramref name="from"/> / <paramref name="to"/> of the sorted
            /// <paramref name="usable"/> points with every refusal of 4.8.1: the baseline limits,
            /// a point under the surface, the frame-speed guard, a swept angle of 180 degrees or
            /// more, the solver, a non-finite value, and the half-arc consistency check when a point
            /// lies at least <see cref="MidpointClearanceSeconds"/> from both ends.
            /// </summary>
            internal static bool TryMeasurePair(
                IList<Sample> usable, int from, int to, BodyConstants body,
                out Elements elements, out string refusal)
            {
                elements = default(Elements);
                refusal = CheckBody(body);
                if (refusal != null) return false;
                if (usable == null || from < 0 || to >= usable.Count || from >= to)
                {
                    refusal = RefuseNoUsablePoints;
                    return false;
                }
                Sample a = usable[from], b = usable[to];
                double baseline = b.UT - a.UT;
                if (!IsFinite(baseline))
                {
                    refusal = RefuseNotFinite;
                    return false;
                }
                if (baseline < MinBaselineSeconds)
                {
                    refusal = RefuseSpanTooShort;
                    return false;
                }
                if (baseline > MaxBaselineSeconds)
                {
                    refusal = RefuseSpanTooLong;
                    return false;
                }

                var positions = new Vector3d[to - from + 1];
                for (int i = from; i <= to; i++)
                {
                    if (usable[i].AltM < 0.0)
                    {
                        refusal = RefuseUnderSurface;
                        return false;
                    }
                    positions[i - from] = ToInertial(usable[i], body);
                }
                Vector3d r1 = positions[0], r2 = positions[positions.Length - 1];
                double rMax = Math.Max(r1.magnitude, r2.magnitude);
                if (FrameSpeedGuardRefuses(rMax, baseline, body))
                {
                    refusal = RefuseFrameSpeed;
                    return false;
                }
                if (SweptAngleDeg(positions) >= 180.0)
                {
                    refusal = RefuseTransferAngle;
                    return false;
                }

                if (!TrySolveArc(r1, r2, baseline, body.GravParameter, out elements, out refusal))
                    return false;
                elements.StartUT = a.UT;
                elements.EndUT = b.UT;
                elements.HalfArcRelInvSma = double.NaN;
                elements.MidUT = double.NaN;

                int mid = PickMidpoint(usable, from, to);
                if (mid < 0) return true;

                Vector3d rm = positions[mid - from];
                double tm = usable[mid].UT;
                if (!TrySolveArc(r1, rm, tm - a.UT, body.GravParameter, out Elements firstHalf, out _)
                    || !TrySolveArc(rm, r2, b.UT - tm, body.GravParameter, out Elements secondHalf, out _))
                {
                    refusal = RefuseHalfArcNoConvergence;
                    return false;
                }
                double inv1 = 1.0 / firstHalf.SemiMajorAxis, inv2 = 1.0 / secondHalf.SemiMajorAxis;
                double scale = Math.Max(Math.Abs(inv1), Math.Abs(inv2));
                double rel = scale > 0.0 ? Math.Abs(inv1 - inv2) / scale : 0.0;
                elements.HalfArcRelInvSma = rel;
                elements.MidUT = tm;
                if (!IsFinite(rel) || rel > HalfArcRelInvSmaTolerance)
                {
                    refusal = RefuseHalfArcsDisagree;
                    return false;
                }
                return true;
            }

            /// <summary>
            /// The frame-speed guard of 4.8.1: the points are body-fixed, so a time-stamp skew of
            /// <see cref="TimeStampSkewSeconds"/> shifts the inertial position by the frame's own
            /// speed at that radius. Refuse when
            /// <c>(2 pi r / rotationPeriod) * skew / baseline &gt; FrameSpeedFraction * sqrt(mu / r)</c>,
            /// with <paramref name="radius"/> the larger of the pair's two radii.
            /// </summary>
            internal static bool FrameSpeedGuardRefuses(double radius, double baseline, BodyConstants body)
            {
                if (!IsFinite(radius) || radius <= 0.0 || !IsFinite(baseline) || baseline <= 0.0) return true;
                double frameSpeed = 2.0 * Math.PI * radius / Math.Abs(body.RotationPeriod);
                double lhs = frameSpeed * TimeStampSkewSeconds / baseline;
                double rhs = FrameSpeedFraction * Math.Sqrt(body.GravParameter / radius);
                return !(lhs <= rhs);
            }

            /// <summary>The inertial position (metres, z = the polar axis, initial rotation dropped)
            /// of a body-fixed sample at its own UT.</summary>
            internal static Vector3d ToInertial(Sample s, BodyConstants body)
            {
                double phaseDeg = 360.0 * s.UT / body.RotationPeriod;
                return BodyFixedCartesian(
                    s.LatDeg, s.LonDeg + phaseDeg, s.AltM, body.Radius);
            }

            // ------------------------------------------------------------------ margins

            /// <summary>
            /// A measured radius against a threshold radius with the margin of 4.8.1: Above when
            /// the radius moved down by <see cref="RadiusMargin"/> is still above, Below when moved up
            /// by it is still below, else Unknown (the rule then behaves as for an unknown orbit).
            /// +infinity reads Above.
            /// </summary>
            internal static MarginReading CompareRadius(double measuredRadius, double thresholdRadius)
            {
                if (double.IsNaN(measuredRadius) || double.IsNaN(thresholdRadius)) return MarginReading.Unknown;
                if (double.IsPositiveInfinity(measuredRadius))
                    return double.IsPositiveInfinity(thresholdRadius) ? MarginReading.Unknown : MarginReading.Above;
                if (double.IsPositiveInfinity(thresholdRadius)) return MarginReading.Below;
                double margin = RadiusMargin(measuredRadius);
                if (measuredRadius - margin > thresholdRadius) return MarginReading.Above;
                if (measuredRadius + margin < thresholdRadius) return MarginReading.Below;
                return MarginReading.Unknown;
            }

            /// <summary>How far a measured radius is moved either way: the larger of
            /// <see cref="MarginFraction"/> of it and <see cref="MarginFloorMeters"/>.</summary>
            internal static double RadiusMargin(double measuredRadius)
                => Math.Max(MarginFraction * Math.Abs(measuredRadius), MarginFloorMeters);

            /// <summary>The orbital period over the semi-major axis moved 1 % either way
            /// (<paramref name="low"/> from 0.99 a, <paramref name="high"/> from 1.01 a). False for an
            /// open orbit or an unusable input.</summary>
            internal static bool TryPeriodBounds(double semiMajorAxis, double gravParameter, out double low, out double high)
            {
                low = high = double.NaN;
                if (!IsFinite(semiMajorAxis) || semiMajorAxis <= 0.0 || !IsFinite(gravParameter) || gravParameter <= 0.0)
                    return false;
                low = Period(semiMajorAxis * (1.0 - MarginFraction), gravParameter);
                high = Period(semiMajorAxis * (1.0 + MarginFraction), gravParameter);
                return IsFinite(low) && IsFinite(high);
            }

            /// <summary>
            /// The correction ratio |a1 - a0| / |a0| with only the measured values moved 1 % either
            /// way (<paramref name="move0"/> / <paramref name="move1"/>; a stored value stays put):
            /// the smallest and largest over the corners. False when either value is unusable or the
            /// two have different signs.
            /// </summary>
            internal static bool TryRelativeChangeBounds(
                double a0, bool move0, double a1, bool move1, out double low, out double high)
            {
                low = high = double.NaN;
                if (!IsFinite(a0) || !IsFinite(a1) || a0 == 0.0 || a1 == 0.0 || Math.Sign(a0) != Math.Sign(a1))
                    return false;
                low = double.PositiveInfinity;
                high = double.NegativeInfinity;
                double[] moved = { 1.0 - MarginFraction, 1.0 + MarginFraction };
                double[] fixedAt = { 1.0 };
                double[] f0 = move0 ? moved : fixedAt, f1 = move1 ? moved : fixedAt;
                for (int i = 0; i < f0.Length; i++)
                    for (int j = 0; j < f1.Length; j++)
                    {
                        double x0 = a0 * f0[i], x1 = a1 * f1[j];
                        double r = Math.Abs(x1 - x0) / Math.Abs(x0);
                        low = Math.Min(low, r);
                        high = Math.Max(high, r);
                    }
                // Moving the two values toward each other can cross: the ratio then reaches zero.
                double m0 = move0 ? MarginFraction : 0.0, m1 = move1 ? MarginFraction : 0.0;
                double lo0 = a0 * (1.0 - m0), hi0 = a0 * (1.0 + m0);
                double lo1 = a1 * (1.0 - m1), hi1 = a1 * (1.0 + m1);
                if (Math.Max(Math.Min(lo0, hi0), Math.Min(lo1, hi1)) <= Math.Min(Math.Max(lo0, hi0), Math.Max(lo1, hi1)))
                    low = 0.0;
                return true;
            }

            // ------------------------------------------------------------------ helpers

            private static string CheckBody(BodyConstants body)
            {
                if (!IsFinite(body.Radius) || body.Radius <= 0.0
                    || !IsFinite(body.GravParameter) || body.GravParameter <= 0.0)
                    return RefuseBodyUnknown;
                if (!IsFinite(body.RotationPeriod) || Math.Abs(body.RotationPeriod) <= double.Epsilon)
                    return RefuseRotationUnknown;
                return null;
            }

            private static double[] SortedEvents(IList<double> eventUTs)
            {
                if (eventUTs == null || eventUTs.Count == 0) return null;
                var events = new double[eventUTs.Count];
                eventUTs.CopyTo(events, 0);
                Array.Sort(events);
                return events;
            }

            // A binary search per point, so a coast with many RCS taps stays near linear.
            private static bool NearEvent(double ut, double[] events)
            {
                if (events == null) return false;
                int i = Array.BinarySearch(events, ut);
                if (i >= 0) return true;
                i = ~i;
                if (i < events.Length && events[i] - ut < EdgeClearanceSeconds) return true;
                if (i > 0 && ut - events[i - 1] < EdgeClearanceSeconds) return true;
                return false;
            }

            // The point nearest the pair's middle that keeps MidpointClearanceSeconds from both
            // ends; -1 when none does.
            private static int PickMidpoint(IList<Sample> usable, int from, int to)
            {
                double t0 = usable[from].UT, t1 = usable[to].UT, middle = 0.5 * (t0 + t1);
                int best = -1;
                double bestDistance = double.PositiveInfinity;
                for (int i = from + 1; i < to; i++)
                {
                    double t = usable[i].UT;
                    if (t - t0 < MidpointClearanceSeconds || t1 - t < MidpointClearanceSeconds) continue;
                    double d = Math.Abs(t - middle);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = i;
                    }
                }
                return best;
            }

            // The angle the path sweeps, summed over consecutive points so a pair more than half a
            // revolution apart is not mistaken for the short way between its ends.
            private static double SweptAngleDeg(Vector3d[] positions)
            {
                double sum = 0.0;
                for (int i = 1; i < positions.Length; i++)
                    sum += AngleDeg(positions[i - 1], positions[i]);
                return Math.Max(sum, AngleDeg(positions[0], positions[positions.Length - 1]));
            }

            private static double AngleDeg(Vector3d a, Vector3d b)
            {
                double denom = a.magnitude * b.magnitude;
                if (!(denom > 0.0)) return 0.0;
                double c = Vector3d.Dot(a, b) / denom;
                if (c > 1.0) c = 1.0;
                else if (c < -1.0) c = -1.0;
                return Math.Acos(c) * (180.0 / Math.PI);
            }

            // One arc r1 -> r2 over tof seconds, the short way (the plane normal is r1 x r2 itself),
            // to the elements at r1.
            private static bool TrySolveArc(
                Vector3d r1, Vector3d r2, double tof, double mu, out Elements elements, out string refusal)
            {
                elements = default(Elements);
                refusal = null;
                Vector3d normal = Vector3d.Cross(r1, r2);
                if (!LambertCopy.Solve(mu, r1, r2, tof, true, normal, out Vector3d v1, out _))
                {
                    refusal = RefuseNoConvergence;
                    return false;
                }
                if (!ElementsFromState(r1, v1, mu, out elements))
                {
                    refusal = RefuseNotFinite;
                    return false;
                }
                return true;
            }

            /// <summary>Semi-major axis, eccentricity, inclination and apsis radii of the state
            /// (<paramref name="r"/>, <paramref name="v"/>) about a body of <paramref name="mu"/>, in a
            /// frame whose z axis is the body's polar axis. False on a non-finite result.</summary>
            internal static bool ElementsFromState(Vector3d r, Vector3d v, double mu, out Elements elements)
            {
                elements = default(Elements);
                double rm = r.magnitude;
                double v2 = Vector3d.Dot(v, v);
                Vector3d h = Vector3d.Cross(r, v);
                double hm = h.magnitude;
                if (!(rm > 0.0) || !(hm > 0.0) || !IsFinite(v2)) return false;
                Vector3d eVec = ((v2 - mu / rm) * r - Vector3d.Dot(r, v) * v) / mu;
                double e = eVec.magnitude;
                double invA = 2.0 / rm - v2 / mu;
                double p = hm * hm / mu;
                double cosInc = h.z / hm;
                if (cosInc > 1.0) cosInc = 1.0;
                else if (cosInc < -1.0) cosInc = -1.0;
                elements.SemiMajorAxis = invA != 0.0 ? 1.0 / invA : double.PositiveInfinity;
                elements.Eccentricity = e;
                elements.InclinationDeg = Math.Acos(cosInc) * (180.0 / Math.PI);
                elements.PeriapsisRadius = p / (1.0 + e);
                elements.Closed = e < 1.0 && invA > 0.0;
                elements.ApoapsisRadius = elements.Closed ? p / (1.0 - e) : double.PositiveInfinity;
                return IsFinite(e) && IsFinite(elements.PeriapsisRadius) && IsFinite(elements.InclinationDeg)
                    && !double.IsNaN(elements.SemiMajorAxis) && !double.IsNaN(elements.ApoapsisRadius);
            }

            private static double Period(double a, double mu) => 2.0 * Math.PI * Math.Sqrt(a * a * a / mu);

            private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

            /// <summary>Own copy of TrajectoryMath.BoundaryFrame.BodyFixedCartesian (z = the
            /// polar axis).</summary>
            internal static Vector3d BodyFixedCartesian(double latDeg, double lonDeg, double altM, double radius)
            {
                double r = radius + altM;
                double lat = latDeg * (Math.PI / 180.0);
                double lon = lonDeg * (Math.PI / 180.0);
                return new Vector3d(
                    r * Math.Cos(lat) * Math.Cos(lon),
                    r * Math.Cos(lat) * Math.Sin(lon),
                    r * Math.Sin(lat));
            }
        }

        /// <summary>Frozen copy of UvLambert (2026-12-05).</summary>
        internal static class LambertCopy
        {
            internal const int MaxNewtonIterations = 60;
            // Below this |sin(transfer angle)| the transfer plane is undefined (~0 or ~180 deg): bail so
            // the caller skips the window rather than returning a garbage conic (plan review M3).
            internal const double MinSinTransferAngle = 1e-6;

            /// <summary>Stumpff C(z) = (1-cos(sqrt z))/z for z&gt;0, (cosh(sqrt -z)-1)/(-z) for z&lt;0, 1/2 at 0.</summary>
            internal static double StumpffC(double z)
            {
                if (z > 1e-9)
                {
                    double s = Math.Sqrt(z);
                    return (1.0 - Math.Cos(s)) / z;
                }
                if (z < -1e-9)
                {
                    double s = Math.Sqrt(-z);
                    return (Math.Cosh(s) - 1.0) / (-z);
                }
                return 0.5; // series limit at z -> 0
            }

            /// <summary>Stumpff S(z) = (sqrt z - sin(sqrt z))/(sqrt z)^3 for z&gt;0, (sinh-sqrt)/... for z&lt;0, 1/6 at 0.</summary>
            internal static double StumpffS(double z)
            {
                if (z > 1e-9)
                {
                    double s = Math.Sqrt(z);
                    return (s - Math.Sin(s)) / (s * s * s);
                }
                if (z < -1e-9)
                {
                    double s = Math.Sqrt(-z);
                    return (Math.Sinh(s) - s) / (s * s * s);
                }
                return 1.0 / 6.0; // series limit at z -> 0
            }

            /// <summary>
            /// Solves Lambert's problem. Returns true with <paramref name="v1"/>/<paramref name="v2"/> (the
            /// velocity at <paramref name="r1"/> and <paramref name="r2"/>) on success; false on a degenerate
            /// geometry (collinear endpoints / ~0 or ~180 deg transfer) or non-convergence - the caller then
            /// skips the window. <paramref name="prograde"/> selects the prograde (vs retrograde) transfer
            /// branch via the sign of the transfer angle from r1 x r2. Units must be consistent
            /// (mu m^3/s^2, positions m, tof s -&gt; velocities m/s; or km throughout). Pure.
            /// </summary>
            /// <remarks>
            /// Thin forwarder to the plane-normal overload with <c>planeNormal = Vector3d.zero</c>, so the
            /// handedness selector falls back to the historical <c>cross.z</c> branch (byte-identical to the
            /// pre-handedness-fix behaviour). Every legacy caller and the Curtis 5.2 textbook case route
            /// through here unchanged.
            /// </remarks>
            internal static bool Solve(
                double mu, Vector3d r1, Vector3d r2, double tof, bool prograde,
                out Vector3d v1, out Vector3d v2)
                => Solve(mu, r1, r2, tof, prograde, Vector3d.zero, out v1, out v2);

            /// <summary>
            /// Plane-normal overload of <see cref="Solve(double, Vector3d, Vector3d, double, bool, out Vector3d, out Vector3d)"/>.
            /// Identical contract, plus an optional <paramref name="planeNormal"/> that supplies a STABLE
            /// handedness axis for the prograde/retrograde branch. When a non-degenerate normal is supplied
            /// the branch rides <c>dot(r1 x r2, planeNormal)</c> (the projection of the transfer plane normal
            /// onto a fixed reference axis) instead of the noise-dominated <c>cross.z</c> component; near a
            /// ~180-degree transfer angle <c>cross.z</c> flips sign on rounding noise and selects the wrong
            /// (retrograde inc=180) branch, while the projection onto a well-defined normal stays stable.
            /// <paramref name="planeNormal"/> = <see cref="Vector3d.zero"/> (or NaN) => legacy <c>cross.z</c>
            /// behaviour, so this is a strict superset of the 7-arg solve. Pure.
            /// </summary>
            internal static bool Solve(
                double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
                out Vector3d v1, out Vector3d v2)
            {
                v1 = Vector3d.zero;
                v2 = Vector3d.zero;
                if (double.IsNaN(mu) || double.IsInfinity(mu) || mu <= 0.0
                    || double.IsNaN(tof) || double.IsInfinity(tof) || tof <= 0.0)
                    return false;

                double r1m = r1.magnitude, r2m = r2.magnitude;
                if (r1m <= 0.0 || r2m <= 0.0)
                    return false;

                double cosdnu = Vector3d.Dot(r1, r2) / (r1m * r2m);
                if (cosdnu > 1.0) cosdnu = 1.0;
                if (cosdnu < -1.0) cosdnu = -1.0;

                // Transfer angle (0..2pi). The prograde/retrograde branch handedness comes from
                // dot(r1 x r2, planeNormal) when a stable plane normal is supplied (the projection of the
                // transfer-plane normal onto a fixed reference axis), falling back to cross.z otherwise. Near
                // a ~180-degree transfer angle cross.z is noise-dominated and flips sign on rounding, picking
                // the wrong (retrograde inc=180) branch; projecting onto a well-defined normal keeps the
                // branch stable. With planeNormal = Vector3d.zero/NaN this is identical to the historical
                // cross.z path (the 7-arg forwarder and Curtis 5.2 are byte-identical).
                Vector3d cross = Vector3d.Cross(r1, r2);
                double handed = (planeNormal.sqrMagnitude > 0.0 && !double.IsNaN(planeNormal.sqrMagnitude))
                    ? Vector3d.Dot(cross, planeNormal)
                    : cross.z;
                double baseAngle = Math.Acos(cosdnu);
                double dnu = prograde
                    ? (handed >= 0.0 ? baseAngle : (2.0 * Math.PI - baseAngle))
                    : (handed < 0.0 ? baseAngle : (2.0 * Math.PI - baseAngle));

                double sindnu = Math.Sin(dnu);
                if (Math.Abs(sindnu) < MinSinTransferAngle)
                    return false; // ~0/~180 deg: transfer plane undefined (caller steps to next window)

                // A = sign(sin dnu) * sqrt(r1*r2*(1+cos dnu)) (equivalent to Curtis A = sin*sqrt(r1 r2/(1-cos))).
                double A = (sindnu > 0.0 ? 1.0 : -1.0) * Math.Sqrt(r1m * r2m * (1.0 + cosdnu));
                if (A == 0.0)
                    return false;

                double sqrtMu = Math.Sqrt(mu);
                double z = 0.0;

                // Newton on F(z) = (y/C)^1.5 * S + A*sqrt(y) - sqrt(mu)*tof, with a y<0 z-bump (Curtis 5.2).
                for (int iter = 0; iter < MaxNewtonIterations; iter++)
                {
                    double C = StumpffC(z);
                    double S = StumpffS(z);
                    double y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);

                    // y must stay positive; for A>0 a too-low z drives it negative -> bump z up.
                    int bump = 0;
                    while (y < 0.0 && bump < MaxNewtonIterations)
                    {
                        z += 0.1;
                        C = StumpffC(z);
                        S = StumpffS(z);
                        y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);
                        bump++;
                    }
                    if (y < 0.0 || double.IsNaN(y))
                        return false;

                    double sqrtY = Math.Sqrt(y);
                    double x = Math.Sqrt(y / C);
                    double F = x * x * x * S + A * sqrtY - sqrtMu * tof;

                    double dFdz;
                    if (Math.Abs(z) > 1e-9)
                    {
                        dFdz = Math.Pow(y / C, 1.5)
                                * ((1.0 / (2.0 * z)) * (C - 3.0 * S / (2.0 * C)) + 3.0 * S * S / (4.0 * C))
                             + (A / 8.0) * (3.0 * (S / C) * sqrtY + A * Math.Sqrt(C / y));
                    }
                    else
                    {
                        double y0 = r1m + r2m - A * Math.Sqrt(2.0);
                        if (y0 <= 0.0)
                            return false;
                        dFdz = (Math.Sqrt(2.0) / 40.0) * Math.Pow(y0, 1.5)
                             + (A / 8.0) * (Math.Sqrt(y0) + A * Math.Sqrt(1.0 / (2.0 * y0)));
                    }

                    if (dFdz == 0.0 || double.IsNaN(dFdz))
                        return false;

                    double zNext = z - F / dFdz;
                    if (double.IsNaN(zNext) || double.IsInfinity(zNext))
                        return false;
                    if (Math.Abs(zNext - z) <= 1e-8 * Math.Max(1.0, Math.Abs(z)))
                    {
                        z = zNext;
                        break;
                    }
                    z = zNext;
                }

                // Final state from the converged z (Lagrange coefficients).
                double Cf = StumpffC(z);
                double Sf = StumpffS(z);
                if (Cf <= 1e-12)
                    return false; // z ran into the C(z)->0 singularity (~ (2pi)^2): diverged
                double yf = r1m + r2m + A * (z * Sf - 1.0) / Math.Sqrt(Cf);
                if (yf <= 0.0 || double.IsNaN(yf))
                    return false;

                // FAIL CLOSED on non-convergence (review C-1). The y<0 bump above only ever RAISES z,
                // which is the Curtis recipe for a prograde transfer < 180 deg (A>0); for a transfer
                // > 180 deg (A<0) Newton can diverge (z runs away) yet still land on a plausible-looking
                // bound ellipse that IsSaneTransferConic would accept and that misses the target by
                // hundreds of percent. The iteration count alone does not prove convergence, so verify the
                // time residual: F(z) = (y/C)^1.5 * S + A*sqrt(y) - sqrt(mu)*tof must be ~0 relative to the
                // sqrt(mu)*tof scale. Converged solutions sit at ~1e-13 relative; diverged ones at >> 1.
                double xf = Math.Sqrt(yf / Cf);
                double residual = xf * xf * xf * Sf + A * Math.Sqrt(yf) - sqrtMu * tof;
                double residualScale = Math.Abs(sqrtMu * tof);
                if (double.IsNaN(residual) || Math.Abs(residual) > 1e-6 * Math.Max(1.0, residualScale))
                    return false;

                double f = 1.0 - yf / r1m;
                double g = A * Math.Sqrt(yf / mu);
                double gdot = 1.0 - yf / r2m;
                if (Math.Abs(g) < 1e-12 || double.IsNaN(g))
                    return false;

                v1 = (r2 - f * r1) / g;
                v2 = (gdot * r2 - r1) / g;
                return !(double.IsNaN(v1.x) || double.IsNaN(v2.x));
            }
        }

        // ------------------------------------------------------------------ the fixed tier set

        /// <summary>
        /// The tier set version 4 reads (design 3.1 ORBIT FACTS, 7.3 step 2), fixed: stored
        /// checkpoint elements, the terminal orbit with the 5.1 checks, the snapshot at a split
        /// fence, the measured tier through the frozen copies above, the held altitude and the
        /// structural facts, under variant A (ruling 8.1 taken as (a)). A different tier or
        /// variant is version 5; the Options knobs exist for the Phase 0 measurement only.
        /// </summary>
        internal static Options FixedTierOptions(bool log = true) => new Options
        {
            Variant = Variant.A,
            UseSnapshotTier = true,
            IgnoreFences = false,
            Measure = MeasureCoast,
            Log = log,
        };

        /// <summary>Engine and RCS events this far outside a coast still keep its points clear
        /// (own copy of the Profile's feed).</summary>
        internal const double MeasureEventWindowSeconds = 60.0;

        /// <summary>
        /// The measured tier of a coast (frozen copy of the Profile's feed, MissionPhaseAnalyzer.MeasureCoast):
        /// the flown physics points of the coast's own body (never an on-rails or predicted
        /// section), engine and RCS events of the coast's recordings within
        /// <see cref="MeasureEventWindowSeconds"/>, measured by <see cref="MeasuredCopy"/>;
        /// first and last are the measurements near the coast's start and end (one serves both
        /// when there is one). False when nothing was measured.
        /// </summary>
        internal static bool MeasureCoast(LineItem c, out MeasuredFact first, out MeasuredFact last)
        {
            first = last = default(MeasuredFact);
            if (c == null || string.IsNullOrEmpty(c.Body)) return false;
            Body f = BodyOf(c.Body);
            if (!f.Known) return false;
            var points = new List<MeasuredCopy.Sample>();
            var recs = new List<Recording>();
            foreach (LineSec s in c.Secs)
            {
                if (!recs.Contains(s.Rec)) recs.Add(s.Rec);
                if (s.OnRails || s.S.source == TrackSectionSource.Predicted) continue;
                List<TrajectoryPoint> frames = s.S.referenceFrame == ReferenceFrame.Relative ? s.S.bodyFixedFrames
                    : s.S.referenceFrame == ReferenceFrame.Absolute ? s.S.frames : null;
                if (frames == null) continue;
                foreach (TrajectoryPoint p in frames)
                {
                    if (p.ut < s.Start - 1e-6 || p.ut > s.End + 1e-6) continue;
                    if (!string.Equals(p.bodyName, c.Body, StringComparison.Ordinal)) continue;
                    points.Add(new MeasuredCopy.Sample(p.ut, p.latitude, p.longitude, p.altitude));
                }
            }
            if (points.Count == 0) return false;
            var events = new List<double>();
            foreach (Recording r in recs)
                if (r?.PartEvents != null)
                    foreach (PartEvent e in r.PartEvents)
                        if (IsThrustEvent(e.eventType)
                            && e.ut >= c.Start - MeasureEventWindowSeconds && e.ut <= c.End + MeasureEventWindowSeconds)
                            events.Add(e.ut);
            events.Sort();
            var body = new MeasuredCopy.BodyConstants(f.Radius, f.GravParameter, f.RotationPeriod);
            MeasuredCopy.TryMeasureCoast(points, c.Start, c.End, events, body, out MeasuredCopy.CoastMeasurement m);
            if (!m.HasFirst && !m.HasLast) return false;
            first = ReadMeasured(m.HasFirst ? m.First : m.Last, f);
            last = ReadMeasured(m.HasLast ? m.Last : m.First, f);
            return true;
        }

        internal static bool IsThrustEvent(PartEventType t)
            => t == PartEventType.EngineIgnited || t == PartEventType.EngineShutdown
            || t == PartEventType.EngineThrottle || t == PartEventType.RCSActivated
            || t == PartEventType.RCSStopped || t == PartEventType.RCSThrottle;

        /// <summary>The two-axis facts of a measured orbit (frozen copy of
        /// MissionPhaseAnalyzer.FromMeasured): every threshold read with the radius margin, a
        /// reading inside the margin leaves that axis unknown. The live reading deliberately
        /// moved on on 2026-12-08 (todo PROFILE-STEP3-REVIEW-LEFTOVERS items 1 and 2: UnderFloor
        /// inside the surface margin on an air body, the near-parabolic energy band) and
        /// version 4 keeps this old one; SplitRuleV4FactLayerPinTests pins both
        /// divergences.</summary>
        internal static MeasuredFact ReadMeasured(MeasuredCopy.Elements m, Body f)
        {
            var o = new MeasuredFact
            {
                Sma = m.SemiMajorAxis, PeriapsisRadius = m.PeriapsisRadius, ApoapsisRadius = m.ApoapsisRadius,
                Closed = m.Closed,
            };
            if (!f.Known) return o;
            double soi = double.IsNaN(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
            MeasuredCopy.MarginReading apVsSoi = MeasuredCopy.CompareRadius(m.ApoapsisRadius, soi);
            if (!m.Closed || apVsSoi == MeasuredCopy.MarginReading.Above) o.Energy = Energy.Escaping;
            else if (apVsSoi == MeasuredCopy.MarginReading.Below) o.Energy = Energy.Bound;
            MeasuredCopy.MarginReading peVsSurface = MeasuredCopy.CompareRadius(m.PeriapsisRadius, f.Radius);
            MeasuredCopy.MarginReading peVsFloor = MeasuredCopy.CompareRadius(m.PeriapsisRadius, f.Floor);
            if (peVsSurface == MeasuredCopy.MarginReading.Below) o.Periapsis = Periapsis.SubSurface;
            else if (peVsFloor == MeasuredCopy.MarginReading.Above) o.Periapsis = Periapsis.Clear;
            else if (peVsSurface == MeasuredCopy.MarginReading.Above && peVsFloor == MeasuredCopy.MarginReading.Below)
                o.Periapsis = Periapsis.InAir;
            return o;
        }
    }
}
