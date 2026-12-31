using System;
using System.Collections.Generic;
using System.Text;

namespace Parsek
{
    // The hover sentences of section 2.4 and the Summary block of section 3 (bodies and
    // landing sites, crew and EVA time, career results, craft facts).
    internal static partial class MissionProfileBuilder
    {
        internal const string ExcludedSentence =
            "Part of this span is not in the mission: excluded on the Missions tab (Advanced).";

        // 4.9 conclusion 5: what the recording did not fly, read from the orbit predicted when
        // it stopped.
        internal const string PredictedSentence =
            "Predicted: the recording stopped before this; read from the orbit predicted then.";

        internal static string PredictedTailSentence(double seconds,
            GameCalendar calendar = default(GameCalendar))
            => "The last " + ProfileLabels.Duration(seconds, calendar)
               + " is predicted: the recording stopped; read from the orbit predicted then.";

        // ------------------------------------------------------------------ hovers

        // The header of a kerbal line whose one surface phase row was left out (rule R4) says
        // where the dropped row did.
        internal const string SurfaceEvaSentence = "On the surface the whole EVA.";

        // lonePhase: the line's one EVA phase whose row rule R3 left out (section 3); the
        // header then counts no phase row and carries that phase's hover extras.

        private static string LineHover(ProfileRowContext ctx, MissionProfileLine line, ProfilePhase lonePhase = null)
        {
            PhasePlan plan = line.Plan;
            var sb = new StringBuilder();
            sb.Append(line.IsPerson ? "EVA: " + line.Name : line.Name ?? "").Append(": ");
            if (line.ParentLineId == null) sb.Append("launched");
            else sb.Append(StartWord(line.StartEvent)).Append(" at ").Append(ctx.Elapsed(plan.StartUT));
            if (lonePhase == null)
            {
                int phases = CountPhases(plan.Phases);
                sb.Append("; ").Append(phases.ToString(Ic)).Append(phases == 1 ? " phase" : " phases");
            }
            string outcome = ProfileLabels.Outcome(plan);
            if (!string.IsNullOrEmpty(outcome)) sb.Append("; ends ").Append(outcome);
            sb.Append('.');
            string aboard = FinalComposition(ctx.Profile, line);
            if (!string.IsNullOrEmpty(aboard)) sb.Append(" Aboard: ").Append(aboard).Append('.');
            if (line.Reflown) sb.Append(' ').Append(ReflownSentence(ctx, line.ReflownUT));
            if (line.ExcludedSpans.Count > 0) sb.Append(' ').Append(ExcludedSentence);
            if (lonePhase != null && lonePhase.Kind == ProfilePhaseKind.EvaSurface) sb.Append(' ').Append(SurfaceEvaSentence);
            if (lonePhase != null) AppendPhaseExtras(sb, lonePhase, ctx.Request.Calendar);
            return sb.ToString();
        }

        // The counts and the predicted-time sentence of a phase's hover (PhaseHover), for a
        // header that stands in for a phase row left out.
        internal static void AppendPhaseExtras(StringBuilder sb, ProfilePhase p,
            GameCalendar calendar = default(GameCalendar))
        {
            int burns = 0, evas = 0, flags = 0;
            foreach (ProfileEvent e in p.Events)
            {
                if (e.Kind == ProfileEventKind.Burn) burns += e.MergedBurns;
                if (e.Kind == ProfileEventKind.Eva) evas++;
                if (e.Kind == ProfileEventKind.FlagPlanted) flags++;
            }
            var parts = new List<string>();
            if (burns > 0) parts.Add(burns.ToString(Ic) + (burns == 1 ? " burn" : " burns"));
            if (evas > 0) parts.Add(evas.ToString(Ic) + (evas == 1 ? " EVA" : " EVAs"));
            if (flags > 0) parts.Add(flags.ToString(Ic) + (flags == 1 ? " flag planted" : " flags planted"));
            if (parts.Count > 0) sb.Append(' ').Append(char.ToUpperInvariant(parts[0][0])).Append(parts[0].Substring(1))
                .Append(parts.Count > 1 ? ", " + string.Join(", ", parts.GetRange(1, parts.Count - 1).ToArray()) : "").Append('.');
            if (p.PredictedSeconds > 0)
                sb.Append(' ').Append(p.PredictedSeconds >= p.Duration - 1e-6 ? PredictedSentence
                    : PredictedTailSentence(p.PredictedSeconds, calendar));
        }

        private static string StartWord(string startEvent)
        {
            switch (startEvent)
            {
                case "Decoupled": return "separated (decoupled)";
                case "Undocked": return "undocked";
                case "EVA": return "went on EVA";
                case "Broke off": return "broke off";
                case "Broke up": return "survived a breakup";
                default: return string.IsNullOrEmpty(startEvent) ? "started" : startEvent.ToLowerInvariant();
            }
        }

        private static string ReflownSentence(ProfileRowContext ctx, double ut)
            => MissionCountingFlight.FlownAgainText + " (Re-Fly at " + ctx.Elapsed(ut)
               + "). The first attempt is not shown.";

        private static string PhaseHover(ProfileRowContext ctx, PhasePlan plan, ProfilePhase p, string label, string result)
        {
            var sb = new StringBuilder(label).Append(": ").Append(ctx.Duration(p.Duration));
            string first = OrbitText(p.FirstOrbit), last = OrbitText(p.LastOrbit);
            if (!ShowsOrbitInHover(p.Kind))
            {
                if (!string.IsNullOrEmpty(result)) sb.Append(", ").Append(result);
            }
            else if (!string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(last) && first != last)
                sb.Append(", ").Append(first).Append(" then ").Append(last);
            else if (!string.IsNullOrEmpty(last))
                sb.Append(", ").Append(last);
            string end = PhaseEndWords(p, result);
            if (!string.IsNullOrEmpty(end)) sb.Append(", ").Append(end);
            int burns = 0, evas = 0, flags = 0;
            foreach (ProfileEvent e in p.Events)
            {
                if (e.Kind == ProfileEventKind.Burn) burns += e.MergedBurns;
                if (e.Kind == ProfileEventKind.Eva) evas++;
                if (e.Kind == ProfileEventKind.FlagPlanted) flags++;
            }
            if (burns > 0) sb.Append(", ").Append(burns.ToString(Ic)).Append(burns == 1 ? " burn" : " burns");
            if (evas > 0) sb.Append(", ").Append(evas.ToString(Ic)).Append(evas == 1 ? " EVA" : " EVAs");
            if (flags > 0) sb.Append(", ").Append(flags.ToString(Ic)).Append(flags == 1 ? " flag planted" : " flags planted");
            sb.Append('.');
            string joined = JoinedSentence(plan, p);
            if (!string.IsNullOrEmpty(joined)) sb.Append(' ').Append(joined);
            if (p.PredictedSeconds > 0)
                sb.Append(' ').Append(p.PredictedSeconds >= p.Duration - 1e-6 ? PredictedSentence
                    : PredictedTailSentence(p.PredictedSeconds, ctx.Request.Calendar));
            if (p.Clipped) sb.Append(' ').Append(ExcludedSentence);
            return sb.ToString();
        }

        // How far a joined span may miss a phase's edge and still hold the whole phase: a dock and
        // the section edge beside it are read from different events.
        private const double JoinedEdgeSeconds = 1.0;

        /// <summary>What the hover of a phase flown docked to another ship says of it: joined for
        /// the whole phase, or for part of it. Empty for a Docked phase, whose row names the
        /// partner, and for a phase no dock reaches into. Pure.</summary>
        internal static string JoinedSentence(PhasePlan plan, ProfilePhase p)
        {
            if (plan == null || p == null || p.Kind == ProfilePhaseKind.Docked) return "";
            var whole = new List<string>();
            var part = new List<string>();
            foreach (ProfileJoinedSpan s in plan.JoinedSpans)
            {
                if (Math.Min(s.EndUT, p.EndUT) - Math.Max(s.StartUT, p.StartUT) <= JoinedEdgeSeconds) continue;
                bool all = s.StartUT <= p.StartUT + JoinedEdgeSeconds && s.EndUT >= p.EndUT - JoinedEdgeSeconds;
                string name = string.IsNullOrEmpty(s.Partner) ? "another ship" : s.Partner;
                List<string> into = all ? whole : part;
                if (!into.Contains(name)) into.Add(name);
            }
            part.RemoveAll(whole.Contains);
            string text = whole.Count > 0 ? "Flown docked together with " + string.Join(" and ", whole.ToArray()) + "." : "";
            if (part.Count > 0)
                text += (text.Length > 0 ? " " : "") + "Docked together with " + string.Join(" and ", part.ToArray()) + " for part of it.";
            return text;
        }

        private static bool ShowsOrbitInHover(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Orbit || k == ProfilePhaseKind.Circularization || k == ProfilePhaseKind.Transfer
               || k == ProfilePhaseKind.Rendezvous || k == ProfilePhaseKind.Aerocapture
               || k == ProfilePhaseKind.Aerobraking || k == ProfilePhaseKind.Injection || k == ProfilePhaseKind.Docked;

        private static string OrbitText(ProfileOrbit o)
        {
            if (!o.IsKnown) return "";
            if (o.Tier == ProfileEvidenceTier.Inferred) return ProfileLabels.About(o.HeldAltitude);
            if (!o.HasShape) return "";
            string shape = o.Kind == ProfileOrbitKind.InOrbit ? ProfileLabels.OrbitShape(o) : ProfileLabels.ApPe(o);
            return o.IsMeasuredOnly ? shape + " (" + ProfileLabels.MeasuredWording + ")" : shape;
        }

        // What MissionProfileRow.Result says of a phase whose hover shows its orbits and those
        // orbit texts do not: where a transfer arrives, that the last orbit escapes, falls or
        // meets a body. A dock's label names its partner already.
        private static string PhaseEndWords(ProfilePhase p, string result)
        {
            if (!ShowsOrbitInHover(p.Kind) || p.Kind == ProfilePhaseKind.Rendezvous
                || p.Kind == ProfilePhaseKind.Docked) return "";
            if (p.Kind == ProfilePhaseKind.Transfer)
                // A transfer no orbit follows results in its last orbit's periapsis, said already.
                return string.IsNullOrEmpty(result) || result.StartsWith("Pe ", StringComparison.Ordinal) ? "" : "into " + result;
            ProfileOrbit o = p.LastOrbit;
            if (!o.IsKnown || o.Tier == ProfileEvidenceTier.Inferred) return "";
            if (!string.IsNullOrEmpty(o.Encounter) && o.DirectEncounter && !o.EncounterIsExit)
                return o.Encounter + " encounter";
            if (!o.HasShape)
                return o.Kind == ProfileOrbitKind.Falling ? "falling"
                    : o.Kind == ProfileOrbitKind.Leaving ? "leaving" : "";
            return o.EncounterIsExit || (o.Energy == ProfileOrbitEnergy.Escaping && double.IsInfinity(o.ApoapsisAltitude))
                ? "escape" : "";
        }

        private static string EventHover(ProfileRowContext ctx, MissionProfileLine line, ProfileEvent e, string label)
        {
            string hover = FlownEventHover(ctx, line, e, label);
            return e.Predicted ? hover + " " + PredictedSentence : hover;
        }

        private static string FlownEventHover(ProfileRowContext ctx, MissionProfileLine line, ProfileEvent e, string label)
        {
            switch (e.Kind)
            {
                case ProfileEventKind.Burn: return BurnHover(ctx, line, e, label);
                case ProfileEventKind.StageSeparation: return StagingHover(e, label);
                case ProfileEventKind.Reflown: return ReflownSentence(ctx, e.UT);
                case ProfileEventKind.FlagPlanted:
                    return ProfileLabels.FlagHover(label, e.Anchor?.Kerbal, e.Anchor?.Body ?? e.Body);
                case ProfileEventKind.Eva:
                    if (e.Anchor != null && e.Anchor.Collapsed && !double.IsNaN(e.Anchor.EndUT))
                        return (e.Anchor.RefName ?? "The kerbal") + " left the vessel for "
                            + ctx.Duration(e.Anchor.EndUT - e.UT) + " and boarded it again.";
                    return label + ".";
                default:
                    string result = EventResult(line, e);
                    if (string.IsNullOrEmpty(result)) return label + ".";
                    bool measured = e.After.IsMeasuredOnly
                        && (e.Kind == ProfileEventKind.SoiEntry || e.Kind == ProfileEventKind.SoiExit);
                    return label + ": " + result + (measured ? " (" + ProfileLabels.MeasuredWording + ")" : "") + ".";
            }
        }

        private static string StagingHover(ProfileEvent e, string label)
        {
            var sb = new StringBuilder(label);
            string endings = e.Anchor?.RefName;
            if (!string.IsNullOrEmpty(endings)) sb.Append(": ").Append(endings);
            if (!double.IsNaN(e.StagingDrop) && e.StagingDrop > 0)
                sb.Append("; the dropped fuel took ").Append(ProfileLabels.DeltaV(e.StagingDrop)).Append(" m/s");
            else if (double.IsNaN(e.StagingDrop) && !string.IsNullOrEmpty(e.DeltaVGap))
                sb.Append("; ").Append(e.DeltaVGap);
            return sb.Append('.').ToString();
        }

        // "Transfer burn: 29 s at 82 km on the LV-T45, 862 m/s spent, 1,022 m/s left. Orbit
        // after: Ap 11,524 km, Pe 82 km, 0.9 deg; Mun encounter, Pe 229 km."
        private static string BurnHover(ProfileRowContext ctx, MissionProfileLine line, ProfileEvent e, string label)
        {
            var sb = new StringBuilder(label).Append(": ").Append(ctx.Duration(e.BurnSeconds));
            if (!double.IsNaN(e.AltitudeAtStart)) sb.Append(" at ").Append(ProfileLabels.Distance(e.AltitudeAtStart));
            string engines = EngineTitles(ctx, e.Engines);
            if (!string.IsNullOrEmpty(engines)) sb.Append(" on the ").Append(engines);
            if (!double.IsNaN(e.SpentRecorded))
            {
                sb.Append(", ").Append(ProfileLabels.DeltaV(e.SpentRecorded)).Append(" m/s spent");
                if (!double.IsNaN(e.LeftRecorded)) sb.Append(", ").Append(ProfileLabels.DeltaV(e.LeftRecorded)).Append(" m/s left");
            }
            else if (!double.IsNaN(e.SpentEstimate))
            {
                sb.Append(", about ").Append(ProfileLabels.DeltaV(e.SpentEstimate)).Append(" m/s (estimated from the orbits)");
            }
            sb.Append('.');
            AppendOrbitAfter(sb, line, e);
            if (double.IsNaN(e.SpentRecorded) && double.IsNaN(e.SpentEstimate) && !string.IsNullOrEmpty(e.DeltaVGap))
                sb.Append(' ').Append(Capitalize(e.DeltaVGap)).Append('.');
            return sb.ToString();
        }

        /// <summary>
        /// The orbit-after sentence of a burn whose orbit only the held altitude shows. The
        /// missing delta-v is explained only when the hover shows no delta-v figure: beside
        /// "120 m/s spent" it is wrong (owner, 2026-12-29). Pure.
        /// </summary>
        internal static string InferredOrbitSentence(double heldAltitude, bool deltaVShown)
            => " Orbit after inferred from the altitude holding at " + ProfileLabels.Distance(heldAltitude)
               + (deltaVShown ? "." : "; no orbit sample, so no delta-v.");

        private static void AppendOrbitAfter(StringBuilder sb, MissionProfileLine line, ProfileEvent e)
        {
            if (e.FloorBurn) return;
            ProfileOrbit o = e.After;
            if (o.Tier == ProfileEvidenceTier.Inferred)
            {
                sb.Append(InferredOrbitSentence(o.HeldAltitude,
                    !double.IsNaN(e.SpentRecorded) || !double.IsNaN(e.SpentEstimate)));
                return;
            }
            if (!o.IsKnown)
            {
                sb.Append(" Orbit after the burn is unknown: the vessel stayed in physics range and no orbit sample was recorded.");
                return;
            }
            if (!o.HasShape)
            {
                sb.Append(" Orbit after: ").Append(CoastsToTheSurface(e) ? CoastToSurfaceText
                    : o.Kind == ProfileOrbitKind.Falling ? "falling" : "leaving");
                if (!string.IsNullOrEmpty(o.Encounter)) AppendEncounter(sb, line, e);
                sb.Append('.');
                return;
            }
            string orbitAfter = o.IsMeasuredOnly ? " Orbit after (" + ProfileLabels.MeasuredWording + "): " : " Orbit after: ";
            if (o.Energy == ProfileOrbitEnergy.Escaping && double.IsInfinity(o.ApoapsisAltitude))
            {
                sb.Append(orbitAfter).Append("escape, Pe ").Append(ProfileLabels.Distance(o.PeriapsisAltitude));
                if (!string.IsNullOrEmpty(o.Encounter) && !o.EncounterIsExit) AppendEncounter(sb, line, e);
                sb.Append('.');
                return;
            }
            sb.Append(orbitAfter).Append(ProfileLabels.ApPe(o));
            string inc = ProfileLabels.Inclination(o.InclinationDeg);
            if (!string.IsNullOrEmpty(inc)) sb.Append(", ").Append(inc);
            if (o.EncounterIsExit) sb.Append("; escape");
            else if (!string.IsNullOrEmpty(o.Encounter)) AppendEncounter(sb, line, e);
            sb.Append('.');
        }

        // "; Mun encounter, Pe 229 km": the periapsis around the met body where the burn leads
        // there directly and the recording holds that orbit.
        private static void AppendEncounter(StringBuilder sb, MissionProfileLine line, ProfileEvent e)
        {
            sb.Append("; ").Append(e.After.Encounter).Append(" encounter");
            double pe = e.After.DirectEncounter ? EncounterPeriapsis(line.Plan, e) : double.NaN;
            if (!double.IsNaN(pe)) sb.Append(", Pe ").Append(ProfileLabels.Distance(pe));
        }

        private static string EngineTitles(ProfileRowContext ctx, List<string> parts)
        {
            if (parts == null || parts.Count == 0) return null;
            var titles = new List<string>();
            foreach (string p in parts)
            {
                string t = null;
                try { t = ctx.Request.PartTitleResolver?.Invoke(p); }
                catch (Exception) { t = null; }
                t = string.IsNullOrEmpty(t) ? p : t;
                if (!string.IsNullOrEmpty(t) && !titles.Contains(t)) titles.Add(t);
            }
            return titles.Count == 0 ? null : string.Join(", ", titles.ToArray());
        }

        private static string Capitalize(string s)
            => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // ------------------------------------------------------------------ summary

        private static void EmitSummary(ProfileRowContext ctx, List<MissionProfileLine> drawn)
        {
            MissionProfile profile = ctx.Profile;
            profile.SummaryFacts.Clear();
            AddFact(profile, BodiesFact(drawn));
            AddFact(profile, LandingsFact(drawn));
            AddFact(profile, FlagsFact(drawn));
            foreach (MissionProfileLine l in drawn) AddFact(profile, CrewFact(ctx, l, drawn));
            AddFact(profile, CareerFact(ctx.Request.Career));
            AddFact(profile, CraftFact(drawn));
            AddFact(profile, VesselsFact(drawn.FindAll(l => !ctx.EmittedLines.Contains(l.LineId ?? ""))));
            AddFact(profile, DebrisFact(ctx.Request.Tree, drawn));
            profile.Rows.Add(new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Summary, Key = "summary", HasCaret = true, Element = "Summary",
                Duration = ctx.Duration(profile.EndUT - profile.StartUT),
                Hover = "The mission at a glance: bodies, landings, crew, career results and craft.",
            });
            foreach (string fact in profile.SummaryFacts)
                profile.Rows.Add(new MissionProfileRow
                {
                    Kind = MissionProfileRowKind.SummaryFact, Depth = 1, Key = UniqueKey(ctx, "summary:" + fact),
                    ParentKey = "summary", Element = fact, Hover = fact,
                });
        }

        private static void AddFact(MissionProfile profile, string fact)
        {
            if (!string.IsNullOrEmpty(fact)) profile.SummaryFacts.Add(fact);
        }

        private static string BodiesFact(List<MissionProfileLine> drawn)
        {
            var bodies = new List<string>();
            foreach (MissionProfileLine l in drawn)
                AddBodies(bodies, l.Plan.Phases);
            return bodies.Count == 0 ? null : "Bodies: " + string.Join(", ", bodies.ToArray());
        }

        // A phase's body, the ones passed inside it (a flyby is a sub-phase), then its target.
        private static void AddBodies(List<string> bodies, List<ProfilePhase> phases)
        {
            foreach (ProfilePhase p in phases)
            {
                AddDistinct(bodies, p.Body);
                AddBodies(bodies, p.SubPhases);
                AddDistinct(bodies, p.TargetBody);
            }
        }

        private static void AddDistinct(List<string> list, string s)
        {
            if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
        }

        private static string LandingsFact(List<MissionProfileLine> drawn)
        {
            var sites = new List<string>();
            foreach (MissionProfileLine l in drawn)
                foreach (ProfileEvent e in AllEvents(l.Plan.Phases))
                    if (e.Kind == ProfileEventKind.Touchdown || e.Kind == ProfileEventKind.Splashdown)
                        AddDistinct(sites, StructureLocationFormatter.BodyBiome(e.Body, e.Biome)
                            + (e.Kind == ProfileEventKind.Splashdown ? " (splashdown)" : ""));
            return sites.Count == 0 ? null : "Landings: " + string.Join("; ", sites.ToArray());
        }

        // "Flags planted: Mun Base (Mun); Flag planted (Kerbin)", in UT order.
        private static string FlagsFact(List<MissionProfileLine> drawn)
        {
            var flags = new List<ProfileEvent>();
            foreach (MissionProfileLine l in drawn)
                foreach (ProfileEvent e in AllEvents(l.Plan.Phases))
                    if (e.Kind == ProfileEventKind.FlagPlanted) flags.Add(e);
            if (flags.Count == 0) return null;
            flags.Sort((a, b) => a.UT.CompareTo(b.UT));
            var parts = new List<string>();
            foreach (ProfileEvent e in flags)
            {
                string name = string.IsNullOrEmpty(e.Anchor?.RefName) ? "unnamed" : e.Anchor.RefName;
                string body = e.Anchor?.Body ?? e.Body;
                parts.Add(string.IsNullOrEmpty(body) ? name : name + " (" + body + ")");
            }
            return (flags.Count == 1 ? "Flag planted: " : "Flags planted: ") + string.Join("; ", parts.ToArray());
        }

        internal static IEnumerable<ProfileEvent> AllEvents(List<ProfilePhase> phases)
        {
            foreach (ProfilePhase p in phases)
            {
                foreach (ProfileEvent e in p.Events) yield return e;
                foreach (ProfileEvent e in AllEvents(p.SubPhases)) yield return e;
            }
        }

        // "Crew of CS Mun Science: Jebediah Kerman (2 EVAs, 3s on EVA, recovered)".
        private static string CrewFact(ProfileRowContext ctx, MissionProfileLine line, List<MissionProfileLine> drawn)
        {
            if (line.IsPerson || line.CrewNames.Count == 0) return null;
            var parts = new List<string>();
            foreach (string kerbal in line.CrewNames)
            {
                int evas = 0;
                double evaSeconds = 0;
                foreach (ProfileEvent e in AllEvents(line.Plan.Phases))
                {
                    if (e.Kind != ProfileEventKind.Eva || e.Anchor == null
                        || !string.Equals(e.Anchor.RefName, kerbal, StringComparison.Ordinal))
                        continue;
                    evas++;
                    evaSeconds += EvaSeconds(e, drawn);
                }
                var sb = new StringBuilder(kerbal);
                var notes = new List<string>();
                if (evas > 0)
                {
                    notes.Add(evas.ToString(Ic) + (evas == 1 ? " EVA" : " EVAs"));
                    notes.Add(ctx.Duration(evaSeconds) + " on EVA");
                }
                string outcome = KerbalOutcome(line, kerbal);
                if (!string.IsNullOrEmpty(outcome)) notes.Add(outcome);
                if (notes.Count > 0) sb.Append(" (").Append(string.Join(", ", notes.ToArray())).Append(')');
                parts.Add(sb.ToString());
            }
            return "Crew of " + line.Name + ": " + string.Join("; ", parts.ToArray());
        }

        private static double EvaSeconds(ProfileEvent e, List<MissionProfileLine> drawn)
        {
            if (e.Anchor.Collapsed && !double.IsNaN(e.Anchor.EndUT)) return e.Anchor.EndUT - e.UT;
            foreach (MissionProfileLine l in drawn)
                if (string.Equals(l.LineId, e.Anchor.Ref, StringComparison.Ordinal))
                    return l.Plan.EndUT - l.Plan.StartUT;
            return 0;
        }

        private static string KerbalOutcome(MissionProfileLine line, string kerbal)
        {
            Recording last = line.Pieces.Count > 0 ? line.Pieces[line.Pieces.Count - 1] : null;
            if (last != null && line.SeatOwners != null
                && line.SeatOwners.TryGetValue(last.RecordingId, out Dictionary<string, string> owners)
                && owners.TryGetValue(kerbal, out string owner))
                kerbal = owner;
            if (last?.CrewEndStates != null && last.CrewEndStates.TryGetValue(kerbal, out KerbalEndState s))
            {
                switch (line.CrewEndStateNow != null ? line.CrewEndStateNow(last, kerbal, s) : s)
                {
                    case KerbalEndState.Dead: return "lost";
                    case KerbalEndState.Recovered: return "recovered";
                    case KerbalEndState.Aboard: return "aboard";
                }
            }
            if (last?.TerminalStateValue == TerminalState.Recovered) return "recovered";
            return null;
        }

        private static string CareerFact(MissionProfileCareerTotals c)
        {
            if (!c.Known) return null;
            var parts = new List<string>();
            if (c.Science != 0) parts.Add("science " + Signed(c.Science, "0.#"));
            if (c.Funds != 0) parts.Add("funds " + Signed(c.Funds, "N0"));
            if (c.Reputation != 0) parts.Add("reputation " + Signed(c.Reputation, "0.#"));
            return parts.Count == 0 ? null : "Career: " + string.Join(", ", parts.ToArray());
        }

        private static string Signed(double v, string format)
            => (v > 0 ? "+" : "") + v.ToString(format, Ic);

        // Part count and stage count at launch, from the root line's first snapshot.
        private static string CraftFact(List<MissionProfileLine> drawn)
        {
            Recording first = drawn.Count > 0 && drawn[0].Pieces.Count > 0 ? drawn[0].Pieces[0] : null;
            ConfigNode snap = first?.GhostVisualSnapshot ?? first?.VesselSnapshot;
            if (snap == null) return null;
            ConfigNode[] parts = snap.GetNodes("PART");
            if (parts == null || parts.Length == 0) return null;
            int maxStage = -1;
            foreach (ConfigNode p in parts)
                if (int.TryParse(p.GetValue("istg"), System.Globalization.NumberStyles.Integer, Ic, out int s) && s > maxStage)
                    maxStage = s;
            string text = "Craft: " + parts.Length.ToString(Ic) + (parts.Length == 1 ? " part" : " parts");
            if (maxStage >= 0) text += ", " + (maxStage + 1).ToString(Ic) + (maxStage == 0 ? " stage" : " stages");
            return text + " at launch";
        }

        private static string VesselsFact(List<MissionProfileLine> drawn)
        {
            var parts = new List<string>();
            foreach (MissionProfileLine l in drawn)
            {
                string outcome = ProfileLabels.Outcome(l.Plan);
                parts.Add((l.IsPerson ? "EVA: " + l.Name : l.Name) + (string.IsNullOrEmpty(outcome) ? "" : " (" + outcome + ")"));
            }
            return parts.Count == 0 ? null : "Vessels: " + string.Join("; ", parts.ToArray());
        }

        private static string DebrisFact(RecordingTree tree, List<MissionProfileLine> drawn)
        {
            if (tree == null) return null;
            var pieces = new HashSet<string>(StringComparer.Ordinal);
            foreach (MissionProfileLine l in drawn)
                foreach (Recording r in l.Pieces) pieces.Add(r.RecordingId);
            int n = 0;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (bp?.ParentRecordingIds == null || bp.ChildRecordingIds == null) continue;
                bool ours = false;
                foreach (string id in bp.ParentRecordingIds) if (id != null && pieces.Contains(id)) ours = true;
                if (!ours) continue;
                foreach (string id in bp.ChildRecordingIds)
                    if (id != null && tree.Recordings.TryGetValue(id, out Recording r) && r != null && r.IsDebris) n++;
            }
            return n == 0 ? null : "Debris: " + ProfileLabels.Pieces(n);
        }
    }
}
