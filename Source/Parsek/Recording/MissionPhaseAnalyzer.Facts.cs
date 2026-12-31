using System;
using System.Collections.Generic;

namespace Parsek
{
    // Stage 1 (design section 4.3): the line's sections become neutral spans with facts only:
    // regime, body, burns (one definition shared with the version-3 burn cuts), engine time,
    // and the orbit facts at each span end with their evidence tier. No meaning is given here.
    internal static partial class MissionPhaseAnalyzer
    {
        /// <summary>A burn shorter than this with no delta-v reading is an RCS tap.</summary>
        internal const double RcsTapSeconds = 0.5;

        /// <summary>Engine events this far outside a burn's sections still time that burn (the
        /// recorder closes a powered section one sample after ignition).</summary>
        internal const double EngineMatchSeconds = 1.5;

        /// <summary>Two ground-level firings closer than this are one burn (staging gaps).</summary>
        internal const double FloorBurnMergeSeconds = RecordingOptimizer.BurnMergeGapSeconds;

        /// <summary>A coast whose altitude stays within this fraction of its radius ...</summary>
        internal const double HoldTightFraction = 0.001;
        /// <summary>... for at least this long reads as a held, bound and clear orbit (inferred).</summary>
        internal const double HoldTightSeconds = 120.0;
        /// <summary>The looser hold: within this fraction for a quarter of the circular period.</summary>
        internal const double HoldLooseFraction = 0.02;

        internal enum ProfileRegime { Surface = 0, Air, Low, Coast, Burn }

        private enum ItemType { Floor = 0, Coast, Burn }

        private sealed class Sec
        {
            public Recording Rec;
            public TrackSection S;
            public ProfileRegime Regime;
            public string Body;
            public double Start;
            public double End;
            // Past the flown end: a finalizer section, or a span of a predicted conic (4.9).
            public bool Predicted;
            // A hop read as the ground it lies on (ReadGroundHops).
            public bool GroundHop;
            public bool OnRails => S.referenceFrame == ReferenceFrame.OrbitalCheckpoint;
            public bool Relative => S.referenceFrame == ReferenceFrame.Relative;
        }

        private sealed class EngineFiring
        {
            public double Start;
            public double End;
            public readonly List<string> Parts = new List<string>();
        }

        private sealed class FloorBurn
        {
            public double Start;
            public double End;
            public readonly List<string> Parts = new List<string>();
        }

        private sealed class Item
        {
            public ItemType Type;
            public ProfileRegime Regime;
            public int First;
            public int Last;
            public string Body;
            public double Start;
            public double End;

            // Floor.
            public readonly List<FloorBurn> FloorBurns = new List<FloorBurn>();

            // Coast.
            public bool HasElements;
            public bool ElementsFromTerminal;
            public OrbitSegment FirstElements;
            public OrbitSegment LastElements;
            // Measured tier (4.8.1), only when no stored elements: near the coast's start and
            // near its end (one measurement serves both when there is one, unless a firing cuts
            // the coast: then a side that could not be measured is unknown).
            public bool HasMeasuredFirst;
            public bool HasMeasuredLast;
            public MeasuredOrbit.Elements MeasuredFirst;
            public MeasuredOrbit.Elements MeasuredLast;
            public double HeldAltitude = double.NaN;
            public string EncounterBody;
            public bool DirectEncounter;
            public bool EncounterIsExit;
            public ProfileOrbit StartOrbit;
            public ProfileOrbit EndOrbit;
            // A coast between two burns of one maneuver: it decides nothing (4.8.2).
            public bool InsideManeuver;
            // (iv): the ground follows before a revolution, so the coast is falling.
            public bool ForcedFalling;
            // The predicted conic ends the line on the ground with no atmosphere between
            // (4.9 conclusion 5): the coast is falling, structurally.
            public bool PredictedFall;
            public Visit Visit;

            // Burn.
            public double BurnStart;
            public double BurnEnd;
            public bool EngineTimed;
            public readonly List<string> Engines = new List<string>();
            public ProfileOrbit Before;
            public ProfileOrbit After;
            public ProfileBurnKind BurnKind;
            public string BurnRule;
            public bool InTransfer;
            public Maneuver Maneuver;

            // Atmosphere pass membership (Air items entered from space).
            public PassGroup Pass;
            public bool PassStart;
        }

        // ------------------------------------------------------------------ sections

        private static void BuildSections(Ctx ctx)
        {
            double cursor = double.NegativeInfinity;
            string lastBody = null;
            for (int p = 0; p < ctx.Line.Pieces.Count; p++)
            {
                Recording rec = ctx.Line.Pieces[p];
                if (rec?.TrackSections == null) continue;
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection s = rec.TrackSections[i];
                    if (s.source == TrackSectionSource.Predicted) continue;
                    if (double.IsNaN(s.startUT) || double.IsNaN(s.endUT)) continue;
                    // Pieces that share an instant (a chain boundary, a parent and its
                    // continuation) are de-duplicated by UT: the later piece wins.
                    if (s.endUT < cursor - 1e-6) continue;
                    double start = Math.Max(s.startUT, cursor);
                    string body = SectionBody(s) ?? lastBody ?? rec.StartBodyName;
                    var sec = new Sec { Rec = rec, S = s, Body = body, Start = start, End = s.endUT };
                    sec.Regime = RegimeOf(ctx, sec);
                    TrimEarlierSections(ctx, start);
                    ctx.Secs.Add(sec);
                    ctx.SectionView.Add(s);
                    cursor = Math.Max(cursor, s.endUT);
                    if (!string.IsNullOrEmpty(body)) lastBody = body;
                }
            }
            cursor = AppendRecordedConicTail(ctx, cursor, ref lastBody);
            AppendPredictedTail(ctx, cursor, lastBody);
        }

        /// <summary>A vessel off the ground for at most this long between two stretches on it
        /// has not flown.</summary>
        internal const double GroundHopMaxSeconds = 3.0;
        /// <summary>... and for at most this long when the stretch holds no sample at all, so
        /// that nothing shows it left the ground.</summary>
        internal const double UnsampledHopMaxSeconds = 10.0;

        /// <summary>... and for at most this long when it stood or drove on the ground on both sides
        /// and nothing of it fired meanwhile: thrown up over a crest or by its own landing, it did
        /// not fly. In low gravity that takes longer than <see cref="GroundHopMaxSeconds"/> and, at
        /// a rover's speed, farther than a low hop.</summary>
        internal const double UnpoweredHopMaxSeconds = 10.0;

        /// <summary>A low hop (owner ruling 2026-12-26: "Leave low hops out"): off the ground for
        /// less than this between two stretches on it ...</summary>
        internal const double LowHopMaxSeconds = 60.0;
        /// <summary>... with its highest and lowest point within this many metres ...</summary>
        internal const double LowHopMaxHeightMeters = 5.0;
        /// <summary>... and never this far from where it left the ground: a move that long on
        /// wheels has a row of its own.</summary>
        internal const double LowHopMaxMeters = DriveMinMeters;

        // Stock calls a vessel flying as soon as no part of it touches the ground, so a wheel
        // over a bump and the jolt of an undock leave a second of air in a drive. That stretch
        // is read as the ground it lies on, for this reading only: the section keeps its label.
        // The ground has to follow it, and to come before it unless the line starts in it; a
        // vessel lost in the air, and one coming down from space, are not on the ground. A
        // kerbal's jump is left to the EVA rules. A longer stretch in which nothing fired
        // (IsUnpoweredHop) reads the same, and so does one that stays low and near its
        // takeoff (IsLowHop) reads the same: a lander hopping on its engines has not gone anywhere.
        private static void ReadGroundHops(Ctx ctx)
        {
            if (ctx.Line.IsEva) return;
            List<Sec> secs = ctx.Secs;
            for (int i = 0; i < secs.Count; i++)
            {
                if (!IsLowFlight(secs[i])) continue;
                int first = i;
                while (i + 1 < secs.Count && IsLowFlight(secs[i + 1])) i++;
                if (!IsGroundHop(secs, first, i) && !IsUnpoweredHop(ctx, first, i) && !IsLowHop(ctx, first, i)) continue;
                for (int k = first; k <= i; k++)
                {
                    secs[k].Regime = ProfileRegime.Surface;
                    secs[k].Body = secs[i + 1].Body ?? secs[k].Body;
                    secs[k].GroundHop = true;
                }
                ctx.Plan.GroundHops++;
            }
        }

        private static bool IsLowFlight(Sec s)
            => (s.Regime == ProfileRegime.Air || s.Regime == ProfileRegime.Low) && !s.OnRails && !s.Predicted;

        private static bool IsGroundHop(List<Sec> secs, int first, int last)
        {
            if (last + 1 >= secs.Count) return false;
            Sec start = secs[first], ground = secs[last + 1], before = first > 0 ? secs[first - 1] : null;
            if (ground.Regime != ProfileRegime.Surface || !SameBody(start.Body, ground.Body)) return false;
            if (before != null && (before.Regime != ProfileRegime.Surface || !SameBody(before.Body, ground.Body))) return false;
            double seconds = secs[last].End - start.Start;
            bool sampled = false;
            for (int k = first; k <= last; k++) sampled |= HasSamples(secs[k].S);
            if (!sampled) return seconds <= UnsampledHopMaxSeconds;
            // A recording that starts in the air takes its first label at once, and the landing
            // only when the recorder's debounce has passed: the stretch is that much longer than
            // the time in the air. Between two labels of one recording both ends are late alike.
            // The second half of an optimizer cut has no branch point, and no fresh start.
            bool freshStart = before == null
                || (before.Rec != start.Rec && !string.IsNullOrEmpty(start.Rec.ParentBranchPointId));
            if (freshStart)
                seconds -= EnvironmentHysteresis.GetDebounceFor(secs[last].S.environment, ground.S.environment);
            return seconds <= GroundHopMaxSeconds + 1e-6;
        }

        private static bool IsUnpoweredHop(Ctx ctx, int first, int last)
        {
            List<Sec> secs = ctx.Secs;
            if (first == 0 || last + 1 >= secs.Count) return false;
            Sec before = secs[first - 1], ground = secs[last + 1];
            if (before.Regime != ProfileRegime.Surface || ground.Regime != ProfileRegime.Surface) return false;
            if (!SameBody(before.Body, ground.Body) || !SameBody(secs[first].Body, ground.Body)) return false;
            double start = secs[first].Start, end = secs[last].End;
            if (!(end - start <= UnpoweredHopMaxSeconds + 1e-6)) return false;
            foreach (MeasuredOrbit.FiringSpan f in FiringSpans(ctx))
                if (f.StartUT <= end && f.EndUT >= start) return false;
            return true;
        }

        // Between two stretches on the same ground, short, low and near its takeoff, by the
        // recorded body-fixed points alone (an anchor-local offset is no height). A section
        // without such points shows nothing of the kind, and its stretch stays a flight.
        private static bool IsLowHop(Ctx ctx, int first, int last)
        {
            List<Sec> secs = ctx.Secs;
            if (first == 0 || last + 1 >= secs.Count) return false;
            Sec before = secs[first - 1], ground = secs[last + 1];
            if (before.Regime != ProfileRegime.Surface || ground.Regime != ProfileRegime.Surface) return false;
            if (!SameBody(before.Body, ground.Body) || !SameBody(secs[first].Body, ground.Body)) return false;
            if (!(secs[last].End - secs[first].Start < LowHopMaxSeconds)) return false;
            var body = ctx.Facts(ground.Body);
            if (!body.Known) return false;
            TrajectoryPoint takeoff = default(TrajectoryPoint);
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            bool any = false;
            for (int k = first; k <= last; k++)
            {
                List<TrajectoryPoint> points = secs[k].Relative ? secs[k].S.bodyFixedFrames : secs[k].S.frames;
                if (points == null || points.Count == 0) return false;
                for (int i = 0; i < points.Count; i++)
                {
                    TrajectoryPoint p = points[i];
                    if (!any) takeoff = p;
                    any = true;
                    low = Math.Min(low, p.altitude);
                    high = Math.Max(high, p.altitude);
                    if (!(high - low <= LowHopMaxHeightMeters)) return false;
                    if (!(SurfaceMeters(body.Radius, takeoff, p) < LowHopMaxMeters)) return false;
                }
            }
            return true;
        }

        private static bool HoldsGroundHop(Ctx ctx, Item it)
        {
            for (int k = it.First; k <= it.Last && k < ctx.Secs.Count; k++)
                if (ctx.Secs[k].GroundHop) return true;
            return false;
        }

        private static bool HoldsGroundHop(Ctx ctx, double start, double end)
        {
            foreach (Sec s in ctx.Secs)
                if (s.GroundHop && s.Start < end && s.End > start) return true;
            return false;
        }

        private static bool HasSamples(TrackSection s)
            => (s.frames != null && s.frames.Count > 0) || (s.bodyFixedFrames != null && s.bodyFixedFrames.Count > 0);

        // A recorded conic past the last section with no section of its own: a predicted coast
        // a takeover made recorded history (PredictedEndingTakeover's kept coast to the takeover
        // and its takeover after the predicted end clear isPredicted and add no section), or a
        // flat segment suffix a sidecar or session merge kept past the sections. The vessel
        // coasted on it (only an on-rails vessel follows a conic), so it is read as an on-rails
        // coast span with its elements as stored evidence, exactly as the predicted conic was
        // read before the takeover, and the flown end moves to its end (capped at its piece's
        // end). Spans before the last section are left to the sections.
        private static double AppendRecordedConicTail(Ctx ctx, double flownEnd, ref string lastBody)
        {
            if (double.IsInfinity(flownEnd)) return flownEnd;
            var spans = new List<Sec>();
            foreach (Recording rec in ctx.Line.Pieces)
            {
                if (rec?.OrbitSegments == null) continue;
                double endCap = double.IsNaN(rec.EndUT) ? double.PositiveInfinity : rec.EndUT;
                foreach (OrbitSegment seg in rec.OrbitSegments)
                {
                    if (seg.isPredicted || seg.semiMajorAxis == 0 || double.IsNaN(seg.semiMajorAxis)
                        || double.IsNaN(seg.startUT) || double.IsNaN(seg.endUT) || seg.endUT <= flownEnd + 1e-6)
                        continue;
                    var s = new TrackSection
                    {
                        environment = SegmentEnvironment.ExoBallistic,
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                        source = TrackSectionSource.Checkpoint,
                        startUT = seg.startUT,
                        endUT = seg.endUT,
                        checkpoints = new List<OrbitSegment> { seg },
                        minAltitude = float.NaN,
                        maxAltitude = float.NaN,
                    };
                    spans.Add(new Sec
                    {
                        Rec = rec, S = s, Body = seg.bodyName ?? lastBody ?? rec.StartBodyName,
                        Start = seg.startUT, End = endCap < seg.endUT ? endCap : seg.endUT,
                        Regime = ProfileRegime.Coast,
                    });
                }
            }
            spans.Sort((a, b) => a.Start.CompareTo(b.Start));
            double cursor = flownEnd;
            foreach (Sec sec in spans)
            {
                double start = Math.Max(sec.Start, cursor);
                if (sec.End <= start + 1e-6) continue;
                sec.Start = start;
                if (!string.IsNullOrEmpty(sec.Body)) lastBody = sec.Body;
                ctx.Secs.Add(sec);
                ctx.SectionView.Add(sec.S);
                cursor = sec.End;
            }
            return cursor;
        }

        // ------------------------------------------------------------------ predicted tail

        /// <summary>A predicted conic is sampled this often for its atmosphere entry, which is
        /// then bisected.</summary>
        internal const double PredictedTailSampleSeconds = 5.0;

        // The line's end past its last flown section (4.9 conclusion 5): what the finalizer
        // predicted in the last piece, its Predicted sections and its predicted conics, clipped
        // to start at the flown end and to end at the piece's end. A conic of a line that ends
        // on the ground (Destroyed, Landed, Splashed) becomes a coast down to its first
        // descending crossing of the atmosphere top and an atmosphere span from there to its
        // end, so the descent is read back from the predicted entry; on any other ending it
        // stays one coast. The spans are marked predicted; their elements are never stored
        // evidence (FindElements skips isPredicted segments) and their altitudes are not read.
        private static void AppendPredictedTail(Ctx ctx, double flownEnd, string lastBody)
        {
            Recording last = ctx.Line.Pieces[ctx.Line.Pieces.Count - 1];
            if (last == null || double.IsInfinity(flownEnd)) return;
            bool groundEnd = last.TerminalStateValue == TerminalState.Destroyed
                || last.TerminalStateValue == TerminalState.Landed
                || last.TerminalStateValue == TerminalState.Splashed;
            var spans = new List<Sec>();
            if (last.TrackSections != null)
                foreach (TrackSection s in last.TrackSections)
                {
                    if (s.source != TrackSectionSource.Predicted || double.IsNaN(s.startUT) || double.IsNaN(s.endUT)) continue;
                    var sec = new Sec
                    {
                        Rec = last, S = s, Body = SectionBody(s) ?? lastBody ?? last.StartBodyName,
                        Start = s.startUT, End = s.endUT, Predicted = true,
                    };
                    sec.Regime = RegimeOf(ctx, sec);
                    spans.Add(sec);
                }
            if (last.OrbitSegments != null)
                foreach (OrbitSegment seg in last.OrbitSegments)
                    if (seg.isPredicted && seg.semiMajorAxis != 0 && !double.IsNaN(seg.semiMajorAxis)
                        && seg.endUT > flownEnd + 1e-6)
                        AddPredictedConic(ctx, last, seg, Math.Max(seg.startUT, flownEnd), groundEnd, spans);
            spans.Sort((a, b) => a.Start.CompareTo(b.Start));
            double endCap = double.IsNaN(last.EndUT) || last.EndUT <= flownEnd ? double.PositiveInfinity : last.EndUT;
            double cursor = flownEnd;
            bool entered = false;
            foreach (Sec sec in spans)
            {
                double start = Math.Max(sec.Start, cursor), end = Math.Min(sec.End, endCap);
                if (end <= start + 1e-6) continue;
                sec.Start = start;
                sec.End = end;
                // Past a predicted atmosphere entry of a ground ending nothing climbs back out.
                if (entered && sec.Regime == ProfileRegime.Coast) sec.Regime = ProfileRegime.Air;
                if (sec.Regime == ProfileRegime.Air) entered = groundEnd;
                if (!string.IsNullOrEmpty(sec.Body)) lastBody = sec.Body;
                ctx.Secs.Add(sec);
                ctx.SectionView.Add(sec.S);
                cursor = end;
            }
            if (cursor > flownEnd) ctx.Plan.PredictedFromUT = flownEnd;
        }

        // Every phase and sub-phase learns how much of its end is predicted, and every event at
        // or after the flown end is marked predicted (the hover says so).
        private static void MarkPredicted(Ctx ctx)
        {
            double from = ctx.Plan.PredictedFromUT;
            if (double.IsNaN(from)) return;
            MarkPredicted(ctx.Plan.Phases, from);
        }

        private static void MarkPredicted(List<ProfilePhase> phases, double from)
        {
            foreach (ProfilePhase p in phases)
            {
                p.PredictedSeconds = Math.Max(0, p.EndUT - Math.Max(p.StartUT, from));
                foreach (ProfileEvent e in p.Events)
                    e.Predicted = e.UT > from + 1e-6;
                MarkPredicted(p.SubPhases, from);
            }
        }

        private static void AddPredictedConic(Ctx ctx, Recording rec, OrbitSegment seg, double start, bool groundEnd,
            List<Sec> spans)
        {
            double entry = groundEnd ? PredictedEntryUT(ctx, seg, start) : double.NaN;
            if (double.IsNaN(entry) || entry > start + 1e-6)
                spans.Add(PredictedConicSec(rec, seg, start, double.IsNaN(entry) ? seg.endUT : entry, ProfileRegime.Coast));
            if (!double.IsNaN(entry))
                spans.Add(PredictedConicSec(rec, seg, Math.Max(start, entry), seg.endUT, ProfileRegime.Air));
        }

        private static Sec PredictedConicSec(Recording rec, OrbitSegment seg, double start, double end, ProfileRegime regime)
        {
            var s = new TrackSection
            {
                environment = regime == ProfileRegime.Air ? SegmentEnvironment.Atmospheric : SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Predicted,
                startUT = start,
                endUT = end,
                checkpoints = new List<OrbitSegment> { seg },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };
            return new Sec { Rec = rec, S = s, Body = seg.bodyName, Start = start, End = end, Regime = regime, Predicted = true };
        }

        // The first UT at or after `start` where the predicted conic is at or below the
        // atmosphere top of its body (the conic's own radius, so no frame enters); NaN on an
        // airless or unknown body, or when the conic stays above the top over its span.
        private static double PredictedEntryUT(Ctx ctx, OrbitSegment seg, double start)
        {
            var f = ctx.Facts(seg.bodyName);
            if (!f.Known || f.AtmosphereDepth <= 0 || !(f.GravParameter > 0) || seg.endUT <= start) return double.NaN;
            double top = f.Radius + f.AtmosphereDepth;
            if (seg.semiMajorAxis * (1 - seg.eccentricity) >= top) return double.NaN;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    seg, f.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                return double.NaN;
            Func<double, bool> inside = ut => orbit.GetPositionAtUT(ut).magnitude <= top;
            if (inside(start)) return start;
            int n = (int)Math.Min(4000, Math.Max(2, Math.Ceiling((seg.endUT - start) / PredictedTailSampleSeconds)));
            double step = (seg.endUT - start) / n, lo = start;
            for (int i = 1; i <= n; i++)
            {
                double hi = i == n ? seg.endUT : start + i * step;
                if (inside(hi))
                {
                    for (int k = 0; k < 50 && hi - lo > 1e-3; k++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (inside(mid)) hi = mid; else lo = mid;
                    }
                    return hi;
                }
                lo = hi;
            }
            return double.NaN;
        }

        // A later piece that starts before the previous piece's last section ends wins the
        // overlap: drop the earlier sections that lie wholly after its start.
        private static void TrimEarlierSections(Ctx ctx, double start)
        {
            while (ctx.Secs.Count > 0 && ctx.Secs[ctx.Secs.Count - 1].Start > start + 1e-6)
            {
                ctx.Secs.RemoveAt(ctx.Secs.Count - 1);
                ctx.SectionView.RemoveAt(ctx.SectionView.Count - 1);
            }
            if (ctx.Secs.Count > 0 && ctx.Secs[ctx.Secs.Count - 1].End > start)
                ctx.Secs[ctx.Secs.Count - 1].End = start;
        }

        /// <summary>The optimizer's own rule: a section's body is its first checkpoint's or
        /// first frame's (TrackSection has no body field).</summary>
        internal static string SectionBody(TrackSection s)
        {
            if (s.checkpoints != null && s.checkpoints.Count > 0 && !string.IsNullOrEmpty(s.checkpoints[0].bodyName))
                return s.checkpoints[0].bodyName;
            if (s.frames != null && s.frames.Count > 0 && !string.IsNullOrEmpty(s.frames[0].bodyName))
                return s.frames[0].bodyName;
            if (s.bodyFixedFrames != null && s.bodyFixedFrames.Count > 0)
                return s.bodyFixedFrames[0].bodyName;
            return null;
        }

        // A physics section takes its regime from its environment. An on-rails section is
        // always a coast (a packed vessel cannot thrust); its Air / Coast split comes from its
        // conic against the atmosphere top, never from its label (a background on-rails span
        // carries one fixed label).
        private static ProfileRegime RegimeOf(Ctx ctx, Sec sec)
        {
            if (sec.OnRails)
                return OnRailsInsideAtmosphere(ctx, sec) ? ProfileRegime.Air : ProfileRegime.Coast;
            switch (sec.S.environment)
            {
                case SegmentEnvironment.Atmospheric: return ProfileRegime.Air;
                case SegmentEnvironment.Approach: return ProfileRegime.Low;
                case SegmentEnvironment.SurfaceMobile:
                case SegmentEnvironment.SurfaceStationary: return ProfileRegime.Surface;
                case SegmentEnvironment.ExoPropulsive: return ProfileRegime.Burn;
                default: return ProfileRegime.Coast;
            }
        }

        private static bool OnRailsInsideAtmosphere(Ctx ctx, Sec sec)
        {
            if (sec.S.environment != SegmentEnvironment.Atmospheric) return false;
            var f = ctx.Facts(sec.Body);
            if (!f.Known || f.AtmosphereDepth <= 0 || sec.S.checkpoints == null) return false;
            for (int i = 0; i < sec.S.checkpoints.Count; i++)
            {
                OrbitSegment c = sec.S.checkpoints[i];
                double pe = c.semiMajorAxis * (1 - c.eccentricity);
                if (!double.IsNaN(pe) && pe < f.Radius + f.AtmosphereDepth) return true;
            }
            return false;
        }

        private static void ReadLineEnds(Ctx ctx)
        {
            PhasePlan plan = ctx.Plan;
            List<Recording> pieces = ctx.Line.Pieces;
            double start = double.PositiveInfinity, end = double.NegativeInfinity;
            List<DeltaVSnapshot> merged = null;
            for (int i = 0; i < pieces.Count; i++)
            {
                Recording r = pieces[i];
                if (r == null) continue;
                start = Math.Min(start, r.StartUT);
                end = Math.Max(end, r.EndUT);
                merged = DeltaVSnapshotList.Concat(merged, r.DeltaVSnapshots);
            }
            if (ctx.Secs.Count > 0)
            {
                start = Math.Min(start, ctx.Secs[0].Start);
                end = Math.Max(end, ctx.Secs[ctx.Secs.Count - 1].End);
            }
            plan.StartUT = double.IsInfinity(start) ? double.NaN : start;
            plan.EndUT = double.IsInfinity(end) ? double.NaN : end;
            ctx.PhasesEndUT = plan.EndUT;
            if (ctx.Secs.Count > 0 && !double.IsNaN(plan.EndUT))
            {
                double lastSectionEnd = double.NegativeInfinity;
                foreach (Sec s in ctx.Secs) lastSectionEnd = Math.Max(lastSectionEnd, s.End);
                if (!TailReachesLineEnd(lastSectionEnd, LastFlownSampleUT(pieces, plan.EndUT)))
                    ctx.PhasesEndUT = lastSectionEnd;
            }
            Recording last = pieces[pieces.Count - 1];
            plan.Terminal = PredictedTouchdownStockFate.IsMergedAwayCrash(last) ? null : last?.TerminalStateValue;
            plan.EndsEscaping = last != null && !string.IsNullOrEmpty(last.TerminalOrbitBody)
                && EscapingEnding.Is(last, ctx.Facts(last.TerminalOrbitBody));
            plan.EndBody = !string.IsNullOrEmpty(last?.TerminalOrbitBody) ? last.TerminalOrbitBody
                : ctx.Secs.Count > 0 ? ctx.Secs[ctx.Secs.Count - 1].Body : last?.StartBodyName;
            if (merged != null) ctx.Snapshots.AddRange(merged);
            plan.HasSnapshots = ctx.Snapshots.Count > 0;
        }

        /// <summary>The last flown sample of the line's pieces at or before
        /// <paramref name="lineEndUT"/>: its last point or the end of its last recorded (not
        /// predicted) conic, whichever is later; NegativeInfinity when it has neither. A recorded
        /// conic past the last section is a section by then (AppendRecordedConicTail), so in
        /// practice only a point lies past it.</summary>
        internal static double LastFlownSampleUT(List<Recording> pieces, double lineEndUT)
        {
            double last = double.NegativeInfinity;
            if (pieces == null) return last;
            foreach (Recording r in pieces)
            {
                if (r == null) continue;
                if (r.Points != null)
                    for (int i = r.Points.Count - 1; i >= 0; i--)
                        if (r.Points[i].ut <= lineEndUT + 1e-6) { last = Math.Max(last, r.Points[i].ut); break; }
                if (r.OrbitSegments != null)
                    foreach (OrbitSegment seg in r.OrbitSegments)
                        if (!seg.isPredicted && seg.endUT <= lineEndUT + 1e-6) last = Math.Max(last, seg.endUT);
            }
            return last;
        }

        // ------------------------------------------------------------------ engines

        // "Any engine thrusting" over the line, from the engine part events of every piece:
        // burn time is engine time (ignite to last shutdown).
        private static void BuildEngineIntervals(Ctx ctx)
        {
            var events = new List<PartEvent>();
            foreach (Recording r in ctx.Line.Pieces)
            {
                if (r?.PartEvents == null) continue;
                for (int i = 0; i < r.PartEvents.Count; i++)
                {
                    PartEventType t = r.PartEvents[i].eventType;
                    if (t == PartEventType.EngineIgnited || t == PartEventType.EngineShutdown
                        || t == PartEventType.EngineThrottle)
                        events.Add(r.PartEvents[i]);
                }
            }
            // Stable: at a recording seam the stop's EngineShutdown and the next piece's seed
            // EngineIgnited share one UT, and the pair must stay in piece order (GAP3-1). Split
            // rule 4's own copy (SplitRuleV4.Facts EngineFirings) keeps its frozen sort.
            events = FlightRecorder.StableSortByUT(events, e => e.ut);
            var on = new Dictionary<ulong, string>();
            EngineFiring open = null;
            for (int i = 0; i < events.Count; i++)
            {
                PartEvent e = events[i];
                ulong key = ((ulong)e.partPersistentId << 8) | (uint)e.moduleIndex;
                bool fires = e.eventType == PartEventType.EngineIgnited
                    || (e.eventType == PartEventType.EngineThrottle && e.value > 0f);
                if (fires) on[key] = e.partName;
                else on.Remove(key);
                if (on.Count > 0 && open == null)
                    open = new EngineFiring { Start = e.ut };
                if (open != null && fires && !open.Parts.Contains(e.partName ?? ""))
                    open.Parts.Add(e.partName ?? "");
                if (on.Count == 0 && open != null)
                {
                    open.End = e.ut;
                    ctx.Firings.Add(open);
                    open = null;
                }
            }
            if (open != null)
            {
                // An engine still lit when the recording stopped burns to the flown end, never
                // into the prediction.
                open.End = double.IsNaN(ctx.Plan.PredictedFromUT) ? ctx.Plan.EndUT : ctx.Plan.PredictedFromUT;
                ctx.Firings.Add(open);
            }
        }

        // ------------------------------------------------------------------ items

        private static void BuildItems(Ctx ctx)
        {
            bool[] burnSec = MarkBurnSections(ctx);
            int n = ctx.Secs.Count;
            int i = 0;
            while (i < n)
            {
                Sec s = ctx.Secs[i];
                int j = i;
                Item item;
                if (burnSec[i])
                {
                    j = ctx.BurnRunEnd[i];
                    item = NewItem(ctx, ItemType.Burn, ProfileRegime.Burn, i, j);
                    TimeBurn(ctx, item);
                }
                else if (s.Regime == ProfileRegime.Coast || s.Regime == ProfileRegime.Burn)
                {
                    while (j + 1 < n && !burnSec[j + 1] && IsSpace(ctx.Secs[j + 1].Regime)
                        && SameBody(ctx.Secs[j].Body, ctx.Secs[j + 1].Body))
                        j++;
                    item = NewItem(ctx, ItemType.Coast, ProfileRegime.Coast, i, j);
                }
                else
                {
                    while (j + 1 < n && ctx.Secs[j + 1].Regime == s.Regime
                        && SameBody(ctx.Secs[j].Body, ctx.Secs[j + 1].Body))
                        j++;
                    item = NewItem(ctx, ItemType.Floor, s.Regime, i, j);
                }
                ctx.Items.Add(item);
                i = j + 1;
            }
            AttachFloorBurns(ctx);
        }

        private static bool IsSpace(ProfileRegime r) => r == ProfileRegime.Coast || r == ProfileRegime.Burn;

        private static bool SameBody(string a, string b)
            => string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || string.Equals(a, b, StringComparison.Ordinal);

        private static Item NewItem(Ctx ctx, ItemType type, ProfileRegime regime, int first, int last)
        {
            return new Item
            {
                Type = type,
                Regime = regime,
                First = first,
                Last = last,
                Body = ctx.Secs[first].Body,
                Start = ctx.Secs[first].Start,
                End = ctx.Secs[last].End,
            };
        }

        // The burn runs (RecordingOptimizer.ExtendBurnRun over the whole line), with RCS taps
        // (shorter than RcsTapSeconds of engine time) dropped back to coast.
        private static bool[] MarkBurnSections(Ctx ctx)
        {
            int n = ctx.Secs.Count;
            var marks = new bool[n];
            ctx.BurnRunEnd = new int[n];
            int i = 0;
            while (i < n)
            {
                if (!RecordingOptimizer.IsBurnSection(ctx.SectionView[i]))
                {
                    i++;
                    continue;
                }
                int last = Math.Max(i, Math.Min(n - 1, RecordingOptimizer.ExtendBurnRun(ctx.SectionView, i)));
                var probe = NewItem(ctx, ItemType.Burn, ProfileRegime.Burn, i, last);
                TimeBurn(ctx, probe);
                if (probe.BurnEnd - probe.BurnStart >= RcsTapSeconds)
                {
                    for (int k = i; k <= last; k++) marks[k] = true;
                    ctx.BurnRunEnd[i] = last;
                }
                i = last + 1;
            }
            return marks;
        }

        // Burn time is engine time: the firings that overlap the run's sections (a firing
        // continuous across the run's start counts whole). The one exception is the climb: a
        // firing lit on the ground or during the ascent (only floor sections between it and
        // the surface) is the ascent's, whose Spent is the fall in Left across it, so the burn
        // row starts where the space run does (the atmosphere exit, or the low-band exit on an
        // airless body) and no engine time is counted twice. The section span stands in when
        // no engine event exists (RCS only, old data).
        private static void TimeBurn(Ctx ctx, Item b)
        {
            double lo = b.Start - EngineMatchSeconds, hi = b.End + EngineMatchSeconds;
            double start = double.NaN, end = double.NaN;
            for (int i = 0; i < ctx.Firings.Count; i++)
            {
                EngineFiring f = ctx.Firings[i];
                if (f.End < lo || f.Start > hi) continue;
                start = double.IsNaN(start) ? f.Start : Math.Min(start, f.Start);
                end = double.IsNaN(end) ? f.End : Math.Max(end, f.End);
                for (int k = 0; k < f.Parts.Count; k++)
                    if (!b.Engines.Contains(f.Parts[k])) b.Engines.Add(f.Parts[k]);
            }
            b.EngineTimed = !double.IsNaN(start);
            b.BurnStart = b.EngineTimed ? Math.Max(start, PreviousItemEnd(ctx)) : b.Start;
            if (b.EngineTimed && b.BurnStart < b.Start && FollowsTakeoffFloor(ctx, b.First))
                b.BurnStart = b.Start;
            b.BurnEnd = b.EngineTimed ? Math.Min(end, b.End + EngineMatchSeconds) : b.End;
            if (b.BurnEnd < b.BurnStart) b.BurnEnd = b.BurnStart;
        }

        // The sections right before section `first` are floor sections (surface, air, low band)
        // reaching back to the surface or the line's start with no space section between: the
        // vessel climbed through them (the section-level twin of IsTakeoffFloor).
        private static bool FollowsTakeoffFloor(Ctx ctx, int first)
        {
            if (first <= 0) return false;
            for (int k = first - 1; k >= 0; k--)
            {
                ProfileRegime r = ctx.Secs[k].Regime;
                if (r == ProfileRegime.Surface) return true;
                if (IsSpace(r)) return false;
            }
            return true;
        }

        private static double PreviousItemEnd(Ctx ctx)
        {
            for (int i = ctx.Items.Count - 1; i >= 0; i--)
                if (ctx.Items[i].Type == ItemType.Burn) return ctx.Items[i].BurnEnd;
            return double.NegativeInfinity;
        }

        // Firings at ground level (the atmosphere, the low band, the surface) that no space
        // burn covers become floor burns on the floor item their midpoint lies in; gaps up to
        // FloorBurnMergeSeconds merge (staging, throttle flicker). A stay with a hop in it takes
        // none that was lit after the vessel came to the ground: that is the engine of the hops,
        // not of the landing, and its Spent goes to the stay (AddHopSpent).
        private static void AttachFloorBurns(Ctx ctx)
        {
            FloorBurn open = null;
            Item openItem = null;
            for (int i = 0; i < ctx.Firings.Count; i++)
            {
                EngineFiring f = ctx.Firings[i];
                if (CoveredBySpaceBurn(ctx, f)) continue;
                Item floor = FloorItemAt(ctx, 0.5 * (f.Start + f.End));
                if (floor == null) continue;
                if (IsHopFiring(ctx, floor, f)) continue;
                if (open != null && openItem == floor && f.Start - open.End <= FloorBurnMergeSeconds)
                {
                    open.End = Math.Max(open.End, f.End);
                    foreach (string p in f.Parts) if (!open.Parts.Contains(p)) open.Parts.Add(p);
                    continue;
                }
                open = new FloorBurn { Start = f.Start, End = f.End };
                open.Parts.AddRange(f.Parts);
                openItem = floor;
                floor.FloorBurns.Add(open);
            }
            foreach (Item it in ctx.Items)
                it.FloorBurns.RemoveAll(fb => fb.End - fb.Start < RcsTapSeconds);
        }

        private static bool IsHopFiring(Ctx ctx, Item floor, EngineFiring f)
            => floor.Regime == ProfileRegime.Surface && f.Start >= floor.Start && HoldsGroundHop(ctx, floor);

        private static bool CoveredBySpaceBurn(Ctx ctx, EngineFiring f)
        {
            foreach (Item it in ctx.Items)
                if (it.Type == ItemType.Burn && f.Start <= it.BurnEnd && f.End >= it.BurnStart)
                    return true;
            return false;
        }

        private static Item FloorItemAt(Ctx ctx, double ut)
        {
            foreach (Item it in ctx.Items)
                if (it.Type == ItemType.Floor && ut >= it.Start && ut <= it.End) return it;
            return null;
        }

        // ------------------------------------------------------------------ orbits (stratum a)

        private static void ResolveOrbits(Ctx ctx)
        {
            int lastBurnIndex = -1;
            for (int i = 0; i < ctx.Items.Count; i++)
                if (ctx.Items[i].Type == ItemType.Burn) lastBurnIndex = i;
            double lastBurnEnd = lastBurnIndex >= 0 ? ctx.Items[lastBurnIndex].BurnEnd : double.NegativeInfinity;

            for (int i = 0; i < ctx.Items.Count; i++)
            {
                Item c = ctx.Items[i];
                if (c.Type != ItemType.Coast) continue;
                FindElements(ctx, c, i == ctx.Items.Count - 1, lastBurnEnd);
                if (!c.HasElements) MeasureCoast(ctx, c);
                if (!c.HasElements && !(c.HasMeasuredFirst && c.HasMeasuredLast)) c.HeldAltitude = HeldAltitude(ctx, c);
                c.PredictedFall = i == ctx.Items.Count - 1 && PredictedConicHitsGround(ctx, c);
            }
            MarkDirectEncounters(ctx);
            RefreshSides(ctx);
            BuildManeuvers(ctx);
            BuildVisits(ctx);
            ApplyGroundBeatsPeriapsis(ctx);
            RefreshSides(ctx);
            // 4.8.3: (ii) is decided for a visit before (i) looks at it.
            ReadArrivalStays(ctx);
            WalkDepartures(ctx);
            RefreshSides(ctx);
        }

        // The orbit facts of every coast end, every burn side and every maneuver side, from the
        // coast facts as they stand (elements, holds, encounters, the ground).
        private static void RefreshSides(Ctx ctx)
        {
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                Item c = ctx.Items[i];
                if (c.Type != ItemType.Coast) continue;
                c.StartOrbit = CoastOrbit(ctx, i, atEnd: false);
                c.EndOrbit = CoastOrbit(ctx, i, atEnd: true);
            }
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                if (ctx.Items[i].Type != ItemType.Burn) continue;
                ctx.Items[i].Before = BurnBeforeOrbit(ctx, i);
                ctx.Items[i].After = BurnAfterOrbit(ctx, i);
            }
            foreach (Maneuver m in ctx.Maneuvers)
            {
                m.Before = ctx.Items[m.First].Before;
                m.After = ctx.Items[m.Last].After;
            }
        }

        // Stored tier: the elements of a non-predicted on-rails checkpoint in the coast; the
        // terminal orbit only for the line's last coast, and only when its epoch is at or after
        // the end of the line's last burn (a terminal can carry an orbit burns later changed).
        private static void FindElements(Ctx ctx, Item c, bool lastItem, double lastBurnEnd)
        {
            for (int i = c.First; i <= c.Last; i++)
            {
                Sec s = ctx.Secs[i];
                if (!s.OnRails || s.S.checkpoints == null) continue;
                for (int k = 0; k < s.S.checkpoints.Count; k++)
                {
                    OrbitSegment seg = s.S.checkpoints[k];
                    if (seg.isPredicted || seg.semiMajorAxis == 0 || double.IsNaN(seg.semiMajorAxis)) continue;
                    if (!string.IsNullOrEmpty(c.Body) && !string.Equals(seg.bodyName, c.Body, StringComparison.Ordinal))
                        continue;
                    if (!c.HasElements) c.FirstElements = seg;
                    c.LastElements = seg;
                    c.HasElements = true;
                }
            }
            if (c.HasElements || !lastItem) return;
            Recording last = ctx.Line.Pieces[ctx.Line.Pieces.Count - 1];
            if (last == null || !last.TerminalStateValue.HasValue || last.TerminalOrbitSemiMajorAxis == 0
                || double.IsNaN(last.TerminalOrbitSemiMajorAxis)
                || !string.Equals(last.TerminalOrbitBody, c.Body, StringComparison.Ordinal)
                || last.TerminalOrbitEpoch < lastBurnEnd)
                return;
            c.FirstElements = c.LastElements = last.TerminalOrbitAsSegment();
            c.HasElements = true;
            c.ElementsFromTerminal = true;
        }

        // Measured tier (4.8.1): a coast the stored tier found nothing for is handed to the
        // two-position solve once, with its flown physics points on its body (an Absolute
        // section's frames, a Relative section's body-fixed frames, never its anchor-local
        // frames; never an on-rails or predicted span), each section's points clipped to the
        // span the line's de-duplication kept, and the line's engine, RCS, separation and dock
        // events around it.
        // A refusal leaves the coast to the held altitude and the structural tier.
        private static void MeasureCoast(Ctx ctx, Item c)
        {
            if (string.IsNullOrEmpty(c.Body)) return;
            var points = new List<MeasuredOrbit.Sample>();
            for (int i = c.First; i <= c.Last; i++)
            {
                Sec s = ctx.Secs[i];
                if (s.Predicted || s.OnRails || s.S.source == TrackSectionSource.Predicted) continue;
                List<TrajectoryPoint> frames = s.Relative ? s.S.bodyFixedFrames
                    : s.S.referenceFrame == ReferenceFrame.Absolute ? s.S.frames : null;
                if (frames == null) continue;
                for (int k = 0; k < frames.Count; k++)
                {
                    TrajectoryPoint p = frames[k];
                    if (p.ut < s.Start - 1e-6 || p.ut > s.End + 1e-6) continue;
                    if (!string.Equals(p.bodyName, c.Body, StringComparison.Ordinal)) continue;
                    points.Add(new MeasuredOrbit.Sample(p.ut, p.latitude, p.longitude, p.altitude));
                }
            }
            if (points.Count == 0) return;
            var f = ctx.Facts(c.Body);
            var body = f.Known
                ? new MeasuredOrbit.BodyConstants(f.Radius, f.GravParameter, f.RotationPeriod)
                : new MeasuredOrbit.BodyConstants(double.NaN, double.NaN, double.NaN);
            ctx.Plan.MeasureAttempts++;
            MeasuredOrbit.TryMeasureCoast(points, c.Start, c.End, ThrustEventsNear(ctx, c.Start, c.End),
                body, out MeasuredOrbit.CoastMeasurement m, FiringSpans(ctx));
            ctx.Plan.MeasureBurnPoints += m.BurnPoints;
            if (m.CutByFiring) ctx.Plan.MeasureCutCoasts++;
            if (!m.HasFirst && !m.HasLast)
            {
                string reason = m.LastRefusal ?? m.FirstRefusal ?? "unknown";
                ctx.Plan.MeasureRefusals[reason] = ctx.Plan.MeasureRefusals.TryGetValue(reason, out int n) ? n + 1 : 1;
                return;
            }
            ctx.Plan.Measured++;
            // A thrust-free coast has one orbit, so one slot measured serves both, as one
            // checkpoint does. A coast cut by a firing can have two: a side that was not measured
            // stays unknown.
            c.HasMeasuredFirst = m.HasFirst || !m.CutByFiring;
            c.HasMeasuredLast = m.HasLast || !m.CutByFiring;
            c.MeasuredFirst = m.HasFirst ? m.First : m.Last;
            c.MeasuredLast = m.HasLast ? m.Last : m.First;
        }

        // The line's engine, RCS, separation and dock part events within the usable-point clearance of
        // [start, end], from one sorted list built on first use (binary search, no rescan).
        private static List<double> ThrustEventsNear(Ctx ctx, double start, double end)
        {
            if (ctx.ThrustEventUTs == null)
            {
                ctx.ThrustEventUTs = new List<double>();
                foreach (Recording r in ctx.Line.Pieces)
                {
                    if (r?.PartEvents == null) continue;
                    uint rootPid = 0u;
                    bool rootPidRead = false;
                    foreach (PartEvent e in r.PartEvents)
                    {
                        if (!IsThrustEvent(e.eventType)) continue;
                        // A Decoupled event on the root part is a false joint break: nothing
                        // separated, so it gives the coast no impulse (RootPartDecouple).
                        if (e.eventType == PartEventType.Decoupled)
                        {
                            if (!rootPidRead)
                            {
                                rootPid = RootPartDecouple.ReadRecordingRootPartPid(r);
                                rootPidRead = true;
                            }
                            if (RootPartDecouple.IsRootPartDecoupled(e, rootPid)) continue;
                        }
                        ctx.ThrustEventUTs.Add(e.ut);
                    }
                }
                ctx.ThrustEventUTs.Sort();
            }
            List<double> all = ctx.ThrustEventUTs;
            double lo = start - MeasuredOrbit.EdgeClearanceSeconds, hi = end + MeasuredOrbit.EdgeClearanceSeconds;
            int from = all.BinarySearch(lo);
            if (from < 0) from = ~from;
            while (from > 0 && all[from - 1] >= lo) from--;
            var near = new List<double>();
            for (int i = from; i < all.Count && all[i] <= hi; i++) near.Add(all[i]);
            return near;
        }

        // The line's engine and RCS firing spans (MeasuredOrbit.BuildFiringSpans), built once
        // from every piece's events: a steady burn writes events only at its start, its stop and
        // a throttle change, so its middle is dropped by the span, not by the event clearance.
        private static List<MeasuredOrbit.FiringSpan> FiringSpans(Ctx ctx)
        {
            if (ctx.FiringSpans == null)
            {
                var events = new List<PartEvent>();
                foreach (Recording r in ctx.Line.Pieces)
                    if (r?.PartEvents != null) events.AddRange(r.PartEvents);
                ctx.FiringSpans = MeasuredOrbit.BuildFiringSpans(events);
            }
            return ctx.FiringSpans;
        }

        // An event that can move the vessel off its coast's conic (4.8.1): engine and RCS
        // events, and the separation and dock events whose impulse does the same (a decoupler's
        // ejection force, a port's push, the mass a dock joins).
        private static bool IsThrustEvent(PartEventType t)
            => t == PartEventType.EngineIgnited || t == PartEventType.EngineShutdown
               || t == PartEventType.EngineThrottle || t == PartEventType.RCSActivated
               || t == PartEventType.RCSStopped || t == PartEventType.RCSThrottle
               || t == PartEventType.Decoupled || t == PartEventType.Undocked || t == PartEventType.Docked;

        // The line ends on the ground (Destroyed, Landed, Splashed) at the end of this coast,
        // and the predicted conic in it has its periapsis under the atmosphere top or, on an
        // airless body, under the surface.
        private static bool PredictedConicHitsGround(Ctx ctx, Item c)
        {
            Recording last = ctx.Line.Pieces[ctx.Line.Pieces.Count - 1];
            TerminalState? t = last?.TerminalStateValue;
            if (t != TerminalState.Destroyed && t != TerminalState.Landed && t != TerminalState.Splashed) return false;
            Sec s = ctx.Secs[c.Last];
            if (!s.Predicted || s.S.checkpoints == null || s.S.checkpoints.Count == 0) return false;
            OrbitSegment seg = s.S.checkpoints[0];
            var f = ctx.Facts(seg.bodyName);
            if (!f.Known) return false;
            double pe = seg.semiMajorAxis * (1 - seg.eccentricity);
            return !double.IsNaN(pe) && pe < f.Radius + Math.Max(0, f.AtmosphereDepth);
        }

        // Inferred tier: a physics coast whose altitude holds (tightly for two minutes, or
        // within 2 % for a quarter of the circular period at that radius) is bound and clear.
        // Per-section min / max altitude is a bound only, never a sample.
        private static double HeldAltitude(Ctx ctx, Item c)
        {
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            double start = double.NaN, end = double.NaN;
            for (int i = c.First; i <= c.Last; i++)
            {
                Sec s = ctx.Secs[i];
                if (s.OnRails || s.Relative || float.IsNaN(s.S.minAltitude) || float.IsNaN(s.S.maxAltitude))
                    continue;
                min = Math.Min(min, s.S.minAltitude);
                max = Math.Max(max, s.S.maxAltitude);
                if (double.IsNaN(start)) start = s.Start;
                end = s.End;
            }
            if (double.IsNaN(start) || max < min) return double.NaN;
            var f = ctx.Facts(c.Body);
            if (!f.Known) return double.NaN;
            double radius = f.Radius + 0.5 * (min + max);
            double floor = f.Radius + Math.Max(0, f.AtmosphereDepth);
            if (f.Radius + min < floor) return double.NaN;
            double span = end - start;
            double spread = (max - min) / radius;
            if (spread <= HoldTightFraction && span >= HoldTightSeconds) return 0.5 * (min + max);
            double period = f.GravParameter > 0 ? 2 * Math.PI * Math.Sqrt(radius * radius * radius / f.GravParameter) : double.NaN;
            if (spread <= HoldLooseFraction && !double.IsNaN(period) && span >= 0.25 * period)
                return 0.5 * (min + max);
            return double.NaN;
        }

        // Encounter (hindsight): a coast that ends in an SOI change is an encounter of the next
        // body. Rule (i) (WalkDepartures) marks the coasts before it that were on the way.
        private static void MarkDirectEncounters(Ctx ctx)
        {
            List<Item> items = ctx.Items;
            for (int i = 0; i + 1 < items.Count; i++)
            {
                Item c = items[i], next = items[i + 1];
                if (c.Type != ItemType.Coast || !IsSpaceItem(next) || SameBodyStrict(c.Body, next.Body))
                    continue;
                if (string.IsNullOrEmpty(c.Body) || string.IsNullOrEmpty(next.Body)) continue;
                if (IsTeleportAt(ctx, i + 1)) continue;
                c.EncounterBody = next.Body;
                c.DirectEncounter = true;
                c.EncounterIsExit = string.Equals(ctx.Facts(c.Body).ParentName, next.Body, StringComparison.Ordinal);
            }
        }

        private static bool IsSpaceItem(Item it) => it.Type == ItemType.Coast || it.Type == ItemType.Burn;

        private static bool SameBodyStrict(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

        // The correction test of 4.8.3 (i). A measured side holds it only with each measured
        // semi-major axis moved 1 % either way; inside the margin it reads as an unknown orbit
        // does (no correction).
        private static bool IsCorrection(Item before, Item after)
        {
            if (!(before.HasElements || before.HasMeasuredLast) || !(after.HasElements || after.HasMeasuredFirst))
                return false;
            bool m0 = !before.HasElements, m1 = !after.HasElements;
            double a0 = m0 ? before.MeasuredLast.SemiMajorAxis : before.LastElements.semiMajorAxis;
            double a1 = m1 ? after.MeasuredFirst.SemiMajorAxis : after.FirstElements.semiMajorAxis;
            return SmaWithinCorrection(a0, m0, a1, m1);
        }

        /// <summary>The semi-major axis test of <c>IsCorrection</c>; a measured value
        /// (<paramref name="m0"/> / <paramref name="m1"/>) is moved 1 % either way and the
        /// change must stay within the correction ratio at every corner.</summary>
        internal static bool SmaWithinCorrection(double a0, bool m0, double a1, bool m1)
        {
            if (double.IsNaN(a0) || double.IsNaN(a1) || Math.Sign(a0) != Math.Sign(a1)) return false;
            if (!m0 && !m1)
                return Math.Abs(a1 - a0) / Math.Max(1.0, Math.Abs(a0)) <= RecordingOptimizer.BurnCorrectionRelSma;
            return MeasuredOrbit.TryRelativeChangeBounds(a0, m0, a1, m1, out _, out double high)
                   && high <= RecordingOptimizer.BurnCorrectionRelSma;
        }

        // The orbit facts at one end of coast i, strongest tier first.
        private static ProfileOrbit CoastOrbit(Ctx ctx, int i, bool atEnd)
        {
            Item c = ctx.Items[i];
            var f = ctx.Facts(c.Body);
            ProfileOrbit o;
            if (c.HasElements)
                o = FromSegment(atEnd ? c.LastElements : c.FirstElements, f, ProfileEvidenceTier.Stored);
            else if (atEnd ? c.HasMeasuredLast : c.HasMeasuredFirst)
                o = FromMeasured(atEnd ? c.MeasuredLast : c.MeasuredFirst, f, c.Body);
            else if (!double.IsNaN(c.HeldAltitude))
                o = Held(c.HeldAltitude, c.Body);
            else
                o = StructuralCoastOrbit(ctx, i);
            if (c.PredictedFall && o.Kind == ProfileOrbitKind.Unknown && string.IsNullOrEmpty(c.EncounterBody))
                o = Falling(ctx, c.Body, ProfileEvidenceTier.Structural);
            // A child line whose first coast shows no orbit of its own (all of it flown beside
            // the ship that released it) is still on the parent's orbit.
            if (i == 0 && !o.IsKnown && ctx.Line.ParentOrbit.IsKnown && SameBodyStrict(c.Body, ctx.Line.ParentOrbit.Body))
                o = ctx.Line.ParentOrbit;
            if (c.ForcedFalling && o.Kind != ProfileOrbitKind.Falling)
            {
                o.Periapsis = ctx.HasAtmosphere(c.Body) ? ProfilePeriapsis.InAir : ProfilePeriapsis.SubSurface;
                if (o.Tier == ProfileEvidenceTier.None) o.Tier = ProfileEvidenceTier.Structural;
                if (o.Energy == ProfileOrbitEnergy.Unknown) o.Energy = ProfileOrbitEnergy.Bound;
            }
            o.Body = c.Body;
            if (!string.IsNullOrEmpty(c.EncounterBody))
            {
                o.Encounter = c.EncounterBody;
                o.DirectEncounter = c.DirectEncounter;
                o.EncounterIsExit = c.EncounterIsExit;
                if (o.Tier == ProfileEvidenceTier.None) o.Tier = ProfileEvidenceTier.Structural;
            }
            return o;
        }

        private static ProfileOrbit StructuralCoastOrbit(Ctx ctx, int i)
        {
            Item c = ctx.Items[i];
            Item prev = i > 0 ? ctx.Items[i - 1] : null;
            if (EndsAtFloorEntry(ctx, i) || (prev != null && IsFloorExit(prev)))
                return Falling(ctx, c.Body, ProfileEvidenceTier.Structural);
            if (prev != null && prev.Type == ItemType.Coast && !SameBodyStrict(prev.Body, c.Body)
                && string.Equals(ctx.Facts(c.Body).ParentName, prev.Body, StringComparison.Ordinal))
                return new ProfileOrbit { Tier = ProfileEvidenceTier.Structural, Energy = ProfileOrbitEnergy.Escaping };
            return default(ProfileOrbit);
        }

        // A floor run entered from space proves the coast before it was falling: the
        // atmosphere or the ground; the low band only when the ground follows it.
        private static bool EndsAtFloorEntry(Ctx ctx, int i)
        {
            for (int k = i + 1; k < ctx.Items.Count; k++)
            {
                Item it = ctx.Items[k];
                if (it.Type != ItemType.Floor) return false;
                if (it.Regime == ProfileRegime.Air || it.Regime == ProfileRegime.Surface) return true;
            }
            return false;
        }

        private static bool IsFloorExit(Item floor)
            => floor.Type == ItemType.Floor
               && (floor.Regime == ProfileRegime.Air || floor.Regime == ProfileRegime.Surface
                   || floor.Regime == ProfileRegime.Low);

        private static ProfileOrbit Falling(Ctx ctx, string body, ProfileEvidenceTier tier)
            => new ProfileOrbit
            {
                Tier = tier,
                Body = body,
                Energy = ProfileOrbitEnergy.Bound,
                Periapsis = ctx.HasAtmosphere(body) ? ProfilePeriapsis.InAir : ProfilePeriapsis.SubSurface,
            };

        private static ProfileOrbit Held(double altitude, string body)
            => new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Inferred,
                Body = body,
                Energy = ProfileOrbitEnergy.Bound,
                Periapsis = ProfilePeriapsis.Clear,
                HeldAltitude = altitude,
                ApoapsisAltitude = altitude,
                PeriapsisAltitude = altitude,
                InclinationDeg = double.NaN,
            };

        /// <summary>
        /// The two-axis orbit facts of a measured orbit (4.8.1), every threshold read with the
        /// radius margin (<see cref="MeasuredOrbit.CompareRadius"/>): bound when closed and the
        /// apoapsis is inside the SOI, escaping when open or the apoapsis is past it; the
        /// periapsis under the surface, in the air, or clear of the floor. A reading inside the
        /// margin leaves that axis unknown, except a periapsis inside the surface's margin on a
        /// body with air, which is under the floor either way (UnderFloor: falling, depth
        /// unknown). Near a parabola the sign of 1 / a is noise: inside the band the radius
        /// floor carries to 1 / a (<see cref="NearParabolicInvSmaBand"/>) the orbit is escaping
        /// only when even the band's closed end puts the apoapsis past the SOI, else unknown.
        /// </summary>
        internal static ProfileOrbit FromMeasured(MeasuredOrbit.Elements m, RecordingOptimizer.BodyFacts f, string body)
        {
            var o = new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Measured,
                Body = body,
                HasMeasured = true,
                Measured = m,
                InclinationDeg = m.InclinationDeg,
                HeldAltitude = double.NaN,
            };
            double radius = f.Known ? f.Radius : 0;
            o.ApoapsisAltitude = m.ApoapsisRadius - radius;
            o.PeriapsisAltitude = m.PeriapsisRadius - radius;
            if (!f.Known) return o;
            double soi = double.IsNaN(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
            o.Energy = MeasuredEnergy(m, soi);
            double floor = f.Radius + Math.Max(0, f.AtmosphereDepth);
            MeasuredOrbit.MarginReading peVsSurface = MeasuredOrbit.CompareRadius(m.PeriapsisRadius, f.Radius);
            MeasuredOrbit.MarginReading peVsFloor = MeasuredOrbit.CompareRadius(m.PeriapsisRadius, floor);
            if (peVsSurface == MeasuredOrbit.MarginReading.Below) o.Periapsis = ProfilePeriapsis.SubSurface;
            else if (peVsFloor == MeasuredOrbit.MarginReading.Above) o.Periapsis = ProfilePeriapsis.Clear;
            else if (peVsSurface == MeasuredOrbit.MarginReading.Above && peVsFloor == MeasuredOrbit.MarginReading.Below)
                o.Periapsis = ProfilePeriapsis.InAir;
            else if (f.AtmosphereDepth > 0 && peVsFloor == MeasuredOrbit.MarginReading.Below)
                o.Periapsis = ProfilePeriapsis.UnderFloor;
            return o;
        }

        /// <summary>The half-width of the band around 1 / a = 0 inside which a measured orbit's
        /// open or closed sign is noise: the radius floor <see cref="MeasuredOrbit.MarginFloorMeters"/>
        /// carried to 1 / a by vis-viva at the periapsis (1 / a = 2 / r - v^2 / mu moves by
        /// 2 dr / r^2 for a radius error dr), read at the periapsis radius, the smallest radius
        /// of the orbit and so the widest band.</summary>
        internal static double NearParabolicInvSmaBand(double periapsisRadius)
            => periapsisRadius > 0 ? 2 * MeasuredOrbit.MarginFloorMeters / (periapsisRadius * periapsisRadius) : 0;

        // The energy axis of a measured orbit (4.8.1). Outside the near-parabolic band: escaping
        // when open or the apoapsis is past the SOI with its margin, bound when closed and the
        // apoapsis is inside it, else unknown. Inside the band: escaping only when the band's
        // closed end (the most bound 1 / a the noise allows) still puts the apoapsis past the
        // SOI, else unknown.
        private static ProfileOrbitEnergy MeasuredEnergy(MeasuredOrbit.Elements m, double soi)
        {
            double rp = m.PeriapsisRadius;
            double invA = double.IsInfinity(m.SemiMajorAxis) || m.SemiMajorAxis == 0 ? 0 : 1.0 / m.SemiMajorAxis;
            double band = NearParabolicInvSmaBand(rp);
            if (band > 0 && !double.IsNaN(invA) && Math.Abs(invA) <= band)
            {
                double hi = invA + band;
                double apMin = hi > 0 ? 2.0 / hi - rp : double.PositiveInfinity;
                return MeasuredOrbit.CompareRadius(apMin, soi) == MeasuredOrbit.MarginReading.Above
                    ? ProfileOrbitEnergy.Escaping : ProfileOrbitEnergy.Unknown;
            }
            MeasuredOrbit.MarginReading apVsSoi = MeasuredOrbit.CompareRadius(m.ApoapsisRadius, soi);
            if (!m.Closed || apVsSoi == MeasuredOrbit.MarginReading.Above) return ProfileOrbitEnergy.Escaping;
            if (apVsSoi == MeasuredOrbit.MarginReading.Below) return ProfileOrbitEnergy.Bound;
            return ProfileOrbitEnergy.Unknown;
        }

        /// <summary>The two-axis orbit facts of stored elements around a body (the axes through
        /// <see cref="ProfileOrbitShape.Classify"/>, the formula the map shares).</summary>
        internal static ProfileOrbit FromSegment(OrbitSegment seg, RecordingOptimizer.BodyFacts f, ProfileEvidenceTier tier)
        {
            var o = new ProfileOrbit
            {
                Tier = tier,
                Body = seg.bodyName,
                HasElements = true,
                Elements = seg,
                InclinationDeg = seg.inclination,
                HeldAltitude = double.NaN,
            };
            double a = seg.semiMajorAxis, e = seg.eccentricity;
            bool closed = e < 1 && a > 0;
            double ap = closed ? a * (1 + e) : double.PositiveInfinity;
            double pe = a * (1 - e);
            double radius = f.Known ? f.Radius : 0;
            o.ApoapsisAltitude = ap - radius;
            o.PeriapsisAltitude = pe - radius;
            if (!f.Known)
            {
                o.Energy = closed ? ProfileOrbitEnergy.Bound : ProfileOrbitEnergy.Escaping;
                return o;
            }
            ProfileOrbitShape shape = ProfileOrbitShape.Classify(a, e, f.Radius, f.AtmosphereDepth, f.SoiRadius);
            o.Energy = shape.Energy;
            o.Periapsis = shape.Periapsis;
            return o;
        }
    }
}
