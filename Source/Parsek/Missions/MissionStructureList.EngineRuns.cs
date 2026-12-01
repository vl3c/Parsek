using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The Log's "Engine running" rows (docs/dev/design-mission-profile.md section 2.6, the
    // player rule): an engine switched on and off again reads as ONE row with its start time
    // and how long it burned, and burns of the same engines less than
    // EngineRunGroupGapSeconds apart read as one row whose expander lists each burn. Display
    // only: the recorded part events are read, never changed.
    internal static partial class MissionStructureListBuilder
    {
        /// <summary>Burns of the same engines with less coast than this between one's end and
        /// the next one's start read as one row (a player trimming an orbit taps the engine
        /// many times). The Profile groups its burn rows by the same gap.</summary>
        internal const double EngineRunGroupGapSeconds = 120.0;

        /// <summary>Engines lit and cut together (one action group, one staging) within this
        /// window of each other at both ends are one firing of a cluster.</summary>
        internal const double EngineClusterMomentSeconds = 0.5;

        private sealed class EngineFiring
        {
            internal Recording Rec;
            internal long Key;
            internal PartEvent On;
            internal double Start;
            internal double End;
            internal bool Used;
        }

        private sealed class EngineCluster
        {
            internal Recording Rec;
            internal double Start;
            internal double End;
            internal string Signature;
            internal readonly List<EngineFiring> Firings = new List<EngineFiring>();
        }

        // Pairs each engine's "on" with its next "off": on the same recording, else on a
        // recording this one continues (the recorder closed the engine out at the cut and the
        // continuation re-seeded it on), else the recorder's close-out of it on its own
        // recording (its stage left, or the recording ended with it burning). Then clusters
        // engines that fired together, groups a cluster's burns that follow each other closely
        // and adds one row per group. Returns the events that did not pair, for the ordinary
        // rows. `shown` is sorted by recording then UT.
        private static List<ActionEvent> AddEngineRunSteps(List<StructureStep> steps, BuildContext ctx,
            List<ActionEvent> shown, List<ActionEvent> closeOuts)
        {
            var consumed = new bool[shown.Count];
            var firings = new List<EngineFiring>();
            var open = new Dictionary<long, int>();
            var unpairedOn = new List<int>();
            var unpairedOff = new List<int>();
            string recId = null;
            for (int i = 0; i < shown.Count; i++)
            {
                if (!string.Equals(shown[i].Rec.RecordingId, recId, StringComparison.Ordinal))
                {
                    foreach (int o in open.Values) unpairedOn.Add(o);
                    open.Clear();
                    recId = shown[i].Rec.RecordingId;
                }
                PartEvent pe = shown[i].Event;
                if (ActionFamily(pe.eventType) != 7) continue;
                long key = ActionKey(7, pe);
                if (pe.eventType == PartEventType.EngineIgnited)
                {
                    if (open.TryGetValue(key, out int earlier)) unpairedOn.Add(earlier);
                    open[key] = i;
                    continue;
                }
                if (open.TryGetValue(key, out int on))
                {
                    open.Remove(key);
                    consumed[on] = consumed[i] = true;
                    firings.Add(NewFiring(shown[on], key, pe.ut));
                    continue;
                }
                unpairedOff.Add(i);
            }
            foreach (int o in open.Values) unpairedOn.Add(o);
            PairAcrossRecordings(ctx, shown, consumed, firings, unpairedOn, unpairedOff);
            PairWithCloseOuts(ctx, shown, consumed, firings, unpairedOn, closeOuts);
            ctx.EngineFirings = firings.Count;

            foreach (List<EngineCluster> run in GroupRuns(ClusterFirings(ctx, firings)))
            {
                steps.Add(BuildEngineRunStep(ctx, run));
                ctx.EngineRunRows++;
                if (run.Count > 1) ctx.EngineRunGroupedRows++;
            }

            var kept = new List<ActionEvent>(shown.Count);
            for (int i = 0; i < shown.Count; i++)
                if (!consumed[i]) kept.Add(shown[i]);
            return kept;
        }

        private static EngineFiring NewFiring(ActionEvent on, long key, double end)
            => new EngineFiring { Rec = on.Rec, Key = key, On = on.Event, Start = on.Event.ut, End = end };

        // An "off" with no "on" before it on its own recording pairs with the latest unpaired
        // "on" of the same engine on a recording it continues (a chain cut, a split): the
        // engine burned across the cut. The firing belongs to the recording it started on.
        private static void PairAcrossRecordings(BuildContext ctx, List<ActionEvent> shown, bool[] consumed,
            List<EngineFiring> firings, List<int> unpairedOn, List<int> unpairedOff)
        {
            if (unpairedOn.Count == 0 || unpairedOff.Count == 0) return;
            var onsByKey = new Dictionary<long, List<int>>();
            foreach (int o in unpairedOn)
            {
                long key = ActionKey(7, shown[o].Event);
                if (!onsByKey.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    onsByKey[key] = list;
                }
                list.Add(o);
            }
            foreach (int off in unpairedOff)
            {
                ActionEvent offEvent = shown[off];
                long key = ActionKey(7, offEvent.Event);
                if (!onsByKey.TryGetValue(key, out List<int> candidates)) continue;
                HashSet<string> ancestors = AncestorsOf(ctx, offEvent.Rec.RecordingId);
                if (ancestors.Count == 0) continue;
                int best = -1;
                foreach (int o in candidates)
                {
                    if (consumed[o] || shown[o].Event.ut > offEvent.Event.ut) continue;
                    if (!ancestors.Contains(shown[o].Rec.RecordingId ?? "")) continue;
                    if (best < 0 || shown[o].Event.ut > shown[best].Event.ut) best = o;
                }
                if (best < 0) continue;
                consumed[best] = consumed[off] = true;
                firings.Add(NewFiring(shown[best], key, offEvent.Event.ut));
                ctx.EngineFiringsAcrossRecordings++;
            }
        }

        // An "on" still unpaired burned until the recorder closed the engine out: its stage
        // left, or its recording ended with it burning. When that close-out is the recorder's
        // cut at its recording's end and a recording continuing this one carries the same
        // engine on (re-seeded, never switched there) to a close-out of its own, the burn went
        // on into it: the walk follows the continuation to the close-out where it stopped.
        private static void PairWithCloseOuts(BuildContext ctx, List<ActionEvent> shown, bool[] consumed,
            List<EngineFiring> firings, List<int> unpairedOn, List<ActionEvent> closeOuts)
        {
            if (closeOuts == null || closeOuts.Count == 0) return;
            var claimed = new bool[closeOuts.Count];
            Dictionary<string, List<string>> successors = SuccessorsOf(ctx);
            foreach (int o in unpairedOn)
            {
                if (consumed[o]) continue;
                ActionEvent on = shown[o];
                long key = ActionKey(7, on.Event);
                int best = EarliestCloseOut(closeOuts, claimed, on.Rec, key, on.Event.ut);
                var visited = new HashSet<string>(StringComparer.Ordinal) { on.Rec.RecordingId ?? "" };
                while (best >= 0 && IsAtRecordingEnd(closeOuts[best]))
                {
                    int next = -1;
                    if (successors.TryGetValue(closeOuts[best].Rec.RecordingId ?? "", out List<string> succ))
                    {
                        foreach (string id in succ)
                        {
                            Recording r = ctx.Rec(id);
                            if (r == null || !visited.Add(id) || HasShownEngineEvent(shown, r, key)) continue;
                            int c = EarliestCloseOut(closeOuts, claimed, r, key, closeOuts[best].Event.ut);
                            if (c >= 0) { next = c; break; }
                        }
                    }
                    if (next < 0) break;
                    best = next;
                    ctx.EngineFiringsAcrossRecordings++;
                }
                if (best < 0) continue;
                claimed[best] = true;
                consumed[o] = true;
                firings.Add(NewFiring(on, key, closeOuts[best].Event.ut));
                ctx.EngineFiringsToCloseOut++;
            }
        }

        private static int EarliestCloseOut(List<ActionEvent> closeOuts, bool[] claimed, Recording rec,
            long key, double fromUT)
        {
            int best = -1;
            for (int c = 0; c < closeOuts.Count; c++)
            {
                if (claimed[c] || !ReferenceEquals(closeOuts[c].Rec, rec)) continue;
                if (ActionKey(7, closeOuts[c].Event) != key || closeOuts[c].Event.ut < fromUT) continue;
                if (best < 0 || closeOuts[c].Event.ut < closeOuts[best].Event.ut) best = c;
            }
            return best;
        }

        private static bool IsAtRecordingEnd(ActionEvent closeOut)
            => Math.Abs(closeOut.Event.ut - closeOut.Rec.EndUT) <= ContinuationSeedEpsilonSeconds;

        private static bool HasShownEngineEvent(List<ActionEvent> shown, Recording rec, long key)
        {
            for (int i = 0; i < shown.Count; i++)
                if (ReferenceEquals(shown[i].Rec, rec) && ActionFamily(shown[i].Event.eventType) == 7
                    && ActionKey(7, shown[i].Event) == key)
                    return true;
            return false;
        }

        // recording id -> the recordings that continue it (the reverse of Predecessors).
        private static Dictionary<string, List<string>> SuccessorsOf(BuildContext ctx)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var children = new List<string>(ctx.Predecessors.Keys);
            children.Sort(StringComparer.Ordinal);
            foreach (string child in children)
                foreach (string parent in ctx.Predecessors[child])
                {
                    if (parent == null) continue;
                    if (!result.TryGetValue(parent, out List<string> list))
                    {
                        list = new List<string>();
                        result[parent] = list;
                    }
                    list.Add(child);
                }
            return result;
        }

        private static HashSet<string> AncestorsOf(BuildContext ctx, string recordingId)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (recordingId == null || !ctx.Predecessors.TryGetValue(recordingId, out List<string> preds))
                return result;
            var stack = new Stack<string>(preds);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (id == null || string.Equals(id, recordingId, StringComparison.Ordinal) || !result.Add(id))
                    continue;
                if (ctx.Predecessors.TryGetValue(id, out List<string> more))
                    foreach (string m in more) stack.Push(m);
            }
            return result;
        }

        // Engines of one recording lit and cut at the same moments are one cluster firing.
        private static List<EngineCluster> ClusterFirings(BuildContext ctx, List<EngineFiring> firings)
        {
            firings.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Rec.RecordingId, b.Rec.RecordingId);
                if (c != 0) return c;
                c = a.Start.CompareTo(b.Start);
                if (c != 0) return c;
                c = a.End.CompareTo(b.End);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            var clusters = new List<EngineCluster>();
            for (int i = 0; i < firings.Count; i++)
            {
                EngineFiring first = firings[i];
                if (first.Used) continue;
                var cluster = new EngineCluster { Rec = first.Rec, Start = first.Start, End = first.End };
                for (int j = i; j < firings.Count; j++)
                {
                    EngineFiring f = firings[j];
                    if (!ReferenceEquals(f.Rec, first.Rec) || f.Start - first.Start > EngineClusterMomentSeconds)
                        break;
                    if (f.Used || Math.Abs(f.End - first.End) > EngineClusterMomentSeconds) continue;
                    f.Used = true;
                    cluster.Firings.Add(f);
                    cluster.End = Math.Max(cluster.End, f.End);
                }
                var keys = new List<long>();
                foreach (EngineFiring f in cluster.Firings) keys.Add(f.Key);
                keys.Sort();
                var parts = new List<string>(keys.Count);
                foreach (long k in keys) parts.Add(k.ToString(CultureInfo.InvariantCulture));
                cluster.Signature = string.Join(",", parts.ToArray());
                clusters.Add(cluster);
            }
            return clusters;
        }

        /// <summary>
        /// Groups the burns of the same engines on one recording whose coast between one
        /// burn's end and the next one's start is at most <see cref="EngineRunGroupGapSeconds"/>.
        /// Input in recording-then-start order; each group in start order. Pure.
        /// </summary>
        private static List<List<EngineCluster>> GroupRuns(List<EngineCluster> clusters)
        {
            var runs = new List<List<EngineCluster>>();
            var openRun = new Dictionary<string, List<EngineCluster>>(StringComparer.Ordinal);
            foreach (EngineCluster c in clusters)
            {
                string runKey = (c.Rec.RecordingId ?? "") + "|" + c.Signature;
                if (openRun.TryGetValue(runKey, out List<EngineCluster> run)
                    && c.Start - run[run.Count - 1].End <= EngineRunGroupGapSeconds)
                {
                    run.Add(c);
                    continue;
                }
                run = new List<EngineCluster> { c };
                openRun[runKey] = run;
                runs.Add(run);
            }
            return runs;
        }

        private static StructureStep BuildEngineRunStep(BuildContext ctx, List<EngineCluster> run)
        {
            EngineCluster first = run[0];
            double total = 0;
            foreach (EngineCluster c in run) total += c.End - c.Start;
            var titles = new List<string>(first.Firings.Count);
            foreach (EngineFiring f in first.Firings) titles.Add(ctx.Title(f.On.partName));
            List<string> groups = FormatTitleGroups(titles);
            string head = EngineRunHead(total, run.Count);
            string full = head + " (" + string.Join(", ", groups.ToArray()) + ")";
            string label = ShortenList(head, groups);
            List<StructureSubStep> subSteps = null;
            if (run.Count > 1)
            {
                subSteps = new List<StructureSubStep>(run.Count);
                foreach (EngineCluster c in run)
                    subSteps.Add(new StructureSubStep { UT = c.Start, Label = "Burn " + BurnDuration(c.End - c.Start) });
            }
            return new StructureStep
            {
                UT = first.Start,
                Kind = StructureStepKind.PartAction,
                Label = label,
                Tooltip = label == full ? null : full,
                Location = StructureLocationFormatter.AtRecordingTrajectory(first.Rec, first.Start),
                VesselName = ctx.VesselOf(first.Rec.RecordingId),
                RecordingId = first.Rec.RecordingId,
                SortPid = first.Firings[0].On.partPersistentId,
                SubSteps = subSteps,
            };
        }

        /// <summary>"Engine running 34s", or "Engine running 1m 5s in 5 burns" for a group (the
        /// engine time summed over its burns). Pure.</summary>
        internal static string EngineRunHead(double totalSeconds, int burns)
        {
            string head = "Engine running " + BurnDuration(totalSeconds);
            return burns > 1 ? head + " in " + burns.ToString(CultureInfo.InvariantCulture) + " burns" : head;
        }

        /// <summary>How long an engine burned: the Profile's duration text, with "&lt;1s" for a
        /// burn shorter than a second. Pure.</summary>
        internal static string BurnDuration(double seconds)
        {
            if (!double.IsNaN(seconds) && !double.IsInfinity(seconds) && seconds < 1.0) return "<1s";
            return ProfileLabels.Duration(seconds);
        }
    }
}
