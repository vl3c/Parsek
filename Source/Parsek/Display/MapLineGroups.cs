using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Which rule of docs/dev/design-map-lines-by-section.md 2.4 made a group.</summary>
    internal enum MapGroupRule
    {
        /// <summary>G1 / G1b: the climb to the circularization's end, or to the injection's first burn.</summary>
        Launch = 0,
        /// <summary>G2 / G2b: one orbit of an Orbit or Rendezvous run, closed by the maneuver that changes it.</summary>
        Orbit,
        /// <summary>G3 (and the injection's burn of G1b): one body of a leg.</summary>
        Transfer,
        /// <summary>G4 / G4b: a fall to the ground or the line's end.</summary>
        Fall,
        /// <summary>G5: an aerobraking, aerocapture or atmosphere pass section.</summary>
        AirPass,
        /// <summary>G6: a surface stay or an atmospheric flight.</summary>
        SurfaceOrAir,
        /// <summary>G7: docked.</summary>
        Docked,
        /// <summary>G8: anything else (Unclassified, a lone circularization or injection).</summary>
        Other,
    }

    /// <summary>What sits at a group edge (the <c>openedBy</c> / <c>closedBy</c> of the log line, 7.1).</summary>
    internal enum MapGroupEdgeKind
    {
        LineStart = 0,
        LineEnd,
        /// <summary>A Profile section edge taken as it is, with no maneuver or SOI change on it.</summary>
        Section,
        Maneuver,
        Soi,
        /// <summary>G2b: a new stored conic with no orbit-changing maneuver before it.</summary>
        Implicit,
    }

    internal struct MapGroupEdge
    {
        public MapGroupEdgeKind Kind;
        public ProfileBurnKind BurnKind;
        public ProfilePhaseKind Phase;

        public override string ToString()
        {
            switch (Kind)
            {
                case MapGroupEdgeKind.LineStart: return "start";
                case MapGroupEdgeKind.LineEnd: return "end";
                case MapGroupEdgeKind.Maneuver: return "maneuver:" + BurnKind;
                case MapGroupEdgeKind.Soi: return "soi";
                case MapGroupEdgeKind.Implicit: return "implicit";
                default: return "section:" + Phase;
            }
        }
    }

    /// <summary>
    /// One group of a line: the part of a Mission Profile section the map draws at a time
    /// (design-map-lines-by-section.md 2.4), half-open <c>[StartUT, EndUT)</c>. Built once per
    /// line and never mutated after.
    /// </summary>
    internal sealed class MapLineGroup
    {
        public int Index;
        public double StartUT;
        public double EndUT;
        public MapGroupRule Rule;
        /// <summary>The Profile phase of the group's first section.</summary>
        public ProfilePhaseKind Phase;
        public string Body;
        public MapGroupEdge OpenedBy;
        public MapGroupEdge ClosedBy;
        /// <summary>The maneuvers whose first burn starts in the group, in UT order.</summary>
        public IReadOnlyList<ProfileManeuverSpan> Maneuvers = Array.Empty<ProfileManeuverSpan>();
        /// <summary>The maneuver that ends exactly at <see cref="EndUT"/> (an orbit change or an
        /// arrival, R4: drawn ahead in this group); null when none does.</summary>
        public ProfileManeuverSpan ClosingManeuver;
        /// <summary>The maneuver that ends exactly at <see cref="StartUT"/>: its After is the orbit
        /// this group starts on. Null when none does.</summary>
        public ProfileManeuverSpan ArrivedBy;
        /// <summary>The orbit the group starts on, when the Profile knows it: the arriving
        /// maneuver's After, else the first section's FirstOrbit when the group starts with it.</summary>
        public ProfileOrbit StartOrbit;
        /// <summary>G2b: the stored conic that opened the group.</summary>
        public bool HasOpeningConic;
        public OrbitSegment OpeningConic;
        public bool IsLast;

        /// <summary>A stay (G2) the Profile gives a bound, clear shape for (stored or measured
        /// elements, 2.5); a held altitude has no shape.</summary>
        public bool HasStayElements
            => Rule == MapGroupRule.Orbit && StartOrbit.HasShape && StartOrbit.Kind == ProfileOrbitKind.InOrbit;

        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} [{3:F1},{4:F1}) {5}->{6}",
                Index, Rule, Body ?? "-", StartUT, EndUT, OpenedBy, ClosedBy);
    }

    /// <summary>Why a recording draws today's window instead of its group (2.8, 7.1 <c>groupSrc=fallback:</c>).</summary>
    internal static class MapGroupFallback
    {
        internal const string NotReady = "not-ready";
        internal const string Eva = "eva";
        internal const string Tiling = "tiling";
        internal const string Empty = "empty";
        internal const string NonePrefix = "none:";
        internal const string LoopUnit = "loop-unit";
        internal const string Overlap = "overlap";
        internal const string LoopShifted = "loop-shifted";
        internal const string OutsideLine = "outside-line";
        /// <summary>The head is before the first group: the forward pass's BeforeDataStart
        /// path (2.4), not logged as a group fallback.</summary>
        internal const string BeforeLine = "before-line";
    }

    /// <summary>The per-frame facts the fallback reads (2.8), never seen by <see cref="MapLineGroups.Build"/>.</summary>
    internal struct MapGroupFrameFacts
    {
        /// <summary>The tree's section map and groups are built.</summary>
        public bool TreeReady;
        /// <summary>The line's own reason for no groups (an EVA line, a tiling problem, a none
        /// answer), null when it has groups.</summary>
        public string LineReason;
        /// <summary>A loop unit, mission loop unit, re-aim member or supply route unit names a member of the chain run.</summary>
        public bool LoopUnit;
        /// <summary>An overlap recording, or (arc Prefix) an overlap instance vessel.</summary>
        public bool Overlap;
        /// <summary>(arc Prefix) the pid is loop-shifted.</summary>
        public bool LoopShifted;
        /// <summary>(arc Prefix) the orbit epoch shift of the pid; 0 or NaN when none.</summary>
        public double EpochShift;
    }

    /// <summary>The window the forward pass draws this frame (3.1).</summary>
    internal struct MapDrawWindow
    {
        public double From;
        public double Stop;
        public bool FromProfile;

        public string Src => FromProfile ? "profile" : "fallback";
    }

    /// <summary>What part of one traced leg is drawn (3.2): NaN bounds are the leg's own ends.</summary>
    internal struct MapLegClip
    {
        public bool Draw;
        public double From;
        public double To;
    }

    internal enum MapArcClipMode
    {
        /// <summary>Today's rule: the arc of the stored segment's span.</summary>
        Segment = 0,
        /// <summary>Stock's full ellipse.</summary>
        FullEllipse,
        /// <summary>From the head forward to the group's end.</summary>
        Open,
    }

    /// <summary>The stock orbit line's clip (3.3).</summary>
    internal struct MapArcClip
    {
        public MapArcClipMode Mode;
        public double From;
        public double To;
    }

    /// <summary>
    /// The map and Tracking Station lines by Mission Profile section
    /// (docs/dev/design-map-lines-by-section.md): the groups of one Profile line
    /// (<see cref="Build"/>, <see cref="Find"/>), the per-frame fallback (2.8) and the four
    /// draw decisions (3.1 to 3.4). Pure: reads only the Recording module's section types,
    /// never a Missions type (Missions references Display), allocates only in Build.
    /// </summary>
    internal static class MapLineGroups
    {
        /// <summary>Two instants this close are one edge (the analyzer's mark tolerance).</summary>
        internal const double EdgeToleranceSeconds = 1e-6;

        /// <summary>An open arc keeps at least this much span (3.3 step 5).</summary>
        internal const double MinOpenArcSeconds = 1.0;

        // ------------------------------------------------------------------ build

        private sealed class Draft
        {
            public double Start;
            public double End;
            public MapGroupRule Rule;
            public ProfilePhaseKind Phase;
            public ProfilePhaseKind LastKind;
            public string Body;
            public bool HasFallSection;
            public bool StartsAtSection;
            public ProfileOrbit FirstSectionOrbit;
            public readonly List<RecordingSection> Sections = new List<RecordingSection>();
        }

        private struct Cut
        {
            public double UT;
            public MapGroupEdge Edge;
            public string BodyAfter;
            public bool HasConic;
            public OrbitSegment Conic;
        }

        /// <summary>The groups of <paramref name="line"/>; empty when the line takes the fallback.</summary>
        internal static MapLineGroup[] Build(RecordingSectionLine line) => Build(line, null, out string _);

        internal static MapLineGroup[] Build(RecordingSectionLine line, out string fallbackReason)
            => Build(line, null, out fallbackReason);

        /// <summary>
        /// The groups of one Profile line (2.4), first to last, tiling the line's sections
        /// half-open with no gap and no overlap. Empty, with <paramref name="fallbackReason"/>
        /// set, for an empty line, an EVA line or a plan that does not tile (G9). Deterministic:
        /// the same line gives the same groups. <paramref name="bodyFacts"/> (null: none) reads
        /// the orbit a G2b group starts on from its opening conic, the way the analyzer reads a
        /// stored conic; the caller fills it from the live bodies.
        /// </summary>
        internal static MapLineGroup[] Build(RecordingSectionLine line,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts, out string fallbackReason)
        {
            fallbackReason = LineFallbackReason(line);
            if (fallbackReason != null) return Array.Empty<MapLineGroup>();
            IReadOnlyList<RecordingSection> sections = line.Sections;
            var maneuvers = new List<ProfileManeuverSpan>();
            var soi = new List<RecordingSoiChange>();
            foreach (RecordingSection s in sections)
            {
                if (s.Maneuvers != null) maneuvers.AddRange(s.Maneuvers);
                if (s.SoiChanges != null) soi.AddRange(s.SoiChanges);
            }

            List<Draft> drafts = Drafts(sections);
            var groups = new List<MapLineGroup>();
            foreach (Draft d in drafts)
                foreach (MapLineGroup g in CutDraft(d, maneuvers, soi))
                    // A zero-length group holds no instant; dropping it keeps the tiling.
                    if (g.EndUT - g.StartUT > EdgeToleranceSeconds) groups.Add(g);
            if (groups.Count == 0)
            {
                fallbackReason = MapGroupFallback.Empty;
                return Array.Empty<MapLineGroup>();
            }
            for (int i = 0; i < groups.Count; i++)
            {
                MapLineGroup g = groups[i];
                g.Index = i;
                if (i > 0) g.StartUT = groups[i - 1].EndUT;
                g.IsLast = i == groups.Count - 1;
                g.Maneuvers = ManeuversStartingIn(maneuvers, g.StartUT, g.EndUT, g.IsLast);
                g.ClosingManeuver = ManeuverEndingAt(maneuvers, g.EndUT);
                g.ArrivedBy = ManeuverEndingAt(maneuvers, g.StartUT);
                if (g.ArrivedBy != null && g.ArrivedBy.After.IsKnown) g.StartOrbit = g.ArrivedBy.After;
                else if (g.HasOpeningConic && bodyFacts != null)
                    g.StartOrbit = MissionPhaseAnalyzer.FromSegment(g.OpeningConic,
                        bodyFacts(g.OpeningConic.bodyName), ProfileEvidenceTier.Stored);
                // A plain section edge is named by the section that opens after it.
                if (i > 0 && groups[i - 1].ClosedBy.Kind == MapGroupEdgeKind.Section)
                    groups[i - 1].ClosedBy = new MapGroupEdge { Kind = MapGroupEdgeKind.Section, Phase = g.Phase };
            }
            groups[0].OpenedBy = new MapGroupEdge { Kind = MapGroupEdgeKind.LineStart };
            groups[groups.Count - 1].ClosedBy = new MapGroupEdge { Kind = MapGroupEdgeKind.LineEnd };
            return groups.ToArray();
        }

        /// <summary>Why a line has no groups (G9), or null. Pure.</summary>
        internal static string LineFallbackReason(RecordingSectionLine line)
        {
            if (line == null || line.Sections == null || line.Sections.Count == 0) return MapGroupFallback.Empty;
            if (line.IsEva) return MapGroupFallback.Eva;
            if (line.TilingProblem != null) return MapGroupFallback.Tiling;
            for (int i = 0; i < line.Sections.Count; i++)
            {
                RecordingSection s = line.Sections[i];
                if (s == null || double.IsNaN(s.StartUT) || double.IsNaN(s.EndUT) || s.EndUT < s.StartUT)
                    return MapGroupFallback.Tiling;
                if (i > 0 && Math.Abs(s.StartUT - line.Sections[i - 1].EndUT) > EdgeToleranceSeconds)
                    return MapGroupFallback.Tiling;
            }
            return null;
        }

        /// <summary>The fallback reason of a lookup answer with no line to draw (G9), or null
        /// when the slice has a line.</summary>
        internal static string SliceFallbackReason(RecordingSectionSlice slice)
        {
            if (slice == null) return MapGroupFallback.NotReady;
            if (slice.NoneReason != null) return MapGroupFallback.NonePrefix + slice.NoneReason;
            return slice.Line == null ? MapGroupFallback.Empty : null;
        }

        // Stage one: the sections merged into runs (G1, G1b, G2's run, G4, G4b); every other
        // section is one draft.
        private static List<Draft> Drafts(IReadOnlyList<RecordingSection> sections)
        {
            var drafts = new List<Draft>();
            double movedStart = double.NaN;
            for (int i = 0; i < sections.Count; i++)
            {
                RecordingSection s = sections[i];
                Draft prev = drafts.Count > 0 ? drafts[drafts.Count - 1] : null;
                if (s.Kind == ProfilePhaseKind.Injection && TryInjection(s, i + 1 < sections.Count ? sections[i + 1] : null,
                        prev, drafts, out double cut))
                {
                    movedStart = cut;
                    continue;
                }
                if (prev != null && Joins(prev, s))
                {
                    prev.End = s.EndUT;
                    prev.Sections.Add(s);
                    prev.LastKind = s.Kind;
                    if (IsFallKind(s.Kind))
                    {
                        prev.HasFallSection = true;
                        prev.Rule = MapGroupRule.Fall;
                    }
                    continue;
                }
                var d = new Draft
                {
                    Start = double.IsNaN(movedStart) ? s.StartUT : movedStart,
                    End = s.EndUT,
                    Rule = RuleOf(s),
                    Phase = s.Kind,
                    LastKind = s.Kind,
                    Body = s.Body,
                    HasFallSection = IsFallKind(s.Kind),
                    StartsAtSection = double.IsNaN(movedStart),
                    FirstSectionOrbit = s.FirstOrbit,
                };
                d.Sections.Add(s);
                drafts.Add(d);
                movedStart = double.NaN;
            }
            return drafts;
        }

        // G1b: the launch group closes at the injection maneuver's FIRST burn's start, and the
        // transfer group opens there; the Injection section itself is folded into the two.
        private static bool TryInjection(RecordingSection s, RecordingSection next, Draft prev, List<Draft> drafts,
            out double cut)
        {
            cut = double.NaN;
            ProfileManeuverSpan m = null;
            if (s.Maneuvers != null)
                foreach (ProfileManeuverSpan x in s.Maneuvers)
                    if (x.BurnKind == ProfileBurnKind.Injection) { m = x; break; }
            if (m == null) return false;
            cut = Math.Max(s.StartUT, Math.Min(m.FirstBurnStartUT, s.EndUT));
            if (prev != null && prev.Rule == MapGroupRule.Launch && SameBody(prev.Body, s.Body))
            {
                prev.End = cut;
                prev.Sections.Add(s);
            }
            else if (cut > s.StartUT + EdgeToleranceSeconds)
            {
                var head = new Draft
                {
                    Start = s.StartUT, End = cut, Rule = MapGroupRule.Launch, Phase = s.Kind, LastKind = s.Kind,
                    Body = s.Body, StartsAtSection = true, FirstSectionOrbit = s.FirstOrbit,
                };
                head.Sections.Add(s);
                drafts.Add(head);
            }
            if (next != null && next.Kind == ProfilePhaseKind.Transfer) return true;
            // No Transfer follows: the injection's burn is a leg group of its own.
            var tail = new Draft
            {
                Start = cut, End = s.EndUT, Rule = MapGroupRule.Transfer, Phase = s.Kind, LastKind = s.Kind,
                Body = s.Body,
            };
            tail.Sections.Add(s);
            drafts.Add(tail);
            cut = double.NaN;
            return true;
        }

        private static bool Joins(Draft d, RecordingSection s)
        {
            if (!SameBody(d.Body, s.Body)) return false;
            switch (d.Rule)
            {
                case MapGroupRule.Launch:
                    // G1: the ascent and the circularization are one group.
                    return d.LastKind == ProfilePhaseKind.Ascent && s.Kind == ProfilePhaseKind.Circularization;
                case MapGroupRule.Orbit:
                    // G2: an Orbit <-> Rendezvous edge on one body is not a cut by itself.
                    return IsOrbitKind(s.Kind);
                case MapGroupRule.Fall:
                    // G4: deorbit, descent and reentry on one body are one fall; G4b: a falling
                    // coast joins the fall's own Reentry or Descent.
                    if (!IsFallKind(s.Kind)) return false;
                    return d.HasFallSection
                        || s.Kind == ProfilePhaseKind.Reentry || s.Kind == ProfilePhaseKind.Descent;
                default:
                    return false;
            }
        }

        internal static MapGroupRule RuleOf(RecordingSection s)
        {
            switch (s.Kind)
            {
                case ProfilePhaseKind.Prelaunch:
                case ProfilePhaseKind.Ascent:
                case ProfilePhaseKind.Circularization:
                    return MapGroupRule.Launch;
                case ProfilePhaseKind.Orbit:
                case ProfilePhaseKind.Rendezvous:
                    return MapGroupRule.Orbit;
                case ProfilePhaseKind.Transfer:
                    return MapGroupRule.Transfer;
                case ProfilePhaseKind.Deorbit:
                case ProfilePhaseKind.Descent:
                case ProfilePhaseKind.Reentry:
                case ProfilePhaseKind.SuborbitalHop:
                    return MapGroupRule.Fall;
                case ProfilePhaseKind.Aerobraking:
                case ProfilePhaseKind.Aerocapture:
                case ProfilePhaseKind.AtmospherePass:
                    return MapGroupRule.AirPass;
                case ProfilePhaseKind.SurfaceStay:
                case ProfilePhaseKind.Flight:
                    return MapGroupRule.SurfaceOrAir;
                case ProfilePhaseKind.Docked:
                    return MapGroupRule.Docked;
                case ProfilePhaseKind.Unclassified:
                    // G4b: a coast that ends falling with no maneuver to open a fall.
                    return s.UnclassifiedReason == MissionPhaseAnalyzer.ReasonFallingNoAscent
                        ? MapGroupRule.Fall : MapGroupRule.Other;
                default:
                    return MapGroupRule.Other;
            }
        }

        private static bool IsOrbitKind(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Orbit || k == ProfilePhaseKind.Rendezvous;

        // The sections G4 merges; a falling coast (G4b) is a Fall draft that has none of them.
        private static bool IsFallKind(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Deorbit || k == ProfilePhaseKind.Descent || k == ProfilePhaseKind.Reentry;

        /// <summary>The maneuvers that keep the ship orbiting (2.4: "orbit change"): G2 cuts at
        /// their last burn's end (R2, R4).</summary>
        internal static bool IsOrbitChange(ProfileBurnKind k)
            => k == ProfileBurnKind.OrbitChange || k == ProfileBurnKind.PlaneChange
               || k == ProfileBurnKind.Phasing || k == ProfileBurnKind.Approach;

        /// <summary>The maneuvers that arrive in an orbit: already Profile section edges, and
        /// inside an orbit run they close their group at the last burn's end like an orbit
        /// change (R4).</summary>
        internal static bool IsArrival(ProfileBurnKind k)
            => k == ProfileBurnKind.Circularization || k == ProfileBurnKind.Capture
               || k == ProfileBurnKind.CaptureAerobraking || k == ProfileBurnKind.PeriapsisRaise;

        /// <summary>The maneuvers that leave an orbit (R3): they open the group after them at
        /// their first burn's start. Correction and Unknown are no cut.</summary>
        internal static bool IsDeparture(ProfileBurnKind k)
            => k == ProfileBurnKind.Transfer || k == ProfileBurnKind.Return || k == ProfileBurnKind.Escape
               || k == ProfileBurnKind.Injection || k == ProfileBurnKind.Deorbit || k == ProfileBurnKind.Landing
               || k == ProfileBurnKind.PeriapsisLowering;

        // Stage two: one draft's groups. Every draft is cut at a change of body (R2; G3 for a
        // Transfer); an orbit run (G2) also at each maneuver that changes the orbit (its last
        // burn's end) or leaves it (its first burn's start), and then at each new stored conic
        // with no such maneuver before it (G2b).
        private static List<MapLineGroup> CutDraft(Draft d, List<ProfileManeuverSpan> maneuvers,
            List<RecordingSoiChange> soi)
        {
            var cuts = new List<Cut>();
            foreach (RecordingSoiChange c in soi)
                if (Inside(c.UT, d.Start, d.End))
                    cuts.Add(new Cut { UT = c.UT, Edge = new MapGroupEdge { Kind = MapGroupEdgeKind.Soi }, BodyAfter = c.ToBody });
            if (d.Rule == MapGroupRule.Orbit)
                foreach (ProfileManeuverSpan m in maneuvers)
                {
                    double ut;
                    if (IsOrbitChange(m.BurnKind) || IsArrival(m.BurnKind)) ut = m.LastBurnEndUT;
                    else if (IsDeparture(m.BurnKind)) ut = m.FirstBurnStartUT;
                    else continue;
                    if (Inside(ut, d.Start, d.End))
                        cuts.Add(new Cut
                        {
                            UT = ut, Edge = new MapGroupEdge { Kind = MapGroupEdgeKind.Maneuver, BurnKind = m.BurnKind },
                        });
                }
            cuts.Sort((a, b) => a.UT.CompareTo(b.UT));
            DedupeCuts(cuts);
            if (d.Rule == MapGroupRule.Orbit) AddImplicitCuts(d, cuts);

            var list = new List<MapLineGroup>();
            double start = d.Start;
            string body = d.Body;
            MapGroupEdge opened = EdgeAt(d.Start, d.Phase, maneuvers, soi, opening: true);
            bool hasConic = false;
            OrbitSegment conic = default(OrbitSegment);
            foreach (Cut c in cuts)
            {
                list.Add(NewGroup(d, start, c.UT, body, opened, c.Edge, hasConic, conic, list.Count == 0));
                start = c.UT;
                if (c.BodyAfter != null) body = c.BodyAfter;
                opened = c.Edge;
                hasConic = c.HasConic;
                conic = c.Conic;
            }
            list.Add(NewGroup(d, start, d.End, body, opened,
                EdgeAt(d.End, d.LastKind, maneuvers, soi, opening: false), hasConic, conic, list.Count == 0));
            return list;
        }

        private static MapLineGroup NewGroup(Draft d, double start, double end, string body, MapGroupEdge opened,
            MapGroupEdge closed, bool hasConic, OrbitSegment conic, bool first)
        {
            var g = new MapLineGroup
            {
                StartUT = start, EndUT = end, Rule = d.Rule, Phase = d.Phase, Body = body,
                OpenedBy = opened, ClosedBy = closed, HasOpeningConic = hasConic, OpeningConic = conic,
            };
            if (first && d.StartsAtSection) g.StartOrbit = d.FirstSectionOrbit;
            return g;
        }

        // Two cuts at one instant are one; the first cause in UT order (a maneuver before an
        // SOI change at the same instant, by the stable sort's insertion order) is kept.
        private static void DedupeCuts(List<Cut> cuts)
        {
            for (int i = cuts.Count - 1; i > 0; i--)
                if (cuts[i].UT - cuts[i - 1].UT <= EdgeToleranceSeconds) cuts.RemoveAt(i);
        }

        // G2b: inside each piece of an orbit run, two adjacent stored conics that are not the
        // same orbit cut at the second one's start. A maneuver cut between them already split
        // them into two pieces, so only conics of one piece are compared.
        private static void AddImplicitCuts(Draft d, List<Cut> cuts)
        {
            var conics = new List<OrbitSegment>();
            foreach (RecordingSection s in d.Sections)
                if (s.Conics != null) conics.AddRange(s.Conics);
            if (conics.Count < 2) return;
            var added = new List<Cut>();
            for (int k = 1; k < conics.Count; k++)
            {
                OrbitSegment a = conics[k - 1], b = conics[k];
                double ut = b.startUT;
                if (!Inside(ut, d.Start, d.End)) continue;
                if (PieceIndex(cuts, a.startUT) != PieceIndex(cuts, ut)) continue;
                if (TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(a, b)) continue;
                if (NearAnyCut(cuts, ut)) continue;
                added.Add(new Cut
                {
                    UT = ut, Edge = new MapGroupEdge { Kind = MapGroupEdgeKind.Implicit }, HasConic = true, Conic = b,
                });
            }
            if (added.Count == 0) return;
            cuts.AddRange(added);
            cuts.Sort((x, y) => x.UT.CompareTo(y.UT));
            DedupeCuts(cuts);
        }

        // Which piece between the cuts an instant lies in (half-open, a cut starts a piece).
        private static int PieceIndex(List<Cut> cuts, double ut)
        {
            int n = 0;
            foreach (Cut c in cuts)
                if (c.UT <= ut + EdgeToleranceSeconds) n++;
            return n;
        }

        private static bool NearAnyCut(List<Cut> cuts, double ut)
        {
            foreach (Cut c in cuts)
                if (Math.Abs(c.UT - ut) <= EdgeToleranceSeconds) return true;
            return false;
        }

        private static bool Inside(double ut, double start, double end)
            => ut > start + EdgeToleranceSeconds && ut < end - EdgeToleranceSeconds;

        // What sits at a draft's edge taken from the sections: a maneuver that starts or ends
        // there, else an SOI change, else the section edge itself.
        private static MapGroupEdge EdgeAt(double ut, ProfilePhaseKind phase, List<ProfileManeuverSpan> maneuvers,
            List<RecordingSoiChange> soi, bool opening)
        {
            ProfileManeuverSpan starting = null, ending = null;
            foreach (ProfileManeuverSpan m in maneuvers)
            {
                if (starting == null && Math.Abs(m.FirstBurnStartUT - ut) <= EdgeToleranceSeconds) starting = m;
                if (ending == null && Math.Abs(m.LastBurnEndUT - ut) <= EdgeToleranceSeconds) ending = m;
            }
            ProfileManeuverSpan hit = opening ? (starting ?? ending) : (ending ?? starting);
            if (hit != null) return new MapGroupEdge { Kind = MapGroupEdgeKind.Maneuver, BurnKind = hit.BurnKind };
            foreach (RecordingSoiChange c in soi)
                if (Math.Abs(c.UT - ut) <= EdgeToleranceSeconds) return new MapGroupEdge { Kind = MapGroupEdgeKind.Soi };
            return new MapGroupEdge { Kind = MapGroupEdgeKind.Section, Phase = phase };
        }

        private static List<ProfileManeuverSpan> ManeuversStartingIn(List<ProfileManeuverSpan> maneuvers,
            double start, double end, bool closedEnd)
        {
            var list = new List<ProfileManeuverSpan>();
            foreach (ProfileManeuverSpan m in maneuvers)
            {
                double t = m.FirstBurnStartUT;
                if (t >= start - EdgeToleranceSeconds && (t < end - EdgeToleranceSeconds || (closedEnd && t <= end)))
                    list.Add(m);
            }
            return list;
        }

        private static ProfileManeuverSpan ManeuverEndingAt(List<ProfileManeuverSpan> maneuvers, double ut)
        {
            foreach (ProfileManeuverSpan m in maneuvers)
                if (Math.Abs(m.LastBurnEndUT - ut) <= EdgeToleranceSeconds) return m;
            return null;
        }

        private static bool SameBody(string a, string b)
            => string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || string.Equals(a, b, StringComparison.Ordinal);

        // ------------------------------------------------------------------ find

        /// <summary>
        /// The group a head UT is in: binary search over the start UTs, half-open, so a head
        /// exactly on an edge is in the NEXT group. -1 before the first group's start and at or
        /// past the last group's end (no "last group" catch, 2.4).
        /// </summary>
        internal static int Find(IReadOnlyList<MapLineGroup> groups, double headUT)
        {
            if (groups == null || groups.Count == 0 || double.IsNaN(headUT)) return -1;
            if (headUT < groups[0].StartUT || headUT >= groups[groups.Count - 1].EndUT) return -1;
            int lo = 0, hi = groups.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (groups[mid].StartUT <= headUT) lo = mid;
                else hi = mid - 1;
            }
            return headUT < groups[lo].EndUT ? lo : -1;
        }

        // ------------------------------------------------------------------ per-frame fallback

        /// <summary>
        /// The per-frame fallback (2.8): null when the head's group is used (its index in
        /// <paramref name="groupIndex"/>), else the reason the recording draws today's window.
        /// Loops, overlap copies and route units are read here every frame, never at build, so
        /// toggling one after the groups were built takes effect the same frame.
        /// </summary>
        internal static string FrameFallbackReason(MapGroupFrameFacts facts, IReadOnlyList<MapLineGroup> groups,
            double headUT, out int groupIndex)
        {
            groupIndex = -1;
            if (!facts.TreeReady) return MapGroupFallback.NotReady;
            if (facts.LineReason != null) return facts.LineReason;
            if (facts.LoopUnit) return MapGroupFallback.LoopUnit;
            if (facts.Overlap) return MapGroupFallback.Overlap;
            if (facts.LoopShifted || (!double.IsNaN(facts.EpochShift) && facts.EpochShift != 0))
                return MapGroupFallback.LoopShifted;
            if (groups == null || groups.Count == 0) return MapGroupFallback.Empty;
            groupIndex = Find(groups, headUT);
            if (groupIndex >= 0) return null;
            return headUT < groups[0].StartUT ? MapGroupFallback.BeforeLine : MapGroupFallback.OutsideLine;
        }

        // ------------------------------------------------------------------ 3.1 window

        /// <summary>
        /// The forward pass's window (3.1): with no group, today's <paramref name="fallbackFrom"/>
        /// and <paramref name="fallbackStop"/>; with one, from the head to the group's end,
        /// clamped to the chain run's data end <paramref name="runDataEndUT"/> (2.4), which the
        /// line's last group extends to (5: the predicted tail is part of the last group).
        /// </summary>
        internal static MapDrawWindow ResolveMapDrawWindow(MapLineGroup group, double headUT,
            double fallbackFrom, double fallbackStop, double runDataEndUT = double.PositiveInfinity)
        {
            if (group == null)
                return new MapDrawWindow { From = fallbackFrom, Stop = fallbackStop, FromProfile = false };
            double stop = group.EndUT;
            if (group.Rule == MapGroupRule.AirPass) stop = AirPassDrawStopUT(group, headUT);
            else if (group.Rule == MapGroupRule.Orbit && !group.HasStayElements)
                stop = UnknownShapeStayDrawStopUT(group, headUT);
            bool finiteEnd = !double.IsNaN(runDataEndUT) && !double.IsInfinity(runDataEndUT);
            if (finiteEnd)
                stop = group.IsLast ? runDataEndUT : Math.Min(stop, runDataEndUT);
            return new MapDrawWindow { From = headUT, Stop = stop, FromProfile = true };
        }

        /// <summary>
        /// Owner question Q1 (design 8.1), option (a) as written: a stay the Profile has no
        /// shape for (hand-flown, no stored or measured elements) draws its own recorded path
        /// for every lap it still flies, to the group's end. The one place the answer lives.
        /// </summary>
        internal static double UnknownShapeStayDrawStopUT(MapLineGroup group, double headUT) => group.EndUT;

        /// <summary>
        /// Owner question Q2 (design 8.1), option (a) as written: an air-pass group
        /// (aerobraking, aerocapture) draws every pass and coast ahead of the ghost to the
        /// group's end. The one place the answer lives; option (b) would stop at the next pass,
        /// which the section lookup does not export yet.
        /// </summary>
        internal static double AirPassDrawStopUT(MapLineGroup group, double headUT) => group.EndUT;

        // ------------------------------------------------------------------ 3.2 legs

        /// <summary>
        /// The part of one traced leg to draw (3.2's table). <paramref name="stayDrawnAsEllipse"/>:
        /// an ellipse (stock's or 3.5's) stands for the head's stay this frame, so a same-orbit
        /// coast inside it is not drawn again. NaN bounds mean the leg's own ends.
        /// </summary>
        internal static MapLegClip ResolveLegClip(MapLineGroup group, bool stayDrawnAsEllipse, bool headOnLeg,
            double legStartUT, double legEndUT, double headUT, double bracketBeforeUT, double bracketAfterUT)
        {
            if (group == null) return new MapLegClip { Draw = true, From = double.NaN, To = double.NaN };
            if (stayDrawnAsEllipse && group.Rule == MapGroupRule.Orbit)
            {
                if (headOnLeg) return new MapLegClip { Draw = true, From = bracketBeforeUT, To = bracketAfterUT };
                ProfileManeuverSpan closing = group.ClosingManeuver;
                if (closing == null || legEndUT <= closing.FirstBurnStartUT || legStartUT >= group.EndUT)
                    return new MapLegClip { Draw = false, From = double.NaN, To = double.NaN };
                return new MapLegClip
                {
                    Draw = true, From = closing.FirstBurnStartUT,
                    To = legEndUT > group.EndUT ? group.EndUT : double.NaN,
                };
            }
            double stop = group.Rule == MapGroupRule.Orbit && !group.HasStayElements
                ? UnknownShapeStayDrawStopUT(group, headUT) : group.EndUT;
            if (legStartUT >= stop) return new MapLegClip { Draw = false, From = double.NaN, To = double.NaN };
            if (headOnLeg) return new MapLegClip { Draw = true, From = headUT, To = stop };
            return new MapLegClip { Draw = true, From = double.NaN, To = legEndUT > stop ? stop : double.NaN };
        }

        /// <summary>
        /// The sample window of a partial leg draw (3.2): the last sample at or before
        /// <paramref name="clipFromUT"/> (clamped to <c>[0, m - 2]</c>) to the first sample at
        /// or after <paramref name="clipToUT"/> (clamped to <c>[drawStart + 1, m - 1]</c>), so at
        /// least two samples always draw. NaN is the leg's own end. Binary search; the samples
        /// are sorted by UT.
        /// </summary>
        internal static void ResolveLegDrawIndexRange(IReadOnlyList<double> recordedUTs, double clipFromUT,
            double clipToUT, out int drawStart, out int drawEnd)
        {
            int m = recordedUTs?.Count ?? 0;
            drawStart = 0;
            drawEnd = Math.Max(0, m - 1);
            if (m < 2) return;
            if (!double.IsNaN(clipFromUT))
                drawStart = Clamp(LastAtOrBefore(recordedUTs, m, clipFromUT), 0, m - 2);
            if (!double.IsNaN(clipToUT))
                drawEnd = Clamp(FirstAtOrAfter(recordedUTs, m, clipToUT), drawStart + 1, m - 1);
        }

        // ------------------------------------------------------------------ 3.3 arc clip

        /// <summary>
        /// The stock orbit line's clip for a ghost proto (3.3), in order: no group or a head
        /// outside the segment keep today's segment span; a bound, clear ellipse in an orbit
        /// group is stock's full ellipse (R6); a closed orbit stored over a period or more is
        /// full (today's rule); anything else is open, from the later of the segment start and
        /// the head to the earlier of the segment end and the group end, never shorter than
        /// <see cref="MinOpenArcSeconds"/> (so <c>from &lt; to</c> holds and the sampler never
        /// reads it as a periapsis wrap).
        /// </summary>
        internal static MapArcClip ResolveArcClip(double segStartUT, double segEndUT, double headUT,
            MapLineGroup group, double period, bool hyperbolic, bool boundClearEllipse)
        {
            if (group == null || !(headUT >= segStartUT && headUT < segEndUT))
                return new MapArcClip { Mode = MapArcClipMode.Segment, From = segStartUT, To = segEndUT };
            if (boundClearEllipse && !hyperbolic && group.Rule == MapGroupRule.Orbit)
                return new MapArcClip { Mode = MapArcClipMode.FullEllipse, From = segStartUT, To = segEndUT };
            if (!hyperbolic && period > 0 && segEndUT - segStartUT >= period)
                return new MapArcClip { Mode = MapArcClipMode.FullEllipse, From = segStartUT, To = segEndUT };
            double from = Math.Max(segStartUT, headUT);
            double to = Math.Min(segEndUT, group.EndUT);
            if (!(to - from >= MinOpenArcSeconds)) from = to - MinOpenArcSeconds;
            return new MapArcClip { Mode = MapArcClipMode.Open, From = from, To = to };
        }

        /// <summary>A conic the map draws as a full stay ellipse (2.5's per-piece test, R6):
        /// in an orbit group, elliptic, bound and clear by <see cref="ProfileOrbitShape"/>.</summary>
        internal static bool IsStayConic(MapLineGroup group, double sma, double ecc, double radius,
            double atmosphereDepth, double soiRadius)
            => group != null && group.Rule == MapGroupRule.Orbit && ecc < 1 && sma > 0
               && ProfileOrbitShape.Classify(sma, ecc, radius, atmosphereDepth, soiRadius).IsBoundAndClear;

        // ------------------------------------------------------------------ 3.4 forward arc samples

        /// <summary>
        /// The first sample a partial forward arc draws from (3.4): the last sample at or before
        /// the head, by binary search on the UTs the arc's samples were taken at (sorted),
        /// clamped to <c>[0, count - 2]</c> so two samples always draw.
        /// </summary>
        internal static int ForwardArcSampleIndex(IReadOnlyList<double> sampleUTs, int count, double headUT)
        {
            int n = Math.Min(count, sampleUTs?.Count ?? 0);
            if (n < 2 || double.IsNaN(headUT)) return 0;
            return Clamp(LastAtOrBefore(sampleUTs, n, headUT), 0, n - 2);
        }

        // ------------------------------------------------------------------ helpers

        // The index of the last of the first n sorted values at or before ut; -1 when none.
        private static int LastAtOrBefore(IReadOnlyList<double> uts, int n, double ut)
        {
            int lo = 0, hi = n - 1, hit = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (uts[mid] <= ut) { hit = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return hit;
        }

        // The index of the first of the first n sorted values at or after ut; n when none.
        private static int FirstAtOrAfter(IReadOnlyList<double> uts, int n, double ut)
        {
            int lo = 0, hi = n - 1, hit = n;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (uts[mid] >= ut) { hit = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            return hit;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
