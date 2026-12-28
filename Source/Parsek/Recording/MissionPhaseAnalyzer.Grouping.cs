using System;
using System.Collections.Generic;

namespace Parsek
{
    // Stratum (e) and stage 3 (design section 4.3): the interpreted spans merge into the
    // phases of section 3.1, which tile the line at each level; the events of section 3.2 are
    // placed in the phase that covers their UT; the include set clips; a totality check names
    // whatever no rule claimed.
    internal static partial class MissionPhaseAnalyzer
    {
        /// <summary>A surface stay this short at the very end of a line folds into the phase
        /// before it (a recovery right after touchdown).</summary>
        internal const double SurfaceFoldSeconds = 10.0;

        /// <summary>Drive: surface motion longer than this ...</summary>
        internal const double DriveMinSeconds = 30.0;
        /// <summary>... and farther than this ...</summary>
        internal const double DriveMinMeters = 50.0;
        /// <summary>... with stop-go runs closer than this merged.</summary>
        internal const double DriveMergeSeconds = 60.0;

        internal const string RuleAbortedAscent = "aborted-ascent";
        internal const string RuleTouchdown = "touchdown";
        // A launch that drove away from its pad or runway and did not take off.
        internal const string RuleLaunchDrive = "launch-drive";
        internal const string RuleLaunchHop = "launch-hop";

        private sealed class Mark
        {
            public double UT;
            public ProfilePhaseKind Kind;
            public string Body;
            public string Rule;
            public string Reason;
            public ProfileAnchorInput Anchor;
            // The parent line's leg this child line opens in (4.8.3, last paragraph).
            public ProfilePhase ParentLeg;
        }

        private sealed class GroupState
        {
            public Ctx Ctx;
            public readonly List<Mark> Marks = new List<Mark>();
            public readonly List<ProfileSpan> AtmosphericFlybys = new List<ProfileSpan>();
            public bool HasCurrent => Marks.Count > 0;
            public ProfilePhaseKind Current => Marks.Count > 0 ? Marks[Marks.Count - 1].Kind : ProfilePhaseKind.Unclassified;
        }

        private static Mark Begin(GroupState st, double ut, ProfilePhaseKind kind, string body, string rule,
            string reason = null, ProfileAnchorInput anchor = null)
        {
            if (st.Marks.Count > 0)
            {
                Mark last = st.Marks[st.Marks.Count - 1];
                if (last.Kind == kind && SameBodyStrict(last.Body, body)) return last;
                if (ut < last.UT) ut = last.UT;
                if (ut <= last.UT + 1e-6) st.Marks.RemoveAt(st.Marks.Count - 1);
            }
            var m = new Mark { UT = ut, Kind = kind, Body = body, Rule = rule, Reason = reason, Anchor = anchor };
            st.Marks.Add(m);
            return m;
        }

        private static void GroupPhases(Ctx ctx)
        {
            var st = new GroupState { Ctx = ctx };
            for (int k = 0; k < ctx.Items.Count; k++)
            {
                switch (ctx.Items[k].Type)
                {
                    case ItemType.Floor: OnFloor(st, k); break;
                    case ItemType.Coast: OnCoast(st, k); break;
                    default: OnBurn(st, k); break;
                }
            }
            if (!st.HasCurrent)
                Begin(st, ctx.Items[0].Start, ProfilePhaseKind.Unclassified, ctx.Items[0].Body, null,
                    ReasonNoRuleClaimedLine);
            ApplyDockMarks(st);
            BuildPhasesFromMarks(ctx, st.Marks);
            BuildSubPhases(ctx, st);
            NameLegs(ctx);
        }

        private static bool IsLaunchStart(Ctx ctx)
        {
            Recording first = ctx.Line.Pieces[0];
            return first != null && (!string.IsNullOrEmpty(first.LaunchSiteName)
                || string.Equals(first.StartSituation, "Prelaunch", StringComparison.Ordinal));
        }

        // ------------------------------------------------------------------ floor items

        private static void OnFloor(GroupState st, int k)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            Item prev = k > 0 ? ctx.Items[k - 1] : null;
            bool fromGround = prev == null || (prev.Type == ItemType.Floor && prev.Regime == ProfileRegime.Surface);
            switch (it.Regime)
            {
                case ProfileRegime.Surface:
                    OnSurface(st, k, prev);
                    break;
                case ProfileRegime.Air:
                    if (fromGround) OnTakeoff(st, k);
                    else if (IsSpaceItem(prev)) OnPassEntry(st, k);
                    break;
                default:
                    if (fromGround) OnTakeoff(st, k);
                    else if (IsSpaceItem(prev) && LeadsToSurface(ctx, k)
                        && st.Current != ProfilePhaseKind.Descent && st.Current != ProfilePhaseKind.SuborbitalHop)
                        Begin(st, it.Start, ProfilePhaseKind.Descent, it.Body, "low-band-arrival");
                    break;
            }
        }

        private static void OnSurface(GroupState st, int k, Item prev)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            if (prev == null)
            {
                if (IsLaunchStart(ctx)) Begin(st, it.Start, ProfilePhaseKind.Prelaunch, it.Body, "launch-site");
                else Begin(st, it.Start, ProfilePhaseKind.SurfaceStay, it.Body, "surface-start");
                return;
            }
            bool lastItem = k == ctx.Items.Count - 1;
            if (lastItem && it.End - it.Start < SurfaceFoldSeconds) return;
            Begin(st, it.Start, ProfilePhaseKind.SurfaceStay, it.Body, RuleTouchdown);
        }

        // A takeoff is a launch, a suborbital flight or an atmospheric flight depending on what
        // the rest of the line does (hindsight): space before the ground again, and an orbit or
        // an injection after that.
        private static void OnTakeoff(GroupState st, int k)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            if (!ReachesSpaceBeforeGround(ctx, k))
            {
                // A launch that never reaches space and never comes down to the ground again
                // (destroyed in the air) is an aborted ascent; anything else is a flight.
                bool aborted = IsLaunchStart(ctx) && !LandsAgainAfter(ctx, k)
                    && ctx.Plan.Terminal == TerminalState.Destroyed;
                Begin(st, it.Start, aborted ? ProfilePhaseKind.Ascent : ProfilePhaseKind.Flight, it.Body,
                    aborted ? RuleAbortedAscent : "flight");
                return;
            }
            if (ReachesOrbitOrLeaves(ctx, k)) Begin(st, it.Start, ProfilePhaseKind.Ascent, it.Body, "ascent");
            else Begin(st, it.Start, ProfilePhaseKind.SuborbitalHop, it.Body, "suborbital");
        }

        private static bool LandsAgainAfter(Ctx ctx, int k)
        {
            for (int i = k + 1; i < ctx.Items.Count; i++)
                if (ctx.Items[i].Regime == ProfileRegime.Surface) return true;
            return false;
        }

        private static bool ReachesSpaceBeforeGround(Ctx ctx, int k)
        {
            for (int i = k; i < ctx.Items.Count; i++)
            {
                Item it = ctx.Items[i];
                if (IsSpaceItem(it)) return true;
                if (it.Regime == ProfileRegime.Surface) return false;
            }
            return false;
        }

        private static bool ReachesOrbitOrLeaves(Ctx ctx, int k)
        {
            for (int i = k; i < ctx.Items.Count; i++)
            {
                Item it = ctx.Items[i];
                if (it.Type == ItemType.Floor && (it.Regime == ProfileRegime.Surface || it.PassStart)) return false;
                if (it.Type == ItemType.Floor && it.Regime == ProfileRegime.Low && i > k + 1) return false;
                if (it.Type == ItemType.Burn && IsOrbitOrLeaving(ManeuverAfter(it))) return true;
                if (it.Type == ItemType.Coast && !it.InsideManeuver
                    && (IsOrbitOrLeaving(it.StartOrbit) || IsOrbitOrLeaving(it.EndOrbit)))
                    return true;
            }
            return false;
        }

        private static bool IsOrbitOrLeaving(ProfileOrbit o)
            => o.Kind == ProfileOrbitKind.InOrbit || o.Kind == ProfileOrbitKind.Leaving;

        private static bool LeadsToSurface(Ctx ctx, int k)
        {
            for (int i = k + 1; i < ctx.Items.Count; i++)
            {
                Item it = ctx.Items[i];
                if (it.Type != ItemType.Floor) return false;
                if (it.Regime == ProfileRegime.Surface) return true;
            }
            return false;
        }

        private static void OnPassEntry(GroupState st, int k)
        {
            Item it = st.Ctx.Items[k];
            PassGroup g = it.Pass;
            if (g == null || !it.PassStart || g.Rule == null) return;
            int passIndex = g.PassFirst.IndexOf(k);
            if (g.Rule.BrakeThenLand)
            {
                if (passIndex == g.Passes - 1)
                    Begin(st, it.Start, ProfilePhaseKind.Reentry, it.Body, g.Rule.Name);
                else if (passIndex == 0)
                    Begin(st, it.Start, g.EnergyBefore == ProfileOrbitEnergy.Escaping
                        ? ProfilePhaseKind.Aerocapture : ProfilePhaseKind.Aerobraking, it.Body, g.Rule.Name);
                return;
            }
            if (passIndex != 0) return;
            if (g.Rule.Reads == ProfilePhaseKind.AtmosphericFlyby)
            {
                Item lastAir = st.Ctx.Items[g.PassLast[g.PassLast.Count - 1]];
                st.AtmosphericFlybys.Add(new ProfileSpan(it.Start, lastAir.End));
                return;
            }
            Begin(st, it.Start, g.Rule.Reads, it.Body, g.Rule.Name);
        }

        // ------------------------------------------------------------------ space items

        private static void OnCoast(GroupState st, int k)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            Item prev = k > 0 ? ctx.Items[k - 1] : null;
            if (prev == null)
            {
                if (OpensInParentLeg(ctx, it))
                    Begin(st, it.Start, ProfilePhaseKind.Transfer, it.Body, RuleParentLeg).ParentLeg = ctx.Line.ParentLeg;
                else
                    BeginFromOrbit(st, it.Start, it, "space-start");
                return;
            }
            if (prev.Type == ItemType.Floor)
            {
                switch (st.Current)
                {
                    case ProfilePhaseKind.Ascent: AfterAscent(st, k); break;
                    case ProfilePhaseKind.AtmospherePass: BeginFromOrbit(st, it.Start, it, "after-pass"); break;
                    case ProfilePhaseKind.Prelaunch:
                    case ProfilePhaseKind.SurfaceStay: OnTakeoff(st, k); break;
                }
                return;
            }
            if (!SameBodyStrict(prev.Body, it.Body))
            {
                if (IsTeleportAt(ctx, k)) BeginFromOrbit(st, it.Start, it, RuleTeleport);
                else OnSoiChange(st, k);
            }
        }

        // A child line released in space whose own recording does not show where it went opens
        // in the parent line's leg at the separation (4.8.3, last paragraph). "Does not show"
        // is the recording ending in mid-coast: nothing but coasting on the body it was released
        // over, and no coast that went around. A line with a maneuver, an atmosphere or ground
        // stretch, or an SOI change of its own shows where it went and reads by its own rules.
        private static bool OpensInParentLeg(Ctx ctx, Item first)
        {
            ProfilePhase leg = ctx.Line.ParentLeg;
            if (leg == null || leg.Kind != ProfilePhaseKind.Transfer) return false;
            foreach (Item i in ctx.Items)
            {
                if (i.Type != ItemType.Coast) return false;
                if (WentAround(ctx, i)) return false;
                if (!string.IsNullOrEmpty(i.Body) && !string.IsNullOrEmpty(first.Body) && !SameBodyStrict(i.Body, first.Body))
                    return false;
            }
            return true;
        }

        /// <summary>The parent line's top-level phase at a child's separation instant when it
        /// is a leg (a Transfer), else null: the one fact the builder hands a child line
        /// (4.8.3, last paragraph).</summary>
        internal static ProfilePhase ParentLegAt(PhasePlan parent, double separationUT)
        {
            if (parent == null || double.IsNaN(separationUT)) return null;
            ProfilePhase p = PhaseAt(parent.Phases, separationUT, false);
            return p != null && p.Kind == ProfilePhaseKind.Transfer ? p : null;
        }

        /// <summary>The orbit a child released at <paramref name="separationUT"/> starts on: the
        /// orbit its parent line was staying in at that instant. A separation pushes the pieces
        /// apart by a few m/s at most, so it is the child's orbit too until the child burns.
        /// Unknown when the parent was not in an orbit stay, was in the middle of a maneuver, or
        /// its own orbit is unknown.</summary>
        internal static ProfileOrbit ParentOrbitAt(PhasePlan parent, double separationUT)
        {
            if (parent == null || double.IsNaN(separationUT)) return default(ProfileOrbit);
            ProfilePhase p = PhaseAt(parent.Phases, separationUT, false);
            if (p == null || p.Kind != ProfilePhaseKind.Orbit) return default(ProfileOrbit);
            ProfileOrbit o = p.FirstOrbit;
            double lastEnd = p.StartUT - 1e-6;
            foreach (ProfileManeuverSpan m in parent.ManeuverSpans)
            {
                if (m.FirstBurnStartUT < separationUT && m.LastBurnEndUT > separationUT) return default(ProfileOrbit);
                if (m.LastBurnEndUT > separationUT || m.LastBurnEndUT < lastEnd) continue;
                lastEnd = m.LastBurnEndUT;
                o = m.After;
            }
            return o.Kind == ProfileOrbitKind.InOrbit && SameBodyStrict(o.Body, p.Body) ? o : default(ProfileOrbit);
        }

        private static void AfterAscent(GroupState st, int k)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            ProfileBurnKind next = NextBurnKind(ctx, k);
            if (next == ProfileBurnKind.Circularization)
                Begin(st, it.Start, ProfilePhaseKind.Circularization, it.Body, "ascent-exit-falling");
            else if (next == ProfileBurnKind.Injection)
                Begin(st, it.Start, ProfilePhaseKind.Injection, it.Body, "ascent-exit-injection");
            else
                BeginFromOrbit(st, it.Start, it, "ascent-exit");
        }

        // An ascent firing carried straight into space with no coast between (the burn row
        // starts at the atmosphere exit, TimeBurn): the ascent ends where the burn starts, as
        // it does at a coast (AfterAscent), when the burn circularizes or injects.
        private static void CloseAscentAtBurn(GroupState st, Item b)
        {
            if (b.BurnKind == ProfileBurnKind.Circularization)
                Begin(st, b.BurnStart, ProfilePhaseKind.Circularization, b.Body, "ascent-exit-falling");
            else if (b.BurnKind == ProfileBurnKind.Injection)
                Begin(st, b.BurnStart, ProfilePhaseKind.Injection, b.Body, "ascent-exit-injection");
        }

        private static ProfileBurnKind NextBurnKind(Ctx ctx, int k)
        {
            for (int i = k + 1; i < ctx.Items.Count; i++)
            {
                if (ctx.Items[i].Type == ItemType.Floor) return ProfileBurnKind.Unknown;
                if (ctx.Items[i].Type == ItemType.Burn) return ctx.Items[i].BurnKind;
            }
            return ProfileBurnKind.Unknown;
        }

        private static void BeginFromOrbit(GroupState st, double ut, Item coast, string rule)
            => BeginFromOrbit(st, ut, coast.StartOrbit, coast.Body, rule);

        private static void BeginFromOrbit(GroupState st, double ut, ProfileOrbit o, string body, string rule)
        {
            // An open orbit coming in, and a closed one that only dips into the atmosphere,
            // read by their energy: arriving, and in orbit.
            if (o.Kind == ProfileOrbitKind.Falling && o.Periapsis == ProfilePeriapsis.InAir)
            {
                Begin(st, ut, o.Energy == ProfileOrbitEnergy.Escaping ? ProfilePhaseKind.Transfer : ProfilePhaseKind.Orbit,
                    body, rule);
                return;
            }
            switch (o.Kind)
            {
                case ProfileOrbitKind.InOrbit:
                    Begin(st, ut, ProfilePhaseKind.Orbit, body, rule);
                    break;
                case ProfileOrbitKind.Leaving:
                    Begin(st, ut, ProfilePhaseKind.Transfer, body, rule);
                    break;
                case ProfileOrbitKind.Falling:
                    Begin(st, ut, ProfilePhaseKind.Unclassified, body, rule, ReasonFallingNoAscent);
                    break;
                default:
                    Begin(st, ut, ProfilePhaseKind.Unclassified, body, rule, ReasonOrbitUnknown);
                    break;
            }
        }

        // An SOI change is never a phase boundary inside a transfer (it is an event); it opens a
        // transfer when the line was in an orbit, and it ends a transfer when rule (ii) found
        // the stay starting at the SOI exit itself.
        private static void OnSoiChange(GroupState st, int k)
        {
            Ctx ctx = st.Ctx;
            Item it = ctx.Items[k];
            if (st.Current == ProfilePhaseKind.Transfer)
            {
                if (it.Visit != null && it.Visit.StayAtEntry)
                    Begin(st, it.Start, ProfilePhaseKind.Orbit, it.Body, RuleSoiIntoOrbit);
                return;
            }
            if (st.Current == ProfilePhaseKind.Orbit || st.Current == ProfilePhaseKind.Unclassified
                || st.Current == ProfilePhaseKind.Circularization || st.Current == ProfilePhaseKind.Rendezvous)
                Begin(st, it.Start, ProfilePhaseKind.Transfer, ctx.Items[k - 1].Body, "soi-exit");
        }

        // A phase edge sits on the maneuver, never on one firing (4.8.2): a leaving edge at its
        // first burn's start, an arriving edge at its last burn's end. Every burn of a maneuver
        // carries the maneuver's name, so each edge is placed once, from the burn it sits on.
        private static void OnBurn(GroupState st, int k)
        {
            Item b = st.Ctx.Items[k];
            Maneuver m = b.Maneuver;
            bool first = m == null || m.First == k, last = m == null || m.Last == k;
            // A burn straight after a marked cross-body teleport: the line starts over on the
            // new body. The orbit before the burn is unknown there (BurnBeforeOrbit), so the
            // phase is read from the orbit the burn leaves on that body.
            if (IsTeleportAt(st.Ctx, k)) BeginFromOrbit(st, b.Start, b.After, b.Body, RuleTeleport);
            if (k > 0 && st.Ctx.Items[k - 1].Type == ItemType.Floor && st.Current == ProfilePhaseKind.Ascent)
                CloseAscentAtBurn(st, b);
            switch (b.BurnKind)
            {
                case ProfileBurnKind.Circularization:
                case ProfileBurnKind.Capture:
                case ProfileBurnKind.CaptureAerobraking:
                case ProfileBurnKind.PeriapsisRaise:
                    if (last) Begin(st, b.BurnEnd, ProfilePhaseKind.Orbit, b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.Injection:
                    if (last) Begin(st, b.BurnEnd, ProfilePhaseKind.Transfer, b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.Transfer:
                case ProfileBurnKind.Return:
                case ProfileBurnKind.Escape:
                    if (first) Begin(st, b.BurnStart, ProfilePhaseKind.Transfer, b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.Deorbit:
                    if (first)
                        Begin(st, b.BurnStart, st.Ctx.HasAtmosphere(b.Body) ? ProfilePhaseKind.Deorbit : ProfilePhaseKind.Descent,
                            b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.Landing:
                    if (first && m != null && m.OpensDescent)
                        Begin(st, b.BurnStart, ProfilePhaseKind.Descent, b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.PeriapsisLowering:
                    if (first) Begin(st, b.BurnStart, ProfilePhaseKind.Aerobraking, b.Body, b.BurnRule);
                    break;
                case ProfileBurnKind.Phasing:
                case ProfileBurnKind.Approach:
                    if (first && st.Current != ProfilePhaseKind.Rendezvous)
                        Begin(st, b.BurnStart, ProfilePhaseKind.Rendezvous, b.Body, b.BurnRule,
                            null, NextAnchor(st.Ctx, ProfileEventKind.Docking, b.BurnEnd));
                    break;
                default:
                    if (last && st.Current == ProfilePhaseKind.Unclassified && ManeuverAfter(b).Kind == ProfileOrbitKind.InOrbit)
                        Begin(st, b.BurnEnd, ProfilePhaseKind.Orbit, b.Body, "orbit-reached");
                    break;
            }
        }

        private static ProfileAnchorInput NextAnchor(Ctx ctx, ProfileEventKind kind, double afterUT)
        {
            ProfileAnchorInput best = null;
            foreach (ProfileAnchorInput a in ctx.Line.Anchors)
                if (a.Kind == kind && a.UT >= afterUT && (best == null || a.UT < best.UT)) best = a;
            return best;
        }

        // ------------------------------------------------------------------ docks

        // A dock cuts the line into a Docked phase up to the undock (or the line's end); the
        // phase that was flying resumes after the undock (a rendezvous resumes as the orbit, and
        // a launch that docked before it left the ground resumes as a stay on the surface: it is
        // no longer waiting for its launch, and a Prelaunch phase has no row).
        private static void ApplyDockMarks(GroupState st)
        {
            var docks = new List<ProfileAnchorInput>();
            foreach (ProfileAnchorInput a in st.Ctx.Line.Anchors)
                if (a.Kind == ProfileEventKind.Docking) docks.Add(a);
            docks.Sort((a, b) => a.UT.CompareTo(b.UT));
            foreach (ProfileAnchorInput dock in docks)
            {
                ProfileAnchorInput undock = NextAnchor(st.Ctx, ProfileEventKind.Undocking, dock.UT);
                double end = undock != null ? undock.UT : double.PositiveInfinity;
                Mark resume = null;
                for (int i = st.Marks.Count - 1; i >= 0; i--)
                {
                    Mark m = st.Marks[i];
                    if (m.UT <= end && resume == null) resume = m;
                    if (m.UT > dock.UT && m.UT <= end) st.Marks.RemoveAt(i);
                }
                InsertMark(st.Marks, new Mark
                {
                    UT = dock.UT, Kind = ProfilePhaseKind.Docked, Body = resume?.Body, Rule = "dock", Anchor = dock,
                });
                if (undock == null || resume == null) continue;
                ProfilePhaseKind kind = resume.Kind == ProfilePhaseKind.Rendezvous || resume.Kind == ProfilePhaseKind.Docked
                    ? ProfilePhaseKind.Orbit
                    : resume.Kind == ProfilePhaseKind.Prelaunch ? ProfilePhaseKind.SurfaceStay : resume.Kind;
                InsertMark(st.Marks, new Mark { UT = undock.UT, Kind = kind, Body = resume.Body, Rule = "undock" });
            }
        }

        private static void InsertMark(List<Mark> marks, Mark m)
        {
            int i = marks.Count;
            while (i > 0 && marks[i - 1].UT > m.UT) i--;
            if (i > 0 && Math.Abs(marks[i - 1].UT - m.UT) < 1e-6) marks[i - 1] = m;
            else marks.Insert(i, m);
        }

        // ------------------------------------------------------------------ phases

        private static void BuildPhasesFromMarks(Ctx ctx, List<Mark> marks)
        {
            double lineEnd = ctx.PhasesEndUT;
            // With a flown tail the marks inside it (a dock or an undock's resume, which come
            // from events, not sections) are read after the marks before it, so the phase before
            // the tail ends where the sections end.
            bool hasTail = lineEnd < ctx.Plan.EndUT - 1e-6;
            int headCount = marks.Count;
            if (hasTail)
                while (headCount > 1 && marks[headCount - 1].UT > lineEnd + 1e-6) headCount--;
            for (int i = 0; i < headCount; i++)
            {
                Mark m = marks[i];
                double end = i + 1 < headCount ? marks[i + 1].UT : lineEnd;
                if (end - m.UT <= 0 && i + 1 < headCount) continue;
                var p = new ProfilePhase
                {
                    Kind = m.Kind,
                    StartUT = m.UT,
                    EndUT = Math.Max(end, m.UT),
                    Body = m.Body,
                    Rule = m.Rule,
                    UnclassifiedReason = m.Reason,
                    Anchor = m.Anchor,
                };
                if (m.ParentLeg != null)
                {
                    p.TargetBody = m.ParentLeg.TargetBody;
                    p.Escape = m.ParentLeg.Escape;
                    p.FreeReturnBody = m.ParentLeg.FreeReturnBody;
                }
                else if (p.Kind == ProfilePhaseKind.Transfer) p.TargetBody = ArrivalBody(ctx, p);
                ReadPhaseNumbers(ctx, p);
                ctx.Plan.Phases.Add(p);
            }
            if (ctx.Plan.Phases.Count > 0 && hasTail)
                BuildTailPhases(ctx, marks, headCount, lineEnd);
        }

        // Flown data past the last section (CheckTotality's comment): the stretch from the last
        // section's end to the line's end is its own "In space" phase, so the phases still tile
        // the line and the line's end event lands in it. A dock is an event, not a section, so
        // a Docked phase still reaches into the tail up to its undock or the line's end, and a
        // dock inside the tail still opens one; any other mark there (an undock's resume of what
        // was flying) is flown time no section carries, so the tail reads "In space" from it.
        private static void BuildTailPhases(Ctx ctx, List<Mark> marks, int headCount, double lineEnd)
        {
            List<ProfilePhase> phases = ctx.Plan.Phases;
            ProfilePhase last = phases[phases.Count - 1];
            ProfilePhase docked = last.Kind == ProfilePhaseKind.Docked ? last : null;
            string body = ctx.Secs[ctx.Secs.Count - 1].Body;
            double start = Math.Max(lineEnd, last.EndUT);
            for (int i = headCount; i <= marks.Count; i++)
            {
                Mark m = i < marks.Count ? marks[i] : null;
                bool opensDock = m != null && m.Kind == ProfilePhaseKind.Docked;
                if (m != null && !opensDock && docked == null) continue;
                double end = m != null ? Math.Max(start, m.UT) : ctx.Plan.EndUT;
                if (docked != null) docked.EndUT = Math.Max(docked.EndUT, end);
                else if (end > start + 1e-6)
                    phases.Add(new ProfilePhase
                    {
                        Kind = ProfilePhaseKind.Unclassified, StartUT = start, EndUT = end, Body = body,
                        UnclassifiedReason = ReasonNoRuleClaimedIt,
                    });
                start = Math.Max(start, end);
                docked = null;
                if (!opensDock || m.UT >= ctx.Plan.EndUT - 1e-6) continue;
                docked = new ProfilePhase
                {
                    Kind = ProfilePhaseKind.Docked, StartUT = start, EndUT = start, Body = m.Body ?? body,
                    Rule = m.Rule, Anchor = m.Anchor,
                };
                phases.Add(docked);
            }
        }

        private static string ArrivalBody(Ctx ctx, ProfilePhase p)
        {
            string body = null;
            foreach (Sec s in ctx.Secs)
            {
                if (s.Start > p.EndUT + 1e-6) break;
                if (!string.IsNullOrEmpty(s.Body)) body = s.Body;
            }
            return string.Equals(body, p.Body, StringComparison.Ordinal) ? null : body;
        }

        // The orbit a phase starts on and the one it ends on, the highest altitude it reached,
        // the altitude it left the atmosphere at, and its biome. A flyby has its lowest pass
        // instead of the highest altitude, which is only where the sphere of influence begins.
        private static void ReadPhaseNumbers(Ctx ctx, ProfilePhase p)
        {
            bool first = true;
            foreach (Item c in ctx.Items)
            {
                if (c.Type != ItemType.Coast || c.End < p.StartUT || c.Start > p.EndUT + 2.0) continue;
                if (IsOtherBodyBoundaryCoast(p, c)) continue;
                if (first && c.Start >= p.StartUT - 2.0) { p.FirstOrbit = c.StartOrbit; first = false; }
                if (c.Start >= p.EndUT - 2.0) { p.LastOrbit = c.StartOrbit; break; }
                p.LastOrbit = c.EndOrbit;
                if (first) { p.FirstOrbit = c.EndOrbit; first = false; }
            }
            double max = double.NaN;
            foreach (Sec s in ctx.Secs)
            {
                if (s.End < p.StartUT || s.Start > p.EndUT || s.OnRails || s.Relative || s.Predicted) continue;
                if (!float.IsNaN(s.S.maxAltitude) && (double.IsNaN(max) || s.S.maxAltitude > max)) max = s.S.maxAltitude;
                if (s.Regime == ProfileRegime.Air && s.End <= p.EndUT + 1e-6) p.ExitAltitude = LastAltitude(s);
            }
            if (p.Kind == ProfilePhaseKind.Flyby) p.ClosestAltitude = ClosestAltitude(ctx, p);
            else p.MaxAltitude = max;
        }

        // How low the pass went over the flyby's own body (a height over a moon passed on the
        // way is the moon's flyby's figure): the lowest recorded point, and each on-rails or
        // predicted conic's low point when the ship went through it, else the lower of its two
        // ends.
        private static double ClosestAltitude(Ctx ctx, ProfilePhase p)
        {
            double min = double.NaN;
            foreach (Sec s in ctx.Secs)
            {
                if (s.End < p.StartUT || s.Start > p.EndUT || !SameBodyStrict(s.Body, p.Body)) continue;
                if (s.S.checkpoints != null && s.OnRails)
                    foreach (OrbitSegment seg in s.S.checkpoints)
                        min = Lower(min, ClosestOnConic(ctx, seg, Math.Max(seg.startUT, Math.Max(s.Start, p.StartUT)),
                            Math.Min(seg.endUT, Math.Min(s.End, p.EndUT)), p.Body));
                List<TrajectoryPoint> points = s.Relative ? s.S.bodyFixedFrames : s.OnRails ? null : s.S.frames;
                if (points == null) continue;
                foreach (TrajectoryPoint pt in points)
                    if (pt.ut >= p.StartUT - 1e-6 && pt.ut <= p.EndUT + 1e-6 && SameBodyStrict(pt.bodyName, p.Body))
                        min = Lower(min, pt.altitude);
            }
            return min;
        }

        private static double Lower(double a, double b)
            => double.IsNaN(a) || b < a ? b : a;

        private static double ClosestOnConic(Ctx ctx, OrbitSegment seg, double from, double to, string body)
        {
            var f = ctx.Facts(body);
            if (!f.Known || !(f.GravParameter > 0) || !(to >= from) || !SameBodyStrict(seg.bodyName, body)
                || !BallisticExtrapolator.TwoBodyOrbit.AreSegmentElementsPropagatable(seg, f.GravParameter))
                return double.NaN;
            double a = seg.semiMajorAxis;
            double n = Math.Sqrt(f.GravParameter / Math.Abs(a * a * a));
            double low = seg.epoch - seg.meanAnomalyAtEpoch / n;
            if (seg.eccentricity < 1)
            {
                double period = 2 * Math.PI / n;
                low += Math.Ceiling((from - low) / period) * period;
            }
            if (low >= from && low <= to) return a * (1 - seg.eccentricity) - f.Radius;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    seg, f.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                return double.NaN;
            return Math.Min(orbit.GetPositionAtUT(from).magnitude, orbit.GetPositionAtUT(to).magnitude) - f.Radius;
        }

        // A coast that only touches a phase at an SOI change belongs to the other body: an orbit
        // phase that opens at an SOI exit must not start on the previous body's hyperbola, nor
        // end on the next body's orbit. A transfer spans bodies by design and keeps both ends.
        private static bool IsOtherBodyBoundaryCoast(ProfilePhase p, Item c)
        {
            if (p.Kind == ProfilePhaseKind.Transfer) return false;
            if (string.IsNullOrEmpty(p.Body) || string.IsNullOrEmpty(c.Body) || SameBodyStrict(c.Body, p.Body)) return false;
            bool touchesStart = c.Start < p.StartUT - 2.0 && c.End <= p.StartUT + 2.0;
            bool touchesEnd = c.Start >= p.EndUT - 2.0;
            return touchesStart || touchesEnd;
        }

        private static double LastAltitude(Sec s)
        {
            if (s.S.frames != null && s.S.frames.Count > 0) return s.S.frames[s.S.frames.Count - 1].altitude;
            return float.IsNaN(s.S.maxAltitude) ? double.NaN : s.S.maxAltitude;
        }

        // ------------------------------------------------------------------ sub-phases

        private static void BuildSubPhases(Ctx ctx, GroupState st)
        {
            List<ProfilePhase> phases = ctx.Plan.Phases;
            for (int i = 0; i < phases.Count; i++)
            {
                ProfilePhase p = phases[i];
                bool docksNext = i + 1 < phases.Count && phases[i + 1].Kind == ProfilePhaseKind.Docked;
                if (p.Kind == ProfilePhaseKind.Transfer) AddFlybys(ctx, p);
                if (p.Kind == ProfilePhaseKind.SurfaceStay) AddDrives(ctx, p, docksNext);
                if (p.Kind != ProfilePhaseKind.Prelaunch || !(docksNext || i + 1 == phases.Count)) continue;
                // A rover: it left the pad on its wheels. Its Prelaunch has no row for the drive
                // to hang under, so what it did there is a stay on the surface. A launch that
                // takes off keeps its Prelaunch, taxi and takeoff roll included.
                AddDrives(ctx, p, docksNext);
                // A launch whose engines only lifted it a few metres reads the same way: its hop is
                // part of a stay, and a Prelaunch would leave the vessel with no row at all.
                bool hopped = HoldsGroundHop(ctx, p.StartUT, p.EndUT) && EngineFiredIn(ctx, p.StartUT, p.EndUT);
                if (p.SubPhases.Count == 0 && !hopped) continue;
                p.Kind = ProfilePhaseKind.SurfaceStay;
                p.Rule = p.SubPhases.Count > 0 ? RuleLaunchDrive : RuleLaunchHop;
            }
            foreach (ProfileSpan span in st.AtmosphericFlybys)
            {
                ProfilePhase parent = PhaseAt(ctx.Plan.Phases, span.StartUT, false);
                if (parent == null) continue;
                var sub = new ProfilePhase
                {
                    Kind = ProfilePhaseKind.AtmosphericFlyby, StartUT = span.StartUT, EndUT = span.EndUT,
                    Body = BodyAt(ctx, span.StartUT), Rule = RuleBrakingFlyby,
                };
                ReadPhaseNumbers(ctx, sub);
                AddSubPhase(parent, sub);
            }
        }

        // A flyby is an SOI entry with no capture before the SOI exit, inside a transfer (a
        // capture, a landing or a final entry ends the transfer, so the exit is looked for only
        // up to its end). How low the pass went does not matter: a run in the low band or in the
        // air is part of it. A moon passed on the way is a flyby of its own inside the planet's,
        // and a body the line never left again (it fell in, or the recording stopped) has none.
        private static void AddFlybys(Ctx ctx, ProfilePhase p)
        {
            for (int i = 1; i < ctx.Items.Count; i++)
            {
                Item enter = ctx.Items[i];
                if (enter.Start <= p.StartUT || enter.Start >= p.EndUT || !IsSpaceItem(enter)) continue;
                Item before = ctx.Items[i - 1];
                if (!IsSpaceItem(before) || SameBodyStrict(before.Body, enter.Body)) continue;
                if (!string.Equals(ctx.Facts(enter.Body).ParentName, before.Body, StringComparison.Ordinal)) continue;
                for (int j = i + 1; j < ctx.Items.Count; j++)
                {
                    Item leave = ctx.Items[j];
                    if (leave.Start > p.EndUT + 1e-6 || IsTeleportAt(ctx, j)) break;
                    if (string.IsNullOrEmpty(leave.Body) || IsInSystemOf(ctx, leave.Body, enter.Body)) continue;
                    var sub = new ProfilePhase
                    {
                        Kind = ProfilePhaseKind.Flyby, StartUT = enter.Start, EndUT = leave.Start,
                        Body = enter.Body, Rule = "flyby",
                    };
                    ReadPhaseNumbers(ctx, sub);
                    AddSubPhase(p, sub);
                    break;
                }
            }
        }

        // The body itself, or one that orbits it (a moon, a moon's moon).
        private static bool IsInSystemOf(Ctx ctx, string body, string center)
        {
            for (int guard = 0; guard < 8 && !string.IsNullOrEmpty(body); guard++)
            {
                if (SameBodyStrict(body, center)) return true;
                body = ctx.Facts(body).ParentName;
            }
            return false;
        }

        // Adds a sub-phase to the deepest one of parent that holds its whole span (a moon's
        // flyby inside the planet's, an atmospheric flyby inside its body's), in UT order.
        private static void AddSubPhase(ProfilePhase parent, ProfilePhase sub)
        {
            foreach (ProfilePhase s in parent.SubPhases)
            {
                if (sub.StartUT < s.StartUT - 1e-6 || sub.EndUT > s.EndUT + 1e-6) continue;
                AddSubPhase(s, sub);
                return;
            }
            parent.SubPhases.Add(sub);
            parent.SubPhases.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
        }

        // A drive is surface motion inside a surface stay (a takeoff or landing roll at the
        // stay's edge is not one); stop-go runs closer than DriveMergeSeconds merge. docksNext:
        // the stay ends at a dock, so the vessel drove up to it on the ground.
        private static void AddDrives(Ctx ctx, ProfilePhase p, bool docksNext)
        {
            Sec runFirst = null, runLast = null;
            foreach (Sec s in ctx.Secs)
            {
                if (s.Start < p.StartUT - 1e-6 || s.End > p.EndUT + 1e-6) continue;
                if (s.S.environment != SegmentEnvironment.SurfaceMobile || s.OnRails || s.Relative) continue;
                if (runLast != null && s.Start - runLast.End <= DriveMergeSeconds)
                {
                    runLast = s;
                    continue;
                }
                AddDrive(ctx, p, runFirst, runLast, docksNext);
                runFirst = runLast = s;
            }
            AddDrive(ctx, p, runFirst, runLast, docksNext);
        }

        private static void AddDrive(Ctx ctx, ProfilePhase p, Sec first, Sec last, bool docksNext)
        {
            if (first == null || last == null) return;
            if (last.End - first.Start <= DriveMinSeconds) return;
            // A roll touches the flight it belongs to: the landing before the stay, or the takeoff
            // after it. A stay that opens at the line's start or at an undock had no landing.
            bool landingRoll = first.Start <= p.StartUT + 1.0 && p.Rule == RuleTouchdown;
            bool takeoffRoll = last.End >= p.EndUT - 1.0 && p.EndUT < ctx.PhasesEndUT - 1.0 && !docksNext;
            if (landingRoll || takeoffRoll) return;
            double meters = SurfaceDistance(ctx, first, last);
            if (double.IsNaN(meters) || meters <= DriveMinMeters) return;
            p.SubPhases.Add(new ProfilePhase
            {
                Kind = ProfilePhaseKind.Drive, StartUT = first.Start, EndUT = last.End, Body = first.Body,
                Rule = "drive", DriveDistance = meters,
            });
        }

        private static double SurfaceDistance(Ctx ctx, Sec first, Sec last)
        {
            if (first.S.frames == null || first.S.frames.Count == 0 || last.S.frames == null || last.S.frames.Count == 0)
                return double.NaN;
            TrajectoryPoint a = first.S.frames[0], b = last.S.frames[last.S.frames.Count - 1];
            var f = ctx.Facts(first.Body);
            if (!f.Known) return double.NaN;
            return SurfaceMeters(f.Radius, a, b);
        }

        private static double SurfaceMeters(double radius, TrajectoryPoint a, TrajectoryPoint b)
        {
            double rad = Math.PI / 180.0;
            double dLat = (b.latitude - a.latitude) * rad, dLon = (b.longitude - a.longitude) * rad;
            double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(a.latitude * rad) * Math.Cos(b.latitude * rad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * radius * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
        }

        private static string BodyAt(Ctx ctx, double ut)
        {
            string body = null;
            foreach (Sec s in ctx.Secs)
            {
                if (s.Start > ut) break;
                body = s.Body ?? body;
            }
            return body;
        }

        // ------------------------------------------------------------------ EVA lines

        // EVA lines skip strata (c) and (d): a kerbal is not a vessel the orbit rules describe.
        private static void GroupEva(Ctx ctx)
        {
            var st = new GroupState { Ctx = ctx };
            for (int k = 0; k < ctx.Items.Count; k++)
            {
                Item it = ctx.Items[k];
                if (it.Type == ItemType.Floor && it.Regime == ProfileRegime.Surface)
                {
                    Begin(st, it.Start, ProfilePhaseKind.EvaSurface, it.Body, "eva-surface");
                    continue;
                }
                bool fromSurface = st.Current == ProfilePhaseKind.EvaSurface && st.HasCurrent;
                if (fromSurface && LandsAgain(ctx, k))
                    Begin(st, it.Start, ProfilePhaseKind.JetpackFlight, it.Body, "jetpack-hop");
                else if (st.Current != ProfilePhaseKind.JetpackFlight || !st.HasCurrent)
                    Begin(st, it.Start, ProfilePhaseKind.Eva, it.Body, "eva");
            }
            BuildPhasesFromMarks(ctx, st.Marks);
        }

        private static bool LandsAgain(Ctx ctx, int k)
        {
            for (int i = k + 1; i < ctx.Items.Count; i++)
                if (ctx.Items[i].Type == ItemType.Floor && ctx.Items[i].Regime == ProfileRegime.Surface) return true;
            return false;
        }
    }
}
