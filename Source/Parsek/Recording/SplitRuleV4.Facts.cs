using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Split rule version 4, the fact layer (docs/dev/design-split-rule-v4.md section 3.1): the
    /// line's flown sections become floor, coast and burn items, burns are grouped into
    /// maneuvers broken by fences, and every coast end gets its orbit facts from a FIXED tier
    /// set. Version 4 owns frozen copies of every reader it uses: none of the version-3 burn
    /// helpers and none of the Mission Profile's fact readers is called from here, so a later
    /// fix to either never moves a version-4 decision (design 1.4). The equal parts are pinned
    /// equal by SplitRuleV4JudgmentTests.
    /// Phase 0 (design 7.2): nothing in production calls this code; only the measurement
    /// tests do.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        // ------------------------------------------------------------------ constants

        /// <summary>Burns at most this far apart are one maneuver (own copy, pinned equal to
        /// MissionPhaseAnalyzer.ManeuverGapSeconds).</summary>
        internal const double ManeuverGapSeconds = 120.0;

        /// <summary>Engine-off physics gaps up to this long inside one burn run are merged (own
        /// copy, pinned equal to RecordingOptimizer.BurnMergeGapSeconds).</summary>
        internal const double BurnMergeGapSeconds = 10.0;

        /// <summary>A burn run with less engine time than this is a tap, read as coast (own
        /// copy, pinned equal to MissionPhaseAnalyzer.RcsTapSeconds).</summary>
        internal const double TapSeconds = 0.5;

        /// <summary>Engine events this far outside a run's sections still time it (own copy,
        /// pinned equal to MissionPhaseAnalyzer.EngineMatchSeconds).</summary>
        internal const double EngineMatchSeconds = 1.5;

        /// <summary>The correction step of the semi-major axis (own copy, pinned equal to
        /// RecordingOptimizer.BurnCorrectionRelSma).</summary>
        internal const double CorrectionRelSma = 0.25;

        /// <summary>A candidate this close to another row boundary of the line is dropped (own
        /// copy, pinned equal to RecordingOptimizer.BurnCutMinRowSeconds).</summary>
        internal const double MinRowSeconds = 45.0;

        /// <summary>A coast that alone counts this many revolutions went around (4.8.3).</summary>
        internal const double WentAroundRevolutions = 0.75;

        /// <summary>The snapshot tier reads an ORBIT node whose epoch lies this close to the split.</summary>
        internal const double SnapshotEpochWindowSeconds = 2.0;

        /// <summary>The terminal orbit's epoch may lie this far after the last flown sample (5.1).</summary>
        internal const double TerminalLateSeconds = 1.0;

        /// <summary>Held altitude, tight form: spread within this fraction of the radius ...</summary>
        internal const double HoldTightFraction = 0.001;
        /// <summary>... for at least this long (own copy of the Profile's Inferred tier).</summary>
        internal const double HoldTightSeconds = 120.0;
        /// <summary>Held altitude, loose form: within this fraction for a quarter period.</summary>
        internal const double HoldLooseFraction = 0.02;

        /// <summary>A coast escaping its body is propagated this long (50 Kerbin days) ...</summary>
        internal const double EscapeHorizonSeconds = 50.0 * 21600.0;
        /// <summary>... and this many times that around the Sun.</summary>
        internal const double SunHorizonFactor = 30.0;
        /// <summary>The encounter test's fixed step count over its horizon.</summary>
        internal const int EncounterSteps = 4000;
        /// <summary>The parent is reached when the apoapsis radius is at least this share of
        /// the SOI radius.</summary>
        internal const double ParentReachFraction = 0.9;

        // ------------------------------------------------------------------ frozen ephemeris

        /// <summary>One body of the frozen stock table (KSP 1.12): its shape, SOI, GM, parent
        /// and its own conic around the parent at epoch 0 (angles in degrees, mean anomaly in
        /// radians, the KSP-native convention the recorder stores in OrbitSegment), and the
        /// stock flight-globals index a snapshot's ORBIT REF names.</summary>
        internal struct Body
        {
            internal bool Known;
            internal string Name;
            internal int Index;
            internal double Radius;
            internal double AtmosphereDepth;
            internal double SoiRadius;
            internal double GravParameter;
            internal string Parent;
            internal double Sma;
            internal double Ecc;
            internal double Inc;
            internal double Lan;
            internal double ArgPe;
            internal double MeanAnomalyAtEpoch;
            /// <summary>Sidereal rotation period (s): the measured tier lowers a body-fixed
            /// point to inertial with it (7.3 step 2).</summary>
            internal double RotationPeriod;
            internal double Floor => Radius + Math.Max(0, AtmosphereDepth);
        }

        private static Body B(string name, int index, double radius, double atmo, double soi, double mu,
            string parent, double sma, double ecc, double inc, double lan, double argPe, double m0, double rotation)
            => new Body
            {
                Known = true, Name = name, Index = index, Radius = radius, AtmosphereDepth = atmo,
                SoiRadius = soi, GravParameter = mu, Parent = parent, Sma = sma, Ecc = ecc, Inc = inc,
                Lan = lan, ArgPe = argPe, MeanAnomalyAtEpoch = m0, RotationPeriod = rotation,
            };

        // Version 4's own constant (design 3.1, REACHES). A later table is version 5.
        private static readonly Body[] BodyTable =
        {
            B("Sun", 0, 261600000, 600000, double.PositiveInfinity, 1.1723328e18, null, double.NaN, double.NaN, 0, 0, 0, 0, 432000),
            B("Kerbin", 1, 600000, 70000, 84159286, 3.5316e12, "Sun", 13599840256, 0, 0, 0, 0, 3.14, 21549.425),
            B("Mun", 2, 200000, 0, 2429559.1, 6.5138398e10, "Kerbin", 12000000, 0, 0, 0, 0, 1.7, 138984.38),
            B("Minmus", 3, 60000, 0, 2247428.4, 1.7658e9, "Kerbin", 47000000, 0, 6, 78, 38, 0.9, 40400),
            B("Moho", 4, 250000, 0, 9646663.0, 1.6860938e11, "Sun", 5263138304, 0.2, 7, 70, 15, 3.14, 1210000),
            B("Eve", 5, 700000, 90000, 85109365, 8.1717302e12, "Sun", 9832684544, 0.01, 2.1, 15, 0, 3.14, 80500),
            B("Duna", 6, 320000, 50000, 47921949, 3.0136321e11, "Sun", 20726155264, 0.051, 0.06, 135.5, 0, 3.14, 65517.859),
            B("Ike", 7, 130000, 0, 1049598.9, 1.8568369e10, "Duna", 3200000, 0.03, 0.2, 0, 0, 1.7, 65517.862),
            B("Jool", 8, 6000000, 200000, 2.4559852e9, 2.82528e14, "Sun", 68773560320, 0.05, 1.304, 52, 0, 0.1, 36000),
            B("Laythe", 9, 500000, 50000, 3723645.8, 1.962e12, "Jool", 27184000, 0, 0, 0, 0, 3.14, 52980.879),
            B("Vall", 10, 300000, 0, 2406401.4, 2.074815e11, "Jool", 43152000, 0, 0, 0, 0, 0.9, 105962.09),
            B("Bop", 11, 65000, 0, 1221060.9, 2.4868349e9, "Jool", 128500000, 0.235, 15, 10, 25, 0.9, 544507.43),
            B("Tylo", 12, 600000, 0, 10856518, 2.82528e12, "Jool", 68500000, 0, 0.025, 0, 0, 3.14, 211926.36),
            B("Gilly", 13, 13000, 0, 126123.27, 8289449.8, "Eve", 31500000, 0.55, 12, 80, 10, 0.9, 28255),
            B("Pol", 14, 44000, 0, 1042138.9, 7.2170208e8, "Jool", 179890000, 0.171, 4.25, 2, 15, 0.9, 901902.62),
            B("Dres", 15, 138000, 0, 32832840, 2.1484489e10, "Sun", 40839348203, 0.145, 5, 280, 90, 3.14, 34800),
            B("Eeloo", 16, 210000, 0, 1.1908294e8, 7.4410815e10, "Sun", 90118820000, 0.26, 6.15, 50, 260, 3.14, 19460),
        };

        /// <summary>The frozen table's row for <paramref name="name"/> (Kerbol reads as the Sun);
        /// unknown -> not Known.</summary>
        internal static Body BodyOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return default(Body);
            if (name == "Kerbol") name = "Sun";
            for (int i = 0; i < BodyTable.Length; i++)
                if (string.Equals(BodyTable[i].Name, name, StringComparison.Ordinal)) return BodyTable[i];
            return default(Body);
        }

        internal static string BodyNameOfIndex(int index)
        {
            for (int i = 0; i < BodyTable.Length; i++)
                if (BodyTable[i].Index == index) return BodyTable[i].Name;
            return null;
        }

        internal static IEnumerable<Body> ChildrenOf(string parent)
        {
            for (int i = 0; i < BodyTable.Length; i++)
                if (string.Equals(BodyTable[i].Parent, parent, StringComparison.Ordinal)) yield return BodyTable[i];
        }

        // ------------------------------------------------------------------ fact types

        internal enum Regime { Surface = 0, Air, Low, Coast, Burn }

        internal enum LineItemType { Floor = 0, Coast, Burn, Fence }

        internal enum Energy { Unknown = 0, Bound, Escaping }

        internal enum Periapsis { Unknown = 0, Clear, InAir, SubSurface }

        /// <summary>The five coast kinds of 3.1, plus an escaping coast whose periapsis no tier
        /// read (E or EF: every rule that reads one reads the other too, except L1's After).</summary>
        internal enum CoastKind { Unknown = 0, F, O, R, E, EF, EAny }

        /// <summary>The tier that decided a coast's facts (the log's decided-by).</summary>
        internal enum Tier { None = 0, Stored, Terminal, Measured, Held, Structural, Snapshot, Soi }

        /// <summary>A conic in the recorder's convention (OrbitSegment fields).</summary>
        internal struct Conic
        {
            internal double Sma;
            internal double Ecc;
            internal double Inc;
            internal double Lan;
            internal double ArgPe;
            internal double MeanAnomalyAtEpoch;
            internal double Epoch;
            internal string Body;

            internal static Conic From(OrbitSegment s) => new Conic
            {
                Sma = s.semiMajorAxis, Ecc = s.eccentricity, Inc = s.inclination,
                Lan = s.longitudeOfAscendingNode, ArgPe = s.argumentOfPeriapsis,
                MeanAnomalyAtEpoch = s.meanAnomalyAtEpoch, Epoch = s.epoch, Body = s.bodyName,
            };

            internal bool Valid => !double.IsNaN(Sma) && Sma != 0 && !double.IsNaN(Ecc) && Ecc >= 0;
            internal bool Closed => Ecc < 1 && Sma > 0;
            internal double PeriapsisRadius => Sma * (1 - Ecc);
            internal double ApoapsisRadius => Closed ? Sma * (1 + Ecc) : double.PositiveInfinity;
        }

        /// <summary>A measured orbit as the optional measured tier hands it in: no orientation
        /// and no phase, so the encounter test cannot run on it.</summary>
        internal struct MeasuredFact
        {
            internal double Sma;
            internal double PeriapsisRadius;
            internal double ApoapsisRadius;
            internal bool Closed;
            internal Energy Energy;
            internal Periapsis Periapsis;
        }

        /// <summary>The orbit facts at one end of a coast.</summary>
        internal sealed class OrbitFact
        {
            internal Tier Tier;
            internal string Body;
            internal Energy Energy;
            internal Periapsis Periapsis;
            internal bool HasConic;
            internal Conic Conic;
            internal bool HasMeasuredSma;
            internal double MeasuredSma;
            internal double MeasuredApoapsisRadius;
            /// <summary>The body this coast meets first: a child by the encounter test or by its
            /// own SOI change, or the parent; null when it meets nothing; unknown when no conic.</summary>
            internal string Reaches;
            internal bool ReachKnown;
            internal bool ReachBySoi;
            internal double EvidenceUT = double.NaN;
            internal bool ForcedFalling;

            internal CoastKind Kind
            {
                get
                {
                    if (Energy == Energy.Bound)
                    {
                        if (Periapsis == Periapsis.InAir || Periapsis == Periapsis.SubSurface) return CoastKind.F;
                        if (Periapsis != Periapsis.Clear) return CoastKind.Unknown;
                        if (!ReachKnown) return CoastKind.Unknown;
                        return Reaches != null ? CoastKind.R : CoastKind.O;
                    }
                    if (Energy == Energy.Escaping)
                    {
                        if (Periapsis == Periapsis.Clear) return CoastKind.E;
                        if (Periapsis == Periapsis.InAir || Periapsis == Periapsis.SubSurface) return CoastKind.EF;
                        return CoastKind.EAny;
                    }
                    // An SOI change into a child with no energy evidence: it reaches that child.
                    if (ReachBySoi && Reaches != null && !IsParentOf(Reaches, Body)) return CoastKind.R;
                    return CoastKind.Unknown;
                }
            }

            internal double SmaForCorrection => HasConic ? Conic.Sma : HasMeasuredSma ? MeasuredSma : double.NaN;
        }

        private static bool IsParentOf(string candidateParent, string body)
            => !string.IsNullOrEmpty(body) && string.Equals(BodyOf(body).Parent, candidateParent, StringComparison.Ordinal);

        internal static string KindLabel(CoastKind k)
        {
            switch (k)
            {
                case CoastKind.F: return "F";
                case CoastKind.O: return "O";
                case CoastKind.R: return "R";
                case CoastKind.E: return "E";
                case CoastKind.EF: return "EF";
                case CoastKind.EAny: return "E?";
                default: return "?";
            }
        }

        /// <summary>One flown section of the line, de-duplicated by UT across pieces.</summary>
        internal sealed class LineSec
        {
            internal Recording Rec;
            internal int PieceIndex;
            internal int Index;
            internal TrackSection S;
            internal double Start;
            internal double End;
            internal string Body;
            internal Regime Regime;
            /// <summary>A fence cut this section: its end (or start) is the fence, not the
            /// section's own, so its stored minimum and maximum altitude and its checkpoints
            /// past that instant are not this piece's evidence (3.2: nothing reads past a fence).</summary>
            internal bool ClippedEnd;
            internal bool ClippedStart;
            internal bool OnRails => S.referenceFrame == ReferenceFrame.OrbitalCheckpoint;

            internal LineSec Clip(double start, double end, bool atStart, bool atEnd) => new LineSec
            {
                Rec = Rec, PieceIndex = PieceIndex, Index = Index, S = S, Body = Body, Regime = Regime,
                Start = start, End = end, ClippedStart = ClippedStart || atStart, ClippedEnd = ClippedEnd || atEnd,
            };
        }

        /// <summary>A floor, coast, burn or fence item of the line.</summary>
        internal sealed class LineItem
        {
            internal LineItemType Type;
            internal Regime Regime;
            internal string Body;
            internal double Start;
            internal double End;
            internal readonly List<LineSec> Secs = new List<LineSec>();
            internal Fence Fence;
            // Coast facts.
            internal OrbitFact StartFact;
            internal OrbitFact EndFact;
            internal double Revolutions = double.NaN;

            internal bool IsSpace => Type == LineItemType.Coast || Type == LineItemType.Burn;
        }

        // ------------------------------------------------------------------ sections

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

        /// <summary>The flown sections of the line in time order: predicted sections are never
        /// read; pieces that share an instant are de-duplicated by UT (the later piece wins).</summary>
        internal static List<LineSec> BuildSections(IList<LinePiece> pieces)
        {
            // The line is read in time order: a piece can hold a section later than the next
            // piece's (a chain head that also carries the instant its later switch continuation
            // starts), so the sections of all pieces are ordered by start, piece order breaking ties.
            var order = new List<KeyValuePair<int, int>>();
            for (int p = 0; p < pieces.Count; p++)
            {
                Recording r = pieces[p].Rec;
                if (r?.TrackSections == null) continue;
                for (int i = 0; i < r.TrackSections.Count; i++) order.Add(new KeyValuePair<int, int>(p, i));
            }
            order = order.Select((kv, n) => new { kv, n })
                .OrderBy(x => pieces[x.kv.Key].Rec.TrackSections[x.kv.Value].startUT)
                .ThenBy(x => x.n)
                .Select(x => x.kv).ToList();
            var secs = new List<LineSec>();
            double cursor = double.NegativeInfinity;
            string lastBody = null;
            foreach (KeyValuePair<int, int> pi in order)
            {
                int p = pi.Key, i = pi.Value;
                Recording rec = pieces[p].Rec;
                {
                    TrackSection s = rec.TrackSections[i];
                    if (s.source == TrackSectionSource.Predicted) continue;
                    if (double.IsNaN(s.startUT) || double.IsNaN(s.endUT)) continue;
                    if (s.endUT < cursor - 1e-6) continue;
                    double start = Math.Max(s.startUT, cursor);
                    string body = SectionBody(s) ?? lastBody ?? rec.StartBodyName;
                    while (secs.Count > 0 && secs[secs.Count - 1].Start >= start - 1e-6
                        && secs[secs.Count - 1].End > start)
                        secs.RemoveAt(secs.Count - 1);
                    if (secs.Count > 0 && secs[secs.Count - 1].End > start) secs[secs.Count - 1].End = start;
                    var sec = new LineSec { Rec = rec, PieceIndex = p, Index = i, S = s, Body = body, Start = start, End = s.endUT };
                    sec.Regime = RegimeOf(sec);
                    secs.Add(sec);
                    cursor = Math.Max(cursor, s.endUT);
                    if (!string.IsNullOrEmpty(body)) lastBody = body;
                }
            }
            return secs;
        }

        private static Regime RegimeOf(LineSec sec)
        {
            if (sec.OnRails) return OnRailsInsideAtmosphere(sec) ? Regime.Air : Regime.Coast;
            switch (sec.S.environment)
            {
                case SegmentEnvironment.Atmospheric: return Regime.Air;
                case SegmentEnvironment.Approach: return Regime.Low;
                case SegmentEnvironment.SurfaceMobile:
                case SegmentEnvironment.SurfaceStationary: return Regime.Surface;
                case SegmentEnvironment.ExoPropulsive: return Regime.Burn;
                default: return Regime.Coast;
            }
        }

        private static bool OnRailsInsideAtmosphere(LineSec sec)
        {
            if (sec.S.environment != SegmentEnvironment.Atmospheric) return false;
            Body f = BodyOf(sec.Body);
            if (!f.Known || f.AtmosphereDepth <= 0 || sec.S.checkpoints == null) return false;
            for (int i = 0; i < sec.S.checkpoints.Count; i++)
            {
                OrbitSegment c = sec.S.checkpoints[i];
                double pe = c.semiMajorAxis * (1 - c.eccentricity);
                if (!double.IsNaN(pe) && pe < f.Floor) return true;
            }
            return false;
        }

        /// <summary>A physics-frame powered space section (own copy of the burn unit).</summary>
        internal static bool IsBurnSec(LineSec s) => s.S.environment == SegmentEnvironment.ExoPropulsive && !s.OnRails;

        private static bool IsSpaceRegime(Regime r) => r == Regime.Coast || r == Regime.Burn;

        private static bool SameBody(string a, string b)
            => string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>The last section of the burn run starting at <paramref name="first"/>:
        /// burn sections on one body with physics engine-off gaps up to BurnMergeGapSeconds
        /// merged in (own copy of the run builder). An on-rails section, a body change or a fence
        /// ends it.</summary>
        internal static int ExtendRun(List<LineSec> secs, int first, IList<Fence> fences = null)
        {
            int n = secs.Count;
            int last = first;
            while (true)
            {
                int k = last + 1;
                double gap = 0;
                while (k < n && IsSpaceRegime(secs[k].Regime) && !IsBurnSec(secs[k]) && !secs[k].OnRails
                    && SameBody(secs[k - 1].Body, secs[k].Body))
                {
                    gap += secs[k].End - secs[k].Start;
                    if (gap > BurnMergeGapSeconds) break;
                    k++;
                }
                if (k >= n || gap > BurnMergeGapSeconds || !IsBurnSec(secs[k])
                    || !SameBody(secs[k - 1].Body, secs[k].Body)
                    // A fence between two burn sections ends the run: merging would read the
                    // engine past the fence (3.1 FENCE, a maneuver never spans a fence).
                    || FenceBetween(fences, secs[last].End, secs[k].Start))
                    return last;
                last = k;
            }
        }

        /// <summary>A fence at or after <paramref name="from"/> (less the fence snap) and at or
        /// before <paramref name="to"/> (plus the snap).</summary>
        private static bool FenceBetween(IList<Fence> fences, double from, double to)
        {
            if (fences == null) return false;
            foreach (Fence f in fences)
                if (f.UT >= from - FenceSnapSeconds && f.UT <= to + FenceSnapSeconds) return true;
            return false;
        }

        /// <summary>The engine firings of the line ("any engine thrusting", ignite to last
        /// shutdown), own copy of the Profile's engine intervals.</summary>
        internal static List<KeyValuePair<double, double>> EngineFirings(IList<LinePiece> pieces, double lineEnd)
        {
            var events = new List<PartEvent>();
            foreach (LinePiece p in pieces)
            {
                if (p.Rec?.PartEvents == null) continue;
                foreach (PartEvent e in p.Rec.PartEvents)
                    if (e.eventType == PartEventType.EngineIgnited || e.eventType == PartEventType.EngineShutdown
                        || e.eventType == PartEventType.EngineThrottle)
                        events.Add(e);
            }
            events.Sort((a, b) => a.ut.CompareTo(b.ut));
            var on = new HashSet<ulong>();
            var firings = new List<KeyValuePair<double, double>>();
            double open = double.NaN;
            foreach (PartEvent e in events)
            {
                ulong key = ((ulong)e.partPersistentId << 8) | (uint)e.moduleIndex;
                bool fires = e.eventType == PartEventType.EngineIgnited
                    || (e.eventType == PartEventType.EngineThrottle && e.value > 0f);
                if (fires) on.Add(key);
                else on.Remove(key);
                if (on.Count > 0 && double.IsNaN(open)) open = e.ut;
                if (on.Count == 0 && !double.IsNaN(open))
                {
                    firings.Add(new KeyValuePair<double, double>(open, e.ut));
                    open = double.NaN;
                }
            }
            if (!double.IsNaN(open)) firings.Add(new KeyValuePair<double, double>(open, lineEnd));
            return firings;
        }

        /// <summary>The engine time of a run [start, end]: the firings that overlap it
        /// (EngineMatchSeconds around), clipped; the section span when no firing overlaps.</summary>
        internal static double EngineTime(List<KeyValuePair<double, double>> firings, double start, double end)
        {
            double lo = start - EngineMatchSeconds, hi = end + EngineMatchSeconds;
            double s = double.NaN, e = double.NaN;
            foreach (var f in firings)
            {
                if (f.Value < lo || f.Key > hi) continue;
                s = double.IsNaN(s) ? f.Key : Math.Min(s, f.Key);
                e = double.IsNaN(e) ? f.Value : Math.Max(e, f.Value);
            }
            if (double.IsNaN(s)) return end - start;
            return Math.Min(e, hi) - Math.Max(s, lo);
        }

        // ------------------------------------------------------------------ items

        /// <summary>The line's items: burn runs (taps dropped back to coast), coasts (space on
        /// one body), floor runs (one regime on one body), with every fence inserted as an item
        /// that splits the coast or burn it falls inside.</summary>
        internal static List<LineItem> BuildItems(List<LineSec> secs, List<KeyValuePair<double, double>> firings,
            IList<Fence> fences, bool reverseSameInstant = false)
        {
            int n = secs.Count;
            var burnRunEnd = new int[n];
            var isBurn = new bool[n];
            for (int i = 0; i < n;)
            {
                if (!IsBurnSec(secs[i])) { i++; continue; }
                int last = ExtendRun(secs, i, fences);
                if (EngineTime(firings, secs[i].Start, secs[last].End) >= TapSeconds)
                {
                    for (int k = i; k <= last; k++) isBurn[k] = true;
                    burnRunEnd[i] = last;
                }
                i = last + 1;
            }
            var items = new List<LineItem>();
            for (int i = 0; i < n;)
            {
                int j = i;
                LineItem it;
                if (isBurn[i])
                {
                    j = burnRunEnd[i];
                    it = new LineItem { Type = LineItemType.Burn, Regime = Regime.Burn };
                }
                else if (IsSpaceRegime(secs[i].Regime))
                {
                    while (j + 1 < n && !isBurn[j + 1] && IsSpaceRegime(secs[j + 1].Regime)
                        && SameBody(secs[j].Body, secs[j + 1].Body))
                        j++;
                    it = new LineItem { Type = LineItemType.Coast, Regime = Regime.Coast };
                }
                else
                {
                    while (j + 1 < n && secs[j + 1].Regime == secs[i].Regime && SameBody(secs[j].Body, secs[j + 1].Body))
                        j++;
                    it = new LineItem { Type = LineItemType.Floor, Regime = secs[i].Regime };
                }
                for (int k = i; k <= j; k++) it.Secs.Add(secs[k]);
                it.Body = secs[i].Body;
                it.Start = secs[i].Start;
                it.End = secs[j].End;
                items.Add(it);
                i = j + 1;
            }
            if (fences != null)
            {
                var sorted = new List<Fence>(fences);
                SortFences(sorted, reverseSameInstant);
                foreach (Fence f in sorted) InsertFence(items, f);
            }
            return items;
        }

        private const double FenceSnapSeconds = 0.05;

        private static void InsertFence(List<LineItem> items, Fence f)
        {
            var marker = new LineItem { Type = LineItemType.Fence, Fence = f, Start = f.UT, End = f.UT };
            for (int i = 0; i < items.Count; i++)
            {
                LineItem it = items[i];
                if (it.Type == LineItemType.Fence) continue;
                if (f.UT <= it.Start + FenceSnapSeconds)
                {
                    if (f.Kind == FenceKind.Fork) ClipLastSectionBefore(items, i);
                    marker.Body = it.Body;
                    items.Insert(i, marker);
                    return;
                }
                if (f.UT < it.End - FenceSnapSeconds)
                {
                    // Inside the item: split it (a fence inside a burn splits the burn). A
                    // section that straddles the fence is clipped on both sides, so the head
                    // reads nothing of it past the fence (3.2, the held tier of revision 4).
                    var tail = new LineItem { Type = it.Type, Regime = it.Regime, Body = it.Body, Start = f.UT, End = it.End };
                    var head = new List<LineSec>();
                    foreach (LineSec s in it.Secs)
                    {
                        bool straddles = s.Start < f.UT && s.End > f.UT;
                        if (s.End > f.UT) tail.Secs.Add(straddles ? s.Clip(f.UT, s.End, true, false) : s);
                        if (s.Start < f.UT) head.Add(straddles ? s.Clip(s.Start, f.UT, false, true) : s);
                    }
                    it.Secs.Clear();
                    it.Secs.AddRange(head);
                    it.End = f.UT;
                    marker.Body = it.Body;
                    items.Insert(i + 1, marker);
                    items.Insert(i + 2, tail);
                    return;
                }
            }
            if (f.Kind == FenceKind.Fork) ClipLastSectionBefore(items, items.Count);
            marker.Body = items.Count > 0 ? items[items.Count - 1].Body : null;
            items.Add(marker);
        }

        /// <summary>The section that ends where a fork starts is HEAD's last one, cut by
        /// `RecordingOptimizer.SplitAtUT`, which copies the straddling section's minimum and
        /// maximum altitude to both halves: read as clipped, so only its own samples count
        /// (3.2, nothing reads past a fence).</summary>
        private static void ClipLastSectionBefore(List<LineItem> items, int index)
        {
            for (int k = index - 1; k >= 0; k--)
            {
                if (items[k].Type == LineItemType.Fence) continue;
                List<LineSec> secs = items[k].Secs;
                if (secs.Count == 0) return;
                LineSec s = secs[secs.Count - 1];
                if (!s.ClippedEnd) secs[secs.Count - 1] = s.Clip(s.Start, s.End, false, true);
                return;
            }
        }

        // ------------------------------------------------------------------ Kepler

        /// <summary>The position of a conic around a body of gravitational parameter
        /// <paramref name="mu"/> at <paramref name="ut"/>, in the conic's own inertial frame
        /// (the same frame for every conic in the recorder's convention).</summary>
        internal static bool PositionAt(Conic c, double ut, double mu, out double x, out double y, out double z)
            => new ConicMotion(c, mu).At(ut, out x, out y, out z);

        /// <summary>A conic with every term that does not depend on time already computed, for the
        /// encounter test's thousands of steps. Each stored term is a whole left-to-right prefix or
        /// parenthesis of the original expression, so a position is the same to the last bit: the
        /// split rule version 4 reads it, and committed rows were cut by it.</summary>
        private struct ConicMotion
        {
            private readonly bool valid;
            private readonly double a, e, absA, n, m0, epoch, minor;
            private readonly double xx, xy, yx, yy, zx, zy;

            internal ConicMotion(Conic c, double mu)
            {
                this = default(ConicMotion);
                valid = c.Valid && !double.IsNaN(mu) && mu > 0;
                if (!valid) return;
                a = c.Sma;
                e = c.Ecc;
                absA = Math.Abs(a);
                n = Math.Sqrt(mu / (absA * absA * absA));
                m0 = c.MeanAnomalyAtEpoch;
                epoch = c.Epoch;
                minor = e < 1 ? a * Math.Sqrt(1 - e * e) : absA * Math.Sqrt(e * e - 1);
                double deg = Math.PI / 180.0;
                double O = c.Lan * deg, w = c.ArgPe * deg, inc = c.Inc * deg;
                double cO = Math.Cos(O), sO = Math.Sin(O), cw = Math.Cos(w), sw = Math.Sin(w), ci = Math.Cos(inc), si = Math.Sin(inc);
                xx = cO * cw - sO * sw * ci;
                xy = -cO * sw - sO * cw * ci;
                yx = sO * cw + cO * sw * ci;
                yy = -sO * sw + cO * cw * ci;
                zx = sw * si;
                zy = cw * si;
            }

            internal bool At(double ut, out double x, out double y, out double z)
            {
                x = y = z = double.NaN;
                if (!valid) return false;
                double m = m0 + n * (ut - epoch);
                if (double.IsNaN(m) || double.IsInfinity(m)) return false;
                double px, py;
                if (e < 1)
                {
                    m %= 2 * Math.PI;
                    double E = e > 0.8 ? Math.PI : m;
                    for (int k = 0; k < 50; k++)
                    {
                        double d = (E - e * Math.Sin(E) - m) / (1 - e * Math.Cos(E));
                        E -= d;
                        if (Math.Abs(d) < 1e-12) break;
                    }
                    px = a * (Math.Cos(E) - e);
                    py = minor * Math.Sin(E);
                }
                else
                {
                    double H = Math.Log(2 * Math.Abs(m) / e + 1.8) * Math.Sign(m == 0 ? 1 : m);
                    for (int k = 0; k < 80; k++)
                    {
                        double d = (e * Math.Sinh(H) - H - m) / (e * Math.Cosh(H) - 1);
                        H -= d;
                        if (Math.Abs(d) < 1e-12) break;
                    }
                    px = absA * (e - Math.Cosh(H));
                    py = minor * Math.Sinh(H);
                }
                x = xx * px + xy * py;
                y = yx * px + yy * py;
                z = zx * px + zy * py;
                return !double.IsNaN(x) && !double.IsNaN(y) && !double.IsNaN(z);
            }
        }

        private static bool AnyInReach(List<EncounterChild> children, double nearest, double farthest)
        {
            foreach (EncounterChild k in children)
                if (!(farthest < k.Near || nearest > k.Far)) return true;
            return false;
        }

        /// <summary>A child body in the encounter test: its motion, and the band of distances from
        /// the parent outside which nothing can be inside its SOI (its own distance range widened by
        /// the SOI radius and a millionth, far above the rounding of a position).</summary>
        private struct EncounterChild
        {
            internal string Name;
            internal double SoiRadius, Near, Far;
            internal ConicMotion Motion;

            internal EncounterChild(Body k, double mu)
            {
                Name = k.Name;
                SoiRadius = k.SoiRadius;
                double margin = 1e-6 * k.Sma;
                Near = k.Sma * (1 - k.Ecc) - k.SoiRadius - margin;
                Far = k.Sma * (1 + k.Ecc) + k.SoiRadius + margin;
                Motion = new ConicMotion(BodyConic(k), mu);
            }
        }

        internal static Conic BodyConic(Body b) => new Conic
        {
            Sma = b.Sma, Ecc = b.Ecc, Inc = b.Inc, Lan = b.Lan, ArgPe = b.ArgPe,
            MeanAnomalyAtEpoch = b.MeanAnomalyAtEpoch, Epoch = 0, Body = b.Parent,
        };

        /// <summary>The period of a closed conic around <paramref name="mu"/>, NaN otherwise.</summary>
        internal static double Period(Conic c, double mu)
        {
            if (!c.Valid || !c.Closed || double.IsNaN(mu) || mu <= 0) return double.NaN;
            return 2 * Math.PI * Math.Sqrt(c.Sma * c.Sma * c.Sma / mu);
        }

        /// <summary>
        /// REACHES, the encounter test (3.1): the conic is propagated from <paramref name="fromUT"/>
        /// over one period (bound; an escape 50 days, 30 times that around the Sun) in fixed
        /// steps, stopping at the SOI edge, against the conics of the other children of its body
        /// from the frozen table; it meets child K when its distance to K falls under K's SOI
        /// radius. The parent is met when the conic escapes or its apoapsis radius is at least
        /// 0.9 of the SOI radius. Returns the first body met by time, or null; false when the
        /// body is not in the table.
        /// </summary>
        internal static bool TryEncounter(Conic c, double fromUT, string exclude, out string met, out double metUT)
        {
            met = null;
            metUT = double.NaN;
            Body body = BodyOf(c.Body);
            if (!body.Known || !c.Valid) return false;
            double mu = body.GravParameter;
            bool closed = c.Closed && c.ApoapsisRadius <= body.SoiRadius;
            double horizon = closed ? Period(c, mu)
                : EscapeHorizonSeconds * (body.Name == "Sun" ? SunHorizonFactor : 1.0);
            if (double.IsNaN(horizon) || horizon <= 0) return false;
            var children = new List<EncounterChild>();
            foreach (Body k in ChildrenOf(body.Name))
                if (!string.Equals(k.Name, exclude, StringComparison.Ordinal)) children.Add(new EncounterChild(k, mu));
            var motion = new ConicMotion(c, mu);
            double step = horizon / EncounterSteps;
            // A closed coast whose whole distance range lies outside every child's band meets none,
            // so no step has anything to test. Up to eccentricity 0.8 a position cannot fail between
            // two that succeed (the anomaly is linear in time and the solve stays finite).
            bool nothingInReach = closed && c.Ecc <= 0.8 && !AnyInReach(children, c.PeriapsisRadius, c.ApoapsisRadius)
                && motion.At(fromUT, out _, out _, out _) && motion.At(fromUT + horizon, out _, out _, out _);
            for (int i = 0; i <= EncounterSteps && !nothingInReach; i++)
            {
                double t = fromUT + i * step;
                if (!motion.At(t, out double x, out double y, out double z)) return false;
                double r = Math.Sqrt(x * x + y * y + z * z);
                if (r > body.SoiRadius) break;
                foreach (EncounterChild k in children)
                {
                    if (r < k.Near || r > k.Far) continue;
                    if (!k.Motion.At(t, out double kx, out double ky, out double kz)) continue;
                    double dx = x - kx, dy = y - ky, dz = z - kz;
                    if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < k.SoiRadius)
                    {
                        met = k.Name;
                        metUT = t;
                        return true;
                    }
                }
            }
            if (!string.IsNullOrEmpty(body.Parent) && !string.Equals(body.Parent, exclude, StringComparison.Ordinal)
                && (!closed || c.ApoapsisRadius >= ParentReachFraction * body.SoiRadius))
            {
                met = body.Parent;
                metUT = fromUT;
            }
            return true;
        }

        // ------------------------------------------------------------------ orbit facts

        internal static OrbitFact FromConic(Conic c, Tier tier, double evidenceUT, double fromUT)
        {
            var o = new OrbitFact { Tier = tier, Body = c.Body, HasConic = true, Conic = c, EvidenceUT = evidenceUT };
            Body f = BodyOf(c.Body);
            if (!f.Known || !c.Valid) return o;
            double soi = double.IsInfinity(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
            o.Energy = c.Closed && c.ApoapsisRadius <= soi ? Energy.Bound : Energy.Escaping;
            double pe = c.PeriapsisRadius;
            o.Periapsis = pe < f.Radius ? Periapsis.SubSurface : pe < f.Floor ? Periapsis.InAir : Periapsis.Clear;
            if (TryEncounter(c, fromUT, null, out string met, out _))
            {
                o.ReachKnown = true;
                o.Reaches = met;
            }
            return o;
        }

        internal static OrbitFact FromMeasured(MeasuredFact m, string body, double evidenceUT)
        {
            var o = new OrbitFact
            {
                Tier = Tier.Measured, Body = body, Energy = m.Energy, Periapsis = m.Periapsis,
                HasMeasuredSma = !double.IsNaN(m.Sma), MeasuredSma = m.Sma,
                MeasuredApoapsisRadius = m.ApoapsisRadius, EvidenceUT = evidenceUT,
            };
            // No orientation and no phase: the encounter test cannot run. The parent is read
            // from the apoapsis; a child only when the apoapsis cannot reach any child's band.
            Body f = BodyOf(body);
            if (!f.Known) return o;
            if (m.Energy == Energy.Escaping) { o.ReachKnown = true; o.Reaches = f.Parent; return o; }
            if (!string.IsNullOrEmpty(f.Parent) && m.ApoapsisRadius >= ParentReachFraction * f.SoiRadius)
            {
                o.ReachKnown = true;
                o.Reaches = f.Parent;
                return o;
            }
            bool couldMeetChild = false;
            foreach (Body k in ChildrenOf(f.Name))
                if (m.ApoapsisRadius >= k.Sma * (1 - k.Ecc) - k.SoiRadius && m.PeriapsisRadius <= k.Sma * (1 + k.Ecc) + k.SoiRadius)
                    couldMeetChild = true;
            if (!couldMeetChild) o.ReachKnown = true;
            return o;
        }

        internal static OrbitFact Falling(string body, Tier tier, double evidenceUT)
        {
            Body f = BodyOf(body);
            return new OrbitFact
            {
                Tier = tier, Body = body, Energy = Energy.Bound, EvidenceUT = evidenceUT,
                Periapsis = f.Known && f.AtmosphereDepth > 0 ? Periapsis.InAir : Periapsis.SubSurface,
                ReachKnown = true,
            };
        }

        /// <summary>The ORBIT node of a ghost snapshot (a ProtoVessel VESSEL node) taken at a
        /// split at <paramref name="splitUT"/>: read when its epoch lies within
        /// SnapshotEpochWindowSeconds of the split and its situation is ORBITING, SUB_ORBITAL
        /// or ESCAPING.</summary>
        internal static bool TryReadSnapshotConic(ConfigNode vessel, double splitUT, out Conic c)
        {
            c = default(Conic);
            if (vessel == null) return false;
            ConfigNode v = vessel.HasNode("ORBIT") ? vessel : vessel.GetNode("VESSEL");
            if (v == null) return false;
            string sit = v.GetValue("sit");
            if (sit != "ORBITING" && sit != "SUB_ORBITAL" && sit != "ESCAPING") return false;
            ConfigNode orbit = v.GetNode("ORBIT");
            if (orbit == null) return false;
            var ic = CultureInfo.InvariantCulture;
            if (!double.TryParse(orbit.GetValue("SMA"), NumberStyles.Float, ic, out double sma)
                || !double.TryParse(orbit.GetValue("ECC"), NumberStyles.Float, ic, out double ecc)
                || !double.TryParse(orbit.GetValue("INC"), NumberStyles.Float, ic, out double inc)
                || !double.TryParse(orbit.GetValue("LPE"), NumberStyles.Float, ic, out double lpe)
                || !double.TryParse(orbit.GetValue("LAN"), NumberStyles.Float, ic, out double lan)
                || !double.TryParse(orbit.GetValue("MNA"), NumberStyles.Float, ic, out double mna)
                || !double.TryParse(orbit.GetValue("EPH"), NumberStyles.Float, ic, out double eph)
                || !int.TryParse(orbit.GetValue("REF"), NumberStyles.Integer, ic, out int refIndex))
                return false;
            if (Math.Abs(eph - splitUT) > SnapshotEpochWindowSeconds) return false;
            string body = BodyNameOfIndex(refIndex);
            if (body == null) return false;
            c = new Conic { Sma = sma, Ecc = ecc, Inc = inc, Lan = lan, ArgPe = lpe, MeanAnomalyAtEpoch = mna, Epoch = eph, Body = body };
            return c.Valid;
        }
    }
}
