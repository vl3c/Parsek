using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Split rule version 4, the judgment (docs/dev/design-split-rule-v4.md section 3): the
    /// maneuvers of one vessel line, the kinds of the coasts before and after each, the
    /// candidate table of 3.4, the guards of 3.6, the version-2 agreement and the 45 s spacing.
    /// The result is the line's cut set (UT, rule, role) with the reason every other candidate
    /// was dropped.
    /// Phase 0 (design 7.2): pure, and called only by the measurement tests. Nothing in the
    /// optimizer dispatch reads it and no recording is stamped version 4; the two save keys of
    /// design 6.1 exist in the codec, but no production path sets them.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        // ------------------------------------------------------------------ line types

        /// <summary>CommittedEnd: a past commit's line end (3.2). OrganizedEnd: the point the
        /// organized rows reach, a decision boundary that reads nothing (revision 5). Teleport:
        /// a recorded teleport to another body (a <see cref="SegmentEventType.CrossBodyTeleport"/>
        /// marker, 3.1 revision 7): it reads nothing, and the body change behind it is not an
        /// SOI change, so neither coast beside it reads the other body as reached.</summary>
        internal enum FenceKind { Split = 0, Undock, Fork, CommittedEnd, OrganizedEnd, Teleport }

        /// <summary>A decision boundary of the line (3.1, FENCE).</summary>
        internal sealed class Fence
        {
            internal double UT;
            internal FenceKind Kind;
            internal string BranchPointId;
            /// <summary>True when the line's recording continues through the fence (no row
            /// boundary of the line there).</summary>
            internal bool RecordingContinues;
            /// <summary>The ghost snapshots tier 5 may read, in order: the line's continuation
            /// when the line changes recording here, else the released non-debris vessels.</summary>
            internal readonly List<ConfigNode> Snapshots = new List<ConfigNode>();
            /// <summary>The instant the snapshots describe (the separation's UT); NaN reads
            /// <see cref="UT"/>. A fork fence carries the snapshots of the separation it starts
            /// at, whose UT can lie before the fork's start.</summary>
            internal double SnapshotUT = double.NaN;
            /// <summary>Where the recording the fence was recorded on starts: for a split or an
            /// undock the earliest start of its branch point's parents, for a fork the fork's
            /// own start. A commit end counts a split, undock or fork at its instant only when
            /// that recording started before the commit end (the commit's own rows); NaN
            /// (a fence built by hand) always counts (3.1, revision 6).</summary>
            internal double RecordedFromUT = double.NaN;
        }

        /// <summary>One recording of the line, in order.</summary>
        internal sealed class LinePiece
        {
            internal Recording Rec;
            /// <summary>The piece continues the previous one as its next chain segment (an
            /// optimizer artifact, no row boundary of a pending line).</summary>
            internal bool EntersByChain;
            /// <summary>The piece starts after a switch continuation branch point (a later
            /// session's flight of the same vessel).</summary>
            internal bool EntersBySwitch;
            /// <summary>The piece is the New side of a supersede row (a Re-Fly fork).</summary>
            internal bool IsFork;
            /// <summary>The piece's end, had the line ended there, would not be a branch point:
            /// a later flight's link (a switch continuation) does not count. A commit end
            /// fence at this piece's end reads its terminal orbit (3.2, revision 4).</summary>
            internal bool EndReadableAsLineEnd;
        }

        internal enum Variant { A = 0, W }

        /// <summary>The optional measured tier (4.8.1): fills <paramref name="first"/> and
        /// <paramref name="last"/> for a coast, or returns false.</summary>
        internal delegate bool MeasureCoastFn(LineItem coast, out MeasuredFact first, out MeasuredFact last);

        internal sealed class Options
        {
            internal Variant Variant = Variant.A;
            internal bool UseSnapshotTier = true;
            internal bool IgnoreFences;
            internal MeasureCoastFn Measure;
            internal bool Log = true;
            /// <summary>Measurement only (3.6 G2a, owner ruling 2026-12-04): every arriving
            /// candidate whose stay is real is released from G2a, which is the rule. False
            /// restores revision 3 (only A6 released), to report the rows the ruling moves.</summary>
            internal bool ReleaseArrivalsWithARealStay = true;
            /// <summary>Test only: fences at one instant are inserted in the reverse of their
            /// canonical order, to prove that no tier depends on that order.</summary>
            internal bool ReverseSameInstantFences;
        }

        internal sealed class PriorCut
        {
            internal double UT;
            internal Rule Rule;
        }

        /// <summary>One line to judge.</summary>
        internal sealed class LineInput
        {
            internal string Key;
            internal string TreeId;
            internal readonly List<LinePiece> Pieces = new List<LinePiece>();
            internal readonly List<Fence> Fences = new List<Fence>();
            /// <summary>The terminal orbit of the last piece may be read (the line ends there,
            /// not at a branch point).</summary>
            internal bool TerminalReadable;
            /// <summary>The line ends of the past commits whose rows this line holds (3.2, revision
            /// 5): each is read as the line's end for what lies before it, unless a split, an
            /// undock or a fork stands at the same instant (the commit read that fence there).
            /// A Re-Fly's HEAD end is not one: its commit saw the separation, not a line end.</summary>
            internal readonly List<double> CommitEnds = new List<double>();
            /// <summary>The point the organized rows reach (judged at their commit, read from
            /// <see cref="PriorCuts"/>), NaN when no row of the line is organized.</summary>
            internal double OrganizedUntilUT = double.NaN;
            /// <summary>The organized rows' cuts, read as past.</summary>
            internal readonly List<PriorCut> PriorCuts = new List<PriorCut>();
            internal double StartUT => Pieces.Count > 0 ? Pieces[0].Rec.StartUT : double.NaN;
            internal double EndUT => Pieces.Count > 0 ? Pieces[Pieces.Count - 1].Rec.EndUT : double.NaN;
        }

        internal enum Rule { None = 0, L1, L2, L4, A1, A2, A3, A4, A6 }

        internal enum Status
        {
            Unjudged = 0,
            KeepsKind,
            Correction,
            Organized,
            Guard,
            V2Refused,
            Halves,
            Spacing,
            Kept,
        }

        internal sealed class LineManeuver
        {
            internal int Index;
            internal string Body;
            internal int FirstItem;
            internal int LastItem;
            internal int Burns;
            internal double Start;
            internal double End;
            internal OrbitFact Before;
            internal OrbitFact After;
            internal LineItem CoastBefore;
            internal LineItem CoastAfter;
            /// <summary>A fence bounds the coast before / after (its UT), NaN when none.</summary>
            internal double FenceBefore = double.NaN;
            internal double FenceAfter = double.NaN;
            /// <summary>Burn sections of the first and last burn (the cut instants).</summary>
            internal LineSec FirstSec;
            internal LineSec LastSec;
        }

        internal sealed class CutCandidate
        {
            internal LineManeuver M;
            internal Rule Rule;
            internal double CutUT;
            internal Recording CutRec;
            internal int CutSection = -1;
            internal bool Snapped;
            /// <summary>The nearest section boundary lies across a fence of the maneuver (3.2):
            /// no cut (build step 4).</summary>
            internal bool PlaceCrossesFence;
            internal bool AtPieceEdge;
            internal string Role;
            internal Status Status;
            internal string Reason;
            internal Tier BeforeTier;
            internal Tier AfterTier;
            internal double DecisionUT = double.NaN;
            /// <summary>An A6 whose stay is real, released from G2a (3.6).</summary>
            internal bool StayReal;
            internal bool Leaving => Rule == Rule.L1 || Rule == Rule.L2 || Rule == Rule.L4;
            internal bool Arriving => Rule == Rule.A1 || Rule == Rule.A2 || Rule == Rule.A3
                || Rule == Rule.A4 || Rule == Rule.A6;
        }

        internal sealed class Judgment
        {
            internal LineInput Line;
            internal Options Options;
            internal List<LineSec> Secs;
            internal List<LineItem> Items;
            internal readonly List<LineManeuver> Maneuvers = new List<LineManeuver>();
            /// <summary>Every maneuver's verdict, in UT order (Rule None for unjudged / kind kept).</summary>
            internal readonly List<CutCandidate> Verdicts = new List<CutCandidate>();
            internal readonly List<double> FixedBoundaries = new List<double>();
            internal readonly List<double> V2Cuts = new List<double>();
            internal Recording JoinView;
            /// <summary>Per commit end, in order: the join view of the pieces that end at or
            /// before it, the line as that commit saw it (3.2).</summary>
            internal readonly List<KeyValuePair<double, Recording>> CommitViews = new List<KeyValuePair<double, Recording>>();

            internal IEnumerable<CutCandidate> Kept
            {
                get { foreach (CutCandidate c in Verdicts) if (c.Status == Status.Kept) yield return c; }
            }

            internal IEnumerable<CutCandidate> Candidates
            {
                get { foreach (CutCandidate c in Verdicts) if (c.Rule != Rule.None) yield return c; }
            }
        }

        // ------------------------------------------------------------------ the judgment

        internal static Judgment Judge(LineInput line, Options opt)
        {
            if (opt == null) opt = new Options();
            var j = new Judgment { Line = line, Options = opt };
            j.Secs = BuildSections(line.Pieces);
            double lineEnd = line.EndUT;
            var firings = EngineFirings(line.Pieces, lineEnd);
            var fences = new List<Fence>();
            if (!opt.IgnoreFences) fences.AddRange(line.Fences);
            foreach (double ce in line.CommitEnds)
                fences.Add(new Fence { UT = ce, Kind = FenceKind.CommittedEnd, RecordingContinues = true });
            if (!double.IsNaN(line.OrganizedUntilUT))
                fences.Add(new Fence { UT = line.OrganizedUntilUT, Kind = FenceKind.OrganizedEnd, RecordingContinues = true });
            // Recorded data, not a decision boundary of the tree: read whatever IgnoreFences says.
            fences.AddRange(TeleportFences(line, opt.Log));
            j.Items = BuildItems(j.Secs, firings, fences, opt.ReverseSameInstantFences);
            ResolveCoasts(j);
            BuildManeuvers(j);
            BuildFixedBoundaries(j);
            Decide(j);
            if (opt.Log) LogJudgment(j);
            return j;
        }

        // ------------------------------------------------------------------ coast facts

        private static void ResolveCoasts(Judgment j)
        {
            List<LineItem> items = j.Items;
            double lastBurnEnd = double.NegativeInfinity;
            foreach (LineItem it in items) if (it.Type == LineItemType.Burn) lastBurnEnd = Math.Max(lastBurnEnd, it.End);
            int lastReal = items.Count - 1;
            while (lastReal >= 0 && items[lastReal].Type == LineItemType.Fence) lastReal--;
            for (int i = 0; i < items.Count; i++)
            {
                LineItem c = items[i];
                if (c.Type != LineItemType.Coast) continue;
                LineItem prev = i > 0 ? items[i - 1] : null;
                LineItem next = i + 1 < items.Count ? items[i + 1] : null;
                string exclude = null;
                if (prev != null && prev.IsSpace && !SameBodyStrict(prev.Body, c.Body) && IsParentOf(c.Body, prev.Body))
                    exclude = prev.Body;

                ResolveTiers(j, c, i, exclude, i == lastReal, lastBurnEnd);
                ApplySoiEvents(c, prev, next);
                c.Revolutions = Revolutions(c);

                // (iv): a coast that did not go around and ends on the ground with no exit back
                // to space reads falling, whatever its elements say.
                if (!(c.Revolutions >= WentAroundRevolutions) && EndsOnTheGround(items, i))
                {
                    OrbitFact ff = Falling(c.Body, Tier.Structural, c.End);
                    ff.ForcedFalling = true;
                    c.StartFact = c.EndFact = ff;
                }
            }
        }

        /// <summary>The fixed tier set of 3.1, first tier that answers wins. The fences next
        /// to the coast are read as one cluster per instant (every fence at that instant,
        /// whatever their order), so no tier depends on how same-instant fences are ordered.</summary>
        private static void ResolveTiers(Judgment j, LineItem c, int index, string exclude,
            bool atLineEnd, double lastBurnEnd)
        {
            List<LineItem> items = j.Items;
            List<Fence> before = FenceCluster(items, index, -1, out int prevIdx);
            List<Fence> after = CommitsOwn(FenceCluster(items, index, +1, out int nextIdx));
            LineItem prev = prevIdx >= 0 ? items[prevIdx] : null;
            LineItem next = nextIdx < items.Count ? items[nextIdx] : null;

            // Tier 1: stored.
            StoredFacts(c, exclude);

            // Tier 2: terminal, at the line's end, or at a commit end the coast runs into
            // (what the line read when its commit ended there, 3.2), under the checks of 5.1.
            if (c.StartFact == null)
            {
                OrbitFact term = null;
                if (atLineEnd) TryTerminalFact(j, c.Body, lastBurnEnd, exclude, out term);
                if (term == null && TryCommitLineEnd(after, out double ce)) TryTerminalFactAt(j, ce, c.Body, exclude, out term);
                if (term != null) c.StartFact = c.EndFact = term;
            }

            // Tier 3 (optional): measured.
            if (c.StartFact == null && j.Options.Measure != null
                && j.Options.Measure(c, out MeasuredFact mf, out MeasuredFact ml))
            {
                c.StartFact = FromMeasured(mf, c.Body, c.Start);
                c.EndFact = FromMeasured(ml, c.Body, c.End);
            }

            // Tier 4: held altitude.
            if (c.StartFact == null)
            {
                OrbitFact h = HeldFact(c);
                if (h != null) c.StartFact = c.EndFact = h;
            }

            // Tier 5 (the design's structural tier): a floor exit at the start or a floor
            // entry at the end reads falling (only when no fence stands between).
            if (c.StartFact == null)
            {
                bool exit = before.Count == 0 && prev != null && prev.Type == LineItemType.Floor && SameBodyStrict(prev.Body, c.Body);
                bool entry = after.Count == 0 && next != null && next.Type == LineItemType.Floor && SameBodyStrict(next.Body, c.Body);
                if (exit || entry)
                    c.StartFact = c.EndFact = Falling(c.Body, Tier.Structural, exit ? c.Start : c.End);
            }

            // Snapshot at a fence of the split kind, either side, any fence of the cluster.
            if (c.StartFact == null && j.Options.UseSnapshotTier)
            {
                OrbitFact snap = SnapshotFact(before, c.Body, exclude) ?? SnapshotFact(after, c.Body, exclude);
                if (snap != null) c.StartFact = c.EndFact = snap;
            }
        }

        /// <summary>The fences of the run of fence items next to <paramref name="index"/> in
        /// direction <paramref name="dir"/>; <paramref name="beyond"/> is the first item past
        /// them (-1 or Count when none).</summary>
        internal static List<Fence> FenceCluster(List<LineItem> items, int index, int dir, out int beyond)
        {
            var fences = new List<Fence>();
            int k = index + dir;
            while (k >= 0 && k < items.Count && items[k].Type == LineItemType.Fence)
            {
                fences.Add(items[k].Fence);
                k += dir;
            }
            beyond = k;
            return fences;
        }

        /// <summary>The cluster holds a commit end that reads as a line end: no split, undock
        /// or fork of the commit's own rows at that instant (where one stands, the commit read
        /// that fence, 3.2 revision 5). A later flight's fence at the same instant is not one
        /// the commit saw and is ignored (<see cref="CommitsOwn"/>, revision 6).</summary>
        internal static bool TryCommitLineEnd(List<Fence> cluster, out double ut)
        {
            ut = double.NaN;
            bool end = false;
            foreach (Fence f in CommitsOwn(cluster))
            {
                if (f.Kind == FenceKind.Split || f.Kind == FenceKind.Undock || f.Kind == FenceKind.Fork) return false;
                if (f.Kind == FenceKind.CommittedEnd) { ut = f.UT; end = true; }
            }
            if (!end) ut = double.NaN;
            return end;
        }

        /// <summary>The fences of a cluster that a reading from BEFORE it sees. Where the
        /// cluster holds a commit end, a split, undock or fork recorded on a recording that
        /// started at or after the commit end belongs to a later flight and is dropped: the
        /// commit read its end without it, so the line reads it without it too (revision 6).
        /// A cluster with no commit end is returned as it is.</summary>
        internal static List<Fence> CommitsOwn(List<Fence> cluster)
        {
            double ce = double.NaN;
            foreach (Fence f in cluster) if (f.Kind == FenceKind.CommittedEnd) ce = f.UT;
            if (double.IsNaN(ce)) return cluster;
            var own = new List<Fence>(cluster.Count);
            foreach (Fence f in cluster)
            {
                bool recorded = f.Kind == FenceKind.Split || f.Kind == FenceKind.Undock || f.Kind == FenceKind.Fork;
                if (recorded && !double.IsNaN(f.RecordedFromUT) && f.RecordedFromUT >= ce - CoincideSeconds) continue;
                own.Add(f);
            }
            return own;
        }

        private static OrbitFact HeldFact(LineItem c)
        {
            double held = HeldAltitude(c);
            if (double.IsNaN(held)) return null;
            Body f = BodyOf(c.Body);
            double r = f.Radius + held;
            var m = new MeasuredFact
            {
                Sma = r, PeriapsisRadius = r, ApoapsisRadius = r, Closed = true,
                Energy = Energy.Bound, Periapsis = Periapsis.Clear,
            };
            OrbitFact h = FromMeasured(m, c.Body, c.End);
            h.Tier = Tier.Held;
            return h;
        }

        /// <summary>SOI changes: the coast's own end event, and the entry it starts with.</summary>
        private static void ApplySoiEvents(LineItem c, LineItem prev, LineItem next)
        {
            if (next != null && next.IsSpace && !SameBodyStrict(next.Body, c.Body))
            {
                if (IsParentOf(c.Body, next.Body))
                    ApplySoiReach(c, next.Body, true);
                else if (IsParentOf(next.Body, c.Body))
                    ApplySoiReach(c, next.Body, false);
            }
            if (prev != null && prev.IsSpace && !SameBodyStrict(prev.Body, c.Body) && IsParentOf(prev.Body, c.Body))
            {
                // Entered from the parent: escaping relative to this body, periapsis unknown.
                if (c.StartFact == null) c.StartFact = new OrbitFact { Tier = Tier.Soi, Body = c.Body, EvidenceUT = c.Start };
                if (c.EndFact == null) c.EndFact = c.StartFact;
                if (c.StartFact.Energy == Energy.Unknown) { c.StartFact.Energy = Energy.Escaping; }
                if (c.EndFact.Energy == Energy.Unknown) { c.EndFact.Energy = Energy.Escaping; }
            }
        }

        /// <summary>Revolutions of the coast alone (NaN when its period is unknown).</summary>
        private static double Revolutions(LineItem c)
        {
            OrbitFact rf = c.EndFact ?? c.StartFact;
            if (rf == null || rf.Energy != Energy.Bound) return c.Revolutions;
            double period = double.NaN;
            Body f = BodyOf(c.Body);
            if (rf.HasConic) period = Period(rf.Conic, f.GravParameter);
            else if (rf.HasMeasuredSma && rf.MeasuredSma > 0 && f.Known)
                period = 2 * Math.PI * Math.Sqrt(rf.MeasuredSma * rf.MeasuredSma * rf.MeasuredSma / f.GravParameter);
            return !double.IsNaN(period) && period > 0 ? (c.End - c.Start) / period : c.Revolutions;
        }

        private static bool SameBodyStrict(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

        private static void StoredFacts(LineItem c, string exclude)
        {
            bool found = false;
            OrbitSegment first = default(OrbitSegment), last = default(OrbitSegment);
            double firstUT = double.NaN, lastUT = double.NaN;
            foreach (LineSec s in c.Secs)
            {
                if (!s.OnRails || s.S.checkpoints == null) continue;
                foreach (OrbitSegment seg in s.S.checkpoints)
                {
                    if (seg.isPredicted || seg.semiMajorAxis == 0 || double.IsNaN(seg.semiMajorAxis)) continue;
                    // A checkpoint that starts at or after a fence that clipped this section
                    // is the far side's evidence (3.2).
                    if (s.ClippedEnd && seg.startUT >= s.End - 1e-6) continue;
                    if (!string.IsNullOrEmpty(c.Body) && !string.Equals(seg.bodyName, c.Body, StringComparison.Ordinal))
                        continue;
                    double ut = Math.Max(s.Start, Math.Min(s.End, seg.startUT));
                    if (!found) { first = seg; firstUT = ut; }
                    last = seg;
                    lastUT = ut;
                    found = true;
                }
            }
            if (!found) return;
            c.StartFact = WithExclude(FromConic(Conic.From(first), Tier.Stored, firstUT, firstUT), exclude, firstUT);
            c.EndFact = WithExclude(FromConic(Conic.From(last), Tier.Stored, lastUT, lastUT), exclude, lastUT);
        }

        /// <summary>Re-runs the encounter test without the body the coast just left.</summary>
        private static OrbitFact WithExclude(OrbitFact o, string exclude, double fromUT)
        {
            if (exclude == null || o == null || !o.HasConic) return o;
            o.ReachKnown = false;
            o.Reaches = null;
            if (TryEncounter(o.Conic, fromUT, exclude, out string met, out _))
            {
                o.ReachKnown = true;
                o.Reaches = met;
            }
            return o;
        }

        private static bool TryTerminalFact(Judgment j, string body, double lastBurnEnd, string exclude, out OrbitFact fact)
        {
            fact = null;
            LineInput line = j.Line;
            if (!line.TerminalReadable || line.Pieces.Count == 0) return false;
            Recording last = line.Pieces[line.Pieces.Count - 1].Rec;
            LineSec lastFlown = j.Secs.Count > 0 ? j.Secs[j.Secs.Count - 1] : null;
            return TerminalOf(last, lastFlown?.Body, lastFlown?.End ?? double.NaN, body, lastBurnEnd, exclude, out fact);
        }

        /// <summary>The terminal orbit a line that ended at the commit end <paramref name="ce"/>
        /// read: the recording that ends there (when its end, without the later flight's link,
        /// is not a branch point), checked against the flown sections and burns before
        /// <paramref name="ce"/> only (5.1, 3.2 revision 4).</summary>
        private static bool TryTerminalFactAt(Judgment j, double ce, string body, string exclude, out OrbitFact fact)
        {
            fact = null;
            LinePiece endPiece = null;
            foreach (LinePiece p in j.Line.Pieces)
                if (p.Rec.StartUT < ce - 1e-6 && Math.Abs(p.Rec.EndUT - ce) <= FenceSnapSeconds) endPiece = p;
            if (endPiece == null || !endPiece.EndReadableAsLineEnd) return false;
            LineSec lastFlown = null;
            foreach (LineSec s in j.Secs) if (s.Start < ce - 1e-6) lastFlown = s;
            double lastBurnEnd = double.NegativeInfinity;
            foreach (LineItem it in j.Items)
                if (it.Type == LineItemType.Burn && it.End <= ce + 1e-6) lastBurnEnd = Math.Max(lastBurnEnd, it.End);
            return TerminalOf(endPiece.Rec, lastFlown?.Body, lastFlown == null ? double.NaN : Math.Min(lastFlown.End, ce),
                body, lastBurnEnd, exclude, out fact);
        }

        private static bool TerminalOf(Recording last, string lastFlownBody, double lastFlownEnd, string body,
            double lastBurnEnd, string exclude, out OrbitFact fact)
        {
            fact = null;
            if (!last.TerminalStateValue.HasValue || string.IsNullOrEmpty(last.TerminalOrbitBody)
                || last.TerminalOrbitSemiMajorAxis == 0 || double.IsNaN(last.TerminalOrbitSemiMajorAxis))
                return false;
            if (double.IsNaN(lastFlownEnd) || !string.Equals(lastFlownBody, last.TerminalOrbitBody, StringComparison.Ordinal))
                return false;
            if (!string.Equals(body, last.TerminalOrbitBody, StringComparison.Ordinal)) return false;
            double epoch = last.TerminalOrbitEpoch;
            if (double.IsNaN(epoch) || epoch < lastBurnEnd - 1e-6 || epoch > lastFlownEnd + TerminalLateSeconds)
                return false;
            Conic c = Conic.From(last.TerminalOrbitAsSegment());
            fact = WithExclude(FromConic(c, Tier.Terminal, lastFlownEnd, epoch), exclude, epoch);
            return true;
        }

        private static OrbitFact SnapshotFact(List<Fence> cluster, string body, string exclude)
        {
            foreach (Fence f in cluster)
            {
                OrbitFact o = SnapshotFact(f, body, exclude);
                if (o != null) return o;
            }
            return null;
        }

        private static OrbitFact SnapshotFact(Fence f, string body, string exclude)
        {
            // A split fence, or a fork fence that starts at a separation (3.1 tier 5).
            if (f == null || (f.Kind != FenceKind.Split && f.Kind != FenceKind.Fork)) return null;
            double at = double.IsNaN(f.SnapshotUT) ? f.UT : f.SnapshotUT;
            foreach (ConfigNode snap in f.Snapshots)
            {
                if (!TryReadSnapshotConic(snap, at, out Conic c)) continue;
                if (!string.Equals(c.Body, body, StringComparison.Ordinal)) continue;
                return WithExclude(FromConic(c, Tier.Snapshot, at, at), exclude, at);
            }
            return null;
        }

        private static void ApplySoiReach(LineItem c, string reached, bool toParent)
        {
            if (c.StartFact == null) c.StartFact = new OrbitFact { Tier = Tier.Soi, Body = c.Body, EvidenceUT = c.End };
            if (c.EndFact == null) c.EndFact = c.StartFact;
            foreach (OrbitFact o in new[] { c.StartFact, c.EndFact })
            {
                o.Reaches = reached;
                o.ReachKnown = true;
                o.ReachBySoi = true;
                if (toParent && o.Energy == Energy.Unknown) o.Energy = Energy.Escaping;
                if (toParent && o.Tier == Tier.Soi) o.EvidenceUT = c.End;
                // The SOI change is the evidence of reaching; it arrives at the coast's end.
                o.EvidenceUT = double.IsNaN(o.EvidenceUT) ? c.End : Math.Max(o.EvidenceUT, c.End);
            }
        }

        private static bool EndsOnTheGround(List<LineItem> items, int coastIndex)
        {
            for (int k = coastIndex + 1; k < items.Count; k++)
            {
                LineItem it = items[k];
                if (it.Type == LineItemType.Fence) return false;
                if (it.Type != LineItemType.Floor) return false;
                if (!SameBodyStrict(it.Body, items[coastIndex].Body)) return false;
                if (it.Regime == Regime.Surface) return true;
            }
            return false;
        }

        /// <summary>Held altitude (own copy of the Profile's Inferred tier): a physics coast
        /// whose altitude holds tightly for two minutes, or within 2 % for a quarter period.</summary>
        internal static double HeldAltitude(LineItem c)
        {
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            double start = double.NaN, end = double.NaN;
            foreach (LineSec s in c.Secs)
            {
                if (s.OnRails || s.S.referenceFrame == ReferenceFrame.Relative) continue;
                double lo, hi, from, to;
                if (s.ClippedStart || s.ClippedEnd)
                {
                    // A fence cut the section: its stored extremes cover the far side too, so
                    // only its own samples inside the clipped span count (3.2).
                    if (!SampledAltitudeSpan(s, out lo, out hi, out from, out to)) continue;
                }
                else
                {
                    if (float.IsNaN(s.S.minAltitude) || float.IsNaN(s.S.maxAltitude)) continue;
                    lo = s.S.minAltitude;
                    hi = s.S.maxAltitude;
                    from = s.Start;
                    to = s.End;
                }
                min = Math.Min(min, lo);
                max = Math.Max(max, hi);
                if (double.IsNaN(start)) start = from;
                end = to;
            }
            if (double.IsNaN(start) || max < min) return double.NaN;
            Body f = BodyOf(c.Body);
            if (!f.Known) return double.NaN;
            double radius = f.Radius + 0.5 * (min + max);
            if (f.Radius + min < f.Floor) return double.NaN;
            double span = end - start;
            double spread = (max - min) / radius;
            if (spread <= HoldTightFraction && span >= HoldTightSeconds) return 0.5 * (min + max);
            double period = f.GravParameter > 0 ? 2 * Math.PI * Math.Sqrt(radius * radius * radius / f.GravParameter) : double.NaN;
            if (spread <= HoldLooseFraction && !double.IsNaN(period) && span >= 0.25 * period)
                return 0.5 * (min + max);
            return double.NaN;
        }

        /// <summary>The altitude extremes of a clipped section's own samples inside its span,
        /// and the span those samples cover; false when no sample lies inside it.</summary>
        private static bool SampledAltitudeSpan(LineSec s, out double lo, out double hi, out double from, out double to)
        {
            lo = double.PositiveInfinity; hi = double.NegativeInfinity;
            from = double.NaN; to = double.NaN;
            if (s.S.frames == null) return false;
            foreach (TrajectoryPoint p in s.S.frames)
            {
                if (p.ut < s.Start - 1e-6 || p.ut > s.End + 1e-6 || double.IsNaN(p.altitude)) continue;
                lo = Math.Min(lo, p.altitude);
                hi = Math.Max(hi, p.altitude);
                if (double.IsNaN(from)) from = p.ut;
                to = p.ut;
            }
            return !double.IsNaN(from);
        }

        // ------------------------------------------------------------------ maneuvers

        private static void BuildManeuvers(Judgment j)
        {
            List<LineItem> items = j.Items;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Type != LineItemType.Burn) continue;
                int last = i;
                while (true)
                {
                    int c = last + 1, b = last + 2;
                    if (c < items.Count && items[c].Type == LineItemType.Burn && SameBodyStrict(items[c].Body, items[last].Body)
                        && items[c].Start - items[last].End <= ManeuverGapSeconds)
                    {
                        last = c;
                        continue;
                    }
                    if (b < items.Count && items[c].Type == LineItemType.Coast && items[b].Type == LineItemType.Burn
                        && SameBodyStrict(items[c].Body, items[last].Body) && SameBodyStrict(items[b].Body, items[last].Body)
                        && items[b].Start - items[last].End <= ManeuverGapSeconds)
                    {
                        last = b;
                        continue;
                    }
                    break;
                }
                var m = new LineManeuver
                {
                    Index = j.Maneuvers.Count, Body = items[i].Body, FirstItem = i, LastItem = last,
                    Start = items[i].Start, End = items[last].End,
                    FirstSec = items[i].Secs.Count > 0 ? items[i].Secs[0] : null,
                    LastSec = items[last].Secs.Count > 0 ? items[last].Secs[items[last].Secs.Count - 1] : null,
                };
                for (int k = i; k <= last; k++) if (items[k].Type == LineItemType.Burn) m.Burns++;
                m.Before = BeforeFact(j, m);
                m.After = AfterFact(j, m);
                j.Maneuvers.Add(m);
                i = last;
            }
        }

        private static OrbitFact BeforeFact(Judgment j, LineManeuver m)
        {
            LineItem prev = m.FirstItem > 0 ? j.Items[m.FirstItem - 1] : null;
            if (prev == null) return null;
            switch (prev.Type)
            {
                case LineItemType.Coast:
                    m.CoastBefore = prev;
                    if (m.FirstItem >= 2 && j.Items[m.FirstItem - 2].Type == LineItemType.Fence)
                        m.FenceBefore = j.Items[m.FirstItem - 2].Fence.UT;
                    return SameBodyStrict(prev.Body, m.Body) ? prev.EndFact : null;
                case LineItemType.Floor:
                    return SameBodyStrict(prev.Body, m.Body) ? Falling(m.Body, Tier.Structural, m.Start) : null;
                case LineItemType.Fence:
                    m.FenceBefore = prev.Fence.UT;
                    return j.Options.UseSnapshotTier ? SnapshotFact(FenceCluster(j.Items, m.FirstItem, -1, out _), m.Body, null) : null;
                default:
                    return null;
            }
        }

        private static OrbitFact AfterFact(Judgment j, LineManeuver m)
        {
            LineItem next = m.LastItem + 1 < j.Items.Count ? j.Items[m.LastItem + 1] : null;
            if (next == null)
            {
                double lastBurnEnd = m.End;
                return TryTerminalFact(j, m.Body, lastBurnEnd, null, out OrbitFact t) ? t : null;
            }
            switch (next.Type)
            {
                case LineItemType.Coast:
                    m.CoastAfter = next;
                    if (m.LastItem + 2 < j.Items.Count && j.Items[m.LastItem + 2].Type == LineItemType.Fence)
                        m.FenceAfter = j.Items[m.LastItem + 2].Fence.UT;
                    return SameBodyStrict(next.Body, m.Body) ? next.StartFact : null;
                case LineItemType.Floor:
                    return SameBodyStrict(next.Body, m.Body) ? Falling(m.Body, Tier.Structural, m.End) : null;
                case LineItemType.Fence:
                {
                    m.FenceAfter = next.Fence.UT;
                    List<Fence> cluster = CommitsOwn(FenceCluster(j.Items, m.LastItem, +1, out _));
                    // A commit end right after the maneuver: what the line read when its
                    // commit ended there (the terminal orbit), then the separation's snapshot.
                    if (TryCommitLineEnd(cluster, out double ce) && TryTerminalFactAt(j, ce, m.Body, null, out OrbitFact t))
                        return t;
                    return j.Options.UseSnapshotTier ? SnapshotFact(cluster, m.Body, null) : null;
                }
                default:
                    return null;
            }
        }

        // ------------------------------------------------------------------ row boundaries

        private static void BuildFixedBoundaries(Judgment j)
        {
            LineInput line = j.Line;
            if (line.Pieces.Count == 0) return;
            j.FixedBoundaries.Add(line.StartUT);
            j.FixedBoundaries.Add(line.EndUT);
            for (int p = 1; p < line.Pieces.Count; p++)
            {
                if (line.Pieces[p].EntersByChain) continue;
                j.FixedBoundaries.Add(line.Pieces[p].Rec.StartUT);
            }
            foreach (double ce in line.CommitEnds) j.FixedBoundaries.Add(ce);
            if (!double.IsNaN(line.OrganizedUntilUT)) j.FixedBoundaries.Add(line.OrganizedUntilUT);
            foreach (PriorCut pc in line.PriorCuts) j.FixedBoundaries.Add(pc.UT);
            j.JoinView = BuildJoinView(line.Pieces);
            // The line as each commit saw it: a decision before a commit end reads the version-2
            // view of the pieces that end there, never a later flight (3.2, revision 5).
            var ends = new List<double>(line.CommitEnds);
            ends.Sort();
            double from = double.NegativeInfinity;
            foreach (double ce in ends)
            {
                if (ce <= from + 1e-6) continue;
                var commitPieces = new List<LinePiece>();
                foreach (LinePiece p in line.Pieces) if (p.Rec.EndUT <= ce + FenceSnapSeconds) commitPieces.Add(p);
                Recording view = BuildJoinView(commitPieces);
                j.CommitViews.Add(new KeyValuePair<double, Recording>(ce, view));
                AddV2Cuts(j, view, from, ce);
                from = ce;
            }
            AddV2Cuts(j, j.JoinView, from, double.PositiveInfinity);
            j.FixedBoundaries.AddRange(j.V2Cuts);
        }

        private static void AddV2Cuts(Judgment j, Recording view, double from, double to)
        {
            if (view == null || view.TrackSections.Count < 2) return;
            var map = RecordingOptimizer.BuildPassMap(view);
            for (int s = 1; s < view.TrackSections.Count; s++)
            {
                double ut = view.TrackSections[s].startUT;
                if (ut < from - 1e-6 || ut >= to - 1e-6) continue;
                if (RecordingOptimizer.IsSplittableBoundaryV2(view, s, map, out _)
                    && RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(view, s))
                    j.V2Cuts.Add(ut);
            }
        }

        /// <summary>The version-2 join view of the whole line: every section of every piece
        /// (predicted ones included, as the optimizer sees them), overlaps clipped, stamped
        /// version 2 so no burn map is built.</summary>
        internal static Recording BuildJoinView(IList<LinePiece> pieces)
        {
            if (pieces == null || pieces.Count == 0) return null;
            Recording a = pieces[0].Rec, b = pieces[pieces.Count - 1].Rec;
            var joined = new Recording
            {
                RecordingId = a.RecordingId + "#v4join",
                SplitRuleVersion = RecordingOptimizer.SplitRuleVersionPassRules,
                SegmentRole = a.SegmentRole,
                EvaCrewName = a.EvaCrewName,
                IsDebris = a.IsDebris,
                LaunchSiteName = a.LaunchSiteName,
                StartSituation = a.StartSituation,
                StartBodyName = a.StartBodyName,
                TerminalStateValue = b.TerminalStateValue,
                TerminalOrbitInclination = b.TerminalOrbitInclination,
                TerminalOrbitEccentricity = b.TerminalOrbitEccentricity,
                TerminalOrbitSemiMajorAxis = b.TerminalOrbitSemiMajorAxis,
                TerminalOrbitLAN = b.TerminalOrbitLAN,
                TerminalOrbitArgumentOfPeriapsis = b.TerminalOrbitArgumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = b.TerminalOrbitMeanAnomalyAtEpoch,
                TerminalOrbitEpoch = b.TerminalOrbitEpoch,
                TerminalOrbitBody = b.TerminalOrbitBody,
            };
            double cursor = double.NegativeInfinity;
            foreach (LinePiece p in pieces)
            {
                Recording rec = p.Rec;
                if (rec?.TrackSections != null)
                {
                    foreach (TrackSection s0 in rec.TrackSections)
                    {
                        TrackSection s = s0;
                        if (double.IsNaN(s.startUT) || double.IsNaN(s.endUT)) continue;
                        if (s.endUT < cursor - 1e-6) continue;
                        if (s.startUT < cursor) s.startUT = cursor;
                        var list = joined.TrackSections;
                        while (list.Count > 0 && list[list.Count - 1].startUT >= s.startUT - 1e-6 && list[list.Count - 1].endUT > s.startUT)
                            list.RemoveAt(list.Count - 1);
                        if (list.Count > 0 && list[list.Count - 1].endUT > s.startUT)
                        {
                            TrackSection t = list[list.Count - 1];
                            t.endUT = s.startUT;
                            list[list.Count - 1] = t;
                        }
                        list.Add(s);
                        cursor = Math.Max(cursor, s.endUT);
                    }
                }
                if (rec?.Points != null) joined.Points.AddRange(rec.Points);
                if (rec?.OrbitSegments != null) joined.OrbitSegments.AddRange(rec.OrbitSegments);
            }
            return joined;
        }

        private static int JoinIndexAt(Recording join, double ut)
        {
            if (join == null) return -1;
            for (int s = 1; s < join.TrackSections.Count; s++)
                if (Math.Abs(join.TrackSections[s].startUT - ut) < 1e-6) return s;
            return -1;
        }

        // ------------------------------------------------------------------ decisions

        private sealed class DecideContext
        {
            internal string FromChildParent;   // P, when the line entered P from a child
            internal string FromChild;         // C1
            internal string SiblingTarget;     // C2, reached from sibling C1 through the parent
            internal string SiblingFrom;
            internal string ArrivedBody;       // entered by an SOI change, no arriving cut since
            internal bool Ascent;              // last floor exit (air / ground), no arriving cut since
            internal CutCandidate LastKept;
            internal int ManeuversSinceArrival;
        }

        private static void Decide(Judgment j)
        {
            var ctx = new DecideContext();
            var boundaries = new List<double>(j.FixedBoundaries);
            List<LineItem> items = j.Items;
            int mi = 0;
            for (int i = 0; i < items.Count; i++)
            {
                LineItem it = items[i];
                LineItem prev = i > 0 ? items[i - 1] : null;
                // The context updates from the line's past.
                if (it.IsSpace && prev != null && prev.IsSpace && !SameBodyStrict(prev.Body, it.Body)
                    && !string.IsNullOrEmpty(prev.Body) && !string.IsNullOrEmpty(it.Body))
                    OnSoiChange(ctx, prev.Body, it.Body);
                if (it.Type == LineItemType.Floor)
                {
                    if (SameBodyStrict(ctx.FromChildParent, it.Body)) { ctx.FromChildParent = null; ctx.FromChild = null; }
                    if (it.Regime == Regime.Surface && SameBodyStrict(ctx.SiblingTarget, it.Body)) { ctx.SiblingTarget = null; ctx.SiblingFrom = null; }
                }
                if (it.IsSpace && prev != null && prev.Type == LineItemType.Floor
                    && (prev.Regime == Regime.Air || prev.Regime == Regime.Surface || FloorRunHasAirOrGround(items, i - 1)))
                    ctx.Ascent = true;

                if (mi < j.Maneuvers.Count && j.Maneuvers[mi].FirstItem == i)
                {
                    LineManeuver m = j.Maneuvers[mi++];
                    CutCandidate c = Classify(j, m, ctx);
                    j.Verdicts.Add(c);
                    if (c.Rule != Rule.None && c.Status == Status.Unjudged)
                        Filter(j, c, ctx, boundaries);
                    if (c.Status == Status.Kept) Apply(ctx, c);
                    ctx.ManeuversSinceArrival++;
                    i = m.LastItem;
                }
            }
        }

        private static bool FloorRunHasAirOrGround(List<LineItem> items, int last)
        {
            for (int k = last; k >= 0 && items[k].Type == LineItemType.Floor; k--)
                if (items[k].Regime == Regime.Air || items[k].Regime == Regime.Surface) return true;
            return false;
        }

        private static void OnSoiChange(DecideContext ctx, string from, string to)
        {
            if (IsParentOf(to, from))
            {
                // Up: from child C1 into its parent.
                ctx.FromChildParent = to;
                ctx.FromChild = from;
                if (SameBodyStrict(ctx.SiblingTarget, from)) { ctx.SiblingTarget = null; ctx.SiblingFrom = null; }
            }
            else if (IsParentOf(from, to))
            {
                // Down: from the parent into child C2.
                if (SameBodyStrict(ctx.FromChildParent, from) && !SameBodyStrict(ctx.FromChild, to))
                {
                    ctx.SiblingTarget = to;
                    ctx.SiblingFrom = ctx.FromChild;
                }
                ctx.FromChildParent = null;
                ctx.FromChild = null;
            }
            ctx.ArrivedBody = to;
        }

        private static void Apply(DecideContext ctx, CutCandidate c)
        {
            ctx.LastKept = c;
            if (c.Arriving)
            {
                ctx.ArrivedBody = null;
                ctx.Ascent = false;
                ctx.ManeuversSinceArrival = -1; // the increment after this maneuver makes it 0
                if (SameBodyStrict(ctx.FromChildParent, c.M.Body)) { ctx.FromChildParent = null; ctx.FromChild = null; }
            }
        }

        private static CutCandidate Classify(Judgment j, LineManeuver m, DecideContext ctx)
        {
            var c = new CutCandidate { M = m, Status = Status.Unjudged };
            c.BeforeTier = m.Before?.Tier ?? Tier.None;
            c.AfterTier = m.After?.Tier ?? Tier.None;

            // A maneuver inside the organized rows was judged at its commit.
            if (!double.IsNaN(j.Line.OrganizedUntilUT) && m.Start < j.Line.OrganizedUntilUT)
            {
                ClassifyOrganized(j, m, c);
                return c;
            }

            CoastKind b = m.Before?.Kind ?? CoastKind.Unknown;
            CoastKind a = m.After?.Kind ?? CoastKind.Unknown;
            if (b == CoastKind.Unknown || a == CoastKind.Unknown)
            {
                c.Reason = "unknown-side";
                return c;
            }
            Body body = BodyOf(m.Body);
            bool airless = body.Known && body.AtmosphereDepth <= 0;
            bool escB = b == CoastKind.E || b == CoastKind.EF || b == CoastKind.EAny;
            Rule rule = RuleFor(b, a, escB, airless, m, ctx, out bool correctionTested, out bool isCorrection);

            if (rule == Rule.None)
            {
                c.Status = correctionTested && isCorrection ? Status.Correction : Status.KeepsKind;
                c.Reason = correctionTested && isCorrection ? "correction" : "keeps-kind";
                c.Rule = Rule.None;
                if (a == CoastKind.EAny && (b == CoastKind.O || b == CoastKind.R || b == CoastKind.F))
                {
                    c.Status = Status.Unjudged;
                    c.Reason = "unknown-periapsis-after";
                }
                return c;
            }
            c.Rule = rule;
            bool leaving = rule == Rule.L1 || rule == Rule.L2 || rule == Rule.L4;
            c.CutUT = leaving ? m.Start : m.End;
            c.Role = RoleOf(rule, airless, ctx);
            c.DecisionUT = Math.Max(Ev(m.Before), Ev(m.After));
            ResolveCutPlace(j, c);
            return c;
        }

        /// <summary>A maneuver inside the organized rows reads its row cut from the prior cuts:
        /// a leaving cut belongs to the maneuver it starts, an arriving cut to the one it ends,
        /// and each prior cut to one maneuver only (a burn a fence splits is two maneuvers that
        /// meet at the fence).</summary>
        private static void ClassifyOrganized(Judgment j, LineManeuver m, CutCandidate c)
        {
            c.Status = Status.Organized;
            foreach (PriorCut pc in j.Line.PriorCuts)
            {
                bool leaving = pc.Rule == Rule.L1 || pc.Rule == Rule.L2 || pc.Rule == Rule.L4;
                if (leaving ? pc.UT >= m.End - 1e-3 : pc.UT <= m.Start + 1e-3) continue;
                bool claimed = false;
                foreach (CutCandidate v in j.Verdicts)
                    if (v.Status == Status.Kept && v.Reason == "organized" && Math.Abs(v.CutUT - pc.UT) < 1e-6) claimed = true;
                if (claimed) continue;
                if (pc.UT >= m.Start - 1e-3 && pc.UT <= m.End + 1e-3)
                {
                    c.Rule = pc.Rule;
                    c.CutUT = pc.UT;
                    c.Status = Status.Kept;
                    c.Reason = "organized";
                }
            }
            if (c.Status != Status.Kept) c.Reason = "organized";
        }

        /// <summary>The candidate table of 3.4: the kinds before and after M name the rule.</summary>
        private static Rule RuleFor(CoastKind b, CoastKind a, bool escB, bool airless, LineManeuver m, DecideContext ctx,
            out bool correctionTested, out bool isCorrection)
        {
            correctionTested = false;
            isCorrection = false;
            if (b == CoastKind.O && (a == CoastKind.R || a == CoastKind.E)) return Rule.L1;
            if (b == CoastKind.R && (a == CoastKind.R || a == CoastKind.E))
            {
                correctionTested = true;
                isCorrection = IsCorrection(m, ctx);
                return isCorrection ? Rule.None : Rule.L1;
            }
            if ((b == CoastKind.O || b == CoastKind.R) && a == CoastKind.F) return Rule.L2;
            if (escB && a == CoastKind.F) return airless ? Rule.L4 : Rule.A3;
            if (b == CoastKind.F && (a == CoastKind.O || a == CoastKind.R))
                return a == CoastKind.R && ctx.Ascent ? Rule.A4 : Rule.A1;
            if (b == CoastKind.F && a == CoastKind.E && ctx.Ascent) return Rule.A4;
            if (escB && (a == CoastKind.O || a == CoastKind.R)) return Rule.A2;
            if ((b == CoastKind.O || b == CoastKind.R) && a == CoastKind.O
                && SameBodyStrict(ctx.ArrivedBody, m.Body) && LargeSmaChange(m))
                return Rule.A6;
            return Rule.None;
        }

        private static double Ev(OrbitFact o) => o == null || double.IsNaN(o.EvidenceUT) ? double.NegativeInfinity : o.EvidenceUT;

        private static string RoleOf(Rule rule, bool airless, DecideContext ctx)
        {
            bool leg = ctx.LastKept != null
                && (ctx.LastKept.Rule == Rule.L1 || ctx.LastKept.Rule == Rule.A4 || ctx.LastKept.Rule == Rule.L4);
            if (leg && (rule == Rule.L2 || rule == Rule.A1 || rule == Rule.A4))
                return RecordingOptimizer.SegmentRoles.Transfer;
            switch (rule)
            {
                case Rule.L1: return RecordingOptimizer.SegmentRoles.Transfer;
                case Rule.L2: return airless ? RecordingOptimizer.SegmentRoles.Descent : RecordingOptimizer.SegmentRoles.Deorbit;
                case Rule.L4: return RecordingOptimizer.SegmentRoles.Descent;
                case Rule.A1: return RecordingOptimizer.SegmentRoles.Orbit;
                case Rule.A2: return RecordingOptimizer.SegmentRoles.Orbit;
                case Rule.A3: return RecordingOptimizer.SegmentRoles.Aerobraking;
                case Rule.A4: return RecordingOptimizer.SegmentRoles.Transfer;
                case Rule.A6: return RecordingOptimizer.SegmentRoles.Orbit;
                default: return null;
            }
        }

        private static double SmaOf(OrbitFact o) => o == null ? double.NaN : o.SmaForCorrection;

        private static bool LargeSmaChange(LineManeuver m)
        {
            double a0 = SmaOf(m.Before), a1 = SmaOf(m.After);
            if (double.IsNaN(a0) || double.IsNaN(a1)) return false;
            return Math.Abs(a1 - a0) / Math.Max(1.0, Math.Abs(a0)) > CorrectionRelSma;
        }

        /// <summary>The correction test (3.4): the coast before already meets the body the
        /// coast after meets, did not go around, the semi-major axis moves by at most 25 %, and
        /// M is not the first maneuver since the last arriving cut or the line's start.</summary>
        private static bool IsCorrection(LineManeuver m, DecideContext ctx)
        {
            if (m.Before == null || m.After == null) return false;
            if (!m.Before.ReachKnown || !m.After.ReachKnown || m.Before.Reaches == null) return false;
            if (!SameBodyStrict(m.Before.Reaches, m.After.Reaches)) return false;
            if (m.CoastBefore != null && m.CoastBefore.Revolutions >= WentAroundRevolutions) return false;
            double a0 = SmaOf(m.Before), a1 = SmaOf(m.After);
            if (double.IsNaN(a0) || double.IsNaN(a1)) return false;
            if (Math.Abs(a1 - a0) / Math.Max(1.0, Math.Abs(a0)) > CorrectionRelSma) return false;
            return ctx.ManeuversSinceArrival >= 1;
        }

        /// <summary>The cut instant on a section boundary of the recording that holds it.</summary>
        private static void ResolveCutPlace(Judgment j, CutCandidate c)
        {
            LineManeuver m = c.M;
            bool leaving = c.Leaving;
            LineSec sec = leaving ? m.FirstSec : m.LastSec;
            if (sec == null) return;
            Recording rec = sec.Rec;
            double want = c.CutUT;
            // The boundary in the recording at or nearest the wanted instant.
            int bestIdx = -1;
            double bestUT = double.NaN, bestD = double.PositiveInfinity;
            for (int s = 0; s <= rec.TrackSections.Count; s++)
            {
                double ut = s < rec.TrackSections.Count ? rec.TrackSections[s].startUT : rec.TrackSections[s - 1].endUT;
                double d = Math.Abs(ut - want);
                if (d < bestD) { bestD = d; bestUT = ut; bestIdx = s; }
            }
            if (bestIdx < 0) return;
            // A cut never moves across a fence (3.2, build step 4): where the recording flies
            // through a fence with no section boundary there, the nearest boundary of a maneuver
            // that starts at the fence lies before it, in rows the fence's past owns. No other
            // boundary fits (a later one is inside or past the burn), so the maneuver keeps no cut.
            c.PlaceCrossesFence = (!double.IsNaN(m.FenceBefore) && bestUT < m.FenceBefore - CoincideSeconds)
                || (!double.IsNaN(m.FenceAfter) && bestUT > m.FenceAfter + CoincideSeconds);
            c.Snapped = bestD > 1e-3;
            c.CutUT = bestUT;
            c.CutRec = rec;
            c.CutSection = bestIdx;
            c.AtPieceEdge = bestIdx == 0 || bestIdx >= rec.TrackSections.Count;
        }

        private static void Filter(Judgment j, CutCandidate c, DecideContext ctx, List<double> boundaries)
        {
            LineManeuver m = c.M;
            string guard = Guard(j, c, ctx);
            if (guard != null)
            {
                c.Status = Status.Guard;
                c.Reason = guard;
                return;
            }
            if (c.PlaceCrossesFence)
            {
                c.Status = Status.Guard;
                c.Reason = "fence-place";
                return;
            }
            // Version-2 agreement on the line's join view. "Not a boundary" reads only the two
            // sections at the cut (seam flags, raw classes, bodies; the view is stamped version 2,
            // so no burn map), which a commit's own view holds alike before its end: the answer
            // needs no per-commit view (revision 5). The version-2 cut set does (BuildFixedBoundaries).
            Recording view = j.JoinView;
            int s = JoinIndexAt(view, c.CutUT);
            if (s > 0)
            {
                var map = RecordingOptimizer.BuildPassMap(view);
                RecordingOptimizer.IsSplittableBoundaryV2(view, s, map, out RecordingOptimizer.SplitBoundaryReason r);
                if (r != RecordingOptimizer.SplitBoundaryReason.NotABoundary)
                {
                    c.Status = Status.V2Refused;
                    c.Reason = "v2:" + r;
                    return;
                }
            }
            // Spacing. A cut on an interior row boundary (a piece start, the organized end) adds
            // no row, so that boundary does not space it. A commit end spaces it as the line's
            // end did at that commit (3.2, revision 5): the rows are the same either way.
            foreach (double b in boundaries)
            {
                if (Math.Abs(b - c.CutUT) < CoincideSeconds && b > j.Line.StartUT + CoincideSeconds
                    && b < j.Line.EndUT - CoincideSeconds && !IsCommitEnd(j, b))
                    continue;
                if (Math.Abs(b - c.CutUT) < MinRowSeconds)
                {
                    c.Status = Status.Spacing;
                    c.Reason = string.Format(CultureInfo.InvariantCulture, "short-row near {0:F1}", b);
                    return;
                }
            }
            // Halves.
            if (!HalvesHold(j, c))
            {
                c.Status = Status.Halves;
                c.Reason = "halves";
                return;
            }
            c.Status = Status.Kept;
            c.Reason = "cut";
            boundaries.Add(c.CutUT);
        }

        private const double CoincideSeconds = 1e-3;

        private static bool IsCommitEnd(Judgment j, double ut)
        {
            foreach (double ce in j.Line.CommitEnds) if (Math.Abs(ce - ut) < CoincideSeconds) return true;
            return false;
        }

        /// <summary>The 5 s halves of a cut (3.6); a cut at a piece's edge needs none.</summary>
        private static bool HalvesHold(Judgment j, CutCandidate c)
        {
            if (c.CutRec == null) return true;
            return c.AtPieceEdge || RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(c.CutRec, c.CutSection);
        }

        /// <summary>G1 to G3 (3.6) under the variant; null when no guard holds.</summary>
        private static string Guard(Judgment j, CutCandidate c, DecideContext ctx)
        {
            LineManeuver m = c.M;
            bool variantA = j.Options.Variant == Variant.A;

            // G1 / G1a: a departure (L1, A4) whose coast after leaves C for the parent P.
            if (c.Rule == Rule.L1 || c.Rule == Rule.A4)
            {
                // The coast after M runs to the next maneuver or fence (3.1), across SOI changes:
                // a flyby of one of C's own moons on the way out is still that coast.
                LineItem exitCoast = null;
                int k = m.LastItem + 1;
                while (k < j.Items.Count && j.Items[k].Type == LineItemType.Coast
                    && (SameBodyStrict(j.Items[k].Body, m.Body) || IsParentOf(m.Body, j.Items[k].Body)))
                    k++;
                if (k < j.Items.Count && j.Items[k].IsSpace && IsParentOf(j.Items[k].Body, m.Body))
                    exitCoast = j.Items[k];
                if (exitCoast != null)
                {
                    string parent = exitCoast.Body;
                    if (exitCoast.Type != LineItemType.Coast) return "G1-missing";
                    OrbitFact ev = exitCoast.StartFact;
                    if (ev == null || ev.Tier == Tier.Soi && !ev.HasConic) return "G1-missing";
                    string met = MeetsChild(ev, parent, m.Body, exitCoast.Start);
                    if (met != null) return "G1:" + met;
                    if (!ev.ReachKnown && !ev.HasConic) return "G1-missing";
                    if (variantA && ev.Periapsis == Periapsis.Clear) return "G1a";
                }
            }

            // G2 / G2a: a maneuver around the parent after arriving from a child.
            if (SameBodyStrict(ctx.FromChildParent, m.Body))
            {
                string c1 = ctx.FromChild;
                double fromBefore = m.CoastBefore != null ? m.CoastBefore.End : m.Start;
                string metB = MeetsChild(m.Before, m.Body, c1, fromBefore);
                string metA = MeetsChild(m.After, m.Body, c1, m.End);
                if (metB != null || metA != null) return "G2:" + (metB ?? metA);
                if (variantA && m.After != null && m.After.Kind != CoastKind.F)
                {
                    // A braking burn into an orbit the ship keeps ends the return, at every
                    // body (owner ruling 2026-12-04; the Profile's Capture burn, 4.8.3 ii):
                    // G2a does not hold any arriving candidate whose stay is real. The
                    // measurement switch off restores revision 3 (only A6).
                    bool releasable = c.Rule == Rule.A6 || (j.Options.ReleaseArrivalsWithARealStay && c.Arriving);
                    if (releasable && StayIsReal(j, m, out double realAt))
                    {
                        c.DecisionUT = Math.Max(c.DecisionUT, realAt);
                        c.StayReal = true;
                    }
                    else
                        return "G2a";
                }
            }

            // G3: an arrival at a body reached from a sibling.
            if ((c.Arriving || c.Rule == Rule.L4) && SameBodyStrict(ctx.SiblingTarget, m.Body))
                return "G3:" + ctx.SiblingFrom;
            return null;
        }

        /// <summary>
        /// The stay after an arrival maneuver is real (3.6 G2a, the Profile's 4.8.3 ii read up
        /// to the next fence): read the line forward from the end of <paramref name="m"/> over
        /// its body's coasts and the maneuvers that leave the path bound (reaching or in orbit).
        /// Real when the coasts add up to <see cref="WentAroundRevolutions"/> or more, when the
        /// stretch runs to the line's end (a dock ends a line), or when it ends at a maneuver
        /// that leaves the path falling or escaping (the orbit took one more burn to leave). Not
        /// real when it ends first at a fence, an SOI change, a floor entry or a maneuver with an
        /// unknown side. <paramref name="realAt"/> is the instant the stay became real.
        /// </summary>
        internal static bool StayIsReal(Judgment j, LineManeuver m, out double realAt)
        {
            realAt = double.NaN;
            double revs = 0;
            for (int k = m.LastItem + 1; k < j.Items.Count; k++)
            {
                LineItem it = j.Items[k];
                if (it.Type == LineItemType.Fence)
                {
                    // A commit end is a real end for everything before it: the stay reads as it
                    // did when the line ended there (3.2). Not where a split, an undock or a
                    // fork stands at the same instant: the commit read that fence (revision 5).
                    if (TryCommitLineEnd(FenceCluster(j.Items, k - 1, +1, out _), out double ce))
                    {
                        realAt = ce;
                        return true;
                    }
                    return false;
                }
                if (it.Type == LineItemType.Floor) return false;
                if (!SameBodyStrict(it.Body, m.Body)) return false;
                if (it.Type == LineItemType.Coast)
                {
                    double r = it.Revolutions;
                    if (double.IsNaN(r) || r <= 0) continue;
                    if (revs + r >= WentAroundRevolutions)
                    {
                        realAt = it.Start + (WentAroundRevolutions - revs) / r * (it.End - it.Start);
                        return true;
                    }
                    revs += r;
                    continue;
                }
                if (it.Type != LineItemType.Burn) return false;
                LineManeuver n = null;
                foreach (LineManeuver x in j.Maneuvers) if (x.FirstItem == k) { n = x; break; }
                if (n == null) return false;
                CoastKind a = n.After?.Kind ?? CoastKind.Unknown;
                if (a == CoastKind.F || a == CoastKind.E || a == CoastKind.EF || a == CoastKind.EAny)
                {
                    realAt = n.Start;
                    return true;
                }
                if (a != CoastKind.O && a != CoastKind.R) return false;
                k = n.LastItem;
            }
            realAt = j.Line.EndUT;
            return true;
        }

        /// <summary>The child of <paramref name="parent"/> other than <paramref name="other"/>
        /// that the coast meets (encounter test without <paramref name="other"/>), or null.</summary>
        private static string MeetsChild(OrbitFact o, string parent, string other, double fromUT)
        {
            if (o == null) return null;
            if (o.HasConic && SameBodyStrict(o.Conic.Body, parent))
            {
                double from = double.IsNaN(o.EvidenceUT) ? fromUT : Math.Min(fromUT, o.EvidenceUT);
                if (TryEncounter(o.Conic, from, other, out string met, out _)
                    && met != null && IsParentOf(parent, met))
                    return met;
                return null;
            }
            if (o.ReachKnown && o.Reaches != null && IsParentOf(parent, o.Reaches) && !SameBodyStrict(o.Reaches, other))
                return o.Reaches;
            return null;
        }

        // ------------------------------------------------------------------ logs

        internal static string RuleLabel(Rule r) => r == Rule.None ? "-" : r.ToString();

        internal static string TierLabel(Tier t)
        {
            switch (t)
            {
                case Tier.Stored: return "stored";
                case Tier.Terminal: return "terminal";
                case Tier.Measured: return "measured";
                case Tier.Held: return "held";
                case Tier.Structural: return "structural";
                case Tier.Snapshot: return "snapshot";
                case Tier.Soi: return "soi";
                default: return "none";
            }
        }

        internal static string Describe(Judgment j, CutCandidate c)
        {
            var ic = CultureInfo.InvariantCulture;
            LineManeuver m = c.M;
            string verdict = c.Status == Status.Kept ? "cut" : c.Reason ?? c.Status.ToString();
            string fence = !double.IsNaN(m.FenceAfter) ? m.FenceAfter.ToString("F1", ic)
                : !double.IsNaN(m.FenceBefore) ? m.FenceBefore.ToString("F1", ic) : "none";
            return string.Format(ic,
                "Maneuver cut: line={0} body={1} man=[{2:F1},{3:F1}] burns={4} {5} -> {6} ({7}) {8} at sec={9} ut={10:F1} decided-by={11}/{12} fence={13}",
                j.Line.Key, m.Body ?? "?", m.Start, m.End, m.Burns,
                KindLabel(m.Before?.Kind ?? CoastKind.Unknown), KindLabel(m.After?.Kind ?? CoastKind.Unknown),
                RuleLabel(c.Rule), verdict, c.CutSection, c.Rule == Rule.None ? m.Start : c.CutUT,
                TierLabel(c.BeforeTier), TierLabel(c.AfterTier), fence);
        }

        private static void LogJudgment(Judgment j)
        {
            int kept = 0, guard = 0, spacing = 0, correction = 0, v2 = 0, unjudged = 0;
            foreach (CutCandidate c in j.Verdicts)
            {
                if (c.Rule != Rule.None || c.Status == Status.Correction)
                    ParsekLog.Verbose("SplitRuleV4", Describe(j, c));
                switch (c.Status)
                {
                    case Status.Kept: kept++; break;
                    case Status.Guard: guard++; break;
                    case Status.Spacing: spacing++; break;
                    case Status.Correction: correction++; break;
                    case Status.V2Refused: v2++; break;
                    case Status.Unjudged: unjudged++; break;
                }
            }
            ParsekLog.Verbose("SplitRuleV4", string.Format(CultureInfo.InvariantCulture,
                "Judgment: rules=v4 line={0} variant={1} maneuvers={2} unjudged={3} kept={4} sibling={5} shortRow={6} correction={7} v2refused={8}",
                j.Line.Key, j.Options.Variant, j.Maneuvers.Count, unjudged, kept, guard, spacing, correction, v2));
        }

        // ------------------------------------------------------------------ lines

        /// <summary>
        /// The vessel lines of one tree (3.1, LINE): a chain continues by its next segment,
        /// a branch point that leaves the line open continues it in the same-pid child, a
        /// switch continuation continues it, a dock or board ends it, and a piece named as
        /// <c>OldRecordingId</c> by a supersede row is replaced by the row's New side. EVA
        /// kerbals and debris are not judged (version 1, version 2 only). Fences: every split
        /// of a type other than EVA with at least two non-debris vessels after it (the line's
        /// continuation counts), every undock, and every fork start.
        /// </summary>
        internal static List<LineInput> BuildLines(RecordingTree tree, IList<RecordingSupersedeRelation> supersedes)
        {
            var lines = new List<LineInput>();
            if (tree?.Recordings == null) return lines;
            var oldToNew = new Dictionary<string, string>(StringComparer.Ordinal);
            var forks = new HashSet<string>(StringComparer.Ordinal);
            if (supersedes != null)
                foreach (RecordingSupersedeRelation r in supersedes)
                {
                    if (r == null || string.IsNullOrEmpty(r.OldRecordingId) || string.IsNullOrEmpty(r.NewRecordingId)) continue;
                    oldToNew[r.OldRecordingId] = r.NewRecordingId;
                    forks.Add(r.NewRecordingId);
                }
            var bps = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
            foreach (BranchPoint bp in tree.BranchPoints) if (bp?.Id != null) bps[bp.Id] = bp;

            var nextKind = new Dictionary<string, int>(StringComparer.Ordinal); // 1 chain, 2 branch, 3 switch
            Dictionary<string, string> next = PathSuccessors(tree, bps, oldToNew, nextKind);
            // A row is reached when a predecessor lies on a line: a judged row does, an EVA kerbal
            // or a debris row only when it is reached itself (no line starts on one), and the Old
            // side of a supersede row never does (the walk passes over it to the fork). So a judged
            // row whose only predecessor is an EVA or debris row on no line (a debris piece past
            // its lifetime continued as a plain segment,
            // SwitchSegmentBuilder.InheritDebrisIdentityFromParent) starts its own line, one whose
            // debris predecessor a line walks through stays on that line only, and a fork whose
            // only predecessor is an Old side (a Re-Fly that superseded the line's head) starts
            // the line (revision 8).
            var reached = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in next)
                if (!oldToNew.ContainsKey(kv.Key) && CoveredId(tree, kv.Key)) reached.Add(kv.Value);
            // The fork of a supersede row is reached through its Old side.
            foreach (KeyValuePair<string, string> kv in oldToNew) reached.Add(kv.Value);
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (KeyValuePair<string, string> kv in next)
                    if (!oldToNew.ContainsKey(kv.Key) && !CoveredId(tree, kv.Key) && reached.Contains(kv.Key) && reached.Add(kv.Value)) grew = true;
            }

            var ordered = new List<Recording>(tree.Recordings.Values);
            ordered.Sort((x, y) =>
            {
                int k = x.StartUT.CompareTo(y.StartUT);
                return k != 0 ? k : string.CompareOrdinal(x.RecordingId, y.RecordingId);
            });
            var started = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording start in ordered)
            {
                if (reached.Contains(start.RecordingId) && !oldToNew.ContainsKey(start.RecordingId)) continue;
                if (start.EvaCrewName != null || start.IsDebris) continue;
                string id = Resolve(start.RecordingId, oldToNew);
                bool reachedByOther = false;
                foreach (KeyValuePair<string, string> kv in next)
                    if (string.Equals(kv.Value, id, StringComparison.Ordinal) && !oldToNew.ContainsKey(kv.Key)
                        && (CoveredId(tree, kv.Key) || reached.Contains(kv.Key)))
                        reachedByOther = true;
                // Two Old sides can resolve to one fork (a Re-Fly that superseded a whole chain):
                // the fork starts one line.
                if (reachedByOther || !tree.Recordings.ContainsKey(id) || !started.Add(id)) continue;
                var line = new LineInput { Key = tree.Id + "/" + id, TreeId = tree.Id };
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int enterKind = 0;
                while (id != null && seen.Add(id) && tree.Recordings.TryGetValue(id, out Recording rec))
                {
                    bool fork = forks.Contains(rec.RecordingId);
                    line.Pieces.Add(new LinePiece
                    {
                        Rec = rec, EntersByChain = enterKind == 1 && !fork, EntersBySwitch = enterKind == 3,
                        IsFork = fork, EndReadableAsLineEnd = PieceEndReadsAsLineEnd(tree, bps, rec),
                    });
                    if (!next.TryGetValue(id, out string n)) break;
                    enterKind = nextKind[id];
                    id = n;
                }
                AddFences(tree, bps, line, oldToNew);
                Recording last = line.Pieces[line.Pieces.Count - 1].Rec;
                line.TerminalReadable = LineEndIsNotABranchPoint(tree, bps, last);
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>
        /// The successor of each recording on its vessel's own path (3.1, LINE), for every row
        /// kind: the next chain piece, else the same vessel's child at a branch point other than
        /// a dock or a board, else a switch continuation, resolved through the supersede rows; and
        /// a switch continuation whose branch point sits on an earlier piece of a chain (fixture
        /// interbody-route-recorded: the head keeps it, its tip ends years before the
        /// continuation starts) continues the chain's tip when the tip has no successor of its
        /// own and the continuation starts at or after the tip's end. The lines and the commit
        /// marker read this one walk (revision 8), so a line's end and a marked end never differ.
        /// </summary>
        internal static Dictionary<string, string> PathSuccessors(RecordingTree tree, Dictionary<string, BranchPoint> bps,
            Dictionary<string, string> oldToNew, Dictionary<string, int> nextKind)
        {
            var next = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Recording rec in tree.Recordings.Values)
            {
                string n = Successor(tree, bps, rec, out int kind);
                if (n != null) { next[rec.RecordingId] = Resolve(n, oldToNew); nextKind[rec.RecordingId] = kind; }
            }
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (string.IsNullOrEmpty(rec.ChainId) || rec.ChildBranchPointId == null) continue;
                if (!bps.TryGetValue(rec.ChildBranchPointId, out BranchPoint sw) || sw.Type != BranchPointType.VesselSwitchContinuation)
                    continue;
                if (!next.TryGetValue(rec.RecordingId, out _) || nextKind[rec.RecordingId] != 1) continue;
                Recording tip = rec;
                foreach (Recording o in tree.Recordings.Values)
                    if (string.Equals(o.ChainId, rec.ChainId, StringComparison.Ordinal) && o.ChainBranch == rec.ChainBranch
                        && o.ChainIndex > tip.ChainIndex)
                        tip = o;
                if (tip == rec || next.ContainsKey(tip.RecordingId) || sw.ChildRecordingIds == null || sw.ChildRecordingIds.Count != 1) continue;
                if (!tree.Recordings.TryGetValue(sw.ChildRecordingIds[0], out Recording child) || child.StartUT < tip.EndUT - 1.0) continue;
                next[tip.RecordingId] = Resolve(child.RecordingId, oldToNew);
                nextKind[tip.RecordingId] = 3;
            }
            return next;
        }

        private static bool CoveredId(RecordingTree tree, string id)
            => id != null && tree.Recordings.TryGetValue(id, out Recording r) && JudgmentCovers(r);

        // 5.1: the terminal orbit is read only where the line ends, not at a branch point. A
        // recording whose child branch point released only other vessels (no child carries its
        // pid) and lies before the recording's end flew on past it, so its end is not that point.
        internal static bool LineEndIsNotABranchPoint(RecordingTree tree, Dictionary<string, BranchPoint> bps, Recording last)
        {
            if (last.ChildBranchPointId == null) return true;
            if (!bps.TryGetValue(last.ChildBranchPointId, out BranchPoint bp)) return false;
            if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board) return false;
            if (bp.ParentContinues) return true;
            if (bp.ChildRecordingIds != null)
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                    if (bp.ChildRecordingIds[c] != null && tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out Recording ch)
                        && ch != null && ch.VesselPersistentId == last.VesselPersistentId && last.VesselPersistentId != 0)
                        return false;
            return bp.UT < last.EndUT - 1.0;
        }

        // 3.2: a piece that a switch continuation continues ended as a committed line ended
        // there (the switch builder leaves its terminal state and orbit as they were), so its
        // end is read as a line end at a committed-end fence. Any other branch point reads as
        // LineEndIsNotABranchPoint reads it.
        internal static bool PieceEndReadsAsLineEnd(RecordingTree tree, Dictionary<string, BranchPoint> bps, Recording rec)
        {
            if (rec.ChildBranchPointId != null && bps.TryGetValue(rec.ChildBranchPointId, out BranchPoint bp)
                && bp.Type == BranchPointType.VesselSwitchContinuation)
                return true;
            return LineEndIsNotABranchPoint(tree, bps, rec);
        }

        /// <summary>The recording that continues <paramref name="rec"/>'s vessel on its line:
        /// the next chain piece, else the same vessel's child at a branch point other than a dock
        /// or a board, else a switch continuation. Kind 1 chain, 2 branch, 3 switch.</summary>
        private static string Successor(RecordingTree tree, Dictionary<string, BranchPoint> bps, Recording rec, out int kind)
        {
            kind = 0;
            if (!string.IsNullOrEmpty(rec.ChainId))
                foreach (Recording o in tree.Recordings.Values)
                    if (o != rec && string.Equals(o.ChainId, rec.ChainId, StringComparison.Ordinal)
                        && o.ChainBranch == rec.ChainBranch && o.ChainIndex == rec.ChainIndex + 1)
                    { kind = 1; return o.RecordingId; }
            if (rec.ChildBranchPointId == null || !bps.TryGetValue(rec.ChildBranchPointId, out BranchPoint cbp)
                || cbp.Type == BranchPointType.Dock || cbp.Type == BranchPointType.Board)
                return null;
            foreach (string cid in cbp.ChildRecordingIds)
            {
                if (!tree.Recordings.TryGetValue(cid, out Recording child)) continue;
                if (cbp.Type == BranchPointType.VesselSwitchContinuation
                    || (child.VesselPersistentId != 0 && child.VesselPersistentId == rec.VesselPersistentId
                        && child.EvaCrewName == null))
                {
                    kind = cbp.Type == BranchPointType.VesselSwitchContinuation ? 3 : 2;
                    return cid;
                }
            }
            return null;
        }

        private static string Resolve(string id, Dictionary<string, string> oldToNew)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (id != null && oldToNew.TryGetValue(id, out string n) && seen.Add(id)) id = n;
            return id;
        }

        /// <summary>A fork's start may lie this far after a separation it starts at and still
        /// count as starting there (the window of the snapshot epoch, 3.1 tier 5).</summary>
        internal const double ForkAtSeparationSeconds = SnapshotEpochWindowSeconds;

        private const double ForkStartEpsilonSeconds = 1e-3;

        /// <summary>
        /// The fences of one line (3.1, FENCE). A branch point whose parent is a fork's Old
        /// side and that lies at or before the fork's start belongs to the past the fork
        /// shares with the Old side (the splitter re-parents a branch point at the Re-Fly
        /// instant to TIP, <c>SplitParentLinks.BelongsToTail</c>), so it is a fence of the
        /// line as on the whole line. A child that a supersede row replaced by a piece of the
        /// line is the line's continuation, and its own snapshot (the vessel as it separated)
        /// is the one read. A fork fence starts at the latest split fence within
        /// <see cref="ForkAtSeparationSeconds"/> before it and carries that separation's
        /// snapshots.
        /// </summary>
        private static void AddFences(RecordingTree tree, Dictionary<string, BranchPoint> bps, LineInput line,
            Dictionary<string, string> oldToNew)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LinePiece p in line.Pieces) ids.Add(p.Rec.RecordingId);
            // Old sides of the line's forks, with the fork's start.
            var oldSideForkStart = new Dictionary<string, double>(StringComparer.Ordinal);
            var forkFences = new List<Fence>();
            for (int pi = 0; pi < line.Pieces.Count; pi++)
            {
                LinePiece piece = line.Pieces[pi];
                if (!piece.IsFork || pi == 0) continue;
                foreach (KeyValuePair<string, string> kv in oldToNew)
                    if (string.Equals(Resolve(kv.Key, oldToNew), piece.Rec.RecordingId, StringComparison.Ordinal)
                        && !ids.Contains(kv.Key))
                        oldSideForkStart[kv.Key] = piece.Rec.StartUT;
                var ff = new Fence { UT = piece.Rec.StartUT, Kind = FenceKind.Fork, RecordedFromUT = piece.Rec.StartUT };
                forkFences.Add(ff);
                line.Fences.Add(ff);
            }
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (bp == null) continue;
                bool parentOnLine = false;
                foreach (string pid in bp.ParentRecordingIds)
                {
                    if (ids.Contains(pid)) parentOnLine = true;
                    else if (pid != null && oldSideForkStart.TryGetValue(pid, out double forkStart)
                        && bp.UT <= forkStart + ForkStartEpsilonSeconds)
                        parentOnLine = true;
                }
                if (!parentOnLine) continue;
                if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board
                    || bp.Type == BranchPointType.EVA || bp.Type == BranchPointType.Launch
                    || bp.Type == BranchPointType.Terminal || bp.Type == BranchPointType.VesselSwitchContinuation
                    || bp.Type == BranchPointType.GroundPartPlaced || bp.Type == BranchPointType.InventoryTransfer)
                    continue;
                // The ship's recording goes on uncut past an undock that lets go only a half with no command part.
                if (tree.LetsGoOnlyAnUndockedHalf(bp)) continue;
                string continuation = null;
                int nonDebrisOthers = 0;
                var released = new List<Recording>();
                foreach (string cid in bp.ChildRecordingIds)
                {
                    if (!tree.Recordings.TryGetValue(cid, out Recording child)) continue;
                    if (ids.Contains(cid) || ids.Contains(Resolve(cid, oldToNew))) { continuation = cid; continue; }
                    if (child.IsDebris || child.EvaCrewName != null) continue;
                    nonDebrisOthers++;
                    released.Add(child);
                }
                bool undock = string.Equals(bp.SplitCause, "UNDOCK", StringComparison.Ordinal);
                // The line's own continuation counts as one vessel after the split.
                bool split = nonDebrisOthers + 1 >= 2;
                if (!undock && !split) continue;
                double recordedFrom = double.NaN;
                foreach (string pid in bp.ParentRecordingIds)
                    if (pid != null && tree.Recordings.TryGetValue(pid, out Recording parent)
                        && (double.IsNaN(recordedFrom) || parent.StartUT < recordedFrom))
                        recordedFrom = parent.StartUT;
                var f = new Fence
                {
                    UT = bp.UT, Kind = undock ? FenceKind.Undock : FenceKind.Split, BranchPointId = bp.Id,
                    RecordingContinues = continuation == null, RecordedFromUT = recordedFrom,
                };
                if (continuation != null && tree.Recordings.TryGetValue(continuation, out Recording cr) && cr.GhostVisualSnapshot != null)
                    f.Snapshots.Add(cr.GhostVisualSnapshot);
                else
                    foreach (Recording r in released) if (r.GhostVisualSnapshot != null) f.Snapshots.Add(r.GhostVisualSnapshot);
                // An undock that also releases a non-debris vessel is read as a split for tier 5.
                if (undock && split) f.Kind = FenceKind.Split;
                line.Fences.Add(f);
            }
            // A fork fence carries the snapshots of the separation it starts at.
            foreach (Fence ff in forkFences)
            {
                Fence sep = null;
                foreach (Fence f in line.Fences)
                    if (f.Kind == FenceKind.Split && f.UT <= ff.UT + ForkStartEpsilonSeconds
                        && f.UT >= ff.UT - ForkAtSeparationSeconds && (sep == null || f.UT >= sep.UT))
                        sep = f;
                if (sep == null) continue;
                ff.Snapshots.AddRange(sep.Snapshots);
                ff.SnapshotUT = sep.UT;
            }
            SortFences(line.Fences);
        }

        /// <summary>
        /// The teleport fences of a line (3.1 revision 7): one per
        /// <see cref="SegmentEventType.CrossBodyTeleport"/> marker on any of its pieces (a
        /// marker two pieces both carry is one fence). A recording with no marker, every
        /// recording made before the marker existed among them, gets none, so its judgment
        /// is unchanged.
        /// </summary>
        internal static List<Fence> TeleportFences(LineInput line, bool log = true)
        {
            var fences = new List<Fence>();
            if (line == null) return fences;
            foreach (LinePiece p in line.Pieces)
            {
                List<SegmentEvent> events = p.Rec?.SegmentEvents;
                if (events == null) continue;
                foreach (SegmentEvent e in events)
                {
                    if (e.type != SegmentEventType.CrossBodyTeleport || double.IsNaN(e.ut)) continue;
                    bool dup = false;
                    foreach (Fence f in fences)
                        if (Math.Abs(f.UT - e.ut) <= FenceSnapSeconds) { dup = true; break; }
                    if (dup) continue;
                    fences.Add(new Fence
                    {
                        UT = e.ut, Kind = FenceKind.Teleport, RecordingContinues = true,
                        RecordedFromUT = p.Rec.StartUT,
                    });
                    if (log)
                        ParsekLog.Verbose("SplitRuleV4", string.Format(CultureInfo.InvariantCulture,
                            "Teleport fence: line={0} rec={1} ut={2:F2} ({3}): the body change is a teleport, not an SOI change",
                            line.Key ?? "(none)", p.Rec.RecordingId ?? "(none)", e.ut, e.details ?? "no details"));
                }
            }
            return fences;
        }

        /// <summary>Fences in UT order; at one instant a separation comes before the fork that
        /// starts there, so the maneuver before both reads the separation.</summary>
        internal static void SortFences(List<Fence> fences) => SortFences(fences, false);

        /// <summary>As <see cref="SortFences(List{Fence})"/>; <paramref name="reverseSameInstant"/>
        /// reverses the kind order within one instant. Tier resolution reads a same-instant
        /// cluster as one set, so its result must not move with this switch (3.1).</summary>
        internal static void SortFences(List<Fence> fences, bool reverseSameInstant)
        {
            var keyed = new List<KeyValuePair<int, Fence>>();
            for (int i = 0; i < fences.Count; i++) keyed.Add(new KeyValuePair<int, Fence>(i, fences[i]));
            keyed.Sort((a, b) =>
            {
                int k = a.Value.UT.CompareTo(b.Value.UT);
                if (k == 0) k = ((int)a.Value.Kind).CompareTo((int)b.Value.Kind) * (reverseSameInstant ? -1 : 1);
                return k != 0 ? k : a.Key.CompareTo(b.Key);
            });
            fences.Clear();
            foreach (KeyValuePair<int, Fence> kv in keyed) fences.Add(kv.Value);
        }
    }
}
