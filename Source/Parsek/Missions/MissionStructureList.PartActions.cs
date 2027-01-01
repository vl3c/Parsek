using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The live lookups the Log's part-action and science rows need, supplied by the window so
    /// the builder stays pure. Every member is optional: a null lookup degrades the row text
    /// (a part title in place of an experiment title), never the row itself.
    /// </summary>
    internal sealed class StructureLogDetail
    {
        /// <summary>(part name, module index) -> the experiment id of that part's science
        /// module (<c>ModuleScienceExperiment.experimentID</c>); null when it is not one.</summary>
        internal Func<string, int, string> ExperimentOfPart;

        /// <summary>Experiment id -> its player-facing title ("Crew Report"); null when unknown.</summary>
        internal Func<string, string> ExperimentTitle;

        /// <summary>The effective ledger (ELS). Its <see cref="GameActionType.ScienceEarning"/>
        /// rows tagged to a recording of the tree become "Science transmitted / recovered"
        /// rows. Null shows none.</summary>
        internal IReadOnlyList<GameAction> LedgerActions;
    }

    internal static partial class MissionStructureListBuilder
    {
        /// <summary>One physical action on one part recorded on two recordings (a split, a
        /// dock) lands within this window on both; the copy on the second recording is dropped.</summary>
        internal const double ActionDedupToleranceSeconds = 0.5;

        /// <summary>Science credits of one recording this close together read as one payout
        /// (a recovery pays every stored subject in the same frame).</summary>
        internal const double ScienceCreditMomentSeconds = 1.0;

        // ------------------------------------------------------------------
        // Part actions
        // ------------------------------------------------------------------

        /// <summary>
        /// The Event head a recorded part event reads as in the Log, or null when the event is
        /// not one the Log shows. Shown: what the player does to parts (deploy / retract, gear,
        /// bays, lights, chutes, engines on / off, drills and converters, drain valves, the jetpack, a science
        /// experiment run) and two things that happen to them (a panel or a wheel broken) with
        /// their repair. Not shown: momentary or continuous signals (throttle, RCS puffs,
        /// jetpack thrust, heat glow, a kerbal falling over), robotic motion (the recorder
        /// cannot tell a hinge the player moved from a rover wheel turning as it drives), parts
        /// destroyed (the End row reads a crash), and the events other rows already cover
        /// (staging, jettisons, docking).
        /// </summary>
        internal static string ActionHead(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.DeployableExtended: return "Deployed";
                case PartEventType.DeployableRetracted: return "Retracted";
                case PartEventType.DeployableBroken: return "Broken";
                case PartEventType.GearDeployed: return "Gear deployed";
                case PartEventType.GearRetracted: return "Gear retracted";
                case PartEventType.CargoBayOpened: return "Bay opened";
                case PartEventType.CargoBayClosed: return "Bay closed";
                case PartEventType.LightOn: return "Lights on";
                case PartEventType.LightOff: return "Lights off";
                case PartEventType.LightBlinkEnabled: return "Lights blinking";
                case PartEventType.LightBlinkDisabled: return "Lights steady";
                case PartEventType.ParachuteSemiDeployed: return "Parachute semi-deployed";
                case PartEventType.ParachuteDeployed: return "Parachute deployed";
                case PartEventType.ParachuteCut: return "Parachute cut";
                case PartEventType.ParachuteRepacked: return "Parachute repacked";
                case PartEventType.ParachuteDestroyed: return "Parachute destroyed";
                case PartEventType.EngineIgnited: return "Engine on";
                case PartEventType.EngineShutdown: return "Engine off";
                case PartEventType.ConverterActivated: return "Started";
                case PartEventType.ConverterDeactivated: return "Stopped";
                case PartEventType.EvaJetpackDeployed: return "Jetpack out";
                case PartEventType.EvaJetpackStowed: return "Jetpack stowed";
                case PartEventType.WheelBroken: return "Wheel broken";
                case PartEventType.WheelRepaired: return "Wheel repaired";
                case PartEventType.ScienceExperimentRun: return "Experiment";
                case PartEventType.DrainValveOpened: return "Valve opened";
                case PartEventType.DrainValveClosed: return "Valve closed";
                // Which RCS nozzles fire: a continuous signal like the RCS power events.
                case PartEventType.RCSNozzles: return null;
                case PartEventType.PartRepainted: return null;
                case PartEventType.KerbalHelmetSet: return null;
                case PartEventType.ConvertersChanged: return null;
                default: return null;
            }
        }

        // The on / off families: an event is a re-statement (a seed, a resume, a recorder
        // re-reading the state it already wrote) when the latest earlier event of its family
        // on the same part, along its own lineage, is the same event.
        internal static int ActionFamily(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                case PartEventType.DeployableBroken: return 1;
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted: return 2;
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed: return 3;
                case PartEventType.LightOn:
                case PartEventType.LightOff: return 4;
                case PartEventType.LightBlinkEnabled:
                case PartEventType.LightBlinkDisabled: return 5;
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteRepacked:
                case PartEventType.ParachuteDestroyed: return 6;
                case PartEventType.EngineIgnited:
                case PartEventType.EngineShutdown: return 7;
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated: return 8;
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticMotionStopped: return 9;
                case PartEventType.EvaJetpackDeployed:
                case PartEventType.EvaJetpackStowed: return 10;
                case PartEventType.WheelBroken:
                case PartEventType.WheelRepaired: return 11;
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed: return 12;
                default: return 0;
            }
        }

        // Engines and robotic parts are module-scoped (a part can carry several); every other
        // family is one state per part.
        private static long ActionKey(int family, PartEvent pe)
        {
            int module = family == 7 || family == 9 ? pe.moduleIndex : 0;
            return ((long)family << 40) | ((long)(module & 0xFF) << 32) | pe.partPersistentId;
        }

        private struct ActionEvent
        {
            internal Recording Rec;
            internal PartEvent Event;
            internal string Head;
        }

        private static void AddPartActionSteps(List<StructureStep> steps, BuildContext ctx,
            StructureLogDetail detail)
        {
            if (ctx.Tree.Recordings == null) return;

            var mergeBps = new List<BranchPoint>();
            var splits = new List<BranchPoint>();
            if (ctx.Tree.BranchPoints != null)
                foreach (BranchPoint bp in ctx.Tree.BranchPoints)
                {
                    if (bp == null) continue;
                    if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Undock
                        || bp.Type == BranchPointType.Board)
                        mergeBps.Add(bp);
                    else if (IsSplitBranch(bp))
                        splits.Add(bp);
                }

            var shown = new List<ActionEvent>();
            // The recorder's close-out of an engine still burning when its stage left or its
            // recording ended: never a row, but where that engine's burn ended.
            var engineCloseOuts = new List<ActionEvent>();
            var seen = new Dictionary<long, List<KeyValuePair<string, double>>>();
            var orderedRecs = new List<Recording>(ctx.Tree.Recordings.Values);
            orderedRecs.Sort((a, b) => string.CompareOrdinal(a?.RecordingId, b?.RecordingId));
            foreach (Recording rec in orderedRecs)
            {
                if (rec?.PartEvents == null || rec.IsDebris) continue;
                bool continuation = ctx.IsContinuation(rec);
                for (int i = 0; i < rec.PartEvents.Count; i++)
                {
                    PartEvent pe = rec.PartEvents[i];
                    string head = ActionHead(pe.eventType);
                    if (head == null) continue;
                    if ((DrainValveEvents.IsEvent(pe.eventType) && !DrainValveEvents.HappenedToTheValve(pe))
                        || IsActionSeed(ctx, rec, pe, continuation)
                        || IsActionRestatement(ctx, rec, i))
                    {
                        ctx.SkippedRedundantActions++;
                        continue;
                    }
                    if (IsCloseOut(ctx, rec, pe, splits))
                    {
                        ctx.SkippedCloseOutActions++;
                        if (pe.eventType == PartEventType.EngineShutdown)
                            engineCloseOuts.Add(new ActionEvent { Rec = rec, Event = pe, Head = head });
                        continue;
                    }
                    if (IsDockCoupling(mergeBps, rec, pe))
                    {
                        ctx.SkippedDockCoupling++;
                        continue;
                    }
                    long dedupKey = ((long)pe.eventType << 40)
                                    | ((long)(pe.moduleIndex & 0xFF) << 32) | pe.partPersistentId;
                    if (!seen.TryGetValue(dedupKey, out List<KeyValuePair<string, double>> prior))
                    {
                        prior = new List<KeyValuePair<string, double>>();
                        seen[dedupKey] = prior;
                    }
                    bool duplicate = false;
                    for (int p = 0; p < prior.Count; p++)
                    {
                        if (!string.Equals(prior[p].Key, rec.RecordingId, StringComparison.Ordinal)
                            && Math.Abs(prior[p].Value - pe.ut) <= ActionDedupToleranceSeconds)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate)
                    {
                        ctx.SkippedDuplicates++;
                        continue;
                    }
                    prior.Add(new KeyValuePair<string, double>(rec.RecordingId, pe.ut));
                    shown.Add(new ActionEvent { Rec = rec, Event = pe, Head = head });
                }
            }

            shown.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Rec.RecordingId, b.Rec.RecordingId);
                if (c != 0) return c;
                c = a.Event.ut.CompareTo(b.Event.ut);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Head, b.Head);
                return c != 0 ? c : a.Event.partPersistentId.CompareTo(b.Event.partPersistentId);
            });

            shown = MergeEngineGaps(ctx, shown);
            ctx.ActionEvents = shown.Count;
            // Each engine's on / off pairs become "Engine running" rows; what stays unpaired
            // (an engine still burning when its recording ended) keeps its own row below.
            shown = AddEngineRunSteps(steps, ctx, shown, engineCloseOuts);

            // One row per recording, head and physics moment: an action group that deploys
            // four panels at once is one "Deployed (Solar Panel x4)" row.
            var used = new bool[shown.Count];
            for (int i = 0; i < shown.Count; i++)
            {
                if (used[i]) continue;
                ActionEvent first = shown[i];
                var group = new List<ActionEvent> { first };
                used[i] = true;
                for (int j = i + 1; j < shown.Count; j++)
                {
                    if (!string.Equals(shown[j].Rec.RecordingId, first.Rec.RecordingId, StringComparison.Ordinal)
                        || shown[j].Event.ut - first.Event.ut > DefaultStageMomentSeconds)
                        break;
                    if (used[j] || !string.Equals(shown[j].Head, first.Head, StringComparison.Ordinal))
                        continue;
                    group.Add(shown[j]);
                    used[j] = true;
                }
                steps.Add(first.Event.eventType == PartEventType.ScienceExperimentRun
                    ? BuildExperimentStep(ctx, group, detail)
                    : BuildActionStep(ctx, group));
            }
        }

        /// <summary>An engine off and on again within this long is one burn: autopilots and
        /// short throttle taps flicker an engine many times a second.</summary>
        internal const double EngineBurnGapSeconds = 5.0;
        internal const double EngineBlipSeconds = 0.5;

        /// <summary>Part changes this close to the end of a flight that ends recovered or
        /// destroyed are the recovery or the crash, not the player.</summary>
        internal const double EndCloseOutSeconds = 0.25;

        // Drops each "Engine off" followed by "Engine on" of the same engine within
        // EngineBurnGapSeconds on the same recording (a throttle tap inside one burn), and
        // each "Engine on" followed by "Engine off" within EngineBlipSeconds (a flicker, no
        // burn). An event a pair already dropped never pairs again. `shown` is sorted by
        // recording then UT.
        private static List<ActionEvent> MergeEngineGaps(BuildContext ctx, List<ActionEvent> shown)
        {
            var drop = new bool[shown.Count];
            var lastOff = new Dictionary<long, int>();
            var lastOn = new Dictionary<long, int>();
            string recId = null;
            for (int i = 0; i < shown.Count; i++)
            {
                if (!string.Equals(shown[i].Rec.RecordingId, recId, StringComparison.Ordinal))
                {
                    recId = shown[i].Rec.RecordingId;
                    lastOff.Clear();
                    lastOn.Clear();
                }
                PartEvent pe = shown[i].Event;
                if (ActionFamily(pe.eventType) != 7) continue;
                long key = ActionKey(7, pe);
                if (pe.eventType == PartEventType.EngineShutdown)
                {
                    if (lastOn.TryGetValue(key, out int on)
                        && pe.ut - shown[on].Event.ut <= EngineBlipSeconds)
                    {
                        drop[on] = true;
                        drop[i] = true;
                        ctx.MergedEngineBlips++;
                        lastOn.Remove(key);
                        lastOff.Remove(key);
                        continue;
                    }
                    lastOn.Remove(key);
                    lastOff[key] = i;
                    continue;
                }
                if (lastOff.TryGetValue(key, out int off)
                    && pe.ut - shown[off].Event.ut <= EngineBurnGapSeconds)
                {
                    drop[off] = true;
                    drop[i] = true;
                    ctx.MergedEngineGaps++;
                    lastOff.Remove(key);
                    lastOn.Remove(key);
                    continue;
                }
                lastOff.Remove(key);
                lastOn[key] = i;
            }
            var kept = new List<ActionEvent>(shown.Count);
            for (int i = 0; i < shown.Count; i++)
                if (!drop[i]) kept.Add(shown[i]);
            return kept;
        }

        // The start-of-segment seed rule of the staging rows, without the ancestor check: an
        // on / off action repeats along a lineage, so the restatement test below replaces it.
        private static bool IsActionSeed(BuildContext ctx, Recording rec, PartEvent pe, bool continuation)
        {
            if (pe.eventType == PartEventType.ScienceExperimentRun) return false;
            // A launch's recording starts at the staging that lights its engines: an engine
            // on at that first moment is the launch itself, not a state the recorder found.
            if (pe.eventType == PartEventType.EngineIgnited && !continuation
                && !string.IsNullOrEmpty(rec.LaunchSiteName)
                && string.IsNullOrEmpty(rec.ParentBranchPointId) && rec.ChainIndex <= 0)
                return false;
            if (IsSeedEvent(rec, pe, continuation)) return true;
            return continuation
                   && !string.IsNullOrEmpty(rec.ParentBranchPointId)
                   && ctx.BranchPointsById.TryGetValue(rec.ParentBranchPointId, out BranchPoint origin)
                   && Math.Abs(pe.ut - origin.UT) <= ContinuationSeedEpsilonSeconds;
        }

        // True when the part was already in this state: the latest earlier event of the same
        // family on the same part, first on this recording, else on the recordings it
        // continues, is this very event.
        private static bool IsActionRestatement(BuildContext ctx, Recording rec, int index)
        {
            PartEvent pe = rec.PartEvents[index];
            int family = ActionFamily(pe.eventType);
            if (family == 0) return false;
            long key = ActionKey(family, pe);
            for (int i = index - 1; i >= 0; i--)
            {
                PartEvent x = rec.PartEvents[i];
                int f = ActionFamily(x.eventType);
                if (f == family && ActionKey(f, x) == key)
                    return x.eventType == pe.eventType;
            }

            if (!ctx.Predecessors.TryGetValue(rec.RecordingId ?? "", out List<string> preds))
                return false;
            bool found = false;
            PartEvent latest = default(PartEvent);
            var visited = new HashSet<string>(StringComparer.Ordinal) { rec.RecordingId };
            var stack = new Stack<string>(preds);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (id == null || !visited.Add(id)) continue;
                Recording a = ctx.Rec(id);
                if (a?.PartEvents != null)
                {
                    for (int i = 0; i < a.PartEvents.Count; i++)
                    {
                        PartEvent x = a.PartEvents[i];
                        int f = ActionFamily(x.eventType);
                        if (f != family || ActionKey(f, x) != key) continue;
                        if (x.ut > pe.ut + RootSeedSeconds) continue;
                        if (!found || x.ut >= latest.ut)
                        {
                            latest = x;
                            found = true;
                        }
                    }
                }
                if (ctx.Predecessors.TryGetValue(id, out List<string> more))
                    foreach (string m in more) stack.Push(m);
            }
            return found && latest.eventType == pe.eventType;
        }

        // The recorder closes every running engine when a recording ends (scene exit, crash,
        // a stop), and a stage that leaves takes its running engines with it: neither is the
        // player switching an engine off. A recovery or a crash also changes parts in its
        // last moment (a chute is cut as the vessel is recovered).
        // A linked old tip (split rule v4 5.4) ends at a chain seam: its kept Destroyed is a
        // prediction the later flight dropped, so its last moment closes nothing out.
        private static bool IsLinkedOldTipOf(BuildContext ctx, Recording rec)
        {
            return ctx.Tree?.Recordings != null && LinkedOldTip.Is(rec, ctx.Tree.Recordings.Values);
        }

        private static bool IsCloseOut(BuildContext ctx, Recording rec, PartEvent pe, List<BranchPoint> splits)
        {
            if (pe.eventType == PartEventType.ScienceExperimentRun) return false;
            if (rec.TerminalStateValue.HasValue
                && (rec.TerminalStateValue.Value == TerminalState.Recovered
                    || rec.TerminalStateValue.Value == TerminalState.Destroyed)
                && pe.ut >= rec.EndUT - EndCloseOutSeconds
                && !IsLinkedOldTipOf(ctx, rec))
                return true;
            if (pe.eventType != PartEventType.EngineShutdown) return false;
            if (Math.Abs(pe.ut - rec.EndUT) <= ContinuationSeedEpsilonSeconds) return true;
            for (int i = 0; i < splits.Count; i++)
            {
                BranchPoint bp = splits[i];
                if (Math.Abs(pe.ut - bp.UT) <= StageMomentSeconds(bp) && IsStageOwner(ctx, bp, rec))
                    return true;
            }
            return false;
        }

        private static StructureStep BuildActionStep(BuildContext ctx, List<ActionEvent> group)
        {
            ActionEvent first = group[0];
            string head = first.Head;
            List<string> groups = null;
            // A kerbal's jetpack is not a part the reader knows by title.
            if (first.Event.eventType != PartEventType.EvaJetpackDeployed
                && first.Event.eventType != PartEventType.EvaJetpackStowed)
            {
                var titles = new List<string>(group.Count);
                foreach (ActionEvent a in group)
                    titles.Add(ctx.Title(a.Event.partName));
                groups = FormatTitleGroups(titles);
            }
            string full = groups != null && groups.Count > 0
                ? head + " (" + string.Join(", ", groups.ToArray()) + ")"
                : head;
            string label = groups != null && groups.Count > 0 ? ShortenList(head, groups) : head;
            return ActionStep(ctx, first, StructureStepKind.PartAction, label, full);
        }

        private static StructureStep BuildExperimentStep(BuildContext ctx, List<ActionEvent> group,
            StructureLogDetail detail)
        {
            ActionEvent first = group[0];
            var names = new List<string>(group.Count);
            foreach (ActionEvent a in group)
                names.Add(ExperimentName(ctx, detail, a.Event));
            List<string> groups = FormatTitleGroups(names);
            string head = groups.Count > 1 ? "Experiments: " : "Experiment: ";
            string situation = ExperimentSituationText(first.Event.value);
            string full = head + string.Join(", ", groups.ToArray())
                          + (situation != null ? " (" + situation + ")" : "");
            string label = full;
            if (label.Length > EventCellCharBudget)
            {
                label = ShortenList(head.TrimEnd(' ', ':'), groups);
            }
            return ActionStep(ctx, first, StructureStepKind.Science, label, full);
        }

        private static StructureStep ActionStep(BuildContext ctx, ActionEvent first,
            StructureStepKind kind, string label, string full)
        {
            return new StructureStep
            {
                UT = first.Event.ut,
                Kind = kind,
                Label = label,
                Tooltip = label == full ? null : full,
                Location = StructureLocationFormatter.AtRecordingTrajectory(first.Rec, first.Event.ut),
                VesselName = ctx.VesselOf(first.Rec.RecordingId),
                RecordingId = first.Rec.RecordingId,
                SortPid = first.Event.partPersistentId
            };
        }

        // The experiment's title through the part's science module, else the part's title.
        private static string ExperimentName(BuildContext ctx, StructureLogDetail detail, PartEvent pe)
        {
            string experimentId = null;
            if (detail?.ExperimentOfPart != null && pe.moduleIndex >= 0)
            {
                try { experimentId = detail.ExperimentOfPart(pe.partName, pe.moduleIndex); }
                catch (Exception) { experimentId = null; }
            }
            string title = ExperimentDisplayName(detail, experimentId);
            return !string.IsNullOrEmpty(title) ? title : ctx.Title(pe.partName);
        }

        /// <summary>The player-facing title of an experiment id: the injected lookup, else the
        /// id spaced at its capitals ("mysteryGoo" -> "Mystery Goo"). Null with no id.</summary>
        internal static string ExperimentDisplayName(StructureLogDetail detail, string experimentId)
        {
            if (string.IsNullOrEmpty(experimentId)) return null;
            if (detail?.ExperimentTitle != null)
            {
                string title = null;
                try { title = detail.ExperimentTitle(experimentId); }
                catch (Exception) { title = null; }
                if (!string.IsNullOrEmpty(title)) return title;
            }
            return SpaceWords(experimentId);
        }

        /// <summary>
        /// The words of stock's <c>ExperimentSituations</c> flag the recorder stores in a
        /// <see cref="PartEventType.ScienceExperimentRun"/> event's value; null for any other
        /// value (no situation recorded).
        /// </summary>
        internal static string ExperimentSituationText(float value)
        {
            switch ((int)value)
            {
                case 1: return "landed";
                case 2: return "splashed";
                case 4: return "flying low";
                case 8: return "flying high";
                case 16: return "in space low";
                case 32: return "in space high";
                default: return null;
            }
        }

        /// <summary>"crewReport" -> "Crew Report", "LaunchPad" -> "Launch Pad". Pure.</summary>
        internal static string SpaceWords(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            var sb = new System.Text.StringBuilder(id.Length + 8);
            sb.Append(char.ToUpperInvariant(id[0]));
            for (int i = 1; i < id.Length; i++)
            {
                if (char.IsUpper(id[i]) && !char.IsUpper(id[i - 1]) && id[i - 1] != ' ')
                    sb.Append(' ');
                sb.Append(id[i]);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // Science credits (the ledger)
        // ------------------------------------------------------------------

        private struct ScienceCredit
        {
            internal Recording Rec;
            internal GameAction Action;
        }

        private static void AddScienceCreditSteps(List<StructureStep> steps, BuildContext ctx,
            StructureLogDetail detail)
        {
            if (detail?.LedgerActions == null) return;
            var credits = new List<ScienceCredit>();
            for (int i = 0; i < detail.LedgerActions.Count; i++)
            {
                GameAction a = detail.LedgerActions[i];
                if (a == null || a.Type != GameActionType.ScienceEarning) continue;
                Recording rec = ctx.Rec(a.RecordingId);
                if (rec == null) continue;
                credits.Add(new ScienceCredit { Rec = rec, Action = a });
            }
            ctx.ScienceCredits = credits.Count;
            credits.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Rec.RecordingId, b.Rec.RecordingId);
                if (c != 0) return c;
                c = ((int)a.Action.Method).CompareTo((int)b.Action.Method);
                if (c != 0) return c;
                c = a.Action.UT.CompareTo(b.Action.UT);
                return c != 0 ? c : string.CompareOrdinal(a.Action.SubjectId, b.Action.SubjectId);
            });
            int i0 = 0;
            while (i0 < credits.Count)
            {
                ScienceCredit first = credits[i0];
                int j = i0 + 1;
                while (j < credits.Count
                       && credits[j].Rec == first.Rec
                       && credits[j].Action.Method == first.Action.Method
                       && credits[j].Action.UT - first.Action.UT <= ScienceCreditMomentSeconds)
                    j++;
                steps.Add(BuildScienceCreditStep(ctx, detail, credits.GetRange(i0, j - i0)));
                i0 = j;
            }
        }

        private static StructureStep BuildScienceCreditStep(BuildContext ctx, StructureLogDetail detail,
            List<ScienceCredit> group)
        {
            ScienceCredit first = group[0];
            var names = new List<string>(group.Count);
            double total = 0;
            string body = first.Action.Body, biome = first.Action.Biome;
            bool sameBody = true, sameBiome = true, surface = true;
            foreach (ScienceCredit c in group)
            {
                string name = ExperimentDisplayName(detail, c.Action.ExperimentId)
                              ?? ExperimentDisplayName(detail, ExperimentIdOfSubject(c.Action.SubjectId))
                              ?? "science";
                names.Add(name);
                total += c.Action.GetScienceAwardedPoolCredit();
                if (!string.Equals(c.Action.Body, body, StringComparison.Ordinal)) sameBody = false;
                if (!string.Equals(c.Action.Biome, biome, StringComparison.Ordinal)) sameBiome = false;
                string sit = c.Action.Situation ?? "";
                if (!sit.StartsWith("Srf", StringComparison.Ordinal)
                    && !sit.StartsWith("Flying", StringComparison.Ordinal))
                    surface = false;
            }
            string head = first.Action.Method == ScienceMethod.Recovered
                ? "Science recovered"
                : "Science transmitted";
            List<string> groups = FormatTitleGroups(names);
            string amount = " +" + total.ToString("0.#", CultureInfo.InvariantCulture);
            string full = head + " (" + string.Join(", ", groups.ToArray()) + ")" + amount;
            string label = full.Length <= EventCellCharBudget
                ? full
                : ShortenList(head, groups) + amount;
            string location = !sameBody || string.IsNullOrEmpty(body)
                ? StructureLocationFormatter.AtRecordingTrajectory(first.Rec, first.Action.UT)
                : StructureLocationFormatter.BodyBiome(body,
                    surface && sameBiome && !string.IsNullOrEmpty(biome) ? SpaceWords(biome) : null);
            return new StructureStep
            {
                UT = first.Action.UT,
                Kind = StructureStepKind.Science,
                Label = label,
                Tooltip = label == full ? null : full,
                Location = location,
                VesselName = ctx.VesselOf(first.Rec.RecordingId),
                RecordingId = first.Rec.RecordingId
            };
        }

        /// <summary>"crewReport@KerbinSrfLandedLaunchPad" -> "crewReport"; null with no id.</summary>
        internal static string ExperimentIdOfSubject(string subjectId)
        {
            if (string.IsNullOrEmpty(subjectId)) return null;
            int at = subjectId.IndexOf('@');
            return at > 0 ? subjectId.Substring(0, at) : (at < 0 ? subjectId : null);
        }
    }
}
