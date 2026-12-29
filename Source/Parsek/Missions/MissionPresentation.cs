using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    // Presentation-only derivations for the Missions tab (Stage 1 / Tier 1 of
    // docs/dev/done/research/mission-presentation-ux-analysis-2026-08-12.md). Everything here is a
    // PURE projection of the existing read models (MissionStructure / MissionThroughLineView /
    // MissionCompositionNode) into the strings the window renders: a per-mission summary line
    // (T1.1 / T1.2), delta-phrased interval labels (T1.3), the same-tree dock partner's name
    // (T1.4), the tooltip texts (T1.5), and the loop-conflict screen message (T1.6).
    //
    // Nothing here reads or writes Mission state, playback state, or persistence: the Missions
    // window calls these to decide what to DRAW, and the derivations must stay side-effect free
    // so they can run once per frame per mission from inside an IMGUI draw pass.
    //
    // No Unity / KSP calls: date formatting (KSPUtil.PrintDateCompact) and duration formatting
    // (ParsekTimeFormat) stay at the call site and their RESULTS are passed in as strings, so
    // every rule below is unit-testable headlessly.
    internal static class MissionPresentation
    {
        // Separator + span arrow for the summary line. Built as escapes so the source stays
        // ASCII, the same way MissionsWindowUI builds its caret glyphs and sort arrows
        // (U+00B7 MIDDLE DOT, U+2192 RIGHTWARDS ARROW).
        internal const string SummarySeparator = " \u00b7 ";
        internal const string SummarySpanArrow = " \u2192 ";

        // Joins the summary-detail tooltip's fragments. It must NOT be a hard newline: the
        // Recordings window echoes hover help into a ONE-line strip, and the strip's overflow
        // marquee scrolls horizontally only - a '\n' would put lines 2-3 on clipped rows no
        // scroll can ever reveal.
        internal const string DetailFragmentSeparator = " - ";

        // ---- T1.5 tooltip texts (one place, so the UI and the tests read the same string) ----

        /// <summary>
        /// The include checkbox. This is the F2 fix: the checkbox writes the mission's own
        /// selection (Mission.ExcludedIntervalKeys), which its loop, its Log and its Profile
        /// read; it does NOT hide the first run's ghost, which is what every player assumes it
        /// does. Wording: owner, 2026-12-29.
        /// </summary>
        internal const string IncludeCheckboxTooltip =
            "Part of this mission's loop, Log and Profile. Its first flight still plays.";

        /// <summary>
        /// The T2.2 per-vessel include checkbox: expands to the vessel's own explicit interval
        /// keys (loop-unit membership, no cascade onto separated children, no ghost hiding).
        /// </summary>
        internal const string VesselIncludeCheckboxTooltip =
            IncludeCheckboxTooltip + " A partly-included vessel is completed first; click " +
            "again to exclude it all.";

        /// <summary>
        /// The chapter header row's tri-state include toggle - the only tri-state control in
        /// the mod, and until finding P21 the only unlabelled one: it carried no tooltip while
        /// every sibling checkbox in the tab had one, and its "[~]" marker was defined nowhere
        /// a player could read. The text therefore has to explain the MARKER as well as the
        /// click, because the marker is the only way the mixed state shows.
        /// </summary>
        internal const string ChapterIncludeCheckboxTooltip =
            "Part of this mission's loop, Log and Profile; [~] means only some of it is. One " +
            "click drops the whole chapter, the next brings all of it back. Its first flight still plays.";

        /// <summary>
        /// The ship row's rename hint (owner ruling 2026-12-04): double-clicking one of the
        /// mission's own ship rows renames that ship (a vessel name decision); the mission
        /// keeps its name. Appended to the row's hover only on a row that can be renamed.
        /// </summary>
        internal const string VesselRowRenameHover = "Double-click to rename this ship.";

        // Why a ship row cannot be renamed from the Missions tab (the Verbose log's reason).
        internal const string VesselRowRenameRefusedPerson = "eva-kerbal";
        internal const string VesselRowRenameRefusedPartner = "partner-vessel";
        internal const string VesselRowRenameRefusedDebris = "debris";
        internal const string VesselRowRenameRefusedNoRecording = "no-recording";

        /// <summary>
        /// Whether a Missions-tab ship row can be renamed, and why not. Null when it can: one
        /// of the mission's own vessels whose head recording is committed and not debris. An
        /// EVA kerbal (its name is the kerbal's), another mission's vessel recorded into this
        /// flight (a partner, renamed from its own mission) and debris are refused.
        /// </summary>
        internal static string VesselRowRenameRefusal(MissionVesselRow row, Recording head)
        {
            string byRow = VesselRowRenameRefusalByRow(row);
            if (byRow != null) return byRow;
            if (head == null) return VesselRowRenameRefusedNoRecording;
            if (!string.IsNullOrEmpty(head.EvaCrewName)) return VesselRowRenameRefusedPerson;
            if (head.IsDebris) return VesselRowRenameRefusedDebris;
            return null;
        }

        /// <summary>
        /// The part of <see cref="VesselRowRenameRefusal"/> the row model alone answers (the
        /// per-frame draw reads this one; the arm runs the full check on the head recording).
        /// </summary>
        internal static string VesselRowRenameRefusalByRow(MissionVesselRow row)
        {
            if (row == null) return VesselRowRenameRefusedNoRecording;
            if (row.IsPerson) return VesselRowRenameRefusedPerson;
            if (row.IsPartner) return VesselRowRenameRefusedPartner;
            return null;
        }

        /// <summary>
        /// The ship row's hover: the event chain, then " - Aboard: ..." (a vessel's final
        /// composition; never "\n", the help strip is one line), then the rename hint on a
        /// renamable row. Null when there is nothing to say.
        /// </summary>
        internal static string VesselRowTooltip(string eventPhrase, string aboard, bool renamable)
        {
            string tooltip = string.IsNullOrEmpty(eventPhrase) ? null : eventPhrase;
            if (!string.IsNullOrEmpty(aboard))
                tooltip = tooltip != null ? tooltip + DetailFragmentSeparator + "Aboard: " + aboard : "Aboard: " + aboard;
            if (renamable)
                tooltip = tooltip != null ? tooltip + DetailFragmentSeparator + VesselRowRenameHover : VesselRowRenameHover;
            return tooltip;
        }

        /// <summary>The mission bar's Profile button hover (design-mission-profile.md 2.1).</summary>
        internal const string ProfileButtonTooltip =
            "The mission's phases: orbits, burns, transfers, landings, docking and EVA, with the numbers.";

        // The loop's rule for missions that share a flight is told when it happens, by
        // BuildLoopMovedScreenMessage (owner, 2026-12-29).
        internal const string LoopToggleTooltip =
            "Fly this mission again and again as a ghost. It costs nothing and earns nothing.";

        // The mission's collapse caret (line 2 of the Missions tab's # column, under the index):
        // the house expand-caret glyphs, down while the mission's vessel rows show and right
        // while they are hidden, and a hover naming what the click does.
        internal const string MissionCaretExpandedGlyph = "▼";
        internal const string MissionCaretCollapsedGlyph = "▶";
        internal const string CollapseCaretTooltip = "Collapse this mission";
        internal const string ExpandCaretTooltip = "Expand this mission";

        /// <summary>The caret glyph for a mission whose rows are hidden
        /// (<paramref name="collapsed"/>) or shown.</summary>
        internal static string MissionCollapseCaretGlyph(bool collapsed)
        {
            return collapsed ? MissionCaretCollapsedGlyph : MissionCaretExpandedGlyph;
        }

        /// <summary>The caret's hover: what one click does in the given state.</summary>
        internal static string MissionCollapseCaretTooltip(bool collapsed)
        {
            return collapsed ? ExpandCaretTooltip : CollapseCaretTooltip;
        }

        internal const string WarpToButtonTooltip =
            "Fast-forward the game clock to just before this mission's next launch.";

        internal const string PartnerJourneyTooltip =
            "Include the docked partner's journey (recorded in another mission's tree) in this " +
            "mission's selection and loop. Off until you tick it.";

        internal const string MissionSummaryTooltip =
            "Mission span, duration, vessel and crew counts, how it ended, and the next launch.";

        // The loop-period cell's states (T1.5): one line naming the state the cell is in.
        internal const string PeriodTooltipLoopOff =
            "Loop off - the stored period is shown but nothing relaunches.";
        internal const string PeriodTooltipAutoLoopOff =
            "Loop off - on auto, one ship will fly after the other.";
        // {0} is the time between two launches. Auto and the 10 s a mission is made with ask for no
        // copies, so neither reads Settings > Looping: that is for loops of single recordings.
        internal const string PeriodTooltipAuto =
            "Auto: one ship flies after the other, a launch about every {0}.";
        internal const string PeriodTooltipNotSet =
            "No period set: one ship flies after the other, a launch about every {0}.";
        internal const string PeriodTooltipCapped =
            "A launch every {0}, not the shorter period you set: at most {1} ships of a loop fly at once.";
        internal const string PeriodTooltipLinesUp =
            "A launch about every {0}, not the period you set: each waits until the flight lines up again.";
        internal const string PeriodTooltipLocked =
            "Period locked to the launch / transfer window - set by physics, not editable.";

        /// <summary>
        /// The hover of the locked period cell, which shows the value only: the full display
        /// with its qualifier ("~13d-19d (Mun window, varies)") and then the locked-state
        /// sentence, on ONE line (the help strip it echoes in is one line tall). Pure.
        /// </summary>
        internal static string BuildLockedPeriodTooltip(string fullPeriodDisplay)
        {
            return string.IsNullOrEmpty(fullPeriodDisplay)
                ? PeriodTooltipLocked
                : fullPeriodDisplay + DetailFragmentSeparator + PeriodTooltipLocked;
        }

        // The two "Next launch" (formerly TTL) state words (T1.5).
        internal const string NextLaunchTooltipNotAligned =
            "Not aligned: no repeat launch lines up with the planets or station the way the original did.";
        internal const string NextLaunchTooltipContinuous =
            "Continuous: nothing to line up with, so it repeats at its own interval.";
        internal const string NextLaunchTooltipWorkedOut =
            "The next launch is still being worked out.";

        /// <summary>
        /// The next-launch warning for a launch outside its alignment tolerance when no named
        /// reason (station drift, arrival) is set. Until Missions Model 1 that case was an amber
        /// tint on the Next launch cell with no words at all; the column is gone and the warning
        /// rides the summary line's tooltip instead.
        /// </summary>
        internal const string NextLaunchToleranceWarning =
            "The next launch misses its alignment tolerance; the replay may not line up.";

        // The state words BuildTMinusCellText emits; matched here so the tooltip picker never
        // needs to re-derive the state.
        internal const string NextLaunchTextNotAligned = "not aligned";
        internal const string NextLaunchTextContinuous = "continuous";
        internal const string NextLaunchTextWorkedOut = "being worked out";

        // ===================== T1.1 / T1.2 - the mission summary line =====================

        /// <summary>
        /// The tree-level facts a mission summary line needs. Derived from the tree's read models
        /// only (never from the Mission's selection), so two Missions over one tree share them.
        /// </summary>
        internal struct MissionSummaryFacts
        {
            public bool HasSpan;        // false when no through-line carried a usable UT
            public double StartUT;
            public double EndUT;
            public int VesselCount;     // distinct physical vessels (EVA kerbals and atoms excluded)
            public int CrewCount;       // union of named crew across the tree's legs
            public string TerminalWord; // how the primary (first) root ended ("Landed", ...)

            // T2.1: the union roster in first-appearance order (legs walked by StartUT), so the
            // narrative line can name the crew instead of counting them. Null on a default
            // (tree-less) facts value; empty when no names were recorded.
            public List<string> CrewNames;

            // T2.1: the mission's body path ("Kerbin -> Mun -> Kerbin"). NOT computed by
            // ComputeSummaryFacts (bodies live on Recordings, not on the read models) - the
            // caller derives it via BuildBodyPathText and stamps it here before caching.
            public string BodyPath;

            // Frame-invariant display strings, also caller-stamped before caching (KSPUtil date
            // formatting lives at the call site): the span dates and the narrative line's
            // detail tooltip. Rebuilding them per IMGUI pass was pure allocation churn - only
            // the countdown / loop pieces genuinely change per frame.
            public string StartDateText;
            public string EndDateText;
            public string DetailTooltip;
        }

        /// <summary>
        /// Derives the summary facts for one tree: the span across every through-line, the number
        /// of distinct physical vessels in the composition, the union of named crew across the
        /// tree's legs, and the primary root's terminal word. Pure; a null/empty read model yields
        /// <c>HasSpan == false</c> and zero counts.
        /// </summary>
        internal static MissionSummaryFacts ComputeSummaryFacts(
            MissionStructure structure, MissionThroughLineView view,
            List<MissionCompositionNode> roots, ICollection<string> partnerLegIds = null)
        {
            var facts = new MissionSummaryFacts
            {
                HasSpan = false,
                StartUT = 0.0,
                EndUT = 0.0,
                VesselCount = 0,
                CrewCount = 0,
                TerminalWord = "",
            };

            // Span: earliest through-line start -> latest through-line end. The through-line view
            // is the vessel-level model, so this is the whole mission's wall-clock extent
            // (offshoots included), independent of any interval trim.
            double min = double.PositiveInfinity;
            double max = double.NegativeInfinity;
            if (view != null)
            {
                foreach (var kv in view.ByHeadId)
                {
                    MissionThroughLine tl = kv.Value;
                    if (tl == null)
                        continue;
                    if (!double.IsNaN(tl.StartUT) && tl.StartUT < min) min = tl.StartUT;
                    if (!double.IsNaN(tl.EndUT) && tl.EndUT > max) max = tl.EndUT;
                }
            }
            if (!double.IsInfinity(min) && !double.IsInfinity(max) && max >= min)
            {
                facts.HasSpan = true;
                facts.StartUT = min;
                facts.EndUT = max;
            }

            // Vessels: distinct composition OwnerHeadIds, counting only real vessel intervals -
            // a roster atom is a part, an EVA-kerbal leg is a person, and another mission's
            // vessel that joined the flight (a partner join, <paramref name="partnerLegIds"/>
            // from MissionVesselNaming) or its half after an undock is that mission's, so none
            // of them counts. A joined vessel the naming pass calls this mission's own still
            // counts. Across an own-side undock (the docked pair carried the partner's identity)
            // the ship's own post-undock run is the ship it continues, the same vessel the rows
            // draw as one (MissionVesselRowBuilder.ResolveUndockSides); whether a given undock
            // is followed depends on the row walk (it is not when the run ended at the undock,
            // or when the undock sits on a partner's row), so with any own-side undock the count
            // is the rows' own vessel rows, which always agree with what the tab draws.
            MissionUndockSides undockSides =
                MissionVesselRowBuilder.ResolveUndockSides(structure, partnerLegIds);
            List<MissionVesselRow> undockRows = null;
            if (undockSides.OwnSideByOwnChild.Count > 0 && roots != null)
            {
                undockRows = MissionVesselRowBuilder.Build(roots, null, null, partnerLegIds,
                    null, undockSides);
                facts.VesselCount = CountOwnVesselRows(undockRows);
            }
            else
            {
                var owners = new HashSet<string>(System.StringComparer.Ordinal);
                if (roots != null)
                    for (int i = 0; i < roots.Count; i++)
                        CollectVesselOwners(roots[i], owners, partnerLegIds, undockSides);
                facts.VesselCount = owners.Count;
            }

            // Crew: the union of NAMED crew over the tree's legs (a leg's CrewNames roster comes
            // from Recording.CrewEndStates - the roster aboard the leg), plus any EVA kerbal that
            // has its own leg. Names are the only way to union without double-counting a kerbal
            // that rode several legs; when no names were recorded the count falls back to the
            // largest single-leg crew count. The names are kept in first-appearance order across
            // LEGS (walked by StartUT); within one leg the roster is the structure builder's
            // ordinal sort, so the common single-leg case reads alphabetically, not by seat.
            facts.CrewNames = new List<string>();
            if (structure != null)
            {
                var legsByStart = new List<MissionLeg>();
                foreach (var kv in structure.LegsById)
                    if (kv.Value != null)
                        legsByStart.Add(kv.Value);
                legsByStart.Sort((a, b) =>
                {
                    int cmp = a.StartUT.CompareTo(b.StartUT);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.RecordingId, b.RecordingId);
                });

                var names = new HashSet<string>(System.StringComparer.Ordinal);
                int maxUnnamed = 0;
                for (int i = 0; i < legsByStart.Count; i++)
                {
                    MissionLeg leg = legsByStart[i];
                    for (int n = 0; n < leg.CrewNames.Count; n++)
                        if (!string.IsNullOrEmpty(leg.CrewNames[n]) && names.Add(leg.CrewNames[n]))
                            facts.CrewNames.Add(leg.CrewNames[n]);
                    if (!string.IsNullOrEmpty(leg.EvaCrewName) && names.Add(leg.EvaCrewName))
                        facts.CrewNames.Add(leg.EvaCrewName);
                    if (leg.CrewCount > maxUnnamed)
                        maxUnnamed = leg.CrewCount;
                }
                // Max, not either-or: a leg that recorded only a COUNT (no names) must not have
                // its crew suppressed just because some other leg recorded names.
                facts.CrewCount = System.Math.Max(names.Count, maxUnnamed);
            }

            // Outcome: the primary (first) root vessel's LAST interval end event. Walking by max
            // EndUT over that vessel's own intervals avoids assuming where the survivor sits in
            // the children list. Across an own-side undock the composition run goes on along
            // the partner's half, so the outcome is the end of the primary vessel's ROW, which
            // follows the ship's own leg.
            if (roots != null && roots.Count > 0 && roots[0] != null)
            {
                string word = null;
                if (undockRows != null && undockRows.Count > 0 && undockRows[0] != null
                    && string.Equals(undockRows[0].OwnerHeadId, roots[0].OwnerHeadId,
                        System.StringComparison.Ordinal))
                    word = undockRows[0].EndEvent;
                facts.TerminalWord = word ?? ResolvePrimaryTerminalWord(roots[0]) ?? "";
            }

            return facts;
        }

        // Distinct physical-vessel owners under a composition node. A roster atom carries no
        // OwnerHeadId; an EVA-kerbal interval labels itself with the kerbal's name (so its
        // VesselName equals its CompositionLabel) and is a person, not a vessel.
        private static void CollectVesselOwners(MissionCompositionNode node, HashSet<string> owners,
            ICollection<string> partnerLegIds, MissionUndockSides undockSides)
        {
            if (node == null)
                return;
            if (!node.IsAtom && !string.IsNullOrEmpty(node.OwnerHeadId) && !IsPersonNode(node)
                && !MissionVesselRowBuilder.IsPartnerJoin(node, partnerLegIds)
                && !undockSides.PartnerHalves.Contains(node.OwnerHeadId))
                owners.Add(node.OwnerHeadId);
            for (int i = 0; i < node.Children.Count; i++)
                CollectVesselOwners(node.Children[i], owners, partnerLegIds, undockSides);
        }

        // The vessel rows that are this mission's own vessels: not another mission's (partner)
        // and not a person, at any depth.
        private static int CountOwnVesselRows(List<MissionVesselRow> rows)
        {
            int n = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                MissionVesselRow r = rows[i];
                if (r == null) continue;
                if (!r.IsPartner && !r.IsPerson) n++;
                n += CountOwnVesselRows(r.Children);
            }
            return n;
        }

        // True for an EVA-kerbal interval (a person, not a vessel). Reads the builder-stamped
        // run-level flag: the old label-equality heuristic (VesselName == CompositionLabel)
        // broke on interval 1+ of a kerbal's run, where BuildIntervalLeg nulls EvaCrewName and
        // the labels diverge - which inflated the header's vessel count.
        private static bool IsPersonNode(MissionCompositionNode node)
        {
            return node.IsPerson;
        }

        // The end event of the latest-ending interval belonging to the root's OWN vessel.
        private static string ResolvePrimaryTerminalWord(MissionCompositionNode root)
        {
            string owner = root.OwnerHeadId;
            string best = root.EndEvent;
            double bestEnd = root.EndUT;
            WalkOwnerIntervals(root, owner, ref best, ref bestEnd);
            return best;
        }

        private static void WalkOwnerIntervals(
            MissionCompositionNode node, string owner, ref string best, ref double bestEnd)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                MissionCompositionNode c = node.Children[i];
                if (c == null)
                    continue;
                if (!c.IsAtom && string.Equals(c.OwnerHeadId, owner, System.StringComparison.Ordinal))
                {
                    if (c.EndUT >= bestEnd)
                    {
                        bestEnd = c.EndUT;
                        best = c.EndEvent;
                    }
                    WalkOwnerIntervals(c, owner, ref best, ref bestEnd);
                }
            }
        }

        // NOTE: the T1.1 BuildSummaryLine (span dates + vessel/crew counts on the line) was
        // superseded by BuildNarrativeSummaryLine below and deleted - keeping it alive under
        // test made the dead builder look like the one the header draws.

        private static void Append(StringBuilder sb, string piece)
        {
            if (sb.Length > 0)
                sb.Append(SummarySeparator);
            sb.Append(piece);
        }

        /// <summary>
        /// The next-launch text when it IS a countdown (T1.2), otherwise nothing. The state words
        /// ("not aligned" / "continuous") are never printed on the summary line, where they would
        /// read as a mission outcome: its tooltip explains them. Pure.
        /// </summary>
        internal static string SummaryNextLaunchText(string nextLaunchCellText)
        {
            if (string.IsNullOrEmpty(nextLaunchCellText))
                return null;
            return nextLaunchCellText.StartsWith(ParsekTimeFormat.CountdownPrefix, System.StringComparison.Ordinal)
                ? nextLaunchCellText
                : null;
        }

        /// <summary>
        /// Whether the countdown carries the "(!)" marker: there is a warning, or the loop repeats
        /// without lining up ("not aligned", which the tooltip explains). Pure.
        /// </summary>
        internal static bool IsCountdownWarned(string countdown, string nextLaunchCellText, string warning) =>
            countdown != null && (warning != null
                || string.Equals(nextLaunchCellText, NextLaunchTextNotAligned, System.StringComparison.Ordinal));

        // ===================== T2.1 - the narrative summary line =====================

        // How many crew are NAMED on the narrative line before collapsing to "+N".
        internal const int NarrativeCrewNameCap = 3;

        /// <summary>
        /// Merges per-leg body-transition sequences (each already consecutive-dedup'd, in leg
        /// order along the main through-line) into one body path:
        /// <c>"Kerbin → Mun → Kerbin"</c>. Consecutive duplicates across leg boundaries
        /// collapse (the next leg starts on the body the previous one ended on). A single body
        /// renders as just that body's name; no bodies at all returns null. Pure.
        /// </summary>
        internal static string BuildBodyPathText(List<List<string>> orderedLegBodySequences)
        {
            if (orderedLegBodySequences == null)
                return null;
            var merged = new List<string>();
            for (int i = 0; i < orderedLegBodySequences.Count; i++)
            {
                List<string> seq = orderedLegBodySequences[i];
                if (seq == null)
                    continue;
                for (int j = 0; j < seq.Count; j++)
                {
                    string body = seq[j];
                    if (string.IsNullOrEmpty(body))
                        continue;
                    if (merged.Count == 0 || merged[merged.Count - 1] != body)
                        merged.Add(body);
                }
            }
            if (merged.Count == 0)
                return null;
            return string.Join(SummarySpanArrow, merged.ToArray());
        }

        /// <summary>
        /// The crew piece of the narrative line: up to <see cref="NarrativeCrewNameCap"/> names
        /// joined with commas, then <c>"+N"</c> for the rest
        /// (<c>"Jeb Kerman, Bob Kerman, Val Kerman +2"</c>). Null when there are no names, so the
        /// caller can fall back to the bare count. Pure.
        /// </summary>
        internal static string BuildCrewNamesText(IReadOnlyList<string> crewNames)
        {
            if (crewNames == null || crewNames.Count == 0)
                return null;
            var sb = new StringBuilder();
            int shown = crewNames.Count <= NarrativeCrewNameCap ? crewNames.Count : NarrativeCrewNameCap;
            for (int i = 0; i < shown; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                sb.Append(crewNames[i]);
            }
            int rest = crewNames.Count - shown;
            if (rest > 0)
                sb.Append(" +").Append(rest.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>
        /// The colour of the countdown segment on the summary line, as the rich-text hex of
        /// the house countdown amber (<c>ParsekUI.CountdownTextColor</c>, 1 / 0.8 / 0.4;
        /// a unit test holds the two together).
        /// </summary>
        internal const string SummaryCountdownColorHex = "#ffcc66";

        /// <summary>
        /// The suffix a WARNED countdown carries on the summary line ("Next launch T- 2d 4h (!)"):
        /// every countdown is amber, so without it a launch with a warning (station drift, an
        /// arrival refusal, a launch outside its alignment tolerance) reads exactly like a plain
        /// one until hovered. The warning's words stay in the summary tooltip.
        /// </summary>
        internal const string SummaryCountdownWarningMarker = ParsekTimeFormat.CountdownWarningMarker;

        // What a '<' in player-authored text becomes on the rich-text summary line. Unity's
        // IMGUI rich text has no escape sequence, so a kerbal or body name spelling a real tag
        // ("<b>", "<color=red>") would restyle the rest of the line. U+2039 (single
        // left-pointing angle quotation mark) reads as the same character, is in every
        // Windows-1252 font KSP ships with, and can never open a tag.
        internal const char RichTextOpenReplacement = '‹';

        /// <summary>
        /// Makes text safe to place on a rich-text label: every '&lt;' becomes
        /// <see cref="RichTextOpenReplacement"/>, so nothing in it can open a tag. Null in,
        /// null out. Pure.
        /// </summary>
        internal static string EscapeRichText(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
                return text;
            return text.Replace('<', RichTextOpenReplacement);
        }

        /// <summary>
        /// The T2.1 narrative summary line, as RICH TEXT:
        /// <c>"Kerbin → Mun → Kerbin · 2d 3h · Jeb, Bob, Val · Landed
        /// · &lt;color=#ffcc66&gt;Next launch T- 2d 4h&lt;/color&gt;"</c> (no "Loops ~P" piece:
        /// the period cell beside the line shows the loop period). The
        /// body path leads; when none is derivable the span dates stand in (the T1.1 form), so
        /// the line never starts with a bare duration. Crew renders as names when recorded,
        /// else as the bare count. Every piece is omitted when it has no value. Every piece is
        /// escaped (<see cref="EscapeRichText"/>) and only the countdown segment carries
        /// markup, so the label that draws it must set <c>richText</c>. A countdown that
        /// carries a warning (<paramref name="nextLaunchWarned"/>) ends in
        /// <see cref="SummaryCountdownWarningMarker"/> inside the same coloured segment. Pure -
        /// the caller supplies the already-formatted date / duration / period / countdown strings.
        /// </summary>
        internal static string BuildNarrativeSummaryLine(
            string bodyPathText, string startDateText, string endDateText, string durationText,
            string crewNamesText, int crewCount, string terminalWord, string nextLaunchText,
            bool nextLaunchWarned = false)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();

            if (!string.IsNullOrEmpty(bodyPathText))
            {
                Append(sb, EscapeRichText(bodyPathText));
            }
            else
            {
                bool hasStart = !string.IsNullOrEmpty(startDateText);
                bool hasEnd = !string.IsNullOrEmpty(endDateText);
                if (hasStart && hasEnd)
                    Append(sb, EscapeRichText(startDateText + SummarySpanArrow + endDateText));
                else if (hasStart)
                    Append(sb, EscapeRichText(startDateText));
                else if (hasEnd)
                    Append(sb, EscapeRichText(endDateText));
            }

            if (!string.IsNullOrEmpty(durationText))
                Append(sb, EscapeRichText(durationText));

            if (!string.IsNullOrEmpty(crewNamesText))
                Append(sb, EscapeRichText(crewNamesText));
            else if (crewCount > 0)
                Append(sb, crewCount.ToString(ic) + " crew");

            if (!string.IsNullOrEmpty(terminalWord))
                Append(sb, EscapeRichText(terminalWord));

            if (!string.IsNullOrEmpty(nextLaunchText))
                Append(sb, "<color=" + SummaryCountdownColorHex + ">Next launch "
                    + EscapeRichText(nextLaunchText)
                    + (nextLaunchWarned ? SummaryCountdownWarningMarker : "")
                    + "</color>");

            return sb.ToString();
        }

        /// <summary>
        /// The narrative line's tooltip: the facts the line dropped in favor of the narrative -
        /// full span dates, the vessel count, and the FULL crew roster - so nothing T1.1 showed
        /// became unreachable. All fragments join on ONE line via
        /// <see cref="DetailFragmentSeparator"/>, because the Recordings window's help strip is
        /// one line tall and its marquee cannot recover a hard newline. Falls back to the generic
        /// summary tooltip when there is no detail to show. Pure.
        /// </summary>
        internal static string BuildSummaryDetailTooltip(
            string startDateText, string endDateText, int vesselCount,
            IReadOnlyList<string> crewNames)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();

            bool hasStart = !string.IsNullOrEmpty(startDateText);
            bool hasEnd = !string.IsNullOrEmpty(endDateText);
            if (hasStart && hasEnd)
                sb.Append(startDateText).Append(SummarySpanArrow).Append(endDateText);
            else if (hasStart)
                sb.Append(startDateText);
            else if (hasEnd)
                sb.Append(endDateText);

            if (vesselCount > 0)
            {
                if (sb.Length > 0)
                    sb.Append(DetailFragmentSeparator);
                sb.Append(vesselCount.ToString(ic))
                  .Append(vesselCount == 1 ? " vessel" : " vessels");
            }

            if (crewNames != null && crewNames.Count > 0)
            {
                if (sb.Length > 0)
                    sb.Append(DetailFragmentSeparator);
                sb.Append("Crew: ");
                for (int i = 0; i < crewNames.Count; i++)
                {
                    if (i > 0)
                        sb.Append(", ");
                    sb.Append(crewNames[i]);
                }
            }

            return sb.Length > 0 ? sb.ToString() : MissionSummaryTooltip;
        }

        // ===================== T1.3 - delta-phrased interval labels =====================

        /// <summary>
        /// The name-cell label for one composition row. The FIRST interval of a vessel (and every
        /// row whose separation partner cannot be named) keeps the historical
        /// <c>"Vessel (composition)"</c> form; a LATER interval that starts at a separation whose
        /// peeled sibling is resolvable leads with what happened instead of repeating the vessel
        /// name for the third time down the staircase:
        /// <c>"after undock: Kerbal X Lander left - (pod x1, crew x2)"</c>. Pure.
        /// </summary>
        internal static string BuildIntervalRowLabel(
            string vesselName, string compositionLabel, bool isFirstInterval,
            string startEvent, string peeledVesselName)
        {
            string fallback =
                (!string.IsNullOrEmpty(vesselName)
                 && !string.Equals(vesselName, compositionLabel, System.StringComparison.Ordinal))
                    ? vesselName + " (" + compositionLabel + ")"
                    : (compositionLabel ?? "");

            if (isFirstInterval || string.IsNullOrEmpty(peeledVesselName))
                return fallback;

            string verb = SeparationVerb(startEvent);
            if (verb == null)
                return fallback;

            return "after " + verb + ": " + peeledVesselName + " left - ("
                + (compositionLabel ?? "") + ")";
        }

        /// <summary>
        /// The delta verb for a separation event word, or null when the event is not a separation
        /// (a dock / board / EVA / launch / terminal boundary keeps the plain label). Mirrors
        /// <see cref="MissionCompositionBuilder.BranchEventName"/>'s separation outputs. Pure.
        /// </summary>
        internal static string SeparationVerb(string startEvent)
        {
            switch (startEvent)
            {
                case "Decoupled": return "decouple";
                case "Undocked": return "undock";
                case "Broke off": return "break-off";
                case "Broke up": return "break-up";
                default: return null;
            }
        }

        /// <summary>
        /// The vessel name of the sibling that peeled off at <paramref name="node"/>'s start: the
        /// piece the interval boundary created. The builder attaches a structural peel to the
        /// interval it separated FROM (steps 6-7 of <see cref="MissionCompositionBuilder"/>), so
        /// the peel is a sibling of this interval under the same parent, starting at the same UT.
        /// Returns null when there is no such sibling (nothing to name - the caller keeps the
        /// plain label). Pure.
        /// </summary>
        internal static string ResolvePeeledSiblingVesselName(
            MissionCompositionNode parent, MissionCompositionNode node,
            IReadOnlyDictionary<string, string> vesselNames = null)
        {
            if (parent == null || node == null)
                return null;
            for (int i = 0; i < parent.Children.Count; i++)
            {
                MissionCompositionNode c = parent.Children[i];
                if (c == null || ReferenceEquals(c, node))
                    continue;
                if (c.IsAtom || !c.IsSelectable)
                    continue;
                if (string.Equals(c.HeadLegId, node.HeadLegId, System.StringComparison.Ordinal))
                    continue;
                // Another interval of the SAME vessel is the continuation, not a piece that left it
                // (defensive: the builder chains the survivor as the first child).
                if (!string.IsNullOrEmpty(node.OwnerHeadId)
                    && string.Equals(c.OwnerHeadId, node.OwnerHeadId, System.StringComparison.Ordinal))
                    continue;
                // A person (EVA kerbal) leaves the vessel without ending its interval, so it is
                // never the piece a separation boundary peeled.
                if (IsPersonNode(c))
                    continue;
                if (System.Math.Abs(c.StartUT - node.StartUT) > PeelUtEpsilon)
                    continue;
                // The shared mission vessel name (MissionVesselNaming), keyed by the peel's
                // through-line head, when given.
                if (vesselNames != null && !string.IsNullOrEmpty(c.OwnerHeadId)
                    && vesselNames.TryGetValue(c.OwnerHeadId, out string named)
                    && !string.IsNullOrEmpty(named))
                    return named;
                if (!string.IsNullOrEmpty(c.VesselName))
                    return c.VesselName;
            }
            return null;
        }

        // Both UTs come from the same leg-UT doubles (the peel's clamped origin UT and the
        // survivor interval's start edge), so this only absorbs representation noise - the same
        // rationale as MissionCrossTreeDock.WindowEpsilon. Internal: MissionVesselRowBuilder's
        // boundary matching shares this one constant rather than minting a third copy.
        internal const double PeelUtEpsilon = 1e-3;

        // ===================== T1.4 - naming the same-tree dock partner =====================

        /// <summary>
        /// The full phrase for a same-tree dock / board boundary once the partner is known:
        /// <c>"Docked with Munport Station"</c>. The Start event cell shows only the event word
        /// (the phrase does not fit its column), and this phrase is that cell's tooltip. Falls
        /// back to the bare event word when no partner resolved. Pure.
        /// </summary>
        internal static string BuildDockPartnerStartEventText(string eventWord, string partnerVesselName)
        {
            if (string.IsNullOrEmpty(eventWord))
                return "";
            return string.IsNullOrEmpty(partnerVesselName)
                ? eventWord
                : eventWord + " with " + partnerVesselName;
        }

        /// <summary>
        /// The tooltip of a Missions-tab event cell (Start event / End event, and the mission
        /// bar's value cells), which never clips its text silently: the fuller phrase when one
        /// exists and differs from what the cell shows (<c>"Docked with Depot Station Duna I"</c>
        /// behind a <c>"Docked"</c> cell), else the shown text itself when it is wider than the
        /// cell, else null - a tooltip repeating a fully visible word would only echo it in the
        /// help strip. Pure.
        /// </summary>
        internal static string BuildEventCellTooltip(string shownText, string fullText, bool shownClips)
        {
            if (!string.IsNullOrEmpty(fullText)
                && !string.Equals(fullText, shownText, System.StringComparison.Ordinal))
                return fullText;
            if (shownClips && !string.IsNullOrEmpty(shownText))
                return shownText;
            return null;
        }

        /// <summary>
        /// Stores a mission's summary-countdown warned state and reports whether it CHANGED
        /// (first sighting of a warned countdown included; first sighting of a plain one is not
        /// a change), so the per-frame summary draw logs only transitions. A null / empty key
        /// is never recorded. Pure apart from the dictionary it is handed.
        /// </summary>
        internal static bool RecordCountdownWarnedState(
            Dictionary<string, bool> lastByMission, string missionId, bool warned)
        {
            if (lastByMission == null || string.IsNullOrEmpty(missionId))
                return false;
            bool known = lastByMission.TryGetValue(missionId, out bool last);
            lastByMission[missionId] = warned;
            return known ? last != warned : warned;
        }

        /// <summary>
        /// True for the two merge event words a dock boundary carries.
        /// </summary>
        internal static bool IsDockEventWord(string eventWord)
        {
            return string.Equals(eventWord, "Docked", System.StringComparison.Ordinal)
                || string.Equals(eventWord, "Boarded", System.StringComparison.Ordinal);
        }

        /// <summary>
        /// The OTHER vessel of a same-tree Dock / Board merge, for the interval that begins at
        /// that merge. The merge leg is the through-line member of
        /// <paramref name="ownerHeadId"/> that started at <paramref name="intervalStartUT"/>
        /// through a Dock / Board branch point; a same-tree merge lists TWO branch parents, one of
        /// which is this vessel's own predecessor - the other one is the partner.
        /// <para>Returns null (no partner named, the caller keeps the plain event word) when the
        /// merge leg cannot be found, when the merge has anything other than exactly two parents
        /// (a cross-tree / foreign dock records one), or when the partner leg carries no vessel
        /// name.</para>
        /// Pure.
        /// </summary>
        internal static string ResolveSameTreeDockPartnerVesselName(
            MissionStructure structure, MissionThroughLineView view,
            string ownerHeadId, double intervalStartUT,
            IReadOnlyDictionary<string, string> vesselNames = null)
        {
            if (structure == null || view == null || string.IsNullOrEmpty(ownerHeadId))
                return null;
            if (!view.ByHeadId.TryGetValue(ownerHeadId, out MissionThroughLine tl) || tl == null)
                return null;

            for (int m = 0; m < tl.MemberLegIds.Count; m++)
            {
                if (!structure.LegsById.TryGetValue(tl.MemberLegIds[m], out MissionLeg leg)
                    || leg == null)
                    continue;
                if (!leg.OriginBranchPointType.HasValue)
                    continue;
                if (leg.OriginBranchPointType.Value != BranchPointType.Dock
                    && leg.OriginBranchPointType.Value != BranchPointType.Board)
                    continue;
                if (System.Math.Abs(leg.StartUT - intervalStartUT) > PeelUtEpsilon)
                    continue;
                // Only a same-tree merge names a partner: two parents, one of them this
                // vessel's own line. A coincident member that is NOT that shape (a cross-tree
                // dock records one parent) must not abort the search - a resolvable two-parent
                // merge leg can share the same UT (e.g. a simultaneous board + dock), so keep
                // scanning instead of returning null from inside the loop.
                if (leg.BranchParentIds.Count != 2)
                    continue;
                for (int p = 0; p < leg.BranchParentIds.Count; p++)
                {
                    string parentId = leg.BranchParentIds[p];
                    if (string.IsNullOrEmpty(parentId) || tl.MemberLegIds.Contains(parentId))
                        continue;
                    if (structure.LegsById.TryGetValue(parentId, out MissionLeg partner)
                        && partner != null && !string.IsNullOrEmpty(partner.VesselName))
                    {
                        // The shared mission vessel name (MissionVesselNaming) when given.
                        if (vesselNames != null
                            && vesselNames.TryGetValue(parentId, out string named)
                            && !string.IsNullOrEmpty(named))
                            return named;
                        return partner.VesselName;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The vessel a line docked INTO when it ends at a same-tree Dock / Board: walking the
        /// line from <paramref name="ownerHeadId"/> through
        /// <see cref="MissionThroughLineBuilder.ContinuationSuccessor"/>, the first successor
        /// that is a two-parent Dock / Board merge of the current leg and starts at the line's
        /// <paramref name="endUT"/> (within <see cref="TerminalMergeToleranceSeconds"/>); the
        /// answer is that merge's other parent. Another line took the merged leg, so this line
        /// ended there - another mission's vessel flown to a dock reads
        /// <c>"Docked (Duna Supply 1)"</c>. Null when the line ends no such way. Pure.
        /// </summary>
        internal static string ResolveTerminalDockPartnerVesselName(
            MissionStructure structure, string ownerHeadId, double endUT,
            IReadOnlyDictionary<string, string> vesselNames = null)
        {
            if (structure == null || string.IsNullOrEmpty(ownerHeadId))
                return null;
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            string cur = ownerHeadId;
            while (cur != null && seen.Add(cur)
                   && structure.LegsById.TryGetValue(cur, out MissionLeg leg) && leg != null)
            {
                string next = MissionThroughLineBuilder.ContinuationSuccessor(structure, leg);
                if (next != null && structure.LegsById.TryGetValue(next, out MissionLeg merged)
                    && merged != null && merged.OriginBranchPointType.HasValue
                    && (merged.OriginBranchPointType.Value == BranchPointType.Dock
                        || merged.OriginBranchPointType.Value == BranchPointType.Board)
                    && merged.BranchParentIds.Count == 2
                    && merged.BranchParentIds.Contains(cur)
                    && System.Math.Abs(merged.StartUT - endUT) <= TerminalMergeToleranceSeconds)
                {
                    string other = string.Equals(merged.BranchParentIds[0], cur,
                        System.StringComparison.Ordinal)
                        ? merged.BranchParentIds[1] : merged.BranchParentIds[0];
                    if (other == null
                        || !structure.LegsById.TryGetValue(other, out MissionLeg partner)
                        || partner == null)
                        return null;
                    if (vesselNames != null && vesselNames.TryGetValue(other, out string named)
                        && !string.IsNullOrEmpty(named))
                        return named;
                    return string.IsNullOrEmpty(partner.VesselName) ? null : partner.VesselName;
                }
                cur = next;
            }
            return null;
        }

        // A leg that ends at a dock and the merged leg that starts there are written by two
        // recorders a physics frame or so apart (0.02 s on interbody-route-recorded's Duna
        // dock), so the line's end and the merge's start match only within this.
        internal const double TerminalMergeToleranceSeconds = 1.0;

        // ===================== T1.5 - the state tooltips =====================

        /// <summary>What the editable loop-period cell shows.</summary>
        internal enum LoopPeriodState
        {
            /// <summary>Nothing launches: the period the player set, for later.</summary>
            LoopOff,
            /// <summary>The period the player set, which is the one flown.</summary>
            AsSet,
            /// <summary>The time between two launches of a loop whose period nobody set.</summary>
            OneAfterOther,
            /// <summary>The flown time, longer than the set one: more ships than allowed would be up at once.</summary>
            Capped,
            /// <summary>The flown time, not the set one: each launch waits for its place.</summary>
            LinesUp,
        }

        /// <summary>
        /// Which one it is, from the time between two launches the countdown beside it counts
        /// (<paramref name="flownSeconds"/>, NaN with no launch known). Pure.
        /// </summary>
        internal static LoopPeriodState ResolveLoopPeriodState(
            bool loopEnabled, bool nobodySetIt, double setSeconds, double flownSeconds, bool overlapsItself)
        {
            if (!loopEnabled)
                return LoopPeriodState.LoopOff;
            if (double.IsNaN(flownSeconds) || double.IsInfinity(flownSeconds) || flownSeconds <= 0.0)
                return LoopPeriodState.AsSet;
            if (nobodySetIt && !overlapsItself)
                return LoopPeriodState.OneAfterOther;
            if (!nobodySetIt && System.Math.Abs(flownSeconds - setSeconds) < 0.5)
                return LoopPeriodState.AsSet;
            return overlapsItself ? LoopPeriodState.Capped : LoopPeriodState.LinesUp;
        }

        /// <summary>True when the player set a period and another one is flown (the cell's amber). Pure.</summary>
        internal static bool IsNotThePeriodSet(LoopPeriodState state)
            => state == LoopPeriodState.Capped || state == LoopPeriodState.LinesUp;

        /// <summary>True when the cell shows the flown time, not the period the player set. Pure.</summary>
        internal static bool ShowsTheFlownTime(LoopPeriodState state)
            => state == LoopPeriodState.OneAfterOther || IsNotThePeriodSet(state);

        /// <summary>The hover of the cell's unit button: what the period beside it is, with the flown time
        /// spelled out (<paramref name="flownText"/>); null for the one the player set. Pure.</summary>
        internal static string BuildPeriodStateTooltip(LoopPeriodState state, bool auto, string flownText)
        {
            switch (state)
            {
                case LoopPeriodState.LoopOff:
                    return auto ? PeriodTooltipAutoLoopOff : PeriodTooltipLoopOff;
                case LoopPeriodState.OneAfterOther:
                    return string.Format(auto ? PeriodTooltipAuto : PeriodTooltipNotSet, flownText);
                case LoopPeriodState.Capped:
                    return string.Format(PeriodTooltipCapped, flownText, GhostPlayback.MaxOverlapMissionInstances);
                case LoopPeriodState.LinesUp:
                    return string.Format(PeriodTooltipLinesUp, flownText);
                default:
                    return null;
            }
        }

        /// <summary>
        /// The next-launch note: the state explanation for the two engine words, joined with any
        /// warning. Null when there is nothing to say (no loop, or a plain countdown with no
        /// warning). Since Missions Model 1 it is the tail of the summary line's tooltip
        /// (<see cref="BuildSummaryTooltip"/>), not a cell's. Pure.
        /// </summary>
        internal static string BuildNextLaunchCellTooltip(string cellText, string amberReasons)
        {
            string state = null;
            if (string.Equals(cellText, NextLaunchTextNotAligned, System.StringComparison.Ordinal))
                state = NextLaunchTooltipNotAligned;
            else if (string.Equals(cellText, NextLaunchTextContinuous, System.StringComparison.Ordinal))
                state = NextLaunchTooltipContinuous;
            else if (string.Equals(cellText, NextLaunchTextWorkedOut, System.StringComparison.Ordinal))
                state = NextLaunchTooltipWorkedOut;

            bool hasAmber = !string.IsNullOrEmpty(amberReasons);
            if (state != null && hasAmber)
                return state + "; " + amberReasons;
            if (state != null)
                return state;
            return hasAmber ? amberReasons : null;
        }

        /// <summary>
        /// The mission summary line's tooltip: the detail fragments (span dates, vessel count,
        /// roster) followed by the next-launch note when there is one, joined on ONE line with
        /// <see cref="DetailFragmentSeparator"/> (the help strip it echoes in is one line tall).
        /// Pure.
        /// </summary>
        internal static string BuildSummaryTooltip(string detailTooltip, string nextLaunchNote)
        {
            bool hasDetail = !string.IsNullOrEmpty(detailTooltip);
            bool hasNote = !string.IsNullOrEmpty(nextLaunchNote);
            if (hasDetail && hasNote)
                return detailTooltip + DetailFragmentSeparator + nextLaunchNote;
            return hasDetail ? detailTooltip : (hasNote ? nextLaunchNote : null);
        }

        /// <summary>
        /// The mission bar's "Start event" value (Missions Model 1): the start event of the
        /// mission's FIRST vessel row ("Launch" for an ordinary mission; whatever created the
        /// first vessel otherwise). "" when there is no row. Pure.
        /// </summary>
        internal static string MissionStartEventText(IReadOnlyList<MissionVesselRow> vesselRows)
        {
            if (vesselRows == null || vesselRows.Count == 0 || vesselRows[0] == null)
                return "";
            return vesselRows[0].StartEvent ?? "";
        }

        // ===================== Docked partner rows (Missions Model 1) =====================
        //
        // The Events foldout is gone; its one unique piece of content - naming the OTHER
        // mission a dock connects to, with a "Go to" that opens it - lives on the Docked
        // partner rows. The digest (MissionEventDigest) stays the source of that naming.

        internal const string DockedPartnerPrefix = "Docked partner: ";

        /// <summary>
        /// The name cell of a Docked partner row for a dock another mission recorded onto this
        /// mission's vessel: <c>"Docked partner: CD (mission 'CD Freighter')"</c>, or without
        /// the mission when none names it. Pure.
        /// </summary>
        internal static string BuildDockedPartnerLabel(string partnerVesselName, string partnerMissionName)
        {
            string vessel = string.IsNullOrEmpty(partnerVesselName) ? "?" : partnerVesselName;
            return string.IsNullOrEmpty(partnerMissionName)
                ? DockedPartnerPrefix + vessel
                : DockedPartnerPrefix + vessel + " (mission '" + partnerMissionName + "')";
        }

        /// <summary>
        /// The name cell of a Docked partner row for a dock THIS mission recorded with another
        /// mission's vessel. The digest's partner text already reads <c>"CD (mission 'CD
        /// Freighter')"</c> across a mission boundary. Pure.
        /// </summary>
        internal static string BuildRecordedDockPartnerLabel(string digestPartnerText)
        {
            return string.IsNullOrEmpty(digestPartnerText)
                ? DockedPartnerPrefix + "?"
                : DockedPartnerPrefix + digestPartnerText;
        }

        /// <summary>The Start event word for a recorded dock row: "Boarded" for a boarding
        /// merge, "Docked" otherwise (the same words a foreign link row shows). Pure.</summary>
        internal static string RecordedDockEventWord(string digestVerb)
        {
            return string.Equals(digestVerb, MissionEventDigest.VerbBoarded, System.StringComparison.Ordinal)
                ? "Boarded"
                : "Docked";
        }

        /// <summary>
        /// The digest rows that become Docked partner rows of their OWN: docks this mission's
        /// tree recorded (verb "Docked with" / "Boarded") whose partner lives in another
        /// mission, i.e. rows with a Go to target. Docks another mission recorded onto this
        /// tree ("Docked by" / "Boarded by") are not selected - each already has a row, the
        /// derived foreign link's. Every other digest row (launches, undocks, terminals, gaps)
        /// is not drawn at all. Order kept (the digest is chronological). Pure.
        /// </summary>
        internal static List<MissionEventRow> SelectRecordedCrossMissionDocks(
            IReadOnlyList<MissionEventRow> digest)
        {
            var result = new List<MissionEventRow>();
            if (digest == null)
                return result;
            for (int i = 0; i < digest.Count; i++)
            {
                MissionEventRow row = digest[i];
                bool owned = string.Equals(row.Verb, MissionEventDigest.VerbDockedWith, System.StringComparison.Ordinal)
                    || string.Equals(row.Verb, MissionEventDigest.VerbBoarded, System.StringComparison.Ordinal);
                if (owned && !string.IsNullOrEmpty(row.GoToRecordingId))
                    result.Add(row);
            }
            return result;
        }

        /// <summary>
        /// The digest row a derived foreign dock link corresponds to: the one whose source
        /// branch point IS the link (a foreign link's id is its claiming branch point's id).
        /// False (and a default row) when the digest has none. Pure.
        /// </summary>
        internal static bool FindDigestRowForBranchPoint(
            IReadOnlyList<MissionEventRow> digest, string branchPointId, out MissionEventRow row)
        {
            row = default(MissionEventRow);
            if (digest == null || string.IsNullOrEmpty(branchPointId))
                return false;
            for (int i = 0; i < digest.Count; i++)
            {
                if (string.Equals(digest[i].SourceBranchPointId, branchPointId, System.StringComparison.Ordinal)
                    && !string.Equals(digest[i].Verb, MissionEventDigest.VerbGap, System.StringComparison.Ordinal))
                {
                    row = digest[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The Go to button's tooltip on a Docked partner row: the mission it opens when known,
        /// else the partner it leads to. Pure.
        /// </summary>
        internal static string BuildPartnerGoToTooltip(string partnerMissionName, string partnerText)
        {
            if (!string.IsNullOrEmpty(partnerMissionName))
                return "Show mission '" + partnerMissionName + "' in this list";
            return string.IsNullOrEmpty(partnerText)
                ? "Show the other side of this dock in this list"
                : "Show the other side of this dock in this list: " + partnerText;
        }

        // ===================== T1.6 - the loop-conflict outcome =====================

        /// <summary>
        /// The screen message for a loop that MOVED: enabling one mission's loop cleared the loop
        /// on the missions named in <paramref name="clearedNames"/>, which share a flight with it
        /// (one loop per recording tree, <c>MissionStore.ClearLoopsConflictingWith</c>).
        /// Returns null when nothing was cleared, so the caller posts nothing. Pure.
        /// <para><see cref="ParsekLog.ScreenMessage"/> prefixes "[Parsek] ", so the text starts
        /// with the outcome.</para>
        /// </summary>
        internal static string BuildLoopMovedScreenMessage(
            string winnerName, IReadOnlyList<string> clearedNames)
        {
            if (clearedNames == null || clearedNames.Count == 0)
                return null;
            string winner = string.IsNullOrEmpty(winnerName) ? "(mission)" : winnerName;
            var sb = new StringBuilder();
            sb.Append("Loop moved to '").Append(winner).Append("'. It shares a flight with ");
            for (int i = 0; i < clearedNames.Count; i++)
            {
                if (i > 0)
                    sb.Append(i == clearedNames.Count - 1 ? " and " : ", ");
                string name = string.IsNullOrEmpty(clearedNames[i]) ? "(mission)" : clearedNames[i];
                sb.Append('\'').Append(name).Append('\'');
            }
            sb.Append(", so only one of them can loop.");
            return sb.ToString();
        }
    }
}
