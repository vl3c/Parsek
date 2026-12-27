using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class MissionStructureListBuilder
    {
        // ------------------------------------------------------------------
        // Science data moves (Recording.ScienceDataMoves) and the data aboard at the end
        // ------------------------------------------------------------------

        /// <summary>The two records of one move (its Left and Arrived ends) carry the same UT;
        /// this is the slack the dedupe allows.</summary>
        internal const double DataMoveTwinToleranceSeconds = 0.5;

        private struct DataMoveRow
        {
            internal Recording Rec;
            internal ScienceDataMove Move;
            internal string Key;
        }

        // The stock ExperimentSituations words, keyed by the token a subject id carries.
        private static readonly string[] SituationTokens =
            { "SrfLanded", "SrfSplashed", "FlyingLow", "FlyingHigh", "InSpaceLow", "InSpaceHigh" };
        private static readonly string[] SituationWords =
            { "landed", "splashed", "flying low", "flying high", "in space low", "in space high" };

        /// <summary>
        /// "temperatureScan@KerbinFlyingLowShores" -> "flying low at Shores";
        /// "mysteryGoo@KerbinInSpaceLow" -> "in space low"; null when the id names no
        /// situation. Pure.
        /// </summary>
        internal static string SubjectSituationText(string subjectId)
            => SubjectSituationText(subjectId, null);

        /// <summary>
        /// The situation text with the subject's body added when <paramref name="location"/>
        /// (the row's Location column) does not already name it: "in space high over the Mun",
        /// "landed at Midlands on the Mun". A null location adds no body. Pure.
        /// </summary>
        internal static string SubjectSituationText(string subjectId, string location)
        {
            if (string.IsNullOrEmpty(subjectId)) return null;
            int at = subjectId.IndexOf('@');
            if (at < 0) return null;
            string rest = subjectId.Substring(at + 1);
            int best = -1, bestAt = int.MaxValue;
            for (int i = 0; i < SituationTokens.Length; i++)
            {
                int idx = rest.IndexOf(SituationTokens[i], StringComparison.Ordinal);
                // FlyingLow / FlyingHigh and InSpaceLow / InSpaceHigh share no prefix with
                // each other's full token, so the earliest full match is the situation.
                if (idx >= 0 && idx < bestAt)
                {
                    best = i;
                    bestAt = idx;
                }
            }
            if (best < 0) return null;
            string biome = rest.Substring(bestAt + SituationTokens[best].Length);
            string text = string.IsNullOrEmpty(biome)
                ? SituationWords[best]
                : SituationWords[best] + " at " + SpaceWords(biome);
            string body = rest.Substring(0, bestAt);
            if (location == null || body.Length == 0 || LocationNamesBody(location, body))
                return text;
            bool onGround = best <= 1; // SrfLanded, SrfSplashed
            return text + (onGround ? " on " : " over ") + BodyWords(body);
        }

        /// <summary>True when a Location column text ("Mun", "Mun, Midlands", "Mun orbit")
        /// names <paramref name="body"/>. Pure.</summary>
        internal static bool LocationNamesBody(string location, string body)
        {
            if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(body)) return false;
            if (!location.StartsWith(body, StringComparison.Ordinal)) return false;
            return location.Length == body.Length || location[body.Length] == ',' || location[body.Length] == ' ';
        }

        // The Mun takes the article players use for it; every other body is its own name.
        private static string BodyWords(string body)
            => string.Equals(body, "Mun", StringComparison.Ordinal) ? "the Mun" : body;

        /// <summary>The experiment title of a subject id ("Mystery Goo"), "data" when none.</summary>
        internal static string SubjectTitle(StructureLogDetail detail, string subjectId)
            => ExperimentDisplayName(detail, ExperimentIdOfSubject(subjectId)) ?? "data";

        /// <summary>
        /// The subject entries of one row: each experiment title once ("xN" for repeats), then
        /// the situation once when every subject shares it; with mixed situations each entry
        /// carries its own ("Crew Report in space low"). Pure over the injected titles.
        /// </summary>
        internal static List<string> SubjectEntries(StructureLogDetail detail, IList<string> subjectIds,
            string location = null)
        {
            var titles = new List<string>(subjectIds.Count);
            string shared = null;
            bool same = true;
            for (int i = 0; i < subjectIds.Count; i++)
            {
                string sit = SubjectSituationText(subjectIds[i], location);
                if (i == 0) shared = sit;
                else if (!string.Equals(sit, shared, StringComparison.Ordinal)) same = false;
            }
            for (int i = 0; i < subjectIds.Count; i++)
            {
                string title = SubjectTitle(detail, subjectIds[i]);
                string sit = SubjectSituationText(subjectIds[i], location);
                titles.Add(!same && sit != null ? title + " " + sit : title);
            }
            List<string> entries = FormatTitleGroups(titles);
            if (same && shared != null) entries.Add(shared);
            return entries;
        }

        private static void AddScienceDataMoveSteps(List<StructureStep> steps, BuildContext ctx,
            StructureLogDetail detail)
        {
            if (ctx.Tree.Recordings == null) return;
            var rows = new List<DataMoveRow>();
            var orderedRecs = new List<Recording>(ctx.Tree.Recordings.Values);
            orderedRecs.Sort((a, b) => string.CompareOrdinal(a?.RecordingId, b?.RecordingId));
            List<ScienceDataMove> arrivals = ArrivedMoves(orderedRecs);
            foreach (Recording rec in orderedRecs)
            {
                if (rec?.ScienceDataMoves == null) continue;
                foreach (ScienceDataMove m in rec.ScienceDataMoves)
                {
                    // A move a later build wrote is held verbatim and not shown.
                    if (m == null || m.IsRaw) continue;
                    if (HasArrivedTwin(arrivals, m))
                    {
                        ctx.SkippedDataMoveTwins++;
                        continue;
                    }
                    rows.Add(new DataMoveRow { Rec = rec, Move = m, Key = DataMoveGroupKey(ctx, m) });
                    if (!string.IsNullOrEmpty(m.CounterpartVesselName)
                        && !string.Equals(CounterpartVesselText(ctx, m), m.CounterpartVesselName, StringComparison.Ordinal))
                        ctx.CounterpartNamesCurrent++;
                }
            }
            ctx.DataMoves = rows.Count;
            rows.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Rec.RecordingId, b.Rec.RecordingId);
                if (c != 0) return c;
                c = a.Move.UT.CompareTo(b.Move.UT);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });

            // One row per recording, moment, cause and holder: a kerbal boarding with seven
            // subjects stored into the pod is one row.
            var used = new bool[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                if (used[i]) continue;
                var group = new List<DataMoveRow> { rows[i] };
                used[i] = true;
                for (int j = i + 1; j < rows.Count; j++)
                {
                    if (rows[j].Rec != rows[i].Rec || rows[j].Move.UT - rows[i].Move.UT > DefaultStageMomentSeconds)
                        break;
                    if (used[j] || !string.Equals(rows[j].Key, rows[i].Key, StringComparison.Ordinal)) continue;
                    group.Add(rows[j]);
                    used[j] = true;
                }
                steps.Add(BuildDataMoveStep(ctx, detail, group));
            }
        }

        private static List<ScienceDataMove> ArrivedMoves(List<Recording> recs)
        {
            var arrivals = new List<ScienceDataMove>();
            foreach (Recording rec in recs)
            {
                if (rec?.ScienceDataMoves == null) continue;
                foreach (ScienceDataMove x in rec.ScienceDataMoves)
                    if (x != null && !x.IsRaw && x.Side == ScienceDataMoveSide.Arrived
                        && x.Cause == ScienceDataMoveCause.Moved)
                        arrivals.Add(x);
            }
            return arrivals;
        }

        // A Left end of a move whose Arrived end is on a recording of this tree shows there.
        // The two ends match by subject, moment and the two parts' persistentIds, never by
        // recording id: the optimizer's splits and merges re-key recordings after the move.
        private static bool HasArrivedTwin(List<ScienceDataMove> arrivals, ScienceDataMove m)
        {
            if (m.Side != ScienceDataMoveSide.Left || m.Cause != ScienceDataMoveCause.Moved
                || m.CounterpartPartPersistentId == 0 || m.PartPersistentId == 0)
                return false;
            foreach (ScienceDataMove x in arrivals)
            {
                if (x.PartPersistentId == m.CounterpartPartPersistentId
                    && x.CounterpartPartPersistentId == m.PartPersistentId
                    && string.Equals(x.SubjectId, m.SubjectId, StringComparison.Ordinal)
                    && Math.Abs(x.UT - m.UT) <= DataMoveTwinToleranceSeconds)
                    return true;
            }
            return false;
        }

        // Rows group by what they name: a transmitter or lab row by that part, an arrival or a
        // run into a holder by its destination (sources are listed), everything else by both
        // holders.
        private static string DataMoveGroupKey(BuildContext ctx, ScienceDataMove m)
        {
            bool byOwn = !(m.Side == ScienceDataMoveSide.Left
                           && (m.Cause == ScienceDataMoveCause.Transmitted || m.Cause == ScienceDataMoveCause.ProcessedInLab));
            bool byOther = !(m.Side == ScienceDataMoveSide.Arrived
                             && (m.Cause == ScienceDataMoveCause.Moved || m.Cause == ScienceDataMoveCause.RunIntoHolder));
            string own = byOwn ? (m.HolderKerbal ?? "") + "|" + (m.PartName ?? "") + "|" + m.PartPersistentId : "";
            string other = byOther
                ? (m.CounterpartKerbal ?? "") + "|" + (m.CounterpartPartName ?? "") + "|" + (CounterpartVesselText(ctx, m) ?? "")
                : "";
            return (int)m.Side + ":" + (int)m.Cause + ":" + own + ":" + other;
        }

        private static string OwnHolderText(BuildContext ctx, ScienceDataMove m)
            => !string.IsNullOrEmpty(m.HolderKerbal) ? m.HolderKerbal : ctx.Title(m.PartName);

        private static string OtherHolderText(BuildContext ctx, ScienceDataMove m)
        {
            if (!string.IsNullOrEmpty(m.CounterpartKerbal)) return m.CounterpartKerbal;
            if (string.IsNullOrEmpty(m.CounterpartPartName)) return null;
            string title = ctx.Title(m.CounterpartPartName);
            string vessel = CounterpartVesselText(ctx, m);
            return string.IsNullOrEmpty(vessel) ? title : title + " on " + vessel;
        }

        // The counterpart's vessel as a row names it (owner rule D, design-vessel-and-mission-
        // names.md 7.11): the vessel's current name when the move's counterpart recording is in
        // this tree (a rename after the move shows), else the name stored with the move. The
        // stored text is never rewritten. Null when the move names no other vessel.
        private static string CounterpartVesselText(BuildContext ctx, ScienceDataMove m)
        {
            string stored = m.CounterpartVesselName;
            if (string.IsNullOrEmpty(stored)) return stored;
            string current = ResolveCounterpartVesselName(ctx, m.CounterpartRecordingId);
            return string.IsNullOrEmpty(current) ? stored : current;
        }

        private static string ResolveCounterpartVesselName(BuildContext ctx, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId) || ctx.Rec(recordingId) == null) return null;
            string name = ctx.VesselOf(recordingId);
            return string.IsNullOrEmpty(name) || name == "(vessel)" ? null : name;
        }

        private static StructureStep BuildDataMoveStep(BuildContext ctx, StructureLogDetail detail,
            List<DataMoveRow> group)
        {
            DataMoveRow first = group[0];
            ScienceDataMove m = first.Move;
            var subjects = new List<string>(group.Count);
            foreach (DataMoveRow r in group) subjects.Add(r.Move.SubjectId);
            string location = StructureLocationFormatter.AtRecordingTrajectory(first.Rec, m.UT);
            List<string> entries = SubjectEntries(detail, subjects, location);
            DataMoveWording(ctx, group, out string head, out string tail, out string note);

            string full, label;
            if (m.Cause == ScienceDataMoveCause.RunIntoHolder)
            {
                // Every run of one moment into one holder (a For Science! pass after a
                // situation change) is one row in the #2889 experiment row's shape (owner
                // ruling 2026-11-29): "Experiments: Crew Report, Temperature Scan, data in
                // Mk1 Command Pod".
                string runHead = subjects.Count > 1 ? "Experiments" : "Experiment";
                string run = runHead + ": " + RunSubjectsText(detail, subjects, location);
                full = run + tail;
                label = RunLabel(runHead, run, tail, RunTitles(detail, subjects), subjects.Count);
            }
            else
            {
                string body = head + " (" + string.Join(", ", entries.ToArray()) + ")" + tail;
                full = body + note;
                label = body.Length <= EventCellCharBudget ? body : ShortenList(head, entries);
                // No entry fits: the titles without their situation ("Data went with
                // SC-9001 Science Jr. (Materials Study)"), else the count ("Data stored in Mk1
                // Command Pod (3 results)").
                if (label.Length > EventCellCharBudget || label == head + " (...)")
                {
                    var titles = new List<string>(subjects.Count);
                    foreach (string sub in subjects) titles.Add(SubjectTitle(detail, sub));
                    label = ShortenList(head, FormatTitleGroups(titles));
                }
                if (label.Length > EventCellCharBudget || label == head + " (...)")
                    label = head + " (" + ResultsText(subjects.Count) + ")";
                if (label.Length > EventCellCharBudget) label = head;
            }
            return new StructureStep
            {
                UT = m.UT,
                Kind = StructureStepKind.Science,
                Label = label,
                Tooltip = label == full ? null : full,
                Location = location,
                VesselName = ctx.VesselOf(first.Rec.RecordingId),
                RecordingId = first.Rec.RecordingId,
                SortPid = m.PartPersistentId
            };
        }

        private static List<string> RunTitles(StructureLogDetail detail, List<string> subjects)
        {
            var titles = new List<string>(subjects.Count);
            foreach (string s in subjects) titles.Add(SubjectTitle(detail, s));
            return FormatTitleGroups(titles);
        }

        // The first text that fits the Event cell: the whole row with situation and holder;
        // the titles and the holder; the row without the holder; the titles alone; the first
        // titles, "..." and the holder; the first titles and "..."; the count. Every title
        // before the holder: the hover has the rest.
        internal static string RunLabel(string runHead, string run, string tail, List<string> names, int count)
        {
            string prefix = runHead + ": ";
            string all = prefix + string.Join(", ", names.ToArray());
            var candidates = new List<string> { run + tail, all + tail, run, all };
            for (int keep = names.Count - 1; keep >= 1; keep--)
                candidates.Add(prefix + string.Join(", ", names.GetRange(0, keep).ToArray()) + ", ..." + tail);
            for (int keep = names.Count - 1; keep >= 1; keep--)
                candidates.Add(prefix + string.Join(", ", names.GetRange(0, keep).ToArray()) + ", ...");
            foreach (string c in candidates)
                if (c.Length <= EventCellCharBudget) return c;
            return prefix + ResultsText(count);
        }

        // "Temperature Scan (in space high)", "Crew Report, Temperature Scan (landed at Shores)",
        // the #2889 experiment row's shape.
        private static string RunSubjectsText(StructureLogDetail detail, List<string> subjects, string location)
        {
            List<string> names = RunTitles(detail, subjects);
            List<string> entries = SubjectEntries(detail, subjects, location);
            bool shared = entries.Count == names.Count + 1;
            return shared
                ? string.Join(", ", names.ToArray()) + " (" + entries[entries.Count - 1] + ")"
                : string.Join(", ", entries.ToArray());
        }

        private static void DataMoveWording(BuildContext ctx, List<DataMoveRow> group,
            out string head, out string tail, out string note)
        {
            ScienceDataMove m = group[0].Move;
            string own = OwnHolderText(ctx, m);
            string other = OtherHolderText(ctx, m);
            tail = "";
            note = "";
            switch (m.Cause)
            {
                case ScienceDataMoveCause.Moved:
                    MovedWording(ctx, group, out head, out tail);
                    return;
                case ScienceDataMoveCause.Transmitted:
                    head = other != null ? "Data sent by " + other : "Data sent";
                    return;
                case ScienceDataMoveCause.ProcessedInLab:
                    head = other != null ? "Data processed in " + other : "Data processed in a lab";
                    return;
                case ScienceDataMoveCause.LostWithPart:
                    head = "Data lost with " + own;
                    return;
                case ScienceDataMoveCause.Discarded:
                    head = other != null ? "Duplicate data thrown away" : "Data discarded";
                    tail = " from " + own;
                    if (other != null) note = ", a copy stays in " + other;
                    return;
                case ScienceDataMoveCause.ReturnedFromTransmitter:
                    head = "Data returned to " + own;
                    if (other != null) tail = " from " + other;
                    return;
                case ScienceDataMoveCause.WentWithPart:
                    // A split carried the holder onto another vessel: the new vessel's name
                    // goes to the hover.
                    head = "Data went with " + own;
                    if (!string.IsNullOrEmpty(m.CounterpartKerbal)) note = ", now on " + m.CounterpartKerbal;
                    else
                    {
                        string vessel = CounterpartVesselText(ctx, m);
                        if (!string.IsNullOrEmpty(vessel)) note = ", now on " + vessel;
                    }
                    return;
                case ScienceDataMoveCause.RunIntoHolder:
                    head = "Experiment";
                    tail = ", data in " + own;
                    return;
                default:
                    head = "Data added to " + own;
                    return;
            }
        }

        // An arrival names its destination and lists every source; a Left end shown alone
        // (the destination is not recorded by this tree) names both from its own side.
        private static void MovedWording(BuildContext ctx, List<DataMoveRow> group, out string head, out string tail)
        {
            ScienceDataMove m = group[0].Move;
            string toKerbal, toText;
            var froms = new List<string>();
            bool allFromKerbals = true;
            if (m.Side == ScienceDataMoveSide.Arrived)
            {
                toKerbal = m.HolderKerbal;
                toText = OwnHolderText(ctx, m);
                foreach (DataMoveRow r in group)
                {
                    froms.Add(OtherHolderText(ctx, r.Move) ?? "another vessel");
                    if (string.IsNullOrEmpty(r.Move.CounterpartKerbal)) allFromKerbals = false;
                }
            }
            else
            {
                toKerbal = m.CounterpartKerbal;
                toText = OtherHolderText(ctx, m) ?? "another vessel";
                froms.Add(OwnHolderText(ctx, m));
                allFromKerbals = !string.IsNullOrEmpty(m.HolderKerbal);
            }
            if (!string.IsNullOrEmpty(toKerbal)) head = "Data taken by " + toKerbal;
            else if (allFromKerbals) head = "Data stored in " + toText;
            else head = "Data moved to " + toText;
            tail = " from " + string.Join(", ", DistinctInOrder(froms).ToArray());
        }

        private static List<string> DistinctInOrder(List<string> items)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>(items.Count);
            foreach (string s in items)
                if (s != null && seen.Add(s)) result.Add(s);
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        // ------------------------------------------------------------------
        // Data aboard at the end
        // ------------------------------------------------------------------

        /// <summary>One subject a vessel snapshot holds: the holding part, its crew value
        /// (the kerbal of an EVA part), the subject.</summary>
        internal struct SnapshotScienceData
        {
            internal string PartName;
            internal string Crew;
            internal string SubjectId;
        }

        /// <summary>
        /// Every <c>ScienceData</c> child of every MODULE of every PART of a vessel snapshot
        /// (experiment and container modules both save their data that way). Pure.
        /// </summary>
        internal static List<SnapshotScienceData> ReadSnapshotScienceData(ConfigNode vessel)
        {
            var result = new List<SnapshotScienceData>();
            if (vessel == null) return result;
            foreach (ConfigNode part in vessel.GetNodes("PART"))
            {
                string partName = part.GetValue("name");
                string crew = part.GetValue("crew");
                foreach (ConfigNode module in part.GetNodes("MODULE"))
                    foreach (ConfigNode data in module.GetNodes("ScienceData"))
                    {
                        string subject = data.GetValue("subjectID");
                        if (string.IsNullOrEmpty(subject)) continue;
                        result.Add(new SnapshotScienceData { PartName = partName, Crew = crew, SubjectId = subject });
                    }
            }
            return result;
        }

        // A vessel's last segment that ends with data still aboard and not recovered (a
        // recovery has its payout row; a crash lost the data; a dock or board hands it to the
        // other vessel, whose end row names it).
        private static void AddDataAboardSteps(List<StructureStep> steps, BuildContext ctx,
            StructureLogDetail detail)
        {
            foreach (MissionLeg leg in ctx.Structure.LegsById.Values)
            {
                TerminalState? term = leg.TerminalStateValue;
                if (term == TerminalState.Recovered || term == TerminalState.Destroyed
                    || term == TerminalState.Docked || term == TerminalState.Boarded)
                    continue;
                if (ContinuesInChain(ctx, leg)) continue;
                Recording rec = ctx.Rec(leg.RecordingId);
                // A leg that split (undock, decouple, EVA) goes on in its child recordings.
                if (rec == null || !string.IsNullOrEmpty(rec.ChildBranchPointId)) continue;
                List<SnapshotScienceData> aboard = ReadSnapshotScienceData(rec.VesselSnapshot);
                if (aboard.Count == 0) continue;
                string location = term.HasValue
                    ? TerminalLocation(rec, term.Value, leg.EndsEscaping)
                    : StructureLocationFormatter.AtRecordingTrajectory(rec, leg.EndUT);
                string label, full;
                DataAboardText(ctx, detail, rec, aboard, location, out label, out full);
                ctx.DataAboardRows++;
                steps.Add(new StructureStep
                {
                    UT = leg.EndUT,
                    Kind = StructureStepKind.Science,
                    Label = label,
                    Tooltip = label == full ? null : full,
                    Location = location,
                    VesselName = ctx.VesselOf(leg.RecordingId),
                    RecordingId = leg.RecordingId
                });
            }
        }

        /// <summary>
        /// The Data aboard row's texts. Label: the titles per holder, "Data aboard: Crew Report,
        /// Temperature Scan x2 (Mk1 Command Pod)"; past the Event budget the counts per holder,
        /// "Data aboard: 7 results (Mk1 Command Pod)"; past that the total. Full: every subject
        /// with its situation, per holder.
        /// </summary>
        private static void DataAboardText(BuildContext ctx, StructureLogDetail detail, Recording rec,
            List<SnapshotScienceData> aboard, string location, out string label, out string full)
        {
            var holders = new List<string>();
            var subjectsByHolder = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (SnapshotScienceData d in aboard)
            {
                string holder = IsEvaKerbalPart(d.PartName)
                    ? (!string.IsNullOrEmpty(d.Crew) ? d.Crew : (rec.EvaCrewName ?? ctx.Title(d.PartName)))
                    : ctx.Title(d.PartName);
                holder = holder ?? "";
                if (!subjectsByHolder.TryGetValue(holder, out List<string> list))
                {
                    list = new List<string>();
                    subjectsByHolder[holder] = list;
                    holders.Add(holder);
                }
                list.Add(d.SubjectId);
            }
            holders.Sort(StringComparer.Ordinal);
            const string head = "Data aboard: ";
            var titled = new List<string>(holders.Count);
            var counted = new List<string>(holders.Count);
            var detailed = new List<string>(holders.Count);
            foreach (string holder in holders)
            {
                List<string> subjects = subjectsByHolder[holder];
                var titles = new List<string>(subjects.Count);
                foreach (string subject in subjects) titles.Add(SubjectTitle(detail, subject));
                titled.Add(string.Join(", ", FormatTitleGroups(titles).ToArray()) + " (" + holder + ")");
                counted.Add(ResultsText(subjects.Count) + " (" + holder + ")");
                detailed.Add(string.Join(", ", SubjectEntriesEach(detail, subjects, location).ToArray()) + " (" + holder + ")");
            }
            full = head + string.Join("; ", detailed.ToArray());
            label = head + string.Join("; ", titled.ToArray());
            if (label.Length > EventCellCharBudget) label = head + string.Join("; ", counted.ToArray());
            if (label.Length > EventCellCharBudget) label = head + ResultsText(aboard.Count);
        }

        private static string ResultsText(int count)
            => count.ToString(System.Globalization.CultureInfo.InvariantCulture) + (count == 1 ? " result" : " results");

        // Each subject with its own situation, repeats grouped: "Crew Report landed at Launch Pad x2".
        private static List<string> SubjectEntriesEach(StructureLogDetail detail, List<string> subjects,
            string location)
        {
            var items = new List<string>(subjects.Count);
            foreach (string subject in subjects)
            {
                string sit = SubjectSituationText(subject, location);
                items.Add(SubjectTitle(detail, subject) + (sit != null ? " " + sit : ""));
            }
            return FormatTitleGroups(items);
        }

        internal static bool IsEvaKerbalPart(string partName)
            => !string.IsNullOrEmpty(partName) && partName.StartsWith("kerbalEVA", StringComparison.Ordinal);
    }
}
