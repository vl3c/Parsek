using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.UI.Gallery
{
    /// <summary>
    /// The strings a mocked window MUST have drawn for the apply to count as applied.
    ///
    /// <para><b>WHY THIS EXISTS, and it is the load-bearing part of the whole op.</b> The
    /// obvious read-back - "is the injection member still the object I just wrote?" - is
    /// the vacuous read-back the <c>op=rect</c> settle was first written with and had to
    /// be fixed for: it compares a field with the value just written to it and cannot fail
    /// on any input. Only the DRAW witnesses a data swap. So the applier arms
    /// <c>GuiTreeRecorder.ArmForNextRepaint(label, writeToDisk: false)</c> - the
    /// <c>op=find</c> mechanism - and asserts that every string below appears in the
    /// TARGET WINDOW'S OWN subtree of the tree that frame produced.</para>
    ///
    /// <para><b>WHY THE WITNESSES ARE DERIVED AND NEVER TYPED.</b> Each one is read off
    /// the PAYLOAD, through the same pure per-column formatter the draw method calls. So a
    /// witness is a string that can only be in the tree because the window drew THIS
    /// model: it is not a constant a stale draw could coincidentally match, and it cannot
    /// drift from the cell the formatter renders, because it IS that call.</para>
    ///
    /// <para><b>AND WHY THE COVERED ROW COMES FIRST.</b> A generic "first row" scan
    /// produced witness sets that missed the state's point entirely - seven Structure
    /// states witnessed only their launch row, and several states shared one identical set - so a state could pass its read-back while the cell it exists to
    /// photograph was absent. <see cref="Covered"/> derives from the row that carries the
    /// state's own <c>Covers</c> branch and is tried FIRST; <see cref="Expected"/> only
    /// tops up from the generic scan afterwards. A state with a non-empty <c>Covers</c>
    /// whose covered derivation is empty is refused by the catalogue unit suite.</para>
    ///
    /// <para>Capped at <see cref="MaxWitnesses"/> per state. More would be a longer
    /// conjunction with no more discriminating power, and every extra term is another
    /// chance for a legitimately clipped or folded cell to fail a good capture. The
    /// applier additionally requires every witness to be ABSENT from a PRE-APPLY capture
    /// of the same window, which is what turns "this string is plausible" into "only the
    /// mock put it there".</para>
    /// </summary>
    internal static class GuiMockWitness
    {
        /// <summary>How many derived strings one apply asserts, at most.</summary>
        internal const int MaxWitnesses = 3;

        /// <summary>
        /// The shortest string that can serve as a witness.
        ///
        /// <para>TWO characters: a one-character floor would let the shared <c>-</c>
        /// placeholder through, which matches half the cells in any window.</para>
        /// </summary>
        internal const int MinWitnessLength = 2;

        // The window tab tokens this deriver switches on, named once.
        private const string FlightsTab = "outcomes";
        private const string RankingTab = "ranking", TimelineTab = "timeline", StatisticsTab = "statistics", RecordsTab = "records";

        /// <summary>
        /// The derived witness set for a built payload: the covered-row derivations first,
        /// then the generic scan up to the cap. Empty means the payload carries no
        /// drawable row at all, which the catalogue unit suite refuses outright - a state
        /// with no witness would make <c>mock-not-applied</c> vacuous for exactly that
        /// state.
        /// </summary>
        internal static List<string> Expected(GuiMockPayload payload, string tab,
                                              IReadOnlyList<string> covers)
        {
            List<string> found = Covered(payload, tab, covers);
            AppendGeneric(payload, tab, found);
            return found;
        }

        /// <summary>
        /// The witnesses derived from the rows that carry the state's own <c>Covers</c>
        /// branch keys, in <c>Covers</c> order. Empty when the state claims none.
        ///
        /// <para>This is the half that makes a witness set say something about the state.
        /// It is exposed separately so a unit cell can assert it is non-empty for every
        /// state that claims a branch, rather than trusting that the combined set happened
        /// to include one.</para>
        /// </summary>
        internal static List<string> Covered(GuiMockPayload payload, string tab,
                                             IReadOnlyList<string> covers)
        {
            var found = new List<string>();
            if (payload == null || covers == null) return found;
            for (int i = 0; i < covers.Count && found.Count < MaxWitnesses; i++)
            {
                string cover = covers[i];
                if (string.IsNullOrEmpty(cover)) continue;
                int dot = cover.IndexOf('.');
                if (dot <= 0 || dot >= cover.Length - 1) continue;
                string enumName = cover.Substring(0, dot);
                string member = cover.Substring(dot + 1);

                if (payload.Kerbals.HasValue)
                {
                    AppendKerbalsCovered(payload.Kerbals.Value, tab, enumName, member,
                                         found);
                    AppendKerbalsBoolCovered(payload.Kerbals.Value, tab, cover, found);
                }
                if (payload.Structure != null)
                {
                    AppendStructureCovered(payload.Structure, enumName, member, found);
                    AppendStructureBoolCovered(payload.Structure, cover, found);
                }
                if (payload.Profile != null)
                    AppendProfileCovered(payload.Profile, cover, found);
                if (payload.SpaceRace != null)
                    AppendSpaceRaceCovered(payload.SpaceRace, tab, enumName, member, found);
            }
            return found;
        }

        private static void AppendGeneric(GuiMockPayload payload, string tab,
                                          List<string> into)
        {
            if (payload == null) return;
            if (payload.Kerbals.HasValue) AppendKerbals(payload.Kerbals.Value, tab, into);
            if (payload.Structure != null) AppendStructure(payload.Structure, into);
            if (payload.Profile != null) AppendProfile(payload.Profile, into);
            if (payload.SpaceRace != null) AppendSpaceRace(payload.SpaceRace, tab, into);
        }

        // ----- kerbals: covered -----

        private static void AppendKerbalsCovered(
            KerbalsWindowUI.KerbalsViewModel vm, string tab, string enumName, string member,
            List<string> into)
        {
            if (enumName == "RosterStatus" && tab != FlightsTab)
            {
                KerbalsPresentation.RosterStatus want;
                if (!TryParseEnum(out want, member)) return;
                foreach (KerbalsPresentation.RosterRow row in AllRosterRows(vm))
                {
                    if (row.Status != want) continue;
                    // The STATUS cell is what the state is about, and for Lost / Reserved
                    // its hover text only exists because the real builder resolved the
                    // flight that created the loss or the hold.
                    Add(into, row.StatusText);
                    Add(into, row.StatusTooltipText);
                    return;
                }
                return;
            }

            if (enumName == "ChainMemberStatus" && tab != FlightsTab)
            {
                KerbalsWindowUI.ChainMemberStatus want;
                if (!TryParseEnum(out want, member)) return;
                foreach (KerbalsPresentation.RosterRow row in AllRosterRows(vm))
                {
                    if (!row.MemberStatus.HasValue || row.MemberStatus.Value != want) continue;
                    // A stand-in row nested under its owner is told apart by its Name cell
                    // (the tree glyph), so that is what must be witnessed.
                    Add(into, KerbalsWindowUI.FormatRosterNameCell(row));
                    return;
                }
                return;
            }

            if (enumName == "KerbalEndState")
            {
                KerbalEndState want;
                if (!TryParseEnum(out want, member)) return;
                if (tab == FlightsTab)
                {
                    List<KerbalsPresentation.FlightGroup> groups = vm.Flights;
                    if (groups == null) return;
                    for (int g = 0; g < groups.Count; g++)
                    {
                        List<KerbalsPresentation.FlightRow> rows = groups[g].Rows;
                        if (rows == null) continue;
                        for (int r = 0; r < rows.Count; r++)
                        {
                            if (rows[r].EndState != want) continue;
                            Add(into, rows[r].MissionCellText);
                            return;
                        }
                    }
                    return;
                }
                // On the Roster tab an end state shows through the Last flight cell.
                foreach (KerbalsPresentation.RosterRow row in AllRosterRows(vm))
                {
                    if (row.LastFlightText == null) continue;
                    if (row.LastFlightText.IndexOf(
                            KerbalsPresentation.FormatOutcome(want),
                            StringComparison.Ordinal) < 0)
                        continue;
                    Add(into, row.LastFlightText);
                    return;
                }
            }
        }

        // ----- structure: covered -----

        private static void AppendStructureCovered(GuiMockStructure structure,
                                                   string enumName, string member,
                                                   List<string> into)
        {
            if (enumName != "TerminalState") return;
            TerminalState want;
            if (!TryParseEnum(out want, member)) return;
            string label = MissionStructureListBuilder.FormatEndLabel(want);
            List<StructureStep> steps = structure.Steps;
            if (steps == null) return;
            for (int i = 0; i < steps.Count; i++)
            {
                if (!string.Equals(steps[i].Label, label, StringComparison.Ordinal))
                    continue;
                // The terminal word lives in the Event cell ("End: Orbiting"), so that is
                // what a TerminalState cover must witness.
                Add(into, steps[i].Label);
                Add(into, steps[i].Location);
                return;
            }
        }

        // ----- the bool-driven branches -----
        //
        // Reflection cannot see a branch decided by a bool, and several of the most
        // consequential cells in these windows are: (destroyed), (upcoming), a status
        // tooltip, a collapsed run. Each is a NAMED cover key (see GuiMockCompletenessTests.BoolBranches), and each derives
        // its witness from the row that carries the flag.

        private static void AppendKerbalsBoolCovered(
            KerbalsWindowUI.KerbalsViewModel vm, string tab, string cover, List<string> into)
        {
            switch (cover)
            {
                case "RosterRow.StatusTooltip":
                    if (tab == FlightsTab) return;
                    foreach (KerbalsPresentation.RosterRow row in AllRosterRows(vm))
                    {
                        if (string.IsNullOrEmpty(row.StatusTooltipText)) continue;
                        // The TOOLTIP is the cell this branch exists for, and the dump
                        // carries it as its own key - so it is the witness rather than the
                        // shortened status text beside it.
                        Add(into, row.StatusTooltipText);
                        return;
                    }
                    return;
                case "RosterRow.Chain":
                    // Two or more stand-in rows under one owner: the MID-branch glyph only
                    // a chain that deep draws.
                    if (tab == FlightsTab) return;
                    foreach (KerbalsPresentation.RosterRow row in AllRosterRows(vm))
                    {
                        if (row.Depth < 1 || row.IsLastInSlot) continue;
                        Add(into, KerbalsWindowUI.FormatRosterNameCell(row));
                        return;
                    }
                    return;
                case "FlightRow.MultiSegment":
                    if (tab != FlightsTab) return;
                    foreach (KerbalsPresentation.FlightRow row in AllFlightRows(vm))
                    {
                        if (row.SegmentCount < 2) continue;
                        // The collapsed-segment detail lives in the row's HOVER text since
                        // the 2026-09-15 mission collapse, which is the only place it
                        // still exists.
                        Add(into, row.SegmentSummaryText);
                        return;
                    }
                    return;
                case "FlightRow.CrewNote":
                    if (tab != FlightsTab) return;
                    foreach (KerbalsPresentation.FlightRow row in AllFlightRows(vm))
                    {
                        if (string.IsNullOrEmpty(row.StandInName)) continue;
                        Add(into, row.MissionCellText);
                        return;
                    }
                    return;
            }
        }

        private static void AppendStructureBoolCovered(GuiMockStructure structure,
                                                        string cover, List<string> into)
        {
            List<StructureStep> steps = structure.Steps;
            if (steps == null) return;
            switch (cover)
            {
                case "StructureStep.CollapsedRun":
                    for (int i = 0; i < steps.Count; i++)
                    {
                        if (steps[i].Label == null) continue;
                        if (steps[i].Label.IndexOf(" x", StringComparison.Ordinal) < 0)
                            continue;
                        Add(into, steps[i].Label);
                        return;
                    }
                    return;
            }
        }

        private static IEnumerable<KerbalsPresentation.FlightRow> AllFlightRows(
            KerbalsWindowUI.KerbalsViewModel vm)
        {
            List<KerbalsPresentation.FlightGroup> groups = vm.Flights;
            if (groups == null) yield break;
            for (int g = 0; g < groups.Count; g++)
            {
                List<KerbalsPresentation.FlightRow> rows = groups[g].Rows;
                if (rows == null) continue;
                for (int r = 0; r < rows.Count; r++) yield return rows[r];
            }
        }

        // ----- kerbals: generic -----

        private static IEnumerable<KerbalsPresentation.RosterRow> AllRosterRows(
            KerbalsWindowUI.KerbalsViewModel vm)
        {
            KerbalsPresentation.RosterRowSet set = vm.Roster;
            if (set.Involved != null)
                for (int i = 0; i < set.Involved.Count; i++) yield return set.Involved[i];
            if (set.Plain != null)
                for (int i = 0; i < set.Plain.Count; i++) yield return set.Plain[i];
        }

        private static void AppendKerbals(KerbalsWindowUI.KerbalsViewModel vm, string tab,
                                          List<string> into)
        {
            // The Flights tab draws NOTHING from the roster and vice versa, so the tab
            // decides which half can witness. `outcomes` is the Flights tab's wire token.
            if (tab == FlightsTab)
            {
                List<KerbalsPresentation.FlightGroup> groups = vm.Flights;
                if (groups == null) return;
                for (int g = 0; g < groups.Count && into.Count < MaxWitnesses; g++)
                {
                    // The group header draws as "<arrow> " + HeaderText, so the header
                    // text itself is a substring of a drawn node rather than a whole one -
                    // which is why the tree match is a CONTAINS (see the applier).
                    Add(into, groups[g].HeaderText);
                    List<KerbalsPresentation.FlightRow> rows = groups[g].Rows;
                    if (rows == null) continue;
                    for (int r = 0; r < rows.Count && into.Count < MaxWitnesses; r++)
                        Add(into, rows[r].MissionCellText);
                }
                return;
            }

            AppendRosterRows(vm.Roster.Involved, into);
            if (into.Count < MaxWitnesses) AppendRosterRows(vm.Roster.Plain, into);
        }

        private static void AppendRosterRows(List<KerbalsPresentation.RosterRow> rows,
                                             List<string> into)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Count && into.Count < MaxWitnesses; i++)
            {
                // StatusText and LastFlightText are drawn verbatim as their own cells
                // (DrawRosterRow). The Name cell is not used: it is the one cell every
                // real roster shares with a mocked one (the stock kerbal names).
                Add(into, rows[i].StatusText);
                Add(into, rows[i].LastFlightText);
            }
        }

        // ----- structure: generic -----

        private static void AppendStructure(GuiMockStructure structure, List<string> into)
        {
            List<StructureStep> steps = structure.Steps;
            if (steps == null) return;
            // BACKWARDS, because what makes a structure state distinctive is its ENDING -
            // a forward scan witnessed only the launch row, which every mission run draws,
            // and that was one of the review's findings.
            for (int i = steps.Count - 1; i >= 0 && into.Count < MaxWitnesses; i--)
            {
                Add(into, steps[i].Label);
                Add(into, steps[i].Location);
            }
        }

        // ----- profile -----

        // The row a covered bool branch names: the first row whose Spent the window draws in
        // the house orange (its Element and Spent cells), or the Empty row's sentence.
        private static void AppendProfileCovered(GuiMockProfile mock, string cover,
                                                 List<string> into)
        {
            List<MissionProfileRow> rows = mock.Profile != null ? mock.Profile.Rows : null;
            if (rows == null) return;
            for (int i = 0; i < rows.Count; i++)
            {
                MissionProfileRow row = rows[i];
                if (cover == "MissionProfileRow.SpentOrange"
                    && MissionProfileWindowUI.DrawsSpentInOrange(row))
                {
                    Add(into, row.Element);
                    return;
                }
                if (cover == "MissionProfileRow.Empty" && row.Kind == MissionProfileRowKind.Empty)
                {
                    Add(into, row.Element);
                    return;
                }
            }
        }

        // BACKWARDS, like the Log: a profile's distinctive rows are its ending, and every
        // flight starts with the same launch rows.
        private static void AppendProfile(GuiMockProfile mock, List<string> into)
        {
            List<MissionProfileRow> rows = mock.Profile != null ? mock.Profile.Rows : null;
            if (rows == null) return;
            for (int i = rows.Count - 1; i >= 0 && into.Count < MaxWitnesses; i--)
                Add(into, rows[i].Element);
        }

        // ----- space race -----

        /// <summary>The words that the covered dates of a Space Race board carry (<see cref="SpaceRaceText.DateWord"/>), each once.</summary>
        internal static List<string> DateWordsOf(SpaceRaceView view, IReadOnlyList<string> covers)
        {
            var words = new List<string>();
            foreach (string cover in covers)
            {
                ClaimStatus want;
                if (!cover.StartsWith("ClaimStatus.", StringComparison.Ordinal) || !TryParseEnum(out want, cover.Substring("ClaimStatus.".Length)))
                    continue;
                RaceDateView date = view.Dates.Find(d => d.IsInCell && (d.Entry.Marks & want) != 0);
                string word = date == null ? "" : SpaceRaceText.DateWord(date.Entry);
                if (word.Length > 0 && !words.Contains(word))
                    words.Add(word);
            }
            return words;
        }

        // The first drawn date that carries the covered mark; in the columns its words, which stand apart from the date.
        private static void AppendSpaceRaceCovered(GuiMockSpaceRace mock, string tab, string enumName,
                                                   string member, List<string> into)
        {
            ClaimStatus want;
            if (enumName != "ClaimStatus" || !TryParseEnum(out want, member)) return;
            if (tab == RankingTab || tab == TimelineTab)
            {
                foreach (string word in DateWordsOf(mock.View, new[] { enumName + "." + member }))
                    Add(into, word);
                return;
            }
            foreach (KeyValuePair<RaceDateView, string> date in SpaceRaceTexts(mock))
            {
                if ((date.Key.Entry.Marks & want) == 0) continue;
                Add(into, date.Value);
                return;
            }
        }

        private static void AppendSpaceRace(GuiMockSpaceRace mock, string tab, List<string> into)
        {
            Add(into, mock.Title);
            // The winner line itself can be drawn shortened.
            if (tab == RankingTab && mock.View.Winners != null)
                Add(into, SpaceRaceText.FinalScore);
            if (tab == StatisticsTab || tab == RecordsTab)
                AppendNumbers(mock, tab == RecordsTab ? SpaceRaceTab.Records : SpaceRaceTab.Statistics, into);
            else if (tab == RankingTab)
                AppendRanking(mock.View, mock.IsNarrow, into);
            else if (tab == TimelineTab)
                AppendTimeline(mock.View, into);
            else
            {
                // A name can be cut in a narrow column.
                if (!mock.IsNarrow)
                    Add(into, SpaceRaceText.Name(mock.View.Players[mock.View.Players.Count - 1]));
                foreach (KeyValuePair<RaceDateView, string> date in SpaceRaceTexts(mock))
                    Add(into, date.Value);
            }
        }

        // The ships of the first records, then the longer ones of the numbers; the narrowest window cuts those. Then the players, by
        // the beginning of their names, the last first in the narrowest window to tell it from the same race in the wide one.
        private static void AppendNumbers(GuiMockSpaceRace mock, SpaceRaceTab tab, List<string> into)
        {
            Func<string, float> noWidth = _ => 0f;
            List<SpaceRaceRow> rows = SpaceRaceTable.Build(mock.View, tab, mock.IsAllOpen ? null : new Dictionary<string, bool>(), SpaceRaceColumns.For(2000f, false),
                new SpaceRaceFonts { Cell = noWidth, Bold = noWidth, Small = noWidth }, name => name);
            if (!mock.IsNarrow)
                foreach (Func<SpaceRaceCell, string> textOf in new Func<SpaceRaceCell, string>[] { c => c.Beside, c => c.Text.Length > 2 ? c.Text : "" })
                    foreach (SpaceRaceCell cell in rows.Where(r => r.Cells != null).SelectMany(r => r.Cells).Where(c => c != null))
                        Add(into, textOf(cell));
            foreach (RacePlayerBlock player in mock.IsNarrow ? mock.View.Players.AsEnumerable().Reverse() : mock.View.Players)
                Add(into, player.DisplayName.Substring(0, Math.Min(player.DisplayName.Length, 5)));
            foreach (SpaceRaceRow row in rows)
                Add(into, row.Label);
        }

        // The names over the columns, the last first, which tells the races apart. In the narrowest window a wide
        // name is cut, so only its beginning is asked for.
        private static void AppendRanking(SpaceRaceView view, bool isNarrow, List<string> into)
        {
            List<RaceColumn> columns = RaceColumn.Of(view);
            for (int i = columns.Count - 1; i >= 0; i--)
            {
                string name = SpaceRaceText.ColumnName(view.Players[columns[i].Player], columns[i].Rank);
                Add(into, isNarrow ? name.Substring(0, Math.Min(name.Length, 5)) : name);
            }
        }

        // The line of the own day, which the tab opens on, and the row above it.
        private static void AppendTimeline(SpaceRaceView view, List<string> into)
        {
            RaceTimeline timeline = RaceTimeline.Build(view, view.Players.Find(p => p.IsLocal).FrontierUT, true, new long[0]);
            int own = timeline.Rows.FindIndex(r => r.RowKind == TimelineRowKind.You);
            Add(into, SpaceRaceText.YourDay(timeline));
            if (own > 0 && timeline.Rows[own - 1].RowKind == TimelineRowKind.Day)
                Add(into, SpaceRaceText.DayName(timeline.Rows[own - 1].Day));
        }

        private static IEnumerable<KeyValuePair<RaceDateView, string>> SpaceRaceTexts(GuiMockSpaceRace mock)
        {
            return SpaceRaceTexts(mock, mock.View.Lines);
        }

        internal static IEnumerable<KeyValuePair<RaceDateView, string>> SpaceRaceTexts(GuiMockSpaceRace mock, IEnumerable<RaceLineView> lines)
        {
            foreach (RaceLineView line in lines)
            {
                if (line.Cells == null) continue;
                foreach (RaceCellView cell in line.Cells)
                {
                    if (cell.Date == null) continue;
                    // The time of day can have no room beside words and in a narrow column, the day none behind the longest words.
                    string word = SpaceRaceText.DateWord(cell.Date.Entry);
                    if (word.Length > 0 && (word == SpaceRaceText.AfterTheEnd || cell.ShowTimeOfDay || mock.IsNarrow))
                        yield return new KeyValuePair<RaceDateView, string>(cell.Date, word);
                    else
                        yield return new KeyValuePair<RaceDateView, string>(cell.Date, SpaceRaceText.Cell(cell, mock.IsNarrow ? _ => false : (Func<string, bool>)null));
                }
            }
        }

        // ----- shared -----

        private static bool TryParseEnum<T>(out T value, string member) where T : struct
        {
            value = default(T);
            if (string.IsNullOrEmpty(member)) return false;
            if (!Enum.IsDefined(typeof(T), member)) return false;
            value = (T)Enum.Parse(typeof(T), member);
            return true;
        }

        /// <summary>
        /// Adds a candidate when it is a usable witness: non-empty, not the <c>-</c>
        /// placeholder every column shares, at least <see cref="MinWitnessLength"/>
        /// characters, NOT a bare number, and not already in the set.
        ///
        /// <para>The bare-number exclusion is not decoration - the doc claimed it before
        /// the code did it, which the review caught. A UT, a level number, a reward and a
        /// deadline are all numbers a real window draws every frame, so a numeric witness
        /// would be satisfied by any capture of the same window. A candidate counts as a
        /// number when it contains no letter at all, which also drops <c>"--"</c> and
        /// <c>"0.0%"</c>.</para>
        /// </summary>
        private static void Add(List<string> into, string candidate)
        {
            if (into.Count >= MaxWitnesses) return;
            if (string.IsNullOrEmpty(candidate)) return;
            if (candidate == KerbalsPresentation.EmptyCell) return;
            string trimmed = candidate.Trim();
            if (trimmed.Length < MinWitnessLength) return;
            if (!HasLetter(trimmed)) return;
            for (int i = 0; i < into.Count; i++)
                if (string.Equals(into[i], candidate, StringComparison.Ordinal))
                    return;
            into.Add(candidate);
        }

        private static bool HasLetter(string text)
        {
            for (int i = 0; i < text.Length; i++)
                if (char.IsLetter(text[i])) return true;
            return false;
        }
    }
}
