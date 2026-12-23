using System;
using System.Collections.Generic;

namespace Parsek
{
    // The measured orbit tier of the Mission Profile (design-mission-profile.md 4.8.1): for a
    // thrust-free physics coast with no stored elements, the orbit through two recorded POSITIONS
    // and the time between them, the classical two-position problem, solved with UvLambert
    // (single revolution, the short way).
    //
    // Pure: no Unity scene state, no KSP live state, no logging. Every refusal returns a reason
    // string the caller logs; nothing is guessed, a refused coast falls through to the next tier.
    //
    // Frame. A recorded point is body-fixed (lat, lon, alt) at its UT. It is lowered to an
    // inertial position with the sign of TrajectoryMath.BoundaryFrame (inertial longitude =
    // body-fixed longitude + 360 ut / rotationPeriod, z = the polar axis) through the same pure
    // core, BoundaryFrame.BodyFixedCartesian. The body's constant initial rotation is dropped: it
    // turns the whole frame about the polar axis, which moves the node and nothing read here.
    //
    // Never a point VELOCITY (finding F3: stored point velocities are surface-relative near the
    // planet and metres per second off the conic); only positions and times are read.
    //
    // The facts the analyzer reads carry no node, argument of periapsis or anomaly: they never
    // feed the delta-v estimate or CreateSegment / placement. The Lambert state behind them is
    // kept (StatePosition / StateVelocity at StateUT) for one reader only: the map's stay
    // ellipse (design-map-lines-by-section.md 3.5), through
    // MeasuredOrbitStoredFrame.TryToStoredFrameSegment, which adds the body's initial rotation
    // back to the node and lowers the orbit to the stored frame.
    internal static class MeasuredOrbit
    {
        /// <summary>The pair's two points are at least this far apart in time.</summary>
        internal const double MinBaselineSeconds = 60.0;
        /// <summary>... and at most this far.</summary>
        internal const double MaxBaselineSeconds = 300.0;
        /// <summary>A coast whose usable points span more than this gets a second pair from its
        /// start (the orbit the previous maneuver left).</summary>
        internal const double SecondPairSpanSeconds = 600.0;
        /// <summary>A usable point keeps this far from the coast's ends and from any engine or
        /// RCS part event, and is never inside a firing span (<see cref="FiringSpan"/>).</summary>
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

        /// <summary>The most RCS firing (seconds at full power, each firing counted at its peak
        /// power) that may lie between an end of a coast and the pair its orbit is read from:
        /// attitude taps, whose push stays inside the 1 % margin. More, or any engine firing, and
        /// the pair is on the far side of a burn.</summary>
        internal const double MaxTapSecondsBesidePair = 2.0;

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
        internal const string RefuseAcrossFiring = "across-a-firing";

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

        /// <summary>A stretch in which an engine or RCS module was firing, from its start event
        /// to its stop event (<see cref="BuildFiringSpans"/>; its last event when no stop
        /// followed). Every point inside one is a burn, never a coast.</summary>
        internal struct FiringSpan
        {
            public double StartUT;
            public double EndUT;
            /// <summary>An engine fired in it (false: RCS only).</summary>
            public bool Engine;
            /// <summary>The highest power (0 to 1) an event of it carries.</summary>
            public double PeakPower;

            public FiringSpan(double startUT, double endUT, bool engine = false, double peakPower = 1.0)
            {
                StartUT = startUT;
                EndUT = endUT;
                Engine = engine;
                PeakPower = peakPower;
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
            /// <summary>The pair's first position and the Lambert velocity there, at
            /// <see cref="StateUT"/>, in the measurement frame (z = the polar axis, the body's
            /// initial rotation dropped). Read only by <see cref="MeasuredOrbitStoredFrame.TryToStoredFrameSegment"/>.</summary>
            public bool HasState;
            public double StateUT;
            public Vector3d StatePosition;
            public Vector3d StateVelocity;
        }

        /// <summary>What one coast gives: the orbit near its start and near its end. With one
        /// pair (usable span up to <see cref="SecondPairSpanSeconds"/>) both slots hold the same
        /// measurement, unless a firing cuts the coast (<see cref="CutByFiring"/>). A slot that is not <c>Has*</c> carries its refusal reason.</summary>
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
            /// <summary>Points inside the coast dropped only because they lie in a firing span
            /// (clear of every event, so without the spans they would be measured).</summary>
            public int BurnPoints;
            /// <summary>A firing lies inside the coast: each slot was measured on its own side of
            /// it, so a slot that was refused is an unknown orbit, never the other slot's.</summary>
            public bool CutByFiring;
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
        /// null). <paramref name="firingSpans"/> are the line's firing spans
        /// (<see cref="BuildFiringSpans"/>, may be null): no point inside one is used, however far
        /// it lies from the span's events, so a long steady burn, RCS or engine, is never
        /// measured as part of a coast. The pair rules of 4.8.1 pick one or two pairs; each is
        /// solved and checked. A firing inside the coast cuts it: the first slot is read from the
        /// first firing-free stretch and the last slot from the last one
        /// (<see cref="TryMeasureSide"/>). Returns true when at least one slot was measured.
        /// </summary>
        internal static bool TryMeasureCoast(
            IList<Sample> points, double coastStartUT, double coastEndUT, IList<double> eventUTs,
            BodyConstants body, out CoastMeasurement result, IList<FiringSpan> firingSpans = null)
        {
            result = default(CoastMeasurement);
            string bodyRefusal = CheckBody(body);
            if (bodyRefusal != null)
            {
                result.FirstRefusal = result.LastRefusal = bodyRefusal;
                return false;
            }

            List<Sample> usable = SelectUsable(points, coastStartUT, coastEndUT, eventUTs, firingSpans,
                out result.BurnPoints);
            result.UsablePoints = usable.Count;
            if (usable.Count < 2)
            {
                result.FirstRefusal = result.LastRefusal = RefuseNoUsablePoints;
                return false;
            }

            List<FiringSpan> cuts = SpansInside(MergedSpans(firingSpans), coastStartUT, coastEndUT);
            if (cuts.Count == 0)
                return MeasureStretch(usable, body, ref result);
            result.CutByFiring = true;
            var whole = new CoastMeasurement();
            MeasureStretch(usable, body, ref whole);
            result.HasFirst = TryMeasureSide(usable, coastStartUT, coastEndUT, cuts, true, whole, body,
                out result.First, out result.FirstRefusal);
            result.HasLast = TryMeasureSide(usable, coastStartUT, coastEndUT, cuts, false, whole, body,
                out result.Last, out result.LastRefusal);
            result.TwoPairs = result.HasFirst && result.HasLast && result.First.StartUT != result.Last.StartUT;
            return result.HasFirst || result.HasLast;
        }

        // The spans that overlap the coast's open interval, in order.
        private static List<FiringSpan> SpansInside(FiringSpan[] merged, double startUT, double endUT)
        {
            var inside = new List<FiringSpan>();
            if (merged == null) return inside;
            for (int i = 0; i < merged.Length; i++)
                if (merged[i].StartUT < endUT && merged[i].EndUT > startUT) inside.Add(merged[i]);
            return inside;
        }

        /// <summary>
        /// The orbit on one side of a coast that holds firings (<paramref name="cuts"/>, merged and
        /// sorted), read in this order:
        /// - from the firing-free stretch at that end (a firing under way at the end itself belongs
        ///   to the maneuver beside it);
        /// - when that stretch is too short, from a pair of the coast as a whole
        ///   (<paramref name="whole"/>) with nothing but RCS taps between it and the end
        ///   (<see cref="FiringSecondsBetween"/>). A firing inside that pair is judged by the pair's
        ///   own half-arc check, so a pair that holds one and has no midpoint is refused.
        /// Otherwise the side is unknown.
        /// </summary>
        private static bool TryMeasureSide(
            List<Sample> usable, double coastStartUT, double coastEndUT, List<FiringSpan> cuts,
            bool atStart, CoastMeasurement whole, BodyConstants body, out Elements elements, out string refusal)
        {
            double lo = coastStartUT, hi = coastEndUT;
            if (atStart)
            {
                int k = 0;
                while (k < cuts.Count && cuts[k].StartUT <= lo) lo = cuts[k++].EndUT;
                if (k < cuts.Count) hi = cuts[k].StartUT;
            }
            else
            {
                int k = cuts.Count - 1;
                while (k >= 0 && cuts[k].EndUT >= hi) hi = cuts[k--].StartUT;
                if (k >= 0) lo = cuts[k].EndUT;
            }
            List<Sample> points = Between(usable, lo + EdgeClearanceSeconds, hi - EdgeClearanceSeconds);
            var own = new CoastMeasurement();
            if (points.Count >= 2 && MeasureStretch(points, body, ref own))
            {
                elements = (atStart ? own.HasFirst : !own.HasLast) ? own.First : own.Last;
                refusal = null;
                return true;
            }

            refusal = whole.HasFirst || whole.HasLast ? RefuseAcrossFiring
                : atStart ? whole.FirstRefusal : whole.LastRefusal;
            double end = atStart ? lo : hi;
            for (int slot = 0; slot < 2; slot++)
            {
                bool first = atStart == (slot == 0);
                if (!(first ? whole.HasFirst : whole.HasLast)) continue;
                elements = first ? whole.First : whole.Last;
                if (double.IsNaN(elements.HalfArcRelInvSma)
                    && FiringSecondsBetween(cuts, elements.StartUT, elements.EndUT) > 0.0) continue;
                double beside = atStart
                    ? FiringSecondsBetween(cuts, end, elements.StartUT)
                    : FiringSecondsBetween(cuts, elements.EndUT, end);
                if (beside > MaxTapSecondsBesidePair) continue;
                refusal = null;
                return true;
            }
            elements = default(Elements);
            return false;
        }

        // The firing inside [fromUT, toUT], in seconds at full power; +infinity when an engine
        // fired there.
        private static double FiringSecondsBetween(List<FiringSpan> cuts, double fromUT, double toUT)
        {
            double fired = 0.0;
            for (int i = 0; i < cuts.Count; i++)
            {
                double overlap = Math.Min(cuts[i].EndUT, toUT) - Math.Max(cuts[i].StartUT, fromUT);
                if (overlap < 0.0) continue;
                if (cuts[i].Engine) return double.PositiveInfinity;
                fired += overlap * cuts[i].PeakPower;
            }
            return fired;
        }

        // The sorted usable points with a UT in [fromUT, toUT].
        private static List<Sample> Between(List<Sample> usable, double fromUT, double toUT)
        {
            int lo = 0, hi = usable.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (usable[mid].UT < fromUT) lo = mid + 1;
                else hi = mid;
            }
            int end = lo;
            while (end < usable.Count && usable[end].UT <= toUT) end++;
            return usable.GetRange(lo, end - lo);
        }

        // One firing-free stretch by the pair rules: a slot alone serves both where one pair does.
        private static bool MeasureStretch(List<Sample> usable, BodyConstants body, ref CoastMeasurement result)
        {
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
        /// coast's ends and from every event, outside every firing span (both ends included),
        /// sorted by UT, equal UTs de-duplicated (the later entry in <paramref name="points"/>
        /// wins, as the line's piece de-duplication does).
        /// </summary>
        internal static List<Sample> SelectUsable(
            IList<Sample> points, double coastStartUT, double coastEndUT, IList<double> eventUTs,
            IList<FiringSpan> firingSpans = null)
            => SelectUsable(points, coastStartUT, coastEndUT, eventUTs, firingSpans, out _);

        private static List<Sample> SelectUsable(
            IList<Sample> points, double coastStartUT, double coastEndUT, IList<double> eventUTs,
            IList<FiringSpan> firingSpans, out int burnPoints)
        {
            burnPoints = 0;
            if (points == null) return new List<Sample>();
            double[] events = SortedEvents(eventUTs);
            FiringSpan[] spans = MergedSpans(firingSpans);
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
                if (InsideSpan(s.UT, spans))
                {
                    burnPoints++;
                    continue;
                }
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
            elements.StateUT = a.UT;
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
            return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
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

        // ------------------------------------------------------------------ firing spans

        /// <summary>What one engine or RCS event does to its module's firing span.</summary>
        internal enum FiringEdge
        {
            /// <summary>Not an engine or RCS event.</summary>
            None = 0,
            /// <summary>Starts a span (a module already firing keeps its start; an activation of a
            /// module already left on is a restatement and is not read).</summary>
            Open,
            /// <summary>Changes nothing but the span's last event while it is open.</summary>
            Keep,
            /// <summary>Ends an open span; nothing when none is open.</summary>
            Close,
        }

        /// <summary>
        /// The firing spans of a line's part events (one piece after another), read in UT order;
        /// events of equal UT keep the order given, the order the recorders wrote them. Each
        /// engine or RCS module, keyed by kind, part and module index (an engine and an RCS
        /// module may share a pid and an index), fires from its opening event to its closing one
        /// (<see cref="ReadFiringEdge"/>): an engine from an <c>EngineIgnited</c> or an
        /// <c>EngineThrottle</c> at a positive throttle to an <c>EngineShutdown</c> or a zero
        /// throttle, an RCS module from an <c>RCSActivated</c> at a positive power to an
        /// <c>RCSStopped</c> (or a zero <c>RCSThrottle</c>).
        ///
        /// <para>An RCS event opens a span only when it is an <c>RCSActivated</c> with power.
        /// The current recorder writes <c>RCSActivated</c> only for a firing thruster
        /// (<c>FlightRecorder.IsRcsFiring</c>), and <c>RCSThrottle</c> only between it and its
        /// <c>RCSStopped</c>, so a positive <c>RCSThrottle</c> never opens a span there that the
        /// activation did not. An older recorder wrote <c>RCSActivated</c> when the RCS action
        /// group went on, which stock keeps on while the thrusters are silent (decompiled
        /// <c>ModuleRCS.FixedUpdate</c>, KSP 1.12.5), and an <c>RCSThrottle</c> only when the
        /// power moved by 0.05, so a power that fell under that step to nothing wrote no event:
        /// its powers tell when a burst began, never when it ended (fixture
        /// mun-landing-recorded's pod: activated at power 0 at UT 21592.41, 0.424 down to 0.013
        /// in one second at 21772, then silent until 23121, with no <c>RCSStopped</c>). Such a
        /// module's points keep only the 2 s event clearance, as before.</para>
        ///
        /// <para>A span with no closing event ends at its module's last event. The recorder
        /// closes a firing when the module goes quiet and at every recording stop, but a part that
        /// leaves the vessel while firing (a stage dropped before burnout) is dropped with no event
        /// (<c>FlightRecorder.PruneDepartedTrackingKeys</c>); reading it as firing to the end of the
        /// line would drop every later coast. Such a module stays "on" in the events, so every later
        /// optimizer cut writes its activation again
        /// (<c>RecordingOptimizer.BuildTransientStateSeeds</c>). An activation of a module already
        /// left on therefore only restates it: it neither opens a span nor moves the end of one, so
        /// a cut never changes the spans. A real firing across a cut still runs to its own throttle
        /// and stop events. The result is sorted by start and not merged (the reader merges).
        /// Pure.</para>
        /// </summary>
        internal static List<FiringSpan> BuildFiringSpans(IEnumerable<PartEvent> events)
        {
            var spans = new List<FiringSpan>();
            if (events == null) return spans;
            // Only the engine and RCS events, in UT order, ties in the order given (a stable sort).
            var ordered = new List<KeyValuePair<int, PartEvent>>();
            int seq = 0;
            foreach (PartEvent e in events)
            {
                if (ReadFiringEdge(e, out _) != FiringEdge.None && !double.IsNaN(e.ut))
                    ordered.Add(new KeyValuePair<int, PartEvent>(seq, e));
                seq++;
            }
            ordered.Sort((a, b) =>
            {
                int byUt = a.Value.ut.CompareTo(b.Value.ut);
                return byUt != 0 ? byUt : a.Key.CompareTo(b.Key);
            });
            // Per open module: its span's start and its last event.
            var open = new Dictionary<FiringKey, FiringSpan>();
            // Modules left on: activated (an RCS toggle at power 0 included), not stopped since.
            var leftOn = new HashSet<FiringKey>();
            for (int i = 0; i < ordered.Count; i++)
            {
                PartEvent e = ordered[i].Value;
                FiringEdge edge = ReadFiringEdge(e, out bool rcs);
                var key = new FiringKey(rcs, e.partPersistentId, e.moduleIndex);
                bool activation = e.eventType == PartEventType.EngineIgnited
                    || e.eventType == PartEventType.RCSActivated;
                if (edge == FiringEdge.Close)
                    leftOn.Remove(key);
                else if (edge == FiringEdge.Open || activation)
                {
                    bool wasOn = !leftOn.Add(key);
                    if (activation && wasOn) continue;
                }
                bool isOpen = open.TryGetValue(key, out FiringSpan span);
                switch (edge)
                {
                    case FiringEdge.Open:
                        open[key] = isOpen
                            ? new FiringSpan(span.StartUT, e.ut, !rcs, Math.Max(span.PeakPower, e.value))
                            : new FiringSpan(e.ut, e.ut, !rcs, e.value);
                        break;
                    case FiringEdge.Keep:
                        if (isOpen) open[key] = new FiringSpan(span.StartUT, e.ut, !rcs, Math.Max(span.PeakPower, e.value));
                        break;
                    case FiringEdge.Close:
                        if (isOpen)
                        {
                            spans.Add(new FiringSpan(span.StartUT, Math.Max(span.StartUT, e.ut), !rcs, span.PeakPower));
                            open.Remove(key);
                        }
                        break;
                }
            }
            foreach (KeyValuePair<FiringKey, FiringSpan> stillOpen in open)
                spans.Add(stillOpen.Value);
            spans.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            return spans;
        }

        /// <summary>The edge an event is for its module's firing span (see
        /// <see cref="BuildFiringSpans"/>); <paramref name="rcs"/> tells an RCS module from an
        /// engine.</summary>
        internal static FiringEdge ReadFiringEdge(PartEvent e, out bool rcs)
        {
            rcs = false;
            switch (e.eventType)
            {
                case PartEventType.RCSActivated:
                    rcs = true;
                    return e.value > 0f ? FiringEdge.Open : FiringEdge.Keep;
                case PartEventType.RCSThrottle:
                    rcs = true;
                    return e.value > 0f ? FiringEdge.Keep : FiringEdge.Close;
                case PartEventType.RCSStopped:
                    rcs = true;
                    return FiringEdge.Close;
                case PartEventType.EngineIgnited:
                case PartEventType.EngineThrottle:
                    return e.value > 0f ? FiringEdge.Open : FiringEdge.Close;
                case PartEventType.EngineShutdown:
                    return FiringEdge.Close;
                default:
                    return FiringEdge.None;
            }
        }

        private struct FiringKey : IEquatable<FiringKey>
        {
            private readonly bool rcs;
            private readonly uint pid;
            private readonly int moduleIndex;

            public FiringKey(bool rcs, uint pid, int moduleIndex)
            {
                this.rcs = rcs;
                this.pid = pid;
                this.moduleIndex = moduleIndex;
            }

            public bool Equals(FiringKey other)
                => rcs == other.rcs && pid == other.pid && moduleIndex == other.moduleIndex;

            public override bool Equals(object obj) => obj is FiringKey k && Equals(k);

            public override int GetHashCode()
                => unchecked(((int)pid * 397) ^ (moduleIndex * 31) ^ (rcs ? 1 : 0));
        }

        // The spans sorted by start with every overlap or touch merged, so one binary search
        // per point answers; null when there are none.
        private static FiringSpan[] MergedSpans(IList<FiringSpan> firingSpans)
        {
            if (firingSpans == null || firingSpans.Count == 0) return null;
            var sorted = new List<FiringSpan>(firingSpans.Count);
            for (int i = 0; i < firingSpans.Count; i++)
            {
                FiringSpan s = firingSpans[i];
                if (double.IsNaN(s.StartUT) || double.IsNaN(s.EndUT) || s.EndUT < s.StartUT) continue;
                sorted.Add(s);
            }
            if (sorted.Count == 0) return null;
            sorted.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            var merged = new List<FiringSpan>(sorted.Count);
            FiringSpan cur = sorted[0];
            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].StartUT <= cur.EndUT)
                {
                    if (sorted[i].EndUT > cur.EndUT) cur.EndUT = sorted[i].EndUT;
                    cur.Engine |= sorted[i].Engine;
                    cur.PeakPower = Math.Max(cur.PeakPower, sorted[i].PeakPower);
                    continue;
                }
                merged.Add(cur);
                cur = sorted[i];
            }
            merged.Add(cur);
            return merged.ToArray();
        }

        // A binary search per point over the merged spans: the last span starting at or
        // before ut holds it when it has not ended yet.
        private static bool InsideSpan(double ut, FiringSpan[] spans)
        {
            if (spans == null) return false;
            int lo = 0, hi = spans.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (spans[mid].StartUT <= ut)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return found >= 0 && ut <= spans[found].EndUT;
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
            if (!UvLambert.Solve(mu, r1, r2, tof, true, normal, out Vector3d v1, out _))
            {
                refusal = RefuseNoConvergence;
                return false;
            }
            if (!ElementsFromState(r1, v1, mu, out elements))
            {
                refusal = RefuseNotFinite;
                return false;
            }
            elements.HasState = true;
            elements.StatePosition = r1;
            elements.StateVelocity = v1;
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
    }
}
