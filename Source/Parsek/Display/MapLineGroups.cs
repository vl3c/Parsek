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
        /// <summary>The line's atmosphere passes whose entry lies in the group (the last group
        /// also takes one at its end), in UT order: what the air-pass stop reads (Q2).</summary>
        public IReadOnlyList<RecordingAirPass> AirPasses = Array.Empty<RecordingAirPass>();
        /// <summary>The line's stored conics that overlap the group and stay above the surface,
        /// in UT order, whichever recording holds each: what
        /// <see cref="MapLineGroups.IsCoastOnOneOrbit"/> and
        /// <see cref="MapLineGroups.LeadsIntoOrbit"/> read.</summary>
        public IReadOnlyList<OrbitSegment> Conics = Array.Empty<OrbitSegment>();
        /// <summary>A stay with no stay elements (Q1): one lap of the orbit it holds, in
        /// seconds (<see cref="MapLineGroups.StayLapSeconds"/>); NaN when no period can be read
        /// or the group is not such a stay.</summary>
        public double LapSeconds = double.NaN;

        /// <summary>A stay in an orbit, flown alone (G2) or docked (G7): cut and drawn by the
        /// same rules. A dock on the ground has no orbit, so every per-piece test refuses it.</summary>
        public bool IsOrbitStay => IsOrbitStayRule(Rule);

        internal static bool IsOrbitStayRule(MapGroupRule rule)
            => rule == MapGroupRule.Orbit || rule == MapGroupRule.Docked;

        /// <summary>A stay (G2, G7) the Profile gives a bound, clear shape for (stored or measured
        /// elements, 2.5); a held altitude has no shape.</summary>
        public bool HasStayElements
            => IsOrbitStay && StartOrbit.HasShape && StartOrbit.Kind == ProfileOrbitKind.InOrbit;

        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} [{3:F1},{4:F1}) {5}->{6}",
                Index, Rule, Body ?? "-", StartUT, EndUT, OpenedBy, ClosedBy);
    }

    /// <summary>An option of an owner question (design-map-lines-by-section.md 8.1).</summary>
    internal enum MapOwnerOption
    {
        A = 0,
        B,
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
        /// <summary>A chain-run member replays on a loop clock of its own (the Recordings-tab
        /// loop, any interval unit, overlapping or not, every cycle including the first) or on
        /// its loop-synced parent's clock (2.8).</summary>
        internal const string Loop = "loop";
        internal const string LoopShifted = "loop-shifted";
        internal const string OutsideLine = "outside-line";
        /// <summary>Build was called with no body facts (a caller error, never a line's shape).</summary>
        internal const string NoBodyFacts = "no-body-facts";
        /// <summary>The head is before the first group: today's window (2.4). The line's data
        /// can start up to about half a second before its first section, so this is not the
        /// forward pass's before-data skip.</summary>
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
        /// <summary>A member replays on a loop clock that is not a loop unit's: its own loop
        /// (<c>GhostPlaybackEngine.ShouldLoopPlayback</c>) or a loop-synced parent's.</summary>
        public bool Loop;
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

        /// <summary>
        /// The groups of one Profile line (2.4), first to last, tiling the line's sections
        /// half-open with no gap and no overlap. Empty, with <paramref name="fallbackReason"/>
        /// set, for an empty line, an EVA line or a plan that does not tile (G9). Deterministic:
        /// the same line gives the same groups. <paramref name="bodyFacts"/> is required: it
        /// reads the orbit a G2b group starts on from its opening conic, the way the analyzer
        /// reads a stored conic, so without it such a group would have no stay elements; a
        /// null gives no groups and the reason <see cref="MapGroupFallback.NoBodyFacts"/>. The
        /// caller fills it from the live bodies.
        /// </summary>
        internal static MapLineGroup[] Build(RecordingSectionLine line,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts, out string fallbackReason)
        {
            fallbackReason = LineFallbackReason(line);
            if (fallbackReason == null && bodyFacts == null) fallbackReason = MapGroupFallback.NoBodyFacts;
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
                else if (g.HasOpeningConic)
                    g.StartOrbit = MissionPhaseAnalyzer.FromSegment(g.OpeningConic,
                        bodyFacts(g.OpeningConic.bodyName), ProfileEvidenceTier.Stored);
                g.AirPasses = AirPassesStartingIn(sections, g.StartUT, g.EndUT, g.IsLast);
                g.Conics = ConicsOverlapping(sections, g.StartUT, g.EndUT, bodyFacts);
                if (g.IsOrbitStay && !g.HasStayElements)
                    g.LapSeconds = StayLapSeconds(g, sections, bodyFacts);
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
        // Transfer); an orbit run (G2) or a dock (G7) also at each maneuver that changes the orbit (its last
        // burn's end) or leaves it (its first burn's start), and then at each new stored conic
        // with no such maneuver before it (G2b).
        private static List<MapLineGroup> CutDraft(Draft d, List<ProfileManeuverSpan> maneuvers,
            List<RecordingSoiChange> soi)
        {
            var cuts = new List<Cut>();
            foreach (RecordingSoiChange c in soi)
                if (Inside(c.UT, d.Start, d.End))
                    cuts.Add(new Cut { UT = c.UT, Edge = new MapGroupEdge { Kind = MapGroupEdgeKind.Soi }, BodyAfter = c.ToBody });
            if (MapLineGroup.IsOrbitStayRule(d.Rule))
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
            SortCuts(cuts);
            DedupeCuts(cuts);
            if (MapLineGroup.IsOrbitStayRule(d.Rule)) AddImplicitCuts(d, cuts);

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

        // The sections' conics that overlap [start, end), a below-surface one left out (the map
        // traces it as part of a leg, it is no orbit line).
        private static IReadOnlyList<OrbitSegment> ConicsOverlapping(IReadOnlyList<RecordingSection> sections,
            double start, double end, Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
        {
            List<OrbitSegment> list = null;
            foreach (RecordingSection s in sections)
            {
                if (s.Conics == null) continue;
                foreach (OrbitSegment c in s.Conics)
                {
                    if (!(c.endUT > start + EdgeToleranceSeconds && c.startUT < end - EdgeToleranceSeconds)) continue;
                    if (!(c.endUT > c.startUT)) continue;
                    RecordingOptimizer.BodyFacts f = bodyFacts(c.bodyName);
                    if (f.Known && c.semiMajorAxis * (1.0 - c.eccentricity) < f.Radius) continue;
                    (list ?? (list = new List<OrbitSegment>())).Add(c);
                }
            }
            return list ?? (IReadOnlyList<OrbitSegment>)Array.Empty<OrbitSegment>();
        }

        /// <summary>The slack (s) of the one-orbit test's before / after reads, the conic
        /// anchor's bracket tolerance.</summary>
        internal const double OneOrbitToleranceSeconds = 1.0;

        /// <summary>
        /// PURE (3.8): is the traced stretch <c>[startUT, endUT]</c> on <paramref name="body"/> a
        /// coast on one orbit, the group's nearest conic before it and its nearest one after it
        /// being the same orbit (<see cref="TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay"/>),
        /// whichever recordings hold them? Such a stretch (an EVA or any short physics spell in a
        /// coast, flown with no thrust) is the same path in space as the coast around it. A burn
        /// (another orbit after it), a launch or a landing (no orbit on one side) answers false.
        /// </summary>
        internal static bool IsCoastOnOneOrbit(MapLineGroup group, string body, double startUT, double endUT)
        {
            if (group == null || string.IsNullOrEmpty(body)) return false;
            int before = -1, after = -1;
            for (int i = 0; i < group.Conics.Count; i++)
            {
                OrbitSegment c = group.Conics[i];
                if (!string.Equals(c.bodyName, body, StringComparison.Ordinal)) continue;
                if (c.endUT <= startUT + OneOrbitToleranceSeconds)
                {
                    if (before < 0 || c.endUT > group.Conics[before].endUT) before = i;
                }
                else if (c.startUT >= endUT - OneOrbitToleranceSeconds
                    && (after < 0 || c.startUT < group.Conics[after].startUT))
                {
                    after = i;
                }
            }
            return before >= 0 && after >= 0
                && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(group.Conics[before], group.Conics[after]);
        }

        /// <summary>
        /// PURE (3.8): does the traced stretch <c>[startUT, endUT]</c> on <paramref name="body"/>
        /// lead into an orbit the group draws after it: a conic on its body that starts at or after
        /// its end, and none inside it? True for a deorbit or injection burn, a climb or a pull out
        /// of the air whose group holds the orbit after it, whatever comes before the stretch. A
        /// landing, a surface stay and a climb whose group ends with it have no orbit ahead, and a
        /// stretch flown before the group is not on its line: false.
        /// </summary>
        internal static bool LeadsIntoOrbit(MapLineGroup group, string body, double startUT, double endUT)
        {
            if (group == null || string.IsNullOrEmpty(body)) return false;
            if (endUT <= group.StartUT + EdgeToleranceSeconds) return false; // flown before the group
            bool ahead = false;
            for (int i = 0; i < group.Conics.Count; i++)
            {
                OrbitSegment c = group.Conics[i];
                if (!string.Equals(c.bodyName, body, StringComparison.Ordinal)) continue;
                if (c.endUT <= startUT + OneOrbitToleranceSeconds) continue;
                if (c.startUT < endUT - OneOrbitToleranceSeconds) return false;
                ahead = true;
            }
            return ahead;
        }

        // By UT, then by edge kind (maneuver, SOI, implicit), then by insertion order: an
        // insertion sort, because List.Sort is not stable and the kept cut must not depend on it.
        private static void SortCuts(List<Cut> cuts)
        {
            for (int i = 1; i < cuts.Count; i++)
            {
                Cut c = cuts[i];
                int j = i - 1;
                while (j >= 0 && CutBefore(c, cuts[j]))
                {
                    cuts[j + 1] = cuts[j];
                    j--;
                }
                cuts[j + 1] = c;
            }
        }

        private static bool CutBefore(Cut a, Cut b)
            => a.UT < b.UT || (a.UT == b.UT && CutRank(a.Edge.Kind) < CutRank(b.Edge.Kind));

        private static int CutRank(MapGroupEdgeKind k)
            => k == MapGroupEdgeKind.Maneuver ? 0 : k == MapGroupEdgeKind.Soi ? 1 : 2;

        // Two cuts within the edge tolerance are one: the first in order is kept and names the
        // edge, and it takes the body an SOI change among them switches to and the conic an
        // implicit cut among them opens with, so the group after it is on the right body.
        private static void DedupeCuts(List<Cut> cuts)
        {
            for (int i = cuts.Count - 1; i > 0; i--)
            {
                if (cuts[i].UT - cuts[i - 1].UT > EdgeToleranceSeconds) continue;
                Cut kept = cuts[i - 1], dropped = cuts[i];
                if (kept.BodyAfter == null) kept.BodyAfter = dropped.BodyAfter;
                if (!kept.HasConic && dropped.HasConic)
                {
                    kept.HasConic = true;
                    kept.Conic = dropped.Conic;
                }
                cuts[i - 1] = kept;
                cuts.RemoveAt(i);
            }
        }

        // G2b: inside each piece of an orbit run, two adjacent stored conics that are not the
        // same stay (IsSameStayShape) cut at the second one's start. A maneuver cut between
        // them already split them into two pieces, so only conics of one piece are compared.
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
                if (IsSameStayShape(a, b)) continue;
                if (NearAnyCut(cuts, ut)) continue;
                added.Add(new Cut
                {
                    UT = ut, Edge = new MapGroupEdge { Kind = MapGroupEdgeKind.Implicit }, HasConic = true, Conic = b,
                });
            }
            if (added.Count == 0) return;
            cuts.AddRange(added);
            SortCuts(cuts);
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

        /// <summary>
        /// G2b's shape tolerance, metres (design 2.4, 8.2 A24). On the committed fixtures the
        /// conic pairs of one stay with no burn between them differ by at most 13.9 m (a
        /// recorder re-seed: depot-route 17435.5), and the smallest real orbit change cut
        /// without a burn differs by 197 m (interbody-route, Duna 72353179.4); 50 m sits
        /// between, and is far below a line width at any map scale.
        /// </summary>
        internal const double SameStayShapeMeters = 50.0;

        /// <summary>Two conics are one stay (no G2b cut) when they are about the same body and
        /// each of the three shape changes of <see cref="StayShapeChangeMeters"/> is under
        /// <see cref="SameStayShapeMeters"/>. Pure.</summary>
        internal static bool IsSameStayShape(OrbitSegment a, OrbitSegment b)
        {
            if (string.IsNullOrEmpty(a.bodyName) || !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                return false;
            StayShapeChangeMeters(a, b, out double da, out double de, out double dn);
            return da < SameStayShapeMeters && de < SameStayShapeMeters && dn < SameStayShapeMeters;
        }

        /// <summary>
        /// How far two conics of one body differ in shape, in metres: the change of semi-major
        /// axis, the semi-major axis times the change of the eccentricity vector, and the
        /// semi-major axis times the change of the unit orbit normal. The argument of
        /// periapsis of a nearly round orbit, or the node of a nearly equatorial one, moves
        /// freely without moving the orbit; these three do not. The angular elements are
        /// KSP-native (degrees, LAN from <c>Planetarium.right</c>); both segments' vectors are
        /// built by the same formula in the same element frame, so any rotation that frame
        /// has relative to world space is shared by the two and cancels in each difference's
        /// length. Pure.
        /// </summary>
        internal static void StayShapeChangeMeters(OrbitSegment a, OrbitSegment b,
            out double semiMajorAxis, out double eccentricity, out double plane)
        {
            double scale = Math.Max(Math.Abs(a.semiMajorAxis), Math.Abs(b.semiMajorAxis));
            semiMajorAxis = Math.Abs(a.semiMajorAxis - b.semiMajorAxis);
            ShapeVectors(a, out double aex, out double aey, out double aez, out double anx, out double any, out double anz);
            ShapeVectors(b, out double bex, out double bey, out double bez, out double bnx, out double bny, out double bnz);
            eccentricity = scale * Length(aex - bex, aey - bey, aez - bez);
            plane = scale * Length(anx - bnx, any - bny, anz - bnz);
        }

        // The eccentricity vector (e times the periapsis direction) and the unit orbit normal
        // in the element frame: rotations by the node, the inclination and the argument of
        // periapsis.
        private static void ShapeVectors(OrbitSegment s, out double ex, out double ey, out double ez,
            out double nx, out double ny, out double nz)
        {
            const double Deg = Math.PI / 180.0;
            double o = s.longitudeOfAscendingNode * Deg, i = s.inclination * Deg, w = s.argumentOfPeriapsis * Deg;
            double co = Math.Cos(o), so = Math.Sin(o), ci = Math.Cos(i), si = Math.Sin(i);
            double cw = Math.Cos(w), sw = Math.Sin(w);
            double e = s.eccentricity;
            ex = e * (co * cw - so * sw * ci);
            ey = e * (so * cw + co * sw * ci);
            ez = e * (sw * si);
            nx = so * si;
            ny = -co * si;
            nz = ci;
        }

        private static double Length(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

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

        private static List<RecordingAirPass> AirPassesStartingIn(IReadOnlyList<RecordingSection> sections,
            double start, double end, bool closedEnd)
        {
            var list = new List<RecordingAirPass>();
            foreach (RecordingSection s in sections)
            {
                if (s.AirPasses == null) continue;
                foreach (RecordingAirPass p in s.AirPasses)
                {
                    double t = p.EntryUT;
                    if (t >= start - EdgeToleranceSeconds && (t < end - EdgeToleranceSeconds || (closedEnd && t <= end)))
                        list.Add(p);
                }
            }
            list.Sort((a, b) => a.EntryUT.CompareTo(b.EntryUT));
            return list;
        }

        /// <summary>
        /// Q1's lap (8.1): the period of the orbit a stay with no stay elements holds. Read from
        /// the group's start orbit, else from the first and last orbit of each section the group
        /// overlaps on its body, the first that gives one. NaN when none does. Pure.
        /// </summary>
        internal static double StayLapSeconds(MapLineGroup group, IReadOnlyList<RecordingSection> sections,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
        {
            double lap = OrbitPeriodSeconds(group.StartOrbit, group.Body, bodyFacts);
            if (!double.IsNaN(lap) || sections == null) return lap;
            foreach (RecordingSection s in sections)
            {
                if (s.EndUT <= group.StartUT + EdgeToleranceSeconds || s.StartUT >= group.EndUT - EdgeToleranceSeconds)
                    continue;
                lap = OrbitPeriodSeconds(s.FirstOrbit, group.Body, bodyFacts);
                if (!double.IsNaN(lap)) return lap;
                lap = OrbitPeriodSeconds(s.LastOrbit, group.Body, bodyFacts);
                if (!double.IsNaN(lap)) return lap;
            }
            return double.NaN;
        }

        /// <summary>
        /// The period of a bound orbit on <paramref name="groupBody"/>, in seconds: Kepler's from
        /// the semi-major axis of its stored elements, else of its measured orbit, else of the
        /// circle at its held altitude, else of its apoapsis and periapsis altitudes. NaN for an
        /// unknown, falling or leaving orbit, another body, a body with no facts, or no size.
        /// </summary>
        internal static double OrbitPeriodSeconds(ProfileOrbit orbit, string groupBody,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
        {
            ProfileOrbitKind kind = orbit.Kind;
            if (!orbit.IsKnown || kind == ProfileOrbitKind.Falling || kind == ProfileOrbitKind.Leaving) return double.NaN;
            string body = string.IsNullOrEmpty(orbit.Body) ? groupBody : orbit.Body;
            if (string.IsNullOrEmpty(body) || !SameBody(body, groupBody) || bodyFacts == null) return double.NaN;
            RecordingOptimizer.BodyFacts f = bodyFacts(body);
            if (!f.Known || !(f.GravParameter > 0)) return double.NaN;
            double a = double.NaN;
            if (orbit.HasElements && orbit.Elements.eccentricity < 1 && orbit.Elements.semiMajorAxis > 0)
                a = orbit.Elements.semiMajorAxis;
            else if (orbit.HasMeasured && orbit.Measured.Closed && orbit.Measured.SemiMajorAxis > 0)
                a = orbit.Measured.SemiMajorAxis;
            // A struct default leaves an altitude at 0, not NaN; an orbit is above the surface,
            // so only a positive altitude is a reading.
            else if (IsFinite(orbit.HeldAltitude) && orbit.HeldAltitude > 0)
                a = f.Radius + orbit.HeldAltitude;
            else if (IsFinite(orbit.ApoapsisAltitude) && IsFinite(orbit.PeriapsisAltitude)
                     && orbit.ApoapsisAltitude > 0 && orbit.PeriapsisAltitude > 0)
                a = f.Radius + 0.5 * (orbit.ApoapsisAltitude + orbit.PeriapsisAltitude);
            if (!(a > 0) || double.IsInfinity(a)) return double.NaN;
            return 2.0 * Math.PI * Math.Sqrt(a * a * a / f.GravParameter);
        }

        private static bool IsFinite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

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
        /// Loops (loop units, Recordings-tab loops, loop-synced children), overlap copies and
        /// route units are read here every frame, never at build, so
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
            if (facts.Loop) return MapGroupFallback.Loop;
            if (facts.LoopShifted || (!double.IsNaN(facts.EpochShift) && facts.EpochShift != 0))
                return MapGroupFallback.LoopShifted;
            if (groups == null || groups.Count == 0) return MapGroupFallback.Empty;
            groupIndex = Find(groups, headUT);
            if (groupIndex >= 0) return null;
            return headUT < groups[0].StartUT ? MapGroupFallback.BeforeLine : MapGroupFallback.OutsideLine;
        }

        // ------------------------------------------------------------------ 3.1 window

        /// <summary>
        /// Does the forward pass go on past <c>ComputeForwardWindow</c> (3.1)? With a group it
        /// always does: an icon on a full-loop closed orbit (the stay's ellipse is stock's, and
        /// the orbit change ahead on it draws, R4), a run with no orbit segment and a head no
        /// element brackets (a line flown in physics, whose group ahead across the chain members
        /// still draws) are not early returns. With no group it goes on exactly when today's
        /// window has a forward range. The before-data skip is the caller's, in both paths.
        /// </summary>
        internal static bool KeepsForwardRun(MapLineGroup group, bool fallbackHasForwardRange)
            => group != null || fallbackHasForwardRange;

        /// <summary>
        /// The forward pass's window (3.1): with no group, today's <paramref name="fallbackFrom"/>
        /// and <paramref name="fallbackStop"/>; with one, from the head to
        /// <see cref="DrawStopUT"/>. The window never runs backwards: with the head at or past
        /// the stop (a head past the chain run's data end), <c>Stop == From</c> and the caller
        /// draws nothing ahead. <paramref name="groupStop"/> (null: the owner answers) replaces
        /// <see cref="GroupDrawStopUT"/> for a test.
        /// </summary>
        internal static MapDrawWindow ResolveMapDrawWindow(MapLineGroup group, double headUT,
            double fallbackFrom, double fallbackStop, double runDataEndUT = double.PositiveInfinity,
            Func<MapLineGroup, double, double> groupStop = null)
        {
            if (group == null)
                return new MapDrawWindow { From = fallbackFrom, Stop = fallbackStop, FromProfile = false };
            return new MapDrawWindow
            {
                From = headUT, Stop = DrawStopUT(group, headUT, runDataEndUT, groupStop), FromProfile = true,
            };
        }

        /// <summary>
        /// The one stop every draw decision reads (the window, the leg clip and the arc clip):
        /// the earlier of the group's own stop (<see cref="GroupDrawStopUT"/>, or
        /// <paramref name="groupStop"/> in a test; +infinity or NaN: none) and the group's
        /// drawing end. That end is the group's end clamped to the chain run's data end
        /// <paramref name="runDataEndUT"/> (2.4), and on the line's last group the data end
        /// itself (5: the predicted tail is part of the last group), so an owner answer that
        /// stops earlier holds on the last group too. Never before the head.
        /// </summary>
        internal static double DrawStopUT(MapLineGroup group, double headUT, double runDataEndUT,
            Func<MapLineGroup, double, double> groupStop = null)
        {
            double end = group.EndUT;
            if (IsFinite(runDataEndUT)) end = group.IsLast ? runDataEndUT : Math.Min(end, runDataEndUT);
            double own = groupStop != null ? groupStop(group, headUT) : GroupDrawStopUT(group, headUT);
            double stop = own < end ? own : end;
            return headUT > stop ? headUT : stop;
        }

        /// <summary>The group's own stop before its drawing end: the owner answers for an air
        /// pass (Q2) and a stay of unknown shape (Q1); +infinity (none) for every other group.</summary>
        internal static double GroupDrawStopUT(MapLineGroup group, double headUT)
        {
            if (group.Rule == MapGroupRule.AirPass) return AirPassDrawStopUT(group, headUT);
            if (group.IsOrbitStay && !group.HasStayElements)
                return UnknownShapeStayDrawStopUT(group, headUT);
            return double.PositiveInfinity;
        }

        /// <summary>
        /// Owner question Q1 (design 8.1): what a stay the Profile has no shape for (hand-flown,
        /// no stored or measured elements) draws ahead. Taken as (b), one lap ahead, by the
        /// supervisor on 2026-12-03; an owner answer of (a) changes the option here and nothing
        /// else (the window, the leg clip and the arc clip read it through <see cref="DrawStopUT"/>).
        /// </summary>
        internal static double UnknownShapeStayDrawStopUT(MapLineGroup group, double headUT)
            => UnknownShapeStayDrawStopUT(group, headUT, MapOwnerOption.B);

        /// <summary>
        /// Q1 by option: (a) no stop of its own (every lap it still flies, to the group's end);
        /// (b) one lap (<see cref="MapLineGroup.LapSeconds"/>) past the head, or past the group's
        /// start for a head before it. With no lap to read, (b) draws as (a).
        /// </summary>
        internal static double UnknownShapeStayDrawStopUT(MapLineGroup group, double headUT, MapOwnerOption option)
        {
            if (option == MapOwnerOption.A) return double.PositiveInfinity;
            double lap = group.LapSeconds;
            if (!(lap > 0) || double.IsInfinity(lap)) return double.PositiveInfinity;
            return (headUT > group.StartUT ? headUT : group.StartUT) + lap;
        }

        /// <summary>
        /// Owner question Q2 (design 8.1): how far an air-pass group (aerobraking, aerocapture)
        /// draws ahead. Taken as (b), up to the next dip, by the supervisor on 2026-12-03; an
        /// owner answer of (a) changes the option here and nothing else.
        /// </summary>
        internal static double AirPassDrawStopUT(MapLineGroup group, double headUT)
            => AirPassDrawStopUT(group, headUT, MapOwnerOption.B);

        /// <summary>
        /// Q2 by option: (a) no stop of its own (every pass and coast to the group's end);
        /// (b) the exit of the next dip, the group's first atmosphere pass that starts after the
        /// head (a head inside a dip draws through it and the next one). With no next dip, or a
        /// next dip that never exits (it lands), (b) draws to the group's end.
        /// </summary>
        internal static double AirPassDrawStopUT(MapLineGroup group, double headUT, MapOwnerOption option)
        {
            if (option == MapOwnerOption.A || group.AirPasses == null) return double.PositiveInfinity;
            foreach (RecordingAirPass pass in group.AirPasses)
                if (pass.EntryUT > headUT)
                    return IsFinite(pass.ExitUT) ? pass.ExitUT : double.PositiveInfinity;
            return double.PositiveInfinity;
        }

        // ------------------------------------------------------------------ 3.2 legs

        /// <summary>
        /// The part of one traced leg to draw (3.2's table). <paramref name="stayDrawnAsEllipse"/>:
        /// an ellipse (stock's or 3.5's) stands for the head's stay this frame, so a same-orbit
        /// coast inside it is not drawn again. A leg wholly behind the head is not drawn. Every
        /// bound ahead stops at <see cref="DrawStopUT"/> (the window's stop, with the same
        /// <paramref name="runDataEndUT"/> and <paramref name="groupStop"/>). NaN bounds mean
        /// the leg's own ends. The leg the head is on always draws (<c>Draw</c> true): its
        /// bracket samples carry the marker ride and the ownership publish (3.2, C3, C4), so a
        /// head at the leg's start with the stop at the head still draws the bracket pair.
        /// </summary>
        internal static MapLegClip ResolveLegClip(MapLineGroup group, bool stayDrawnAsEllipse, bool headOnLeg,
            double legStartUT, double legEndUT, double headUT, double bracketBeforeUT, double bracketAfterUT,
            double runDataEndUT = double.PositiveInfinity, Func<MapLineGroup, double, double> groupStop = null)
        {
            if (group == null) return new MapLegClip { Draw = true, From = double.NaN, To = double.NaN };
            if (!headOnLeg && legEndUT <= headUT) return new MapLegClip { Draw = false, From = double.NaN, To = double.NaN };
            double stop = DrawStopUT(group, headUT, runDataEndUT, groupStop);
            if (headOnLeg && !(stayDrawnAsEllipse && group.IsOrbitStay))
                return new MapLegClip { Draw = true, From = headUT, To = stop };
            if (stayDrawnAsEllipse && group.IsOrbitStay)
            {
                if (headOnLeg) return new MapLegClip { Draw = true, From = bracketBeforeUT, To = bracketAfterUT };
                ProfileManeuverSpan closing = group.ClosingManeuver;
                // A stop at or before the closing burn's start (Q1's one lap ahead ending before
                // the orbit change begins) leaves nothing of the burn ahead: drawing it would
                // give From > To.
                if (closing == null || legEndUT <= closing.FirstBurnStartUT || legStartUT >= stop
                    || closing.FirstBurnStartUT >= stop)
                    return new MapLegClip { Draw = false, From = double.NaN, To = double.NaN };
                return new MapLegClip
                {
                    Draw = true, From = closing.FirstBurnStartUT,
                    To = legEndUT > stop ? stop : double.NaN,
                };
            }
            if (legStartUT >= stop) return new MapLegClip { Draw = false, From = double.NaN, To = double.NaN };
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
        /// The end of an orbit group's stay piece (3.5): its closing orbit change's first burn's
        /// start when that falls inside the group, else the group's end. From there on the ghost
        /// flies the change, drawn from the head as an open leg (3.2), so no full stay is drawn,
        /// by stock or by the forward pass (todo MAP-STAY-FULL-NOT-CUT-AT-CLOSING-BURN).
        /// </summary>
        internal static double StayPieceEndUT(MapLineGroup group)
        {
            if (group == null) return double.NaN;
            ProfileManeuverSpan closing = group.ClosingManeuver;
            return closing != null && closing.FirstBurnStartUT < group.EndUT
                ? closing.FirstBurnStartUT : group.EndUT;
        }

        /// <summary>
        /// The stock orbit line's clip for a ghost proto (3.3), in order: no group or a head
        /// outside the segment keep today's segment span; a bound, clear ellipse in an orbit
        /// group is stock's full ellipse (R6) while the head is on the stay piece (before
        /// <see cref="StayPieceEndUT"/>, the cut the forward pass's stay ellipse makes too); a closed orbit stored over a period or more is
        /// full (today's rule); anything else is open, from the later of the segment start and
        /// the head to the earlier of the segment end and <see cref="DrawStopUT"/> (the
        /// window's stop, with the same <paramref name="runDataEndUT"/> and
        /// <paramref name="groupStop"/>), never shorter than <see cref="MinOpenArcSeconds"/>
        /// (so <c>from &lt; to</c> holds and the sampler never reads it as a periapsis wrap).
        /// A head at or past the stop (past the chain run's data end, or past an owner answer's
        /// stop) gets <c>to</c> = the head and so a 1 s arc BEHIND the head, never an empty
        /// one: the floor keeps the sampler safe, not the drawing right. The wiring step
        /// (3.3, step 6) must read <c>To &lt;= head</c> as "nothing ahead" and not draw it.
        /// </summary>
        internal static MapArcClip ResolveArcClip(double segStartUT, double segEndUT, double headUT,
            MapLineGroup group, double period, bool hyperbolic, bool boundClearEllipse,
            double runDataEndUT = double.PositiveInfinity, Func<MapLineGroup, double, double> groupStop = null)
        {
            if (group == null || !(headUT >= segStartUT && headUT < segEndUT))
                return new MapArcClip { Mode = MapArcClipMode.Segment, From = segStartUT, To = segEndUT };
            if (boundClearEllipse && !hyperbolic && group.IsOrbitStay
                && headUT < StayPieceEndUT(group))
                return new MapArcClip { Mode = MapArcClipMode.FullEllipse, From = segStartUT, To = segEndUT };
            if (!hyperbolic && period > 0 && segEndUT - segStartUT >= period)
                return new MapArcClip { Mode = MapArcClipMode.FullEllipse, From = segStartUT, To = segEndUT };
            double from = Math.Max(segStartUT, headUT);
            double to = Math.Min(segEndUT, DrawStopUT(group, headUT, runDataEndUT, groupStop));
            if (!(to - from >= MinOpenArcSeconds)) from = to - MinOpenArcSeconds;
            return new MapArcClip { Mode = MapArcClipMode.Open, From = from, To = to };
        }

        /// <summary>
        /// The clip the arc Prefix applies (3.3 as built, step 6): <see cref="ResolveArcClip"/>,
        /// except that an open clip with nothing ahead of the head (<c>To &lt;= head</c>: a head at
        /// or past the stop, so the 1 s floor put the arc behind it) keeps today's segment span.
        /// Hiding the line there would change a stock line's visibility, which 3.7 leaves to the
        /// branches of today; the segment span is today's shape.
        /// </summary>
        internal static MapArcClip ResolveGhostArcClip(double segStartUT, double segEndUT, double headUT,
            MapLineGroup group, double period, bool hyperbolic, bool boundClearEllipse,
            double runDataEndUT = double.PositiveInfinity, Func<MapLineGroup, double, double> groupStop = null)
        {
            MapArcClip clip = ResolveArcClip(segStartUT, segEndUT, headUT, group, period, hyperbolic,
                boundClearEllipse, runDataEndUT, groupStop);
            if (clip.Mode == MapArcClipMode.Open && !(clip.To > headUT))
                return new MapArcClip { Mode = MapArcClipMode.Segment, From = segStartUT, To = segEndUT };
            return clip;
        }

        /// <summary>No forward run stored an answer for the ghost's recording this frame (the
        /// renderer skipped it, or the Prefix ran before the forward pass).</summary>
        internal const string ArcNoRunAnswer = "no-run";
        /// <summary>The stored answer was decided at another head (a looped clock).</summary>
        internal const string ArcOtherHead = "other-head";

        /// <summary>
        /// Why the arc Prefix keeps today's clip for a proto line (2.8, the arc Prefix's facts), or
        /// null when it reads the group of the forward run's stored answer: an overlap instance
        /// vessel (<c>overlap</c>), a loop-shifted pid or a non-zero epoch shift
        /// (<c>loop-shifted</c>), no answer stored this frame (<c>no-run</c>), or an answer
        /// decided at another head than the Prefix's clock (<c>other-head</c>).
        /// </summary>
        internal static string ArcFallbackReason(bool overlapInstance, bool loopShifted, double epochShift,
            bool answered, double answerHeadUT, double headUT)
        {
            if (overlapInstance) return MapGroupFallback.Overlap;
            if (loopShifted || (!double.IsNaN(epochShift) && epochShift != 0)) return MapGroupFallback.LoopShifted;
            if (!answered) return ArcNoRunAnswer;
            if (!(answerHeadUT == headUT)) return ArcOtherHead;
            return null;
        }

        /// <summary>The facts of one ghost map vessel the arc decisions read (2.8): an overlap
        /// instance vessel, a loop-shifted pid and its epoch shift. One live read feeds both the
        /// arc Prefix and the forward pass's stay test.</summary>
        internal struct ArcPidFacts
        {
            internal bool OverlapInstance;
            internal bool LoopShifted;
            internal double EpochShift;
        }

        /// <summary>The forward run's stored answer as the arc Prefix reads it (3.3, step 6): the
        /// head's group, the head and data end of the run, the map vessel whose stock line the
        /// forward pass counted as drawn whole (0: none) and the shape of the conic its stay test
        /// read (semi-major axis and eccentricity, NaN with no stay). Not answered: no answer
        /// this frame.</summary>
        internal struct RunArcAnswer
        {
            internal bool Answered;
            internal MapLineGroup Group;
            internal double HeadUT;
            internal double RunDataEndUT;
            internal uint StockLinePid;
            internal double StaySma;
            internal double StayEcc;
        }

        /// <summary>The semi-major axis tolerance of <see cref="IsSameConicShape"/>, relative to
        /// the stay conic's (with <see cref="SameConicSmaFloorMeters"/> as its floor): the sma
        /// tolerance of the map display's same-orbit rule
        /// (<c>TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay</c>).</summary>
        internal const double SameConicSmaRelative = 1e-6;
        internal const double SameConicSmaFloorMeters = 10.0;
        /// <summary>The eccentricity tolerance of <see cref="IsSameConicShape"/>, the ecc
        /// tolerance of the map display's same-orbit rule.</summary>
        internal const double SameConicEcc = 1e-5;

        /// <summary>
        /// PURE: is the live orbit the arc Prefix is about to hand to stock the conic the stay
        /// test read (3.3, step 6)? Compared by SHAPE ONLY, semi-major axis and eccentricity,
        /// within the sma and ecc tolerances of the map display's same-orbit rule, so a fragment
        /// of the same coast passes and another conic (the creation seed, or the previous conic
        /// before the map lifecycle replaces it) does not. Any NaN is false. Unlike that rule it
        /// does not compare the body, inclination, ascending node or argument of periapsis, on
        /// purpose: a false refusal would cost the ruled full ellipse of the stay, while a false
        /// pass (a pure plane change keeps the shape) costs at most one lifecycle tick of the old
        /// orbit's full ellipse, which is what stock drew before this check.
        /// </summary>
        internal static bool IsSameConicShape(double staySma, double stayEcc, double liveSma, double liveEcc)
            => Math.Abs(staySma - liveSma) <= Math.Max(SameConicSmaFloorMeters, Math.Abs(staySma) * SameConicSmaRelative)
               && Math.Abs(stayEcc - liveEcc) <= SameConicEcc;

        /// <summary>How the arc Prefix draws a proto line: stock's full ellipse for a stay the
        /// forward pass counted as drawn whole, stock's full ellipse for a line stored over a
        /// period or more (today's rule), or the sampled window.</summary>
        internal enum MapArcDraw
        {
            StockStay,
            StockFullPeriod,
            Sample,
        }

        /// <summary>The arc Prefix's whole decision for one proto line (3.3, step 6). For
        /// <see cref="MapArcDraw.Sample"/>, <c>FromUT</c> / <c>ToUT</c> are the live-frame window
        /// that is sampled and that the dump tap records, and <c>FromHead</c> / <c>ToGroup</c>
        /// say whether that window starts after the stored segment's start and ends before its
        /// end. For a stock draw they are the stored segment.</summary>
        internal struct ArcDrawPlan
        {
            internal MapArcDraw Draw;
            internal string FallbackReason;
            internal double FromUT;
            internal double ToUT;
            internal bool FromHead;
            internal bool ToGroup;
            internal bool LogFullStay;
            internal bool StayNotLive;
        }

        /// <summary>The floor of the `Arc group fallback:` line (7.1), in log-clock seconds.</summary>
        internal const double ArcFallbackPrintWindowSeconds = 5.0;

        /// <summary>One map vessel's `Arc group fallback:` print state (7.1): the last reason and
        /// scene seen, and the reasons printed in the current window. Log only.</summary>
        internal sealed class ArcFallbackPrintState
        {
            internal string LastReason;
            internal int LastScene = -1;
            internal double WindowStart = double.NegativeInfinity;
            internal readonly List<string> PrintedInWindow = new List<string>(4);
        }

        /// <summary>
        /// PURE: does the `Arc group fallback:` line print for <paramref name="reason"/> now (7.1)?
        /// Only on a change of reason or scene for the vessel (a return to no fallback is
        /// remembered silently), and under a floor: a window of
        /// <see cref="ArcFallbackPrintWindowSeconds"/>, opened by a print, inside which a reason
        /// already printed is not printed again, so a reason that flips every frame prints at
        /// most once per reason per window. A scene change opens a new window.
        /// </summary>
        internal static bool DecideArcFallbackPrint(ArcFallbackPrintState st, string reason, int scene, double now)
        {
            if (st == null) return false;
            bool sceneChanged = st.LastScene != scene;
            if (!sceneChanged && string.Equals(st.LastReason, reason, StringComparison.Ordinal)) return false;
            st.LastReason = reason;
            st.LastScene = scene;
            if (sceneChanged)
            {
                st.WindowStart = double.NegativeInfinity;
                st.PrintedInWindow.Clear();
            }
            if (reason == null) return false;
            if (!(now - st.WindowStart < ArcFallbackPrintWindowSeconds))
            {
                st.WindowStart = now;
                st.PrintedInWindow.Clear();
            }
            if (st.PrintedInWindow.Contains(reason)) return false;
            st.PrintedInWindow.Add(reason);
            return true;
        }

        /// <summary><see cref="ArcFallbackReason(bool,bool,double,bool,double,double)"/> over one
        /// vessel's facts.</summary>
        internal static string ArcFallbackReason(ArcPidFacts facts, bool answered, double answerHeadUT, double headUT)
            => ArcFallbackReason(facts.OverlapInstance, facts.LoopShifted, facts.EpochShift, answered, answerHeadUT, headUT);

        /// <summary>
        /// PURE: what the arc Prefix draws for map vessel <paramref name="pid"/>'s proto line,
        /// stored over [<paramref name="segStartUT"/>, <paramref name="segEndUT"/>] (the visible
        /// bounds), at <paramref name="headUT"/> (design-map-lines-by-section.md 3.3, step 6).
        /// Under a fallback fact (<see cref="ArcFallbackReason(ArcPidFacts,bool,double,double)"/>)
        /// the answer is ignored and the line is today's. Otherwise the stay is drawn whole
        /// exactly when the forward pass counted this vessel's stock line as drawn whole
        /// (<see cref="RunArcAnswer.StockLinePid"/>) and the live orbit
        /// (<paramref name="liveSma"/>, <paramref name="liveEcc"/>, the one stock would draw) is
        /// the conic that stay test read (<see cref="IsSameConicShape"/>). A live orbit that is
        /// another conic (the map vessel still carries its creation seed or the previous conic
        /// until the map lifecycle replaces it, on its own cadence) is never drawn whole for the
        /// stay: that frame's line is clipped as without a stay (<c>StayNotLive</c>). Any other
        /// line is clipped by <see cref="ResolveGhostArcClip"/> with the answer's group and run
        /// data end and no stay of its own; a line stored over a period or more stays stock's
        /// full ellipse (today's rule).
        /// </summary>
        internal static ArcDrawPlan DecideGhostArcDraw(uint pid, ArcPidFacts facts, RunArcAnswer answer, double headUT,
            double segStartUT, double segEndUT, double period, bool hyperbolic, double liveSma, double liveEcc)
        {
            string reason = ArcFallbackReason(facts, answer.Answered, answer.HeadUT, headUT);
            bool fullPeriod = !hyperbolic && !double.IsNaN(period) && segEndUT - segStartUT >= period;
            var plan = new ArcDrawPlan { FallbackReason = reason, FromUT = segStartUT, ToUT = segEndUT };
            if (reason == null && pid != 0u && answer.StockLinePid == pid)
            {
                if (IsSameConicShape(answer.StaySma, answer.StayEcc, liveSma, liveEcc))
                {
                    plan.Draw = MapArcDraw.StockStay;
                    plan.LogFullStay = !fullPeriod;
                    return plan;
                }
                plan.StayNotLive = true;
            }
            if (fullPeriod)
            {
                plan.Draw = MapArcDraw.StockFullPeriod;
                return plan;
            }
            MapArcClip clip = ResolveGhostArcClip(segStartUT, segEndUT, headUT,
                reason == null ? answer.Group : null, period, hyperbolic, false,
                reason == null ? answer.RunDataEndUT : double.PositiveInfinity);
            if (clip.Mode == MapArcClipMode.FullEllipse)
            {
                plan.Draw = MapArcDraw.StockFullPeriod;
                return plan;
            }
            plan.Draw = MapArcDraw.Sample;
            if (clip.Mode == MapArcClipMode.Open)
            {
                plan.FromUT = clip.From;
                plan.ToUT = clip.To;
            }
            plan.FromHead = plan.FromUT > segStartUT;
            plan.ToGroup = plan.ToUT < segEndUT;
            return plan;
        }

        /// <summary>A conic the map draws as a full stay ellipse (2.5's per-piece test, R6):
        /// in an orbit or docked group, elliptic, bound and clear by <see cref="ProfileOrbitShape"/>.</summary>
        internal static bool IsStayConic(MapLineGroup group, double sma, double ecc, double radius,
            double atmosphereDepth, double soiRadius)
            => group != null && group.IsOrbitStay && ecc < 1 && sma > 0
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
