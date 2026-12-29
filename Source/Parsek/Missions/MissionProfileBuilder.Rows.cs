using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    // The window's rows (design sections 2.3, 2.4, 3): Summary first, then each drawn line as a
    // header with its phases, the events and sub-phases inside each phase, and a child line
    // under the event that created it. Every cell is a finished string; the window only draws.
    internal static partial class MissionProfileBuilder
    {
        // The row key of a vessel line starts with this; the window reads it to tell a line's
        // main phases (rows hanging under a line) from sub-phases (rows hanging under a phase).
        internal const string LineKeyPrefix = "line:";

        private sealed class ProfileRowContext
        {
            public MissionProfileRequest Request;
            public MissionProfile Profile;
            public string LaunchBody;
            public double MissionStart = double.NaN;
            public bool FirstTimedRowDone;
            public readonly HashSet<string> EmittedLines = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<MissionProfileLine, ProfileBreakup> Breakups =
                new Dictionary<MissionProfileLine, ProfileBreakup>();
            public readonly Dictionary<string, int> KeyUse = new Dictionary<string, int>(StringComparer.Ordinal);
            // The phase each Docked by another mission row sits in (null: after its line's end).
            // Keyed by the dock itself, so a child line emitted mid-parent cannot clobber it.
            public readonly Dictionary<ProfileOtherMissionDock, ProfilePhase> OtherDockPhase =
                new Dictionary<ProfileOtherMissionDock, ProfilePhase>();

            // The two time texts of the window, in the request's calendar.
            public string Elapsed(double ut)
                => StructureTimeFormatter.FormatElapsed(ut - MissionStart, Request.Calendar);
            public string Duration(double seconds)
                => ProfileLabels.Duration(seconds, Request.Calendar);
        }

        private static void EmitRows(ProfileRowContext ctx)
        {
            MissionProfile profile = ctx.Profile;
            var drawn = new List<MissionProfileLine>();
            foreach (MissionProfileLine l in MissionProfileLineBuilder.All(profile.Lines))
                if (l.Plan != null && l.Plan.Phases.Count > 0) drawn.Add(l);
            if (drawn.Count == 0)
            {
                AddEmptyRow(profile);
                return;
            }
            foreach (MissionProfileLine l in drawn)
            {
                if (double.IsNaN(ctx.MissionStart) || l.Plan.StartUT < ctx.MissionStart) ctx.MissionStart = l.Plan.StartUT;
                if (double.IsNaN(profile.EndUT) || l.Plan.EndUT > profile.EndUT) profile.EndUT = l.Plan.EndUT;
            }
            profile.StartUT = ctx.MissionStart;
            FindBreakups(ctx, drawn);
            EmitSummary(ctx, drawn);
            foreach (MissionProfileLine l in profile.Lines)
                EmitLineTree(ctx, l, 0, null);
            DropChildlessCarets(profile.Rows);
            AddGameTimeToHovers(ctx);
        }

        /// <summary>
        /// A caret folds the rows under it, so a row no other row hangs under has none: a phase
        /// with no events, or a line header whose line drew nothing below it, draws the empty
        /// caret slot instead (the label stays aligned with its siblings'). Returns how many
        /// carets it dropped. Pure.
        /// </summary>
        internal static int DropChildlessCarets(List<MissionProfileRow> rows)
        {
            if (rows == null) return 0;
            var parents = new HashSet<string>(StringComparer.Ordinal);
            foreach (MissionProfileRow r in rows)
                if (r != null && r.ParentKey != null) parents.Add(r.ParentKey);
            int dropped = 0;
            foreach (MissionProfileRow r in rows)
            {
                if (r == null || !r.HasCaret) continue;
                if (r.Key != null && parents.Contains(r.Key)) continue;
                r.HasCaret = false;
                r.StartsCollapsed = false;
                dropped++;
            }
            if (dropped > 0)
                ParsekLog.Verbose(Tag, "Profile rows: dropped " + dropped.ToString(Ic) + " caret(s) on rows with no children");
            return dropped;
        }

        // Every timed row's hover leads with the game date and time it happened at, so the
        // calendar time of a touchdown reads off the hover instead of the Timeline.
        private static void AddGameTimeToHovers(ProfileRowContext ctx)
        {
            Func<double, string> date = ctx.Request.GameTimeFormatter;
            if (date == null) return;
            foreach (MissionProfileRow row in ctx.Profile.Rows)
            {
                if (double.IsNaN(row.UT) || double.IsInfinity(row.UT)) continue;
                if (row.Kind != MissionProfileRowKind.Line && row.Kind != MissionProfileRowKind.Phase
                    && row.Kind != MissionProfileRowKind.Event)
                    continue;
                string when;
                try { when = date(row.UT); }
                catch (Exception) { when = null; }
                row.Hover = StructureTimeFormatter.GameTimeHover(when,
                    string.IsNullOrEmpty(row.Hover) ? row.Element : row.Hover);
            }
        }

        // A drawn line, or (for a line the Profile does not draw: a partner, a collapsed EVA, a
        // bridged fork) nothing but its drawn children at the same depth.
        private static void EmitLineTree(ProfileRowContext ctx, MissionProfileLine line, int depth, string parentKey)
        {
            if (ctx.EmittedLines.Contains(line.LineId ?? "")) return;
            if (line.Plan == null || line.Plan.Phases.Count == 0)
            {
                foreach (MissionProfileLine c in line.Children) EmitLineTree(ctx, c, depth, parentKey);
                return;
            }
            EmitLine(ctx, line, depth, parentKey);
        }

        // foldedEva: the EVA event that opened this kerbal's line (rule R4): the header is drawn
        // at the event's place, instant and moment, in place of the event's own row.
        private static void EmitLine(ProfileRowContext ctx, MissionProfileLine line, int depth, string parentKey,
            ProfileEvent foldedEva = null)
        {
            ctx.EmittedLines.Add(line.LineId ?? "");
            PhasePlan plan = line.Plan;
            string key = UniqueKey(ctx, LineKeyPrefix + line.LineId);
            ProfilePhase lone = LoneGenericEvaPhase(line);
            double startUT = foldedEva != null ? foldedEva.UT : plan.StartUT;
            var header = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Line, Depth = depth, Key = key, ParentKey = parentKey,
                HasCaret = true, LineId = line.LineId, UT = startUT,
                Time = TimeCell(ctx, startUT),
                Element = LineElement(line),
                Location = LineLocation(line),
                Duration = ctx.Duration(plan.EndUT - plan.StartUT),
                Result = ProfileLabels.Outcome(plan),
                IsReflown = line.Reflown,
                IsClipped = line.ExcludedSpans.Count > 0,
            };
            SetRecorded(header, plan.SpentRecorded, plan.LeftAtEnd, plan.SpentUnknown);
            if (lone != null)
            {
                // What the dropped phase row said that the header does not: its Spent / Left
                // (the same figures for a one-phase line, filled only where the line's are
                // missing) and its inferred mark. Its hover's extras go to the header's hover.
                if (!header.HasSpent && !double.IsNaN(lone.SpentRecorded)) SetRecorded(header, lone.SpentRecorded, double.NaN);
                if (string.IsNullOrEmpty(header.Left) && !double.IsNaN(lone.LeftAtEnd)) SetRecorded(header, double.NaN, lone.LeftAtEnd);
                header.IsInferred = lone.LastOrbit.Tier == ProfileEvidenceTier.Inferred;
            }
            header.Hover = LineHover(ctx, line, lone);
            if (foldedEva != null && foldedEva.Predicted && !header.Hover.Contains(PredictedSentence))
                header.Hover += " " + PredictedSentence;
            ctx.Profile.Rows.Add(header);
            bool hasTopPhase = PlaceOtherMissionDocks(ctx, line);
            if (lone != null)
            {
                // The kerbal's one EVA phase would repeat the header (same start, span, place
                // and an empty result): its events hang under the header instead.
                ctx.Profile.LoneEvaPhasesDropped++;
                EmitChildren(ctx, line, lone, depth + 1, key);
                foreach (MissionProfileLine c in line.Children) EmitLineTree(ctx, c, depth + 1, key);
                return;
            }
            foreach (ProfilePhase p in plan.Phases)
            {
                if (p.Kind == ProfilePhaseKind.Prelaunch)
                {
                    foreach (ProfileEvent e in p.Events)
                        if (e.Kind != ProfileEventKind.Launch) EmitEvent(ctx, line, e, p, depth + 1, key);
                    continue;
                }
                EmitPhase(ctx, line, p, depth + 1, key);
            }
            // A line of nothing but a prelaunch: its other-mission rows sit under the header.
            if (!hasTopPhase)
                foreach (ProfileOtherMissionDock d in line.OtherMissionDocks)
                    EmitOtherMissionDock(ctx, line, d, depth + 1, key);
            foreach (MissionProfileLine c in line.Children) EmitLineTree(ctx, c, depth + 1, key);
        }

        private static void EmitPhase(ProfileRowContext ctx, MissionProfileLine line, ProfilePhase p, int depth, string parentKey)
        {
            string key = UniqueKey(ctx, "phase:" + line.LineId + ":" + p.Kind + ":" + p.StartUT.ToString("F1", Ic));
            string label = ProfileLabels.PhaseLabel(p, ctx.LaunchBody, p.Anchor?.RefName);
            var row = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Phase, Depth = depth, Key = key, ParentKey = parentKey, HasCaret = true,
                LineId = line.LineId, UT = p.StartUT, PhaseKind = p.Kind,
                PhaseClass = ProfileElementKinds.ClassOf(p.Kind),
                Time = TimeCell(ctx, p.StartUT),
                Element = label,
                Location = PhaseLocation(p),
                Duration = ctx.Duration(p.Duration),
                Result = PhaseResult(ctx, line, p),
                IsClipped = p.Clipped,
                IsInferred = p.LastOrbit.Tier == ProfileEvidenceTier.Inferred,
                IsUnclassified = p.Kind == ProfilePhaseKind.Unclassified,
            };
            SetRecorded(row, p.SpentRecorded, p.LeftAtEnd, p.SpentUnknown);
            row.Hover = PhaseHover(ctx, line.Plan, p, label, row.Result);
            ctx.Profile.Rows.Add(row);
            EmitChildren(ctx, line, p, depth + 1, key);
        }

        // Events and sub-phases of a phase, in UT order (a sub-phase reads before the events at
        // its own start).
        private static void EmitChildren(ProfileRowContext ctx, MissionProfileLine line, ProfilePhase p, int depth, string key)
        {
            var others = new List<ProfileOtherMissionDock>();
            foreach (ProfileOtherMissionDock d in line.OtherMissionDocks)
                if (ctx.OtherDockPhase.TryGetValue(d, out ProfilePhase owner) && owner == p) others.Add(d);
            int e = 0, s = 0, o = 0;
            while (e < p.Events.Count || s < p.SubPhases.Count || o < others.Count)
            {
                double eventUT = e < p.Events.Count ? p.Events[e].UT : double.PositiveInfinity;
                double subUT = s < p.SubPhases.Count ? p.SubPhases[s].StartUT : double.PositiveInfinity;
                double otherUT = o < others.Count ? others[o].UT : double.PositiveInfinity;
                if (s < p.SubPhases.Count && subUT <= eventUT && subUT <= otherUT)
                    EmitPhase(ctx, line, p.SubPhases[s++], depth, key);
                else if (e < p.Events.Count && eventUT <= otherUT)
                {
                    int run = BurnRunLength(p.Events, e, subUT, otherUT);
                    if (run > 1)
                    {
                        EmitBurnGroup(ctx, line, p, p.Events.GetRange(e, run), depth, key);
                        e += run;
                    }
                    else
                        EmitEvent(ctx, line, p.Events[e++], p, depth, key);
                }
                else
                    EmitOtherMissionDock(ctx, line, others[o++], depth, key);
            }
            // After the line's end, after its End row: what another mission did to this vessel
            // once this recording had stopped.
            if (p != LastTopPhase(line.Plan)) return;
            foreach (ProfileOtherMissionDock d in line.OtherMissionDocks)
                if (ctx.OtherDockPhase.TryGetValue(d, out ProfilePhase owner) && owner == null)
                    EmitOtherMissionDock(ctx, line, d, depth, key);
        }

        /// <summary>
        /// How many burns from <paramref name="start"/> read as one group row: burns of the
        /// same kind (and both in space or both at ground level) that follow each other with
        /// at most <see cref="MissionStructureListBuilder.EngineRunGroupGapSeconds"/> of coast
        /// between one's end and the next one's start, with no other row of the phase between
        /// them. 1 when the event is not such a burn. Pure.
        /// </summary>
        internal static int BurnRunLength(List<ProfileEvent> events, int start, double nextSubPhaseUT,
            double nextOtherRowUT)
        {
            if (events == null || start < 0 || start >= events.Count) return 0;
            ProfileEvent first = events[start];
            if (first.Kind != ProfileEventKind.Burn) return 1;
            int n = 1;
            double end = BurnEnd(first);
            for (int j = start + 1; j < events.Count; j++)
            {
                ProfileEvent b = events[j];
                if (b.Kind != ProfileEventKind.Burn || b.BurnKind != first.BurnKind || b.FloorBurn != first.FloorBurn)
                    break;
                if (b.UT >= nextSubPhaseUT || b.UT > nextOtherRowUT) break;
                if (b.UT - end > MissionStructureListBuilder.EngineRunGroupGapSeconds) break;
                n++;
                end = Math.Max(end, BurnEnd(b));
            }
            return n;
        }

        private static double BurnEnd(ProfileEvent e)
        {
            if (!double.IsNaN(e.EndUT)) return e.EndUT;
            return e.UT + (double.IsNaN(e.BurnSeconds) ? 0 : e.BurnSeconds);
        }

        // A group of burns: one row with the burns' summed engine time and fuel and the last
        // burn's result, its caret closed; each burn's own row under it.
        private static void EmitBurnGroup(ProfileRowContext ctx, MissionProfileLine line, ProfilePhase p,
            List<ProfileEvent> burns, int depth, string parentKey)
        {
            ProfileEvent first = burns[0];
            ProfileEvent last = burns[burns.Count - 1];
            int count = 0;
            double seconds = 0, spent = 0;
            bool spentKnown = true, spentEstimated = false, gap = false, inferred = false;
            foreach (ProfileEvent b in burns)
            {
                count += Math.Max(1, b.MergedBurns);
                if (!double.IsNaN(b.BurnSeconds)) seconds += b.BurnSeconds;
                if (!double.IsNaN(b.SpentRecorded)) spent += b.SpentRecorded;
                else if (!double.IsNaN(b.SpentEstimate)) { spent += b.SpentEstimate; spentEstimated = true; }
                else spentKnown = false;
                if (!b.FloorBurn && !b.After.IsKnown
                    && !(b.InnerFiring && b.BurnKind != ProfileBurnKind.Unknown))
                    gap = true;
                if (b.After.Tier == ProfileEvidenceTier.Inferred || b.Before.Tier == ProfileEvidenceTier.Inferred)
                    inferred = true;
            }
            string label = ProfileLabels.BurnGroupLabel(first.BurnKind, count);
            string key = UniqueKey(ctx, "burns:" + line.LineId + ":" + first.BurnKind + ":" + first.UT.ToString("F2", Ic));
            var row = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Event, Depth = depth, Key = key, ParentKey = parentKey,
                HasCaret = true, StartsCollapsed = true, LineId = line.LineId, UT = first.UT,
                EventKind = ProfileEventKind.Burn, BurnKind = first.BurnKind,
                Time = TimeCell(ctx, first.UT),
                Element = label,
                Location = EventLocation(first, p),
                Duration = ctx.Duration(seconds),
                Result = EventResult(line, last),
                IsInferred = inferred,
                HasDataGap = gap || !spentKnown,
            };
            if (spentKnown)
            {
                row.Spent = (spentEstimated ? ProfileLabels.EstimateMark : "") + ProfileLabels.DeltaV(spent);
                row.SpentIsEstimate = spentEstimated;
                row.HasSpent = true;
            }
            else
                row.Spent = ProfileLabels.Missing;
            if (!double.IsNaN(last.LeftRecorded)) row.Left = ProfileLabels.DeltaV(last.LeftRecorded);
            row.Hover = ProfileLabels.BurnGroupHover(label, count, seconds, BurnEnd(last) - first.UT,
                spentKnown ? row.Spent : null, ctx.Request.Calendar);
            ctx.Profile.Rows.Add(row);
            if (last.After.IsKnown)
            {
                var hover = new StringBuilder(row.Hover);
                AppendOrbitAfter(hover, line, last);
                row.Hover = hover.ToString();
            }
            foreach (ProfileEvent b in burns) EmitEvent(ctx, line, b, p, depth + 1, key);
        }

        private static ProfilePhase LastTopPhase(PhasePlan plan)
        {
            for (int i = plan.Phases.Count - 1; i >= 0; i--)
                if (plan.Phases[i].Kind != ProfilePhaseKind.Prelaunch) return plan.Phases[i];
            return null;
        }

        // Which phase each Docked by another mission row of the line sits in: the deepest phase
        // whose span covers its instant (before the first phase: the first; past the line's
        // end: none, drawn after the End row). False when the line has no top-level phase.
        private static bool PlaceOtherMissionDocks(ProfileRowContext ctx, MissionProfileLine line)
        {
            var tops = new List<ProfilePhase>();
            foreach (ProfilePhase p in line.Plan.Phases)
                if (p.Kind != ProfilePhaseKind.Prelaunch) tops.Add(p);
            if (tops.Count == 0) return false;
            foreach (ProfileOtherMissionDock d in line.OtherMissionDocks)
                ctx.OtherDockPhase[d] = d.AfterLineEnd ? null : CoveringPhase(tops, d.UT);
            return true;
        }

        private static ProfilePhase CoveringPhase(List<ProfilePhase> phases, double ut)
        {
            ProfilePhase owner = phases[0];
            for (int i = 0; i < phases.Count; i++)
            {
                if (ut >= phases[i].StartUT && (ut < phases[i].EndUT || i == phases.Count - 1))
                {
                    owner = phases[i];
                    break;
                }
            }
            foreach (ProfilePhase sub in owner.SubPhases)
                if (ut >= sub.StartUT && ut < sub.EndUT) return CoveringPhase(new List<ProfilePhase> { sub }, ut);
            return owner;
        }

        // A dock another mission recorded onto this vessel: named, never expanded (no caret,
        // no child line, no partner phases).
        private static void EmitOtherMissionDock(ProfileRowContext ctx, MissionProfileLine line, ProfileOtherMissionDock d,
            int depth, string parentKey)
        {
            string label = ProfileLabels.OtherMissionDockLabel(d);
            string kind = d.IsUndock ? "undock" : "dock";
            var row = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Event, Depth = depth, ParentKey = parentKey, HasCaret = false,
                Key = UniqueKey(ctx, "other:" + line.LineId + ":" + kind + ":" + d.UT.ToString("F2", Ic)),
                LineId = line.LineId, UT = d.UT,
                EventKind = d.IsUndock ? ProfileEventKind.Undocking
                    : d.ClaimType == BranchPointType.Board ? ProfileEventKind.Board : ProfileEventKind.Docking,
                Time = TimeCell(ctx, d.UT),
                Element = label,
                Result = d.AfterLineEnd ? "not recorded here" : "",
                IsOtherMission = true,
                IsAfterLineEnd = d.AfterLineEnd,
            };
            row.Hover = ProfileLabels.OtherMissionDockHover(d, label);
            ctx.Profile.Rows.Add(row);
            ctx.Profile.OtherMissionEvents++;
        }

        private static void EmitEvent(ProfileRowContext ctx, MissionProfileLine line, ProfileEvent e, ProfilePhase phase,
            int depth, string parentKey)
        {
            // The Docked phase row is the dock itself: no second row for the same instant.
            if (e.Kind == ProfileEventKind.Docking && phase.Kind == ProfilePhaseKind.Docked
                && Math.Abs(e.UT - phase.StartUT) < 1e-6)
                return;
            if (ctx.Breakups.TryGetValue(line, out ProfileBreakup breakup) && breakup.Events.Contains(e))
            {
                if (e == breakup.First) EmitBreakup(ctx, line, breakup, phase, depth, parentKey);
                return;
            }
            string name = e.Anchor?.RefName;
            string label = ProfileLabels.EventLabel(e, name, line.Plan.EndBody,
                ctx.Request.Calendar);
            string key = UniqueKey(ctx, "event:" + line.LineId + ":" + e.Kind + ":" + e.UT.ToString("F2", Ic));
            MissionProfileLine child = ChildLineOf(line, e);
            if (e.Kind == ProfileEventKind.Eva && child != null && child.IsPerson
                && !ctx.EmittedLines.Contains(child.LineId ?? ""))
            {
                // Rule R4: the EVA event and the kerbal's header would both read `EVA: <name>` at
                // the same instant, so the header is drawn in the event's place and stands for
                // both. Separations, undocks and breakups keep their event row and header.
                ctx.Profile.EvasFolded++;
                EmitLine(ctx, child, depth, parentKey, e);
                return;
            }
            bool quietPart = e.Kind == ProfileEventKind.PartPlaced && IsQuietPlacedPart(child);
            var row = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Event, Depth = depth, Key = key, ParentKey = parentKey,
                HasCaret = child != null && !quietPart, LineId = line.LineId, UT = e.UT, EventKind = e.Kind,
                BurnKind = e.Kind == ProfileEventKind.Burn ? e.BurnKind : (ProfileBurnKind?)null,
                Time = TimeCell(ctx, e.UT),
                Element = label,
                Location = EventLocation(e, phase),
                Duration = e.Kind == ProfileEventKind.Burn ? ctx.Duration(e.BurnSeconds) : "",
                Result = EventResult(line, e),
                IsReflown = e.Kind == ProfileEventKind.Reflown,
            };
            FillEventNumbers(row, e);
            row.Hover = EventHover(ctx, line, e, label);
            if (quietPart)
            {
                // The part's line would repeat this row three times (its header, one surface
                // stay, its End): the event row carries the part's outcome instead, and keeps the
                // kerbal's line, so a jump from it keeps watching the kerbal. Marked emitted so
                // the parent's trailing child walk does not draw the part's line after all.
                ctx.EmittedLines.Add(child.LineId ?? "");
                ctx.Profile.QuietPlacedParts++;
                row.FoldedLineIds.Add(child.LineId);
                row.Result = QuietPartResult(child.Plan, phase);
                row.Hover = row.Hover + " " + row.Result + ". " + ProfileLabels.QuietPartSentence;
                ctx.Profile.Rows.Add(row);
                return;
            }
            ctx.Profile.Rows.Add(row);
            if (child != null) EmitLineTree(ctx, child, depth + 1, key);
        }

        /// <summary>
        /// A placed ground part that did nothing after its placement (rule R1 of the 2026-12-19
        /// profile cleanup): a drawn line of one surface stay with no sub-phases, no event but its
        /// End, a Landed or Splashed end, nothing clipped or flown again, no other mission's dock
        /// and no drawn line under it. Such a part is drawn as its Part placed row alone. Pure.
        /// </summary>
        internal static bool IsQuietPlacedPart(MissionProfileLine part)
        {
            PhasePlan plan = part?.Plan;
            if (plan == null || plan.Phases.Count != 1) return false;
            if (plan.Terminal != TerminalState.Landed && plan.Terminal != TerminalState.Splashed) return false;
            if (part.IsPerson || part.Reflown || part.ExcludedSpans.Count > 0 || part.OtherMissionDocks.Count > 0)
                return false;
            ProfilePhase stay = plan.Phases[0];
            if (stay.Kind != ProfilePhaseKind.SurfaceStay || stay.SubPhases.Count > 0 || stay.Clipped) return false;
            foreach (ProfileEvent ev in stay.Events)
                if (ev.Kind != ProfileEventKind.End) return false;
            return !HasDrawnDescendant(part);
        }

        private static bool HasDrawnDescendant(MissionProfileLine line)
        {
            foreach (MissionProfileLine c in line.Children)
                if ((c.Plan != null && c.Plan.Phases.Count > 0) || HasDrawnDescendant(c)) return true;
            return false;
        }

        // "Landed", or "Landed, Duna" when the part ended on another body than the phase the
        // placement sits in (the row's Location stays empty on the phase's own body).
        private static string QuietPartResult(PhasePlan plan, ProfilePhase placedIn)
        {
            string body = plan.EndBody;
            if (placedIn != null && string.Equals(body, placedIn.Body, StringComparison.Ordinal)) body = null;
            return ProfileLabels.Outcome(plan.Terminal, body, plan.EndsEscaping);
        }

        /// <summary>
        /// A kerbal line's one phase that would only repeat its header (rule R3 of the 2026-12-19
        /// profile cleanup, widened by R4 on 2026-12-20): a person line whose plan is exactly one
        /// <c>EVA</c> or <c>On the surface (EVA)</c> phase with no sub-phases, not clipped. Its
        /// row would repeat the header (the header's Location already names the body and its
        /// hover says the EVA stayed on the surface), so the builder drops it and hangs its events
        /// under the header. <c>Jetpack flight</c> is kept: its result (the height reached) says
        /// what the header does not. Null otherwise. Pure.
        /// </summary>
        internal static ProfilePhase LoneGenericEvaPhase(MissionProfileLine line)
        {
            PhasePlan plan = line?.Plan;
            if (plan == null || !line.IsPerson || plan.Phases.Count != 1) return null;
            ProfilePhase p = plan.Phases[0];
            // An inferred orbit tier is no reason to keep it: an EVA phase shows no orbit,
            // neither in its cells nor in its hover.
            if (p.Kind != ProfilePhaseKind.Eva && p.Kind != ProfilePhaseKind.EvaSurface) return null;
            if (p.SubPhases.Count > 0 || p.Clipped) return null;
            return p;
        }

        private static MissionProfileLine ChildLineOf(MissionProfileLine line, ProfileEvent e)
        {
            if (e.Anchor == null || string.IsNullOrEmpty(e.Anchor.Ref) || e.Anchor.Collapsed) return null;
            if (e.Kind != ProfileEventKind.Separation && e.Kind != ProfileEventKind.Eva
                && e.Kind != ProfileEventKind.Breakup && e.Kind != ProfileEventKind.Undocking
                && e.Kind != ProfileEventKind.PartPlaced)
                return null;
            foreach (MissionProfileLine c in line.Children)
                if (string.Equals(c.LineId, e.Anchor.Ref, StringComparison.Ordinal) && c.Plan != null && c.Plan.Phases.Count > 0)
                    return c;
            return null;
        }

        private static string UniqueKey(ProfileRowContext ctx, string key)
        {
            ctx.KeyUse.TryGetValue(key, out int n);
            ctx.KeyUse[key] = n + 1;
            return n == 0 ? key : key + "#" + n.ToString(Ic);
        }

        // ------------------------------------------------------------------ cells

        // The first timed row shows the launch date (the Log's formatter); every other row the
        // mission clock, floored, in the request's days and years; child lines keep the mission clock.
        private static string TimeCell(ProfileRowContext ctx, double ut)
        {
            if (!ctx.FirstTimedRowDone)
            {
                ctx.FirstTimedRowDone = true;
                Func<double, string> date = ctx.Request.DateFormatter;
                return date != null ? (date(ut) ?? "") : ut.ToString("F0", Ic);
            }
            return ctx.Elapsed(ut);
        }

        private static string LineElement(MissionProfileLine line)
        {
            if (line.IsPerson) return "EVA: " + line.Name;
            if (line.CrewNames.Count == 0) return line.Name ?? "";
            var first = new List<string>();
            foreach (string c in line.CrewNames) first.Add(FirstName(c));
            return (line.Name ?? "") + " (" + string.Join(", ", first.ToArray()) + ")";
        }

        // The line's final composition, the CompositionLabel the Missions tab's vessel-row
        // tooltip shows ("pod x1, crew x2"): the last interval of the line's row, or, on a
        // re-flown line, of the fork's row the Re-Fly bridge drew into it (the flown-again path
        // is what the line ends on). Null for a kerbal (its label is its name).
        internal static string FinalComposition(MissionProfile profile, MissionProfileLine line)
        {
            if (line?.Row == null || line.IsPerson) return null;
            MissionCompositionNode fork = null;
            if (profile != null && line.Reflown)
            {
                foreach (MissionProfileLine l in MissionProfileLineBuilder.All(profile.Lines))
                {
                    if (l.Row == null || !string.Equals(l.MergedIntoLineId, line.LineId, StringComparison.Ordinal))
                        continue;
                    MissionCompositionNode end = LastInterval(l.Row);
                    if (end != null && (fork == null || end.EndUT > fork.EndUT)) fork = end;
                }
            }
            return (fork ?? LastInterval(line.Row))?.CompositionLabel;
        }

        private static MissionCompositionNode LastInterval(MissionVesselRow row)
            => row.Intervals.Count > 0 ? row.Intervals[row.Intervals.Count - 1] : null;

        internal static string FirstName(string kerbal)
        {
            if (string.IsNullOrEmpty(kerbal)) return "";
            int space = kerbal.IndexOf(' ');
            return space > 0 ? kerbal.Substring(0, space) : kerbal;
        }

        private static string LineLocation(MissionProfileLine line)
        {
            Recording first = line.Pieces.Count > 0 ? line.Pieces[0] : null;
            if (first == null) return "";
            string body = first.StartBodyName ?? MissionPhaseAnalyzerBodyOf(first);
            if (!string.IsNullOrEmpty(first.LaunchSiteName) && line.ParentLineId == null)
                return StructureLocationFormatter.BodyBiome(body, first.LaunchSiteName);
            return string.IsNullOrEmpty(body) ? "" : body;
        }

        // Where a phase is flown, never a repeat of its label: a transfer reads body to body,
        // a surface stay names its biome.
        private static string PhaseLocation(ProfilePhase p)
        {
            if (p.Kind == ProfilePhaseKind.Transfer && !string.IsNullOrEmpty(p.TargetBody))
                return (p.Body ?? "") + ProfileLabels.Arrow + p.TargetBody;
            return p.Body ?? "";
        }

        // An event shows a location only when it differs from its phase's or names a biome.
        private static string EventLocation(ProfileEvent e, ProfilePhase phase)
        {
            string body = e.Kind == ProfileEventKind.SoiExit ? (e.After.Body ?? e.Body) : e.Body;
            string biome = e.Biome ?? (e.Anchor != null ? e.Anchor.Biome : null);
            bool namesBiome = !string.IsNullOrEmpty(biome)
                && (e.Kind == ProfileEventKind.Touchdown || e.Kind == ProfileEventKind.Splashdown
                    || e.Kind == ProfileEventKind.End || e.Kind == ProfileEventKind.Recovered);
            string where = namesBiome ? StructureLocationFormatter.BodyBiome(body, biome) : body;
            if (string.IsNullOrEmpty(where)) return "";
            return string.Equals(where, PhaseLocation(phase), StringComparison.Ordinal) ? "" : where;
        }

        // spentUnknown: an engine burned and its Spent is not known (8.1), which reads `-`; an
        // empty cell means nothing was spent.
        private static void SetRecorded(MissionProfileRow row, double spent, double left, bool spentUnknown = false)
        {
            if (!double.IsNaN(spent))
            {
                row.Spent = ProfileLabels.DeltaV(spent);
                row.HasSpent = true;
            }
            else if (spentUnknown) row.Spent = ProfileLabels.Missing;
            if (!double.IsNaN(left)) row.Left = ProfileLabels.DeltaV(left);
        }

        private static void FillEventNumbers(MissionProfileRow row, ProfileEvent e)
        {
            if (e.Kind == ProfileEventKind.StageSeparation)
            {
                if (!double.IsNaN(e.LeftRecorded)) row.Left = ProfileLabels.DeltaV(e.LeftRecorded);
                return;
            }
            if (e.Kind != ProfileEventKind.Burn) return;
            if (!double.IsNaN(e.SpentRecorded))
            {
                SetRecorded(row, e.SpentRecorded, e.LeftRecorded);
            }
            else if (!double.IsNaN(e.SpentEstimate))
            {
                row.Spent = ProfileLabels.EstimateMark + ProfileLabels.DeltaV(e.SpentEstimate);
                row.SpentIsEstimate = true;
                row.HasSpent = true;
            }
            else
            {
                row.Spent = ProfileLabels.Missing;
                row.HasDataGap = true;
            }
            if (!e.FloorBurn && !e.After.IsKnown) row.HasDataGap = true;
            row.IsInferred = e.After.Tier == ProfileEvidenceTier.Inferred || e.Before.Tier == ProfileEvidenceTier.Inferred;
        }

        private static string PhaseResult(ProfileRowContext ctx, MissionProfileLine line, ProfilePhase p)
        {
            switch (p.Kind)
            {
                case ProfilePhaseKind.Ascent:
                    return AscentResult(p);
                case ProfilePhaseKind.Transfer:
                    return TransferResult(line, p);
                case ProfilePhaseKind.Reentry:
                    return ReentryResult(p);
                case ProfilePhaseKind.Docked:
                    return p.Anchor != null && p.Anchor.OwnShipAbsorbed
                        ? "own ship absorbed into the partner" : "partner absorbed";
                case ProfilePhaseKind.SuborbitalHop:
                case ProfilePhaseKind.Flight:
                case ProfilePhaseKind.AtmosphericFlyby:
                case ProfilePhaseKind.JetpackFlight:
                    return double.IsNaN(p.MaxAltitude) ? "" : "reached " + ProfileLabels.Distance(p.MaxAltitude);
                case ProfilePhaseKind.Flyby:
                    return double.IsNaN(p.ClosestAltitude) ? "" : "closest " + ProfileLabels.Distance(p.ClosestAltitude);
                case ProfilePhaseKind.Drive:
                    return double.IsNaN(p.DriveDistance) ? "" : ProfileLabels.Distance(p.DriveDistance) + " driven";
                case ProfilePhaseKind.Unclassified:
                    return p.UnclassifiedReason ?? "";
                case ProfilePhaseKind.Rendezvous:
                case ProfilePhaseKind.SurfaceStay:
                case ProfilePhaseKind.EvaSurface:
                case ProfilePhaseKind.Eva:
                case ProfilePhaseKind.Descent:
                case ProfilePhaseKind.Deorbit:
                    return "";
                default:
                    return p.LastOrbit.IsKnown ? ProfileLabels.OrbitResult(p.LastOrbit, double.NaN) : "";
            }
        }

        // "to 70 km, Ap 80 km": the altitude the ascent left the atmosphere at and the
        // apoapsis of the orbit it left on.
        private static string AscentResult(ProfilePhase p)
        {
            if (p.Rule == MissionPhaseAnalyzer.RuleAbortedAscent)
                return double.IsNaN(p.MaxAltitude) ? "" : "reached " + ProfileLabels.Distance(p.MaxAltitude);
            var parts = new List<string>();
            if (!double.IsNaN(p.ExitAltitude)) parts.Add("to " + ProfileLabels.Distance(p.ExitAltitude));
            if (p.LastOrbit.HasShape && !double.IsInfinity(p.LastOrbit.ApoapsisAltitude))
                parts.Add("Ap " + ProfileLabels.Distance(p.LastOrbit.ApoapsisAltitude));
            return string.Join(", ", parts.ToArray());
        }

        private static string TransferResult(MissionProfileLine line, ProfilePhase p)
        {
            ProfilePhase next = NextPhase(line.Plan, p);
            if (next != null && next.Kind == ProfilePhaseKind.Orbit)
            {
                string orbit = ProfileLabels.OrbitName(next.Body);
                return next.FirstOrbit.Tier == ProfileEvidenceTier.Inferred
                    ? ProfileLabels.About(next.FirstOrbit.HeldAltitude) + " " + orbit : orbit;
            }
            if (p.LastOrbit.HasShape) return "Pe " + ProfileLabels.Distance(p.LastOrbit.PeriapsisAltitude);
            return "";
        }

        private static ProfilePhase NextPhase(PhasePlan plan, ProfilePhase p)
        {
            int i = plan.Phases.IndexOf(p);
            return i >= 0 && i + 1 < plan.Phases.Count ? plan.Phases[i + 1] : null;
        }

        private static string ReentryResult(ProfilePhase p)
        {
            int skips = 0;
            foreach (ProfileEvent e in p.Events) if (e.Kind == ProfileEventKind.Skip) skips++;
            switch (p.Rule)
            {
                case MissionPhaseAnalyzer.RuleSkipEntry:
                    return "skip entry (" + skips.ToString(Ic) + (skips == 1 ? " skip)" : " skips)");
                case MissionPhaseAnalyzer.RuleBrakeThenLand: return "after braking passes";
                default: return "direct entry";
            }
        }

        private const string CoastToSurfaceText = "falling (coast to the surface)";

        private static bool CoastsToTheSurface(ProfileEvent e)
            => (e.BurnKind == ProfileBurnKind.Deorbit || e.BurnKind == ProfileBurnKind.Landing)
               && e.After.Tier == ProfileEvidenceTier.Structural && e.After.Periapsis == ProfilePeriapsis.SubSurface;

        private static string EventResult(MissionProfileLine line, ProfileEvent e)
        {
            switch (e.Kind)
            {
                case ProfileEventKind.Burn:
                    if (e.FloorBurn) return "";
                    if (CoastsToTheSurface(e)) return CoastToSurfaceText;
                    return ProfileLabels.OrbitResult(e.After, EncounterPeriapsis(line.Plan, e));
                case ProfileEventKind.SoiEntry:
                    return e.After.HasShape ? "Pe " + ProfileLabels.Distance(e.After.PeriapsisAltitude) : "";
                case ProfileEventKind.SoiExit:
                    return e.After.HasShape ? ProfileLabels.ApPe(e.After) : "";
                case ProfileEventKind.Touchdown:
                    return double.IsNaN(e.SurfaceAltitude) ? "landed" : "landed " + ProfileLabels.Distance(e.SurfaceAltitude);
                case ProfileEventKind.Splashdown:
                    return "splashed";
                case ProfileEventKind.Docking:
                    return e.Anchor != null && e.Anchor.OwnShipAbsorbed ? "own ship absorbed into the partner" : "partner absorbed";
                case ProfileEventKind.Undocking:
                    return "own ship resumes";
                default:
                    return "";
            }
        }

        // The periapsis around the encountered body, from the first stored or measured orbit after the SOI
        // entry the burn leads to.
        private static double EncounterPeriapsis(PhasePlan plan, ProfileEvent burn)
        {
            if (string.IsNullOrEmpty(burn.After.Encounter)) return double.NaN;
            ProfileEvent first = null;
            foreach (ProfileEvent e in AllEvents(plan.Phases))
                if (e.UT > burn.UT && (e.Kind == ProfileEventKind.SoiEntry || e.Kind == ProfileEventKind.SoiExit)
                    && e.After.HasShape
                    && string.Equals(e.After.Body, burn.After.Encounter, StringComparison.Ordinal)
                    && (first == null || e.UT < first.UT))
                    first = e;
            return first != null ? first.After.PeriapsisAltitude : double.NaN;
        }
    }
}
