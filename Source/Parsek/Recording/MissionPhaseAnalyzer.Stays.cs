using System;
using System.Collections.Generic;

namespace Parsek
{
    // Stratum (a), the second half (design section 4.8.3): the phases are STAYS (an orbit, the
    // surface, docked) joined by LEGS. A VISIT is the line's time around one body between two
    // SOI changes. Rule (ii) reads a visit entered by an SOI exit into a bound clear orbit
    // forward from the exit and says whether a stay starts in it and where; rule (i) walks
    // back from an encounter over the maneuvers of a stay to the one that left it; rule (iv)
    // lets the ground beat a periapsis. The names (ii) decides go above table 4.4 (4.8.4).
    internal static partial class MissionPhaseAnalyzer
    {
        /// <summary>A coast WENT AROUND when it alone counts this many revolutions.</summary>
        internal const double WentAroundRevolutions = 0.75;

        /// <summary>A burn that moves the semi-major axis by more than this before a dock flew the
        /// ship to its partner's orbit. Under it is a correction or the last approach of two ships
        /// already on one path: round the Sun 5 % is about 200 m/s.</summary>
        internal const double DockApproachRelSma = 0.05;

        /// <summary>A coast reaches the parent's SOI when its apoapsis radius is at least this
        /// fraction of the SOI radius (or it is escaping).</summary>
        internal const double ExitReachSoiFraction = 0.9;

        internal const string RuleCorrectionInLeg = "correction-in-leg";
        internal const string RuleCorrectionBeforeStay = "correction-before-stay";
        internal const string RuleArrivalCapture = "arrival-capture";
        internal const string RuleSoiIntoOrbit = "soi-into-orbit";

        /// <summary>One visit: items <see cref="First"/> to <see cref="Last"/> around one body.</summary>
        private sealed class Visit
        {
            public int First;
            public int Last;
            public string Body;
            // Entered by an SOI exit from one of this body's children.
            public bool EnteredByExit;
            // Rule (ii) read this visit (entered by an exit into a bound clear orbit).
            public bool ReadByArrival;
            // (ii): no stretch of the visit was real; the leg runs across it.
            public bool NoStay;
            // (ii): where the stay starts, and the arrival maneuver that started it (null when
            // it starts at the SOI exit itself).
            public double StayStartUT = double.NaN;
            public Maneuver Arrival;
            public bool StayAtEntry;
        }

        private enum StretchEnd { SoiChange = 0, LineEnd, Floor, Maneuver, Dock }

        private struct StretchRead
        {
            public bool Real;
            public Maneuver Candidate;
            public double CandidateUT;
            public Maneuver EndManeuver;
            public StretchEnd End;
            // Laps flown from the stretch's start to a candidate found in it.
            public double RevsBeforeCandidate;
        }

        // ------------------------------------------------------------------ visits

        private static void BuildVisits(Ctx ctx)
        {
            ctx.Visits.Clear();
            Visit open = null;
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                Item it = ctx.Items[i];
                if (open == null || IsSoiChangeAt(ctx, i))
                {
                    open = new Visit { First = i, Body = it.Body };
                    if (i > 0 && !IsTeleportAt(ctx, i))
                        open.EnteredByExit = string.Equals(ctx.Facts(ctx.Items[i - 1].Body).ParentName, it.Body,
                            StringComparison.Ordinal);
                    ctx.Visits.Add(open);
                }
                open.Last = i;
                if (string.IsNullOrEmpty(open.Body)) open.Body = it.Body;
                it.Visit = open;
            }
        }

        // Item i starts on another body than item i - 1, both in space: an SOI change.
        private static bool IsSoiChangeAt(Ctx ctx, int i)
        {
            if (i <= 0) return false;
            Item a = ctx.Items[i - 1], b = ctx.Items[i];
            return IsSpaceItem(a) && IsSpaceItem(b) && !string.IsNullOrEmpty(a.Body) && !string.IsNullOrEmpty(b.Body)
                   && !SameBodyStrict(a.Body, b.Body);
        }

        internal const string RuleTeleport = "teleport";

        // How far a CrossBodyTeleport marker may sit outside the gap between the two items.
        private const double TeleportSnapSeconds = 0.05;

        // Item i starts on another body than item i - 1 and a CrossBodyTeleport marker sits at
        // that change: the vessel was moved there (another mod's SetShipOrbit), it never flew an
        // SOI change. Split rule 4 reads the same marker as a fence (SplitRuleV4.TeleportFences).
        // The Profile reads the change as no SOI event, no transfer and no encounter: the line
        // starts over on the new body as a space start would (todo
        // CHEAT-TELEPORT-CROSSBODY-PROFILE-SOI-EVENT).
        private static bool IsTeleportAt(Ctx ctx, int i)
        {
            if (i <= 0 || i >= ctx.Items.Count) return false;
            Item a = ctx.Items[i - 1], b = ctx.Items[i];
            if (SameBodyStrict(a.Body, b.Body)) return false;
            List<double> uts = TeleportUTs(ctx);
            if (uts.Count == 0) return false;
            double lo = Math.Min(a.End, b.Start) - TeleportSnapSeconds;
            double hi = Math.Max(a.End, b.Start) + TeleportSnapSeconds;
            foreach (double ut in uts)
                if (ut >= lo && ut <= hi) return true;
            return false;
        }

        private static List<double> TeleportUTs(Ctx ctx)
        {
            if (ctx.TeleportUTs != null) return ctx.TeleportUTs;
            var uts = new List<double>();
            foreach (Recording r in ctx.Line.Pieces)
            {
                if (r?.SegmentEvents == null) continue;
                foreach (SegmentEvent e in r.SegmentEvents)
                    if (e.type == SegmentEventType.CrossBodyTeleport && !double.IsNaN(e.ut)) uts.Add(e.ut);
            }
            ctx.TeleportUTs = uts;
            return uts;
        }

        // ------------------------------------------------------------------ coast facts

        /// <summary>A bound clear coast's flown time over its own period (stored elements, or
        /// the circular period at a held altitude); zero for any other coast, a coast inside a
        /// maneuver, or one the ground claimed (iv). A measured coast counts the fewest
        /// revolutions its margin allows (the period of the semi-major axis moved 1 % up), and
        /// zero when bound or clear is inside the margin. Every tier counts flown time only:
        /// the predicted span of a coast that merges flown and predicted time is not a
        /// revolution the ship made.</summary>
        private static double Revolutions(Ctx ctx, Item c)
        {
            if (c.Type != ItemType.Coast || c.InsideManeuver || c.ForcedFalling) return 0;
            var f = ctx.Facts(c.Body);
            if (!f.Known || !(f.GravParameter > 0)) return 0;
            double flownEnd = double.IsNaN(ctx.Plan.PredictedFromUT) ? c.End : Math.Min(c.End, ctx.Plan.PredictedFromUT);
            double flown = Math.Max(0, flownEnd - c.Start);
            double a;
            if (c.HasElements)
            {
                ProfileOrbit o = FromSegment(c.FirstElements, f, ProfileEvidenceTier.Stored);
                if (o.Energy != ProfileOrbitEnergy.Bound || o.Periapsis != ProfilePeriapsis.Clear) return 0;
                a = c.FirstElements.semiMajorAxis;
            }
            else if (c.HasMeasuredFirst)
                return MeasuredRevolutions(c.MeasuredFirst, f, c.Body, flown);
            else if (!double.IsNaN(c.HeldAltitude))
                a = f.Radius + c.HeldAltitude;
            else
                return 0;
            if (!(a > 0)) return 0;
            double period = 2 * Math.PI * Math.Sqrt(a * a * a / f.GravParameter);
            return period > 0 ? flown / period : 0;
        }

        /// <summary>The revolutions a measured orbit counts over <paramref name="flownSeconds"/>:
        /// the fewest its margin allows (the period of the semi-major axis moved 1 % up), and zero
        /// when bound or clear is inside the margin.</summary>
        internal static double MeasuredRevolutions(MeasuredOrbit.Elements m, RecordingOptimizer.BodyFacts f,
            string body, double flownSeconds)
        {
            ProfileOrbit o = FromMeasured(m, f, body);
            if (o.Energy != ProfileOrbitEnergy.Bound || o.Periapsis != ProfilePeriapsis.Clear) return 0;
            if (!MeasuredOrbit.TryPeriodBounds(m.SemiMajorAxis, f.GravParameter, out _, out double longest))
                return 0;
            return longest > 0 ? Math.Max(0, flownSeconds) / longest : 0;
        }

        private static bool WentAround(Ctx ctx, Item c) => Revolutions(ctx, c) >= WentAroundRevolutions;

        /// <summary>
        /// The coast's orbit already gets to <paramref name="target"/> (4.8.3, a copy of the
        /// optimizer's band test): for a child of the coast's body, its apoapsis radius is at
        /// least the child's periapsis radius minus its SOI radius and its periapsis radius at
        /// most the child's apoapsis radius plus its SOI radius; for the parent, it escapes or
        /// its apoapsis radius reaches <see cref="ExitReachSoiFraction"/> of the SOI radius.
        /// </summary>
        private static bool Reaches(Ctx ctx, Item c, string target)
        {
            if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(c.Body)) return false;
            var f = ctx.Facts(c.Body);
            if (!f.Known) return false;
            double ap, pe;
            if (!c.HasElements && c.HasMeasuredLast)
                return ReachesMeasured(f, c.Body, c.MeasuredLast, target, ctx.Facts(target));
            if (c.HasElements)
            {
                double a = c.LastElements.semiMajorAxis, e = c.LastElements.eccentricity;
                if (double.IsNaN(a) || double.IsNaN(e)) return false;
                ap = e < 1 && a > 0 ? a * (1 + e) : double.PositiveInfinity;
                pe = a * (1 - e);
            }
            else if (!double.IsNaN(c.HeldAltitude))
                ap = pe = f.Radius + c.HeldAltitude;
            else
                return false;
            if (string.Equals(f.ParentName, target, StringComparison.Ordinal))
                return double.IsInfinity(ap) || (f.SoiRadius > 0 && ap >= ExitReachSoiFraction * f.SoiRadius);
            var t = ctx.Facts(target);
            if (!t.Known || !string.Equals(t.ParentName, c.Body, StringComparison.Ordinal)
                || double.IsNaN(t.OrbitSma) || double.IsNaN(t.SoiRadius))
                return false;
            double ecc = double.IsNaN(t.OrbitEcc) ? 0 : t.OrbitEcc;
            return ap >= t.OrbitSma * (1 - ecc) - t.SoiRadius && pe <= t.OrbitSma * (1 + ecc) + t.SoiRadius;
        }

        /// <summary>The band test of Reaches on a measured orbit around <paramref name="body"/>
        /// (<paramref name="t"/> the target's facts): each radius comparison holds only with the
        /// radius margin; inside it the coast reads as an unknown orbit does (no reach).</summary>
        internal static bool ReachesMeasured(RecordingOptimizer.BodyFacts f, string body,
            MeasuredOrbit.Elements m, string target, RecordingOptimizer.BodyFacts t)
        {
            const MeasuredOrbit.MarginReading Above = MeasuredOrbit.MarginReading.Above;
            const MeasuredOrbit.MarginReading Below = MeasuredOrbit.MarginReading.Below;
            if (string.Equals(f.ParentName, target, StringComparison.Ordinal))
            {
                if (double.IsPositiveInfinity(m.ApoapsisRadius)) return true;
                return f.SoiRadius > 0 && MeasuredOrbit.CompareRadius(m.ApoapsisRadius, ExitReachSoiFraction * f.SoiRadius) == Above;
            }
            if (!t.Known || !string.Equals(t.ParentName, body, StringComparison.Ordinal)
                || double.IsNaN(t.OrbitSma) || double.IsNaN(t.SoiRadius))
                return false;
            double ecc = double.IsNaN(t.OrbitEcc) ? 0 : t.OrbitEcc;
            return MeasuredOrbit.CompareRadius(m.ApoapsisRadius, t.OrbitSma * (1 - ecc) - t.SoiRadius) == Above
                   && MeasuredOrbit.CompareRadius(m.PeriapsisRadius, t.OrbitSma * (1 + ecc) + t.SoiRadius) == Below;
        }

        // ------------------------------------------------------------------ (iv)

        // (iv) The ground beats a periapsis: a coast that did not go around and ends at a floor
        // run that ends on the ground (a touchdown, or the line destroyed inside it) is falling,
        // whatever its elements say. A pass that exits again is not touched.
        private static void ApplyGroundBeatsPeriapsis(Ctx ctx)
        {
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                Item c = ctx.Items[i];
                if (c.Type != ItemType.Coast || c.InsideManeuver) continue;
                if (!FloorRunEndsOnGround(ctx, i) || WentAround(ctx, c)) continue;
                c.ForcedFalling = true;
            }
        }

        // The floor run right after item i reaches the surface, or the line ends inside it, with
        // no space item between. A line that stops on the fall counts whatever its terminal
        // state says, as (iii)'s ground test counts it (GroundEnds): the recording never saw
        // the ship climb out again.
        private static bool FloorRunEndsOnGround(Ctx ctx, int i)
        {
            if (i + 1 >= ctx.Items.Count || ctx.Items[i + 1].Type != ItemType.Floor) return false;
            for (int k = i + 1; k < ctx.Items.Count; k++)
            {
                Item it = ctx.Items[k];
                if (it.Type != ItemType.Floor) return false;
                if (it.Regime == ProfileRegime.Surface) return true;
            }
            return true;
        }

        // ------------------------------------------------------------------ (ii)

        // (ii) Arrival by SOI exit into a bound clear orbit. Each stretch of the visit is read
        // forward from its start; the first real one says where the stay starts. A visit with
        // no real stretch has no stay: the leg runs across it.
        private static void ReadArrivalStays(Ctx ctx)
        {
            foreach (Visit v in ctx.Visits)
            {
                if (!v.EnteredByExit) continue;
                Item first = ctx.Items[v.First];
                if (first.Type != ItemType.Coast || first.StartOrbit.Kind != ProfileOrbitKind.InOrbit) continue;
                v.ReadByArrival = true;
                ReadVisitStretches(ctx, v);
                ForceArrivalNames(ctx, v);
            }
        }

        private static void ReadVisitStretches(Ctx ctx, Visit v)
        {
            int start = v.First;
            double startUT = ctx.Items[v.First].Start;
            Maneuver startManeuver = null;
            while (true)
            {
                StretchRead r = ReadStretch(ctx, v, start, startUT, startManeuver);
                if (r.Real)
                {
                    v.StayStartUT = r.CandidateUT;
                    v.Arrival = r.Candidate;
                    v.StayAtEntry = r.Candidate == null;
                    return;
                }
                // Read again from a later maneuver that makes the path bound and clear again.
                Maneuver back = r.EndManeuver != null ? NextManeuverBackToOrbit(ctx, v, r.EndManeuver) : null;
                if (back == null)
                {
                    v.NoStay = true;
                    return;
                }
                start = back.Last + 1;
                startUT = ctx.Items[back.Last].BurnEnd;
                startManeuver = back;
            }
        }

        // One stretch, from item `start` to the first of: an SOI change, a floor entry, a
        // maneuver that leaves the path falling or escaping, a dock, the line's end. The
        // candidate is the first maneuver in it that changes the semi-major axis by more than
        // BurnCorrectionRelSma, else the stretch's own start (startManeuver on a re-read). A dock
        // is a stay the ship flew to, except one made on the way (DockedOnTheWay): the stretch is
        // read on past that dock.
        private static StretchRead ReadStretch(Ctx ctx, Visit v, int start, double startUT, Maneuver startManeuver,
            double docksAfterUT = double.NegativeInfinity)
        {
            var r = new StretchRead();
            double dock = FirstDockIn(ctx, Math.Max(startUT, docksAfterUT), ctx.Items[v.Last].End);
            Maneuver cand = null;
            double revsFromCand = 0, revsFromStart = 0;
            StretchEnd end = StretchEnd.SoiChange;
            bool stopped = false;
            for (int i = start; i <= v.Last && !stopped; i++)
            {
                Item it = ctx.Items[i];
                if (!double.IsNaN(dock) && it.Start >= dock - 1e-6) { end = StretchEnd.Dock; stopped = true; continue; }
                if (it.Type == ItemType.Floor) { end = StretchEnd.Floor; stopped = true; continue; }
                if (it.Type == ItemType.Coast)
                {
                    double revs = Revolutions(ctx, it);
                    revsFromStart += revs;
                    revsFromCand += revs;
                    continue;
                }
                Maneuver m = it.Maneuver;
                if (LeavesFallingOrEscaping(m.After)) { end = StretchEnd.Maneuver; r.EndManeuver = m; stopped = true; continue; }
                if (cand == null && ChangesSemiMajorAxis(m))
                {
                    cand = m;
                    revsFromCand = 0;
                    r.RevsBeforeCandidate = revsFromStart;
                }
                i = m.Last;
            }
            if (!stopped)
                end = !double.IsNaN(dock) ? StretchEnd.Dock
                    : v.Last == ctx.Items.Count - 1 ? StretchEnd.LineEnd : StretchEnd.SoiChange;
            Maneuver arrival = cand ?? startManeuver;
            double revsCounted = cand != null ? revsFromCand : revsFromStart;
            if (end == StretchEnd.Dock && arrival == null && revsCounted < WentAroundRevolutions)
            {
                StretchRead on = ReadStretch(ctx, v, start, startUT, null, dock);
                if (DockedOnTheWay(ctx, v, start, dock, on)) return on;
            }
            r.End = end;
            r.Candidate = arrival;
            r.CandidateUT = arrival != null ? ctx.Items[arrival.Last].BurnEnd : startUT;
            r.Real = revsCounted >= WentAroundRevolutions || end == StretchEnd.Dock || end == StretchEnd.LineEnd
                     || (arrival != null && end == StretchEnd.Maneuver);
            return r;
        }

        // Two ships on one path that docked before either arrived, or a ship that flew to its
        // partner? `on` is the stretch read without the dock. Laps flown before the arrival it
        // finds (docked ones count) are a stay. So is a dock the ship changed its orbit for by
        // more than DockApproachRelSma, more than a correction or the last approach needs. And
        // the path to another body must be the one flown at the dock, no such change after it.
        private static bool DockedOnTheWay(Ctx ctx, Visit v, int start, double dock, StretchRead on)
        {
            if (on.Candidate != null && on.RevsBeforeCandidate >= WentAroundRevolutions) return false;
            // The arrival brakes into the stay; a burn that widens the orbit left the dock.
            if (on.Candidate != null && on.End != StretchEnd.SoiChange
                && SemiMajorAxisOf(on.Candidate.After) > SemiMajorAxisOf(on.Candidate.Before)) return false;
            double until = on.End == StretchEnd.SoiChange ? double.PositiveInfinity : dock;
            for (int i = start; i <= v.Last && ctx.Items[i].Start < until - 1e-6; i++)
            {
                if (ctx.Items[i].Type != ItemType.Burn) continue;
                Maneuver m = ctx.Items[i].Maneuver;
                if (ChangesSemiMajorAxis(m, DockApproachRelSma)) return false;
                i = m.Last;
            }
            return true;
        }

        private static bool LeavesFallingOrEscaping(ProfileOrbit after)
            => after.Kind == ProfileOrbitKind.Falling || after.Energy == ProfileOrbitEnergy.Escaping;

        // An orbit on both sides and a semi-major axis change over BurnCorrectionRelSma. A
        // measured side holds it only with each measured semi-major axis moved 1 % either way;
        // inside the margin it reads as an unknown orbit does (no change).
        private static bool ChangesSemiMajorAxis(Maneuver m, double relative = RecordingOptimizer.BurnCorrectionRelSma)
        {
            if (!m.Before.HasShape || !m.After.HasShape) return false;
            bool m0 = !m.Before.HasElements, m1 = !m.After.HasElements;
            return SmaChangeBeyondCorrection(SemiMajorAxisOf(m.Before), m0, SemiMajorAxisOf(m.After), m1, relative);
        }

        private static double SemiMajorAxisOf(ProfileOrbit o)
            => o.HasElements ? o.Elements.semiMajorAxis : o.Measured.SemiMajorAxis;

        /// <summary>The semi-major axis test of <c>ChangesSemiMajorAxis</c>; a measured value
        /// (<paramref name="m0"/> / <paramref name="m1"/>) is moved 1 % either way and the change
        /// must hold at every corner.</summary>
        internal static bool SmaChangeBeyondCorrection(double a0, bool m0, double a1, bool m1,
            double relative = RecordingOptimizer.BurnCorrectionRelSma)
        {
            if (double.IsNaN(a0) || double.IsNaN(a1)) return false;
            if (Math.Sign(a0) != Math.Sign(a1)) return true;
            if (!m0 && !m1)
                return Math.Abs(a1 - a0) / Math.Max(1.0, Math.Abs(a0)) > relative;
            return MeasuredOrbit.TryRelativeChangeBounds(a0, m0, a1, m1, out double low, out _)
                   && low > relative;
        }

        private static double FirstDockIn(Ctx ctx, double fromUT, double toUT)
        {
            double dock = double.NaN;
            foreach (ProfileAnchorInput a in ctx.Line.Anchors)
                if (a.Kind == ProfileEventKind.Docking && a.UT > fromUT + 1e-6 && a.UT <= toUT + 1e-6
                    && (double.IsNaN(dock) || a.UT < dock))
                    dock = a.UT;
            return dock;
        }

        // The first maneuver after `after` in the visit, before any floor entry, whose orbit
        // after is bound and clear again.
        private static Maneuver NextManeuverBackToOrbit(Ctx ctx, Visit v, Maneuver after)
        {
            for (int i = after.Last + 1; i <= v.Last; i++)
            {
                Item it = ctx.Items[i];
                if (it.Type == ItemType.Floor) return null;
                if (it.Type != ItemType.Burn) continue;
                if (it.Maneuver.After.Kind == ProfileOrbitKind.InOrbit) return it.Maneuver;
                i = it.Maneuver.Last;
            }
            return null;
        }

        // The names (ii) decides, above table 4.4: every maneuver of a visit with no stay is a
        // correction; before a real stay, corrections; the arrival maneuver, the capture.
        private static void ForceArrivalNames(Ctx ctx, Visit v)
        {
            foreach (Maneuver m in ManeuversIn(ctx, v))
            {
                if (v.NoStay) Force(m, ProfileBurnKind.Correction, RuleCorrectionInLeg);
                else if (m == v.Arrival) Force(m, ProfileBurnKind.Capture, RuleArrivalCapture);
                else if (ctx.Items[m.Last].BurnEnd <= v.StayStartUT + 1e-6)
                    Force(m, ProfileBurnKind.Correction, RuleCorrectionBeforeStay);
            }
        }

        private static void Force(Maneuver m, ProfileBurnKind kind, string rule)
        {
            m.ForcedKind = kind;
            m.ForcedRule = rule;
        }

        private static IEnumerable<Maneuver> ManeuversIn(Ctx ctx, Visit v)
        {
            foreach (Maneuver m in ctx.Maneuvers)
                if (m.First >= v.First && m.First <= v.Last) yield return m;
        }

        // ------------------------------------------------------------------ (i)

        // (i) Departure: from each coast that ends in an SOI change, walk back over the
        // maneuvers since the stay began. A maneuver is stepped over only when it passes the
        // correction test, the coast before it reaches the encounter body and did not go
        // around, and it is not the first maneuver of the stay. The walk only marks coasts as
        // on the way; the maneuver it stops at names itself by table 4.4.
        private static void WalkDepartures(Ctx ctx)
        {
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                Item c = ctx.Items[i];
                if (c.Type != ItemType.Coast || !c.DirectEncounter) continue;
                WalkBackFrom(ctx, i);
            }
        }

        private static void WalkBackFrom(Ctx ctx, int coast)
        {
            List<Item> items = ctx.Items;
            Item c = items[coast];
            Visit v = c.Visit;
            double stayStart = StayStartBefore(ctx, v, coast);
            Maneuver firstOfStay = FirstManeuverFrom(ctx, v, stayStart);
            int k = coast;
            while (k - 1 >= v.First && items[k - 1].Type == ItemType.Burn)
            {
                Maneuver m = items[k - 1].Maneuver;
                int before = m.First - 1;
                if (before < v.First || items[before].Type != ItemType.Coast || m == firstOfStay) return;
                if (!double.IsNaN(stayStart) && items[m.First].BurnStart < stayStart - 1e-6) return;
                Item coastBefore = items[before];
                if (!IsCorrection(coastBefore, items[m.Last + 1])) return;
                if (!Reaches(ctx, coastBefore, c.EncounterBody) || WentAround(ctx, coastBefore)) return;
                for (int j = before; j < k; j++)
                {
                    Item it = items[j];
                    if (it.Type != ItemType.Coast || !string.IsNullOrEmpty(it.EncounterBody)) continue;
                    it.EncounterBody = c.EncounterBody;
                    it.EncounterIsExit = c.EncounterIsExit;
                }
                k = before;
            }
        }

        // Where the stay the walk may not cross began, before item `before`: the stay (ii)
        // found, a line that starts in orbit, and the end of the last arriving maneuver (the
        // orbit before it not in orbit, the orbit after it in orbit). NaN when the visit has no
        // stay before that item.
        private static double StayStartBefore(Ctx ctx, Visit v, int before)
        {
            if (v.NoStay) return double.NaN;
            double start = v.StayStartUT;
            Item first = ctx.Items[v.First];
            if (v.First == 0 && first.Type == ItemType.Coast && first.StartOrbit.Kind == ProfileOrbitKind.InOrbit)
                start = Later(start, first.Start);
            foreach (Maneuver m in ManeuversIn(ctx, v))
            {
                if (m.Last >= before) break;
                if (m.Before.Kind != ProfileOrbitKind.InOrbit && m.After.Kind == ProfileOrbitKind.InOrbit)
                    start = Later(start, ctx.Items[m.Last].BurnEnd);
            }
            return start;
        }

        private static double Later(double a, double b) => double.IsNaN(a) ? b : Math.Max(a, b);

        // The first maneuver of the visit whose first burn starts at or after `ut`.
        private static Maneuver FirstManeuverFrom(Ctx ctx, Visit v, double ut)
        {
            if (double.IsNaN(ut)) return null;
            foreach (Maneuver m in ManeuversIn(ctx, v))
                if (ctx.Items[m.First].BurnStart >= ut - 1e-6) return m;
            return null;
        }

        // ------------------------------------------------------------------ legs

        /// <summary>Where a departure's leg ends: the body of the first later visit with a stay
        /// (or a floor, or the line's last visit), and whether the leg passed another body than
        /// the one it left and its parent. False when the line never leaves the visit.</summary>
        private static bool ReadLeg(Ctx ctx, Maneuver m, out string finalBody, out bool passesOther)
        {
            finalBody = null;
            passesOther = false;
            Visit dep = ctx.Items[m.First].Visit;
            int vi = ctx.Visits.IndexOf(dep);
            if (vi < 0 || vi + 1 >= ctx.Visits.Count) return false;
            string parent = ctx.Facts(dep.Body).ParentName;
            for (int j = vi + 1; j < ctx.Visits.Count; j++)
            {
                Visit w = ctx.Visits[j];
                finalBody = w.Body;
                if (!SameBodyStrict(w.Body, dep.Body) && !SameBodyStrict(w.Body, parent)) passesOther = true;
                if (VisitEndsLeg(ctx, w)) break;
            }
            return true;
        }

        // A visit ends a leg when a stay starts in it, or it reaches the floor.
        private static bool VisitEndsLeg(Ctx ctx, Visit w)
        {
            if (w.ReadByArrival) return !w.NoStay;
            for (int i = w.First; i <= w.Last; i++)
                if (ctx.Items[i].Type == ItemType.Floor) return true;
            foreach (Maneuver m in ManeuversIn(ctx, w))
                if (m.Before.Kind != ProfileOrbitKind.InOrbit && m.After.Kind == ProfileOrbitKind.InOrbit) return true;
            return false;
        }

        // ------------------------------------------------------------------ leg names

        // A transfer that ends around the parent of the body it left (not the launch body) is
        // an escape; one that comes back to an entry or a stay at the body it left after a
        // flyby is a free return (4.8.4). A leg that leaves an orbit of the star and flies past
        // planets always ends around the star again: it is a transfer to the last planet it passed.
        private static void NameLegs(Ctx ctx)
        {
            List<ProfilePhase> phases = ctx.Plan.Phases;
            for (int i = 0; i < phases.Count; i++)
            {
                ProfilePhase p = phases[i];
                if (p.Kind != ProfilePhaseKind.Transfer || p.Rule == RuleParentLeg) continue;
                if (string.IsNullOrEmpty(p.TargetBody))
                {
                    var left = ctx.Facts(p.Body);
                    if (left.Known && string.IsNullOrEmpty(left.ParentName))
                    {
                        foreach (ProfilePhase sub in p.SubPhases)
                            if (sub.Kind == ProfilePhaseKind.Flyby
                                && SameBodyStrict(ctx.Facts(sub.Body).ParentName, p.Body))
                                p.TargetBody = sub.Body;
                        continue;
                    }
                    if (!ComesBackToEntryOrStay(phases, i)) continue;
                    foreach (ProfilePhase sub in p.SubPhases)
                        if (sub.Kind == ProfilePhaseKind.Flyby) { p.FreeReturnBody = sub.Body; break; }
                    continue;
                }
                p.Escape = string.Equals(p.TargetBody, ctx.Facts(p.Body).ParentName, StringComparison.Ordinal)
                           && !string.Equals(p.TargetBody, ctx.Line.LaunchBodyName, StringComparison.Ordinal);
            }
        }

        // The leg at phases[i] comes back to the body it left: the next phase is an entry or a
        // stay at that body, or the line stops on the leg falling back toward it. A leg that
        // ends anywhere else (hyperbolic in the body's SOI, a stay around another body) is a
        // plain transfer.
        private static bool ComesBackToEntryOrStay(List<ProfilePhase> phases, int i)
        {
            ProfilePhase p = phases[i];
            if (i + 1 < phases.Count)
            {
                ProfilePhase q = phases[i + 1];
                return SameBodyStrict(q.Body, p.Body) && IsEntryOrStay(q.Kind);
            }
            ProfileOrbit last = p.LastOrbit;
            return SameBodyStrict(last.Body, p.Body) && last.Kind == ProfileOrbitKind.Falling;
        }

        private static bool IsEntryOrStay(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Orbit || k == ProfilePhaseKind.Circularization || k == ProfilePhaseKind.Rendezvous
               || k == ProfilePhaseKind.Docked || k == ProfilePhaseKind.SurfaceStay || k == ProfilePhaseKind.Deorbit
               || k == ProfilePhaseKind.Descent || k == ProfilePhaseKind.Reentry || k == ProfilePhaseKind.Aerocapture
               || k == ProfilePhaseKind.Aerobraking || k == ProfilePhaseKind.AtmosphericFlyby
               || k == ProfilePhaseKind.AtmospherePass;
    }
}
