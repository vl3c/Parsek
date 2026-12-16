using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Why the watch warp cap holds (design-far-watch.md 8.6).</summary>
    internal enum WatchWarpCapReason
    {
        None = 0,
        // The moments first: when two stretches overlap, the message names the moment.
        Docking,
        Undocking,
        EvaExit,
        Boarding,
        // Then what the ghost is doing.
        InAtmosphere,
        MovingOnSurface,
        LowFlight,
        Suborbital,
    }

    /// <summary>The body facts the cap reads, plain values so the decision is pure.</summary>
    internal struct WatchWarpCapBody
    {
        internal string Name;
        internal double Radius;
        internal double GravParameter;
        internal bool HasAtmosphere;
        internal double AtmosphereDepth;
        /// <summary>
        /// The height below which a suborbital path is capped: stock's own altitude limit for
        /// 10,000x warp on this body (<c>timeWarpAltitudeLimits[6]</c>, the pre-mod snapshot).
        /// </summary>
        internal double LowLineAltitude;
        /// <summary>
        /// A path whose lowest point is under this height comes back down: the atmosphere's top,
        /// or on an airless world its highest terrain.
        /// </summary>
        internal double GroundLineAltitude;
        internal bool Rotates;
        internal double RotationPeriod;
        internal double InitialRotationDegrees;
    }

    /// <summary>One stretch of a recording during which the cap holds (recording UT).</summary>
    internal struct WatchWarpCapInterval
    {
        internal double StartUT;
        internal double EndUT;
        internal WatchWarpCapReason Reason;
        internal string BodyName;
    }

    /// <summary>A docking, undocking, EVA exit or boarding moment of the watched recording.</summary>
    internal struct WatchWarpCapMoment
    {
        internal double UT;
        internal WatchWarpCapReason Reason;
    }

    /// <summary>Where the watched ghost stands against the cap at one recording UT.</summary>
    internal struct WatchWarpCapWindow
    {
        /// <summary>The reason the cap holds now, or None.</summary>
        internal WatchWarpCapReason Now;
        internal string NowBody;
        /// <summary>Recording seconds until the next capped stretch starts (0 inside one, NaN when none is ahead).</summary>
        internal double SecondsToCap;
        /// <summary>The reason of the next capped stretch (the current one when inside).</summary>
        internal WatchWarpCapReason Next;
        internal string NextBody;
        internal bool HasCap => !double.IsNaN(SecondsToCap);
    }

    /// <summary>
    /// The watch warp cap (owner rulings 2026-12-13, design-far-watch.md 8.6), pure. While the
    /// player watches a ghost (near watch, far watch, Mission Rewatch and its Profile jumps),
    /// time warp goes no faster than <see cref="CapRate"/> through the parts of a flight worth
    /// seeing: take-off and landing (in an atmosphere, low flight over an airless world, a
    /// suborbital path under stock's own 10,000x line), moving on the ground or water, and a
    /// window around each docking, undocking, EVA exit and boarding. Everything else (resting on
    /// the ground, any orbit however low, an escape, a transfer, a long EVA drift) warps at any
    /// rate. The stretches are read from the watched recording, so the cap can start before
    /// the stretch does, one rung at a time, the way stock's own warp-to slows down.
    /// </summary>
    internal static class WatchWarpCap
    {
        internal const string Tag = "WatchWarpCap";
        /// <summary>The highest rate allowed during a capped stretch (owner, 2026-12-15: 100x, was 1000x).</summary>
        internal const double CapRate = 100.0;
        /// <summary>Game seconds the cap holds before and after a docking, undocking, EVA exit or boarding.</summary>
        internal const double MomentWindowSeconds = 120.0;
        /// <summary>Stock's warp-rate index whose altitude limit is the suborbital low line (10,000x in stock's table).</summary>
        internal const int StockLowLineRateIndex = 6;
        /// <summary>A physics-sampled coast is judged at most this often (game seconds).</summary>
        internal const double SampleStrideSeconds = 2.0;
        /// <summary>The most periapsis passes one orbit segment is walked for.</summary>
        internal const int MaxDipsPerSegment = 64;
        /// <summary>Real seconds each rung above the cap runs before the next step down toward a stretch.</summary>
        internal const double StepHoldRealSeconds = 1.0;
        /// <summary>How long the message stays (stock's own warp message: 3 s).</summary>
        internal const float MessageSeconds = 3f;

        private const double TwoPi = 2.0 * Math.PI;

        /// <summary>
        /// True when a rate request steps down from a rung the cap no longer allows: that step
        /// must be instant, because stock's eased step spends about 1 s of real time near the
        /// old rate (from 100000x that is some 50000 game seconds past the stretch's start).
        /// </summary>
        internal static bool ForceInstantStepDown(int currentIndex, int allowedIndex, int requestedIndex)
        {
            return currentIndex > allowedIndex && requestedIndex < currentIndex;
        }

        /// <summary>
        /// Adds the stretches of the piece the watch hands over to (the next chain piece or branch
        /// child) that start at or after the watched piece's end, so a rest or an orbit that is its
        /// own row still sees the next row's take-off, descent or moment coming. A stretch of the
        /// next piece that starts before the hand-over is clipped to it. Returns how many were added.
        /// </summary>
        internal static int AppendNextPieceIntervals(List<WatchWarpCapInterval> intervals,
            IList<WatchWarpCapInterval> nextPiece, double handOverUT)
        {
            if (intervals == null || nextPiece == null || double.IsNaN(handOverUT))
                return 0;
            int added = 0;
            for (int i = 0; i < nextPiece.Count; i++)
            {
                WatchWarpCapInterval iv = nextPiece[i];
                if (!(iv.EndUT > handOverUT))
                    continue;
                if (iv.StartUT < handOverUT)
                    iv.StartUT = handOverUT;
                intervals.Add(iv);
                added++;
            }
            return added;
        }

        /// <summary>
        /// True when stock is still easing down from above the allowed rung although its index
        /// already reads that rung or a lower one (an eased step that started before the cap
        /// tightened): the cap then finishes the step at once, at stock's own target rung. Only while a cap is in force (the allowed rung is
        /// below the top), so an ordinary climb or a free warp is never touched.
        /// </summary>
        internal static bool ShouldFinishEasedStepDown(float liveRate, int currentIndex, int allowedIndex, IList<float> rates)
        {
            if (rates == null || allowedIndex < 0 || allowedIndex >= rates.Count - 1 || currentIndex > allowedIndex)
                return false;
            return liveRate > rates[allowedIndex] * 1.001f + 0.001f;
        }

        /// <summary>
        /// The cap's rung: the one nearest <see cref="CapRate"/> by ratio, the lower one on a tie
        /// (0 for a missing ladder). On stock's ladder that is 100x itself; on a modded ladder with
        /// no 100x step (BetterTimeWarp's five-step 1, 5, 25, 125, ...) it is 125x, not 25x.
        /// </summary>
        internal static int CapIndex(IList<float> rates)
        {
            int cap = 0;
            if (rates == null)
                return 0;
            double best = double.MaxValue;
            for (int k = 1; k < rates.Count; k++)
            {
                if (!(rates[k] > 0.0))
                    continue;
                double distance = Math.Abs(Math.Log(rates[k] / CapRate));
                if (distance < best - 1e-9)
                {
                    best = distance;
                    cap = k;
                }
            }
            return cap;
        }

        /// <summary>
        /// The highest rung allowed now: the top of the ladder when no capped stretch is ahead,
        /// the cap inside one, and before one the stepped slowdown
        /// (<see cref="WarpLadder.SteppedRateIndex"/>, each rung above the cap held
        /// <see cref="StepHoldRealSeconds"/>, no ease: a cap step is instant) that brings the
        /// rate down to the cap by the stretch's start.
        /// </summary>
        internal static int AllowedRateIndex(WatchWarpCapWindow window, IList<float> rates, double tickRealS)
        {
            if (rates == null || rates.Count == 0)
                return 0;
            int top = rates.Count - 1;
            if (!window.HasCap)
                return top;
            return WarpLadder.SteppedRateIndex(window.SecondsToCap, rates, top, CapIndex(rates),
                StepHoldRealSeconds, 0.0, tickRealS);
        }

        /// <summary>
        /// The cap at recording UT <paramref name="ut"/> over the recording's stretches: the
        /// reason now (the stretch containing it, moments first), else the seconds to the next one.
        /// </summary>
        internal static WatchWarpCapWindow WindowAt(IList<WatchWarpCapInterval> intervals, double ut)
        {
            var w = new WatchWarpCapWindow { SecondsToCap = double.NaN };
            if (intervals == null || double.IsNaN(ut))
                return w;
            double nextStart = double.NaN;
            for (int i = 0; i < intervals.Count; i++)
            {
                WatchWarpCapInterval iv = intervals[i];
                if (ut >= iv.StartUT && ut < iv.EndUT)
                {
                    if (w.Now == WatchWarpCapReason.None || iv.Reason < w.Now)
                    {
                        w.Now = iv.Reason;
                        w.NowBody = iv.BodyName;
                    }
                }
                else if (iv.StartUT > ut && (double.IsNaN(nextStart) || iv.StartUT < nextStart))
                {
                    nextStart = iv.StartUT;
                    w.Next = iv.Reason;
                    w.NextBody = iv.BodyName;
                }
            }
            if (w.Now != WatchWarpCapReason.None)
            {
                w.SecondsToCap = 0.0;
                w.Next = w.Now;
                w.NextBody = w.NowBody;
            }
            else if (!double.IsNaN(nextStart))
            {
                w.SecondsToCap = nextStart - ut;
            }
            return w;
        }

        /// <summary>
        /// Every capped stretch of one recording: its track sections by what the ghost does there
        /// (in an atmosphere, moving on the surface, low over an airless world, a suborbital coast
        /// under the low line), its predicted tail past the last section, and a window of
        /// <see cref="MomentWindowSeconds"/> around each moment. <paramref name="bodyOf"/> answers
        /// null for a body it does not know; such a coast is not capped.
        /// </summary>
        internal static List<WatchWarpCapInterval> BuildIntervals(IList<TrackSection> sections,
            IList<OrbitSegment> orbitSegments, IList<WatchWarpCapMoment> moments,
            Func<string, WatchWarpCapBody?> bodyOf)
        {
            var result = new List<WatchWarpCapInterval>();
            double lastSectionEnd = double.NegativeInfinity;
            if (sections != null)
            {
                for (int i = 0; i < sections.Count; i++)
                {
                    TrackSection s = sections[i];
                    if (!(s.endUT > s.startUT))
                        continue;
                    if (s.endUT > lastSectionEnd)
                        lastSectionEnd = s.endUT;
                    AddSection(result, s, bodyOf);
                }
            }
            if (orbitSegments != null)
            {
                for (int i = 0; i < orbitSegments.Count; i++)
                {
                    OrbitSegment seg = orbitSegments[i];
                    if (!seg.isPredicted || seg.endUT <= lastSectionEnd)
                        continue;
                    double from = Math.Max(seg.startUT, lastSectionEnd);
                    AddSegmentDips(result, seg, from, seg.endUT, bodyOf);
                }
            }
            if (moments != null)
            {
                for (int i = 0; i < moments.Count; i++)
                {
                    WatchWarpCapMoment m = moments[i];
                    if (double.IsNaN(m.UT) || double.IsInfinity(m.UT) || m.Reason == WatchWarpCapReason.None)
                        continue;
                    result.Add(new WatchWarpCapInterval
                    {
                        StartUT = m.UT - MomentWindowSeconds,
                        EndUT = m.UT + MomentWindowSeconds,
                        Reason = m.Reason,
                    });
                }
            }
            return result;
        }

        /// <summary>The recording UT the first stretch starts at, for the log (NaN with none).</summary>
        internal static double FirstStretchUT(IList<WatchWarpCapInterval> intervals)
        {
            double first = double.NaN;
            for (int i = 0; intervals != null && i < intervals.Count; i++)
                if (!(intervals[i].StartUT >= first))
                    first = intervals[i].StartUT;
            return first;
        }

        private static void AddSection(List<WatchWarpCapInterval> result, TrackSection s,
            Func<string, WatchWarpCapBody?> bodyOf)
        {
            string body = SectionBodyName(s);
            switch (s.environment)
            {
                case SegmentEnvironment.Atmospheric:
                    Add(result, s.startUT, s.endUT, WatchWarpCapReason.InAtmosphere, body);
                    return;
                case SegmentEnvironment.SurfaceMobile:
                    Add(result, s.startUT, s.endUT, WatchWarpCapReason.MovingOnSurface, body);
                    return;
                case SegmentEnvironment.Approach:
                    Add(result, s.startUT, s.endUT, WatchWarpCapReason.LowFlight, body);
                    return;
                case SegmentEnvironment.ExoBallistic:
                case SegmentEnvironment.ExoPropulsive:
                    break;
                default:
                    return;
            }
            if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
            {
                if (s.checkpoints == null)
                    return;
                for (int i = 0; i < s.checkpoints.Count; i++)
                {
                    OrbitSegment seg = s.checkpoints[i];
                    double from = Math.Max(seg.startUT, s.startUT);
                    double to = Math.Min(seg.endUT, s.endUT);
                    if (to > from)
                        AddSegmentDips(result, seg, from, to, bodyOf);
                }
                return;
            }
            // A Relative stretch is flown beside another vessel: its frames are offsets from that
            // vessel, and its own path is the body-fixed shadow recorded with them. Without one
            // (fewer than two samples) only the moments around a docking cover it.
            AddSampledCoast(result, s,
                s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames, bodyOf);
        }

        private static string SectionBodyName(TrackSection s)
        {
            if (s.frames != null && s.frames.Count > 0 && !string.IsNullOrEmpty(s.frames[0].bodyName))
                return s.frames[0].bodyName;
            if (s.checkpoints != null && s.checkpoints.Count > 0)
                return s.checkpoints[0].bodyName;
            if (s.bodyFixedFrames != null && s.bodyFixedFrames.Count > 0)
                return s.bodyFixedFrames[0].bodyName;
            return null;
        }

        private static void Add(List<WatchWarpCapInterval> result, double start, double end,
            WatchWarpCapReason reason, string body)
        {
            if (!(end > start))
                return;
            // A stretch that continues the previous one of the same reason extends it.
            int last = result.Count - 1;
            if (last >= 0 && result[last].Reason == reason && result[last].BodyName == body
                && start <= result[last].EndUT && end > result[last].EndUT)
            {
                WatchWarpCapInterval iv = result[last];
                iv.EndUT = end;
                result[last] = iv;
                return;
            }
            result.Add(new WatchWarpCapInterval { StartUT = start, EndUT = end, Reason = reason, BodyName = body });
        }

        /// <summary>
        /// Whether a conic comes back down: closed or open, its lowest point is under the body's
        /// ground line (the atmosphere's top, or the highest terrain of an airless world).
        /// </summary>
        internal static bool IsSuborbital(FarWatchConic c, WatchWarpCapBody body)
        {
            if (!FarWatchConicMath.IsUsable(c))
                return false;
            return FarWatchConicMath.PeriapsisRadius(c) < body.Radius + Math.Max(0.0, body.GroundLineAltitude);
        }

        /// <summary>
        /// The stretches of one orbit segment, between <paramref name="from"/> and
        /// <paramref name="to"/>, where a path that comes back down is under the body's low line.
        /// An orbit (its lowest point above the ground line) and an escape that never comes down
        /// add nothing.
        /// </summary>
        internal static void AddSegmentDips(List<WatchWarpCapInterval> result, OrbitSegment seg, double from,
            double to, Func<string, WatchWarpCapBody?> bodyOf)
        {
            WatchWarpCapBody? found = bodyOf != null ? bodyOf(seg.bodyName) : null;
            if (!found.HasValue || !(to > from))
                return;
            WatchWarpCapBody body = found.Value;
            FarWatchConic c = FarWatchConicMath.FromSegment(seg, body.GravParameter);
            if (!IsSuborbital(c, body))
                return;
            double rLow = body.Radius + body.LowLineAltitude;
            double a = c.SemiMajorAxis;
            double e = c.Eccentricity;
            double n = FarWatchConicMath.MeanMotion(c);
            if (!(n > 0.0))
                return;
            double ms;
            if (e < 1.0)
            {
                double cosE = (1.0 - rLow / a) / e;
                if (e <= 0.0 || cosE <= -1.0)
                {
                    // The whole conic sits under the low line.
                    Add(result, from, to, WatchWarpCapReason.Suborbital, seg.bodyName);
                    return;
                }
                if (cosE >= 1.0)
                    return;
                double es = Math.Acos(cosE);
                ms = es - e * Math.Sin(es);
                double mFrom = FarWatchConicMath.MeanAnomalyAt(c, from);
                long k = (long)Math.Floor((mFrom + ms) / TwoPi);
                for (int pass = 0; pass < MaxDipsPerSegment; pass++, k++)
                {
                    double center = from + (TwoPi * k - mFrom) / n;
                    double start = center - ms / n;
                    if (start >= to)
                        break;
                    double end = center + ms / n;
                    Add(result, Math.Max(start, from), Math.Min(end, to), WatchWarpCapReason.Suborbital, seg.bodyName);
                }
                return;
            }
            // An open path: one dip around its periapsis.
            double coshF = (1.0 - rLow / a) / e;
            if (coshF <= 1.0)
                return;
            double f = Math.Log(coshF + Math.Sqrt(coshF * coshF - 1.0));
            ms = e * Math.Sinh(f) - f;
            double m0 = FarWatchConicMath.MeanAnomalyAt(c, from);
            double peUT = from - m0 / n;
            Add(result, Math.Max(peUT - ms / n, from), Math.Min(peUT + ms / n, to),
                WatchWarpCapReason.Suborbital, seg.bodyName);
        }

        /// <summary>
        /// A physics-sampled coast: every <see cref="SampleStrideSeconds"/>, the two-body arc
        /// through two samples (positions turned from the body's surface frame into a frame that
        /// does not turn with it) says whether the path comes back down; such a stretch under the
        /// low line is capped. <paramref name="frames"/> are the section's body-fixed samples: its
        /// own frames when Absolute, its <c>bodyFixedFrames</c> when Relative.
        /// </summary>
        private static void AddSampledCoast(List<WatchWarpCapInterval> result, TrackSection s,
            List<TrajectoryPoint> frames, Func<string, WatchWarpCapBody?> bodyOf)
        {
            if (frames == null || frames.Count < 2 || bodyOf == null)
                return;
            int prev = 0;
            for (int i = 1; i < frames.Count; i++)
            {
                TrajectoryPoint p0 = frames[prev];
                TrajectoryPoint p1 = frames[i];
                double dt = p1.ut - p0.ut;
                if (dt < SampleStrideSeconds && i < frames.Count - 1)
                    continue;
                prev = i;
                if (!(dt > 0.0) || p0.bodyName != p1.bodyName)
                    continue;
                WatchWarpCapBody? found = bodyOf(p1.bodyName);
                if (!found.HasValue)
                    continue;
                WatchWarpCapBody body = found.Value;
                if (!(p1.altitude < body.LowLineAltitude) && !(p0.altitude < body.LowLineAltitude))
                    continue;
                Vector3d r0 = InertialPosition(p0, body);
                Vector3d r1 = InertialPosition(p1, body);
                Vector3d v;
                double miss;
                if (!FarWatchConicMath.TryFitFollowVelocity(r0, r1, dt, body.GravParameter, false, Vector3d.zero, out v, out miss))
                    v = (r1 - r0) / dt;
                FarWatchConic c;
                if (!FarWatchConicMath.TryFromStateVector(r1, v, body.GravParameter, p1.ut, body.Name, out c))
                    continue;
                if (IsSuborbital(c, body))
                    Add(result, Math.Max(p0.ut, s.startUT), Math.Min(p1.ut, s.endUT), WatchWarpCapReason.Suborbital, body.Name);
            }
        }

        /// <summary>
        /// A body-fixed sample (latitude, longitude, altitude) as a position in a frame that does
        /// not turn with the body: longitude plus the body's rotation angle at the sample's UT
        /// (<c>initialRotation + 360 ut / rotationPeriod</c>). Any such frame serves, because only
        /// the conic's shape is read.
        /// </summary>
        internal static Vector3d InertialPosition(TrajectoryPoint p, WatchWarpCapBody body)
        {
            double turn = body.Rotates && body.RotationPeriod > 0.0
                ? body.InitialRotationDegrees + 360.0 * p.ut / body.RotationPeriod
                : body.InitialRotationDegrees;
            double lat = p.latitude * Math.PI / 180.0;
            double lon = (p.longitude + turn) * Math.PI / 180.0;
            double r = body.Radius + p.altitude;
            return new Vector3d(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Sin(lat), r * Math.Cos(lat) * Math.Sin(lon));
        }

        /// <summary>
        /// The message when the cap refuses or lowers the warp, in stock's form:
        /// <c>Cannot warp faster than 100x while Kerbal X is flying in the atmosphere</c>, or for
        /// a stretch still ahead <c>Cannot warp faster than 1000x: Kerbal X enters the atmosphere soon</c>.
        /// </summary>
        internal static string FormatMessage(float allowedRate, string vesselName, WatchWarpCapWindow w)
        {
            string rate = allowedRate.ToString("0", CultureInfo.InvariantCulture) + "x";
            string name = string.IsNullOrEmpty(vesselName) ? "the watched vessel" : vesselName;
            if (w.Now != WatchWarpCapReason.None)
                return "Cannot warp faster than " + rate + " while " + Present(w.Now, name, w.NowBody);
            return "Cannot warp faster than " + rate + ": " + Ahead(w.Next, name, w.NextBody);
        }

        private static string Present(WatchWarpCapReason reason, string name, string body)
        {
            switch (reason)
            {
                case WatchWarpCapReason.Docking: return name + " is docking";
                case WatchWarpCapReason.Undocking: return name + " is undocking";
                case WatchWarpCapReason.EvaExit: return "a kerbal is going on EVA";
                case WatchWarpCapReason.Boarding: return "a kerbal is boarding";
                case WatchWarpCapReason.InAtmosphere: return name + " is flying in the atmosphere";
                case WatchWarpCapReason.MovingOnSurface: return name + " is moving on the surface";
                case WatchWarpCapReason.LowFlight:
                    return name + " is flying low" + (string.IsNullOrEmpty(body) ? "" : " over " + body);
                case WatchWarpCapReason.Suborbital: return name + " is on a suborbital path";
                default: return name + " is busy";
            }
        }

        private static string Ahead(WatchWarpCapReason reason, string name, string body)
        {
            switch (reason)
            {
                case WatchWarpCapReason.Docking: return name + " docks soon";
                case WatchWarpCapReason.Undocking: return name + " undocks soon";
                case WatchWarpCapReason.EvaExit: return "a kerbal goes on EVA soon";
                case WatchWarpCapReason.Boarding: return "a kerbal boards soon";
                case WatchWarpCapReason.InAtmosphere: return name + " enters the atmosphere soon";
                case WatchWarpCapReason.MovingOnSurface: return name + " starts moving on the surface soon";
                case WatchWarpCapReason.LowFlight:
                    return name + " flies low" + (string.IsNullOrEmpty(body) ? "" : " over " + body) + " soon";
                case WatchWarpCapReason.Suborbital: return name + " comes down soon";
                default: return name + " needs a slower warp soon";
            }
        }

        /// <summary>The moment a branch point of the watched recording stands for, or None.</summary>
        internal static WatchWarpCapReason MomentReasonFor(BranchPointType type)
        {
            switch (type)
            {
                case BranchPointType.Dock: return WatchWarpCapReason.Docking;
                case BranchPointType.Undock: return WatchWarpCapReason.Undocking;
                case BranchPointType.EVA: return WatchWarpCapReason.EvaExit;
                case BranchPointType.Board: return WatchWarpCapReason.Boarding;
                default: return WatchWarpCapReason.None;
            }
        }

        /// <summary>The moment a part event of the watched recording stands for, or None.</summary>
        internal static WatchWarpCapReason MomentReasonFor(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.Docked: return WatchWarpCapReason.Docking;
                case PartEventType.Undocked: return WatchWarpCapReason.Undocking;
                default: return WatchWarpCapReason.None;
            }
        }

        /// <summary>The log form of a window: <c>now=InAtmosphere</c> or <c>next=Suborbital in=812.4s</c> or <c>none</c>.</summary>
        internal static string Describe(WatchWarpCapWindow w)
        {
            if (w.Now != WatchWarpCapReason.None)
                return "now=" + w.Now + (string.IsNullOrEmpty(w.NowBody) ? "" : " body=" + w.NowBody);
            if (w.HasCap)
                return "next=" + w.Next + " in=" + w.SecondsToCap.ToString("0.0", CultureInfo.InvariantCulture) + "s";
            return "none";
        }
    }
}
