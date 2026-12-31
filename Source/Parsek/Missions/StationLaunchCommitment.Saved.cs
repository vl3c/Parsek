using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The kept launches in a save: a load would else find others where a station was moved since they were announced.
    internal static partial class StationLaunchCommitment
    {
        private const string EntryNode = "LAUNCHES", LaunchNode = "LAUNCH", WaitNode = "WAIT", BaseNode = "BASE";
        // A chain is found again from its first launch on, so all of it is saved. A longer one: a schedule that keeps its launches in
        // their order (rung 0) finds them again, any other has the launch before the one in the air and the next ones.
        private const int MostSaved = 64, SavedBefore = 1, SavedAfter = 3;

        /// <summary>The kept launches of <paramref name="missionId"/> by chain.</summary>
        internal static Dictionary<string, Entry> EntriesOf(string missionId)
        {
            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, Entry> kept in byMission)
                if (IsOf(kept.Key, missionId))
                    entries[kept.Key] = kept.Value;
            return entries;
        }

        /// <summary>Puts <paramref name="entries"/> in place of the kept launches of <paramref name="missionId"/>.</summary>
        internal static void SetEntries(string missionId, Dictionary<string, Entry> entries)
        {
            foreach (string key in EntriesOf(missionId).Keys)
                byMission.Remove(key);
            foreach (KeyValuePair<string, Entry> kept in entries)
                byMission[kept.Key] = kept.Value;
        }

        /// <summary>The launches are announced last of all in a build: what its runs were timed by.</summary>
        internal static void NoteKept(string missionId)
        {
            if (string.IsNullOrEmpty(missionId))
                return;
            Dictionary<string, Entry> kept = null;
            foreach (string key in new[] { missionId, RouteRunKey(missionId) })
                if (runs.TryGetValue(key, out LoopRun run))
                    run.Kept = kept = kept ?? EntriesOf(missionId);
        }

        private static bool IsOf(string key, string missionId)
            => string.Equals(key, missionId, StringComparison.Ordinal) || key.StartsWith(missionId + "\n", StringComparison.Ordinal)
                || string.Equals(key, EarlierRulesKey(missionId), StringComparison.Ordinal);

        /// <summary>Under which the launches of a loop by the timing rules before these are kept.</summary>
        internal static string EarlierRulesKey(string missionId) => missionId + "|earlier";

        internal static ConfigNode[] NodesOf(ConfigNode parent) => parent.GetNodes(EntryNode);

        private static string KeyOf(ConfigNode node) => KeyOf(node.GetValue("mission"), node.GetValue("chain"));

        /// <summary>Writes every kept launch but those that still wait in <paramref name="waiting"/> for the first build since the
        /// load. The nodes it wrote.</summary>
        internal static List<ConfigNode> SaveAll(ConfigNode parent, List<ConfigNode> waiting, double nowUT)
        {
            var kept = new Dictionary<string, Entry>(byMission, StringComparer.Ordinal);
            foreach (ConfigNode node in waiting)
                kept.Remove(KeyOf(node));
            return Save(parent, kept, nowUT);
        }

        /// <summary>Moves the launches of <paramref name="missionId"/> out of <paramref name="saved"/>, and keeps to those that
        /// <paramref name="inTime"/> lets. False when it refused any.</summary>
        internal static bool TakeUp(string missionId, List<ConfigNode> saved, Predicate<ConfigNode> inTime)
        {
            bool all = true;
            foreach (ConfigNode node in saved.FindAll(n => IsOf(KeyOf(n), missionId)))
            {
                saved.Remove(node);
                if (!inTime(node))
                    all = false;
                else if (TryRead(node, out string key, out Entry entry) && !byMission.ContainsKey(key))
                    byMission[key] = entry;
            }
            return all;
        }

        internal static List<ConfigNode> Save(ConfigNode parent, Dictionary<string, Entry> entries, double nowUT)
        {
            var ic = CultureInfo.InvariantCulture;
            var written = new List<ConfigNode>();
            foreach (KeyValuePair<string, Entry> kept in entries)
            {
                List<StationCommittedLaunch> launches = kept.Value.Launches;
                if (launches.Count == 0)
                    continue;
                bool inOrder = launches[0].Rung == 0;
                if (inOrder && launches.Count > MostSaved)
                    continue;
                int from = 0, to = launches.Count;
                if (launches.Count > MostSaved)
                {
                    int next = launches.FindIndex(l => l.LaunchUT > nowUT);
                    from = Math.Max(0, (next < 0 ? launches.Count : next) - 1 - SavedBefore);
                    to = Math.Min(launches.Count, from + 1 + SavedBefore + SavedAfter);
                }
                ConfigNode node = parent.AddNode(EntryNode);
                written.Add(node);
                int split = kept.Key.IndexOf('\n');
                node.AddValue("mission", split < 0 ? kept.Key : kept.Key.Substring(0, split));
                if (split >= 0)
                    node.AddValue("chain", kept.Key.Substring(split + 1));
                node.AddValue("spacing", kept.Value.MinSpacingSeconds.ToString("R", ic));
                node.AddValue("recordedStartUT", kept.Value.RecordedStartUT.ToString("R", ic));
                for (int i = from; i < to; i++)
                    Write(node.AddNode(LaunchNode), launches[i]);
            }
            return written;
        }

        /// <summary>The launch a route's chain was counted from (<see cref="Mission.RouteLadderBase"/>); none unless it is set.</summary>
        internal static void SaveBase(ConfigNode parent, in StationLadderBase from)
        {
            if (!from.Set)
                return;
            ConfigNode node = parent.AddNode(BaseNode);
            Write(node, new StationCommittedLaunch
            {
                LaunchUT = from.LaunchUT, ShiftRevs = from.Laps, Cycle = from.Cycle, Rung = from.Rung, CoastLapSeconds = from.CoastLapSeconds,
                Later = from.Later, Circling = from.Circling,
            }, counted: true);
            if (from.Derived)
                node.AddValue("derived", "True");
        }

        internal static StationLadderBase LoadBase(ConfigNode parent)
        {
            ConfigNode node = parent.GetNode(BaseNode);
            return node == null || !TryRead(node, out StationCommittedLaunch from) ? default : new StationLadderBase
            {
                Set = true, LaunchUT = from.LaunchUT, Laps = from.ShiftRevs, Cycle = from.Cycle, Rung = from.Rung, CoastLapSeconds = from.CoastLapSeconds,
                Later = from.Later, Circling = from.Circling, Derived = node.GetValue("derived") == "True",
            };
        }

        // Every launch of a schedule that is not asked by its cycles has rung 0 and no cycle.
        private static void Write(ConfigNode node, in StationCommittedLaunch launch, bool counted = false)
        {
            var ic = CultureInfo.InvariantCulture;
            node.AddValue("ut", launch.LaunchUT.ToString("R", ic));
            if (launch.ShiftRevs != 0)
                node.AddValue("laps", launch.ShiftRevs.ToString(ic));
            if (launch.Rung == 0 && !counted)
                return;
            node.AddValue("cycle", launch.Cycle.ToString(ic));
            node.AddValue("rung", launch.Rung.ToString(ic));
            if (launch.GridOriginKnown)
                node.AddValue("originUT", launch.GridOriginUT.ToString("R", ic));
            if (launch.CoastLapSeconds > 0.0)
                node.AddValue("lap", launch.CoastLapSeconds.ToString("R", ic));
            foreach (LadderWait wait in launch.Later ?? new LadderWait[0])
            {
                ConfigNode n = node.AddNode(WaitNode);
                n.AddValue("kind", wait.Kind.ToString());
                n.AddValue("at", wait.AtUT.ToString("R", ic));
                n.AddValue("steps", wait.Steps.ToString(ic));
                n.AddValue("step", wait.StepSeconds.ToString("R", ic));
                if (wait.Turned)
                    n.AddValue("turned", "True");
            }
            if (launch.Circling != null)
                node.AddValue("circling", string.Join(",", launch.Circling.AtUT.ToString("R", ic), launch.Circling.Laps.ToString(ic),
                    launch.Circling.LapSeconds.ToString("R", ic), launch.Circling.DeltaV.ToString("R", ic)));
            if (launch.UndockWaits != null)
                node.AddValue("undockWaits", string.Join(",", Array.ConvertAll(launch.UndockWaits, w => w.ToString("R", ic))));
        }

        internal static Dictionary<string, Entry> Load(ConfigNode parent)
        {
            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (ConfigNode node in parent?.GetNodes(EntryNode) ?? new ConfigNode[0])
                if (TryRead(node, out string key, out Entry entry))
                    entries[key] = entry;
            return entries;
        }

        private static bool TryRead(ConfigNode node, out string key, out Entry entry)
        {
            entry = null;
            key = KeyOf(node);
            if (string.IsNullOrEmpty(node.GetValue("mission")) || !Number(node.GetValue("spacing"), out double spacing)
                || !Number(node.GetValue("recordedStartUT"), out double recordedStartUT))
                return false;
            var launches = new List<StationCommittedLaunch>();
            foreach (ConfigNode n in node.GetNodes(LaunchNode))
            {
                if (!TryRead(n, out StationCommittedLaunch launch))
                    break;
                launches.Add(launch);
            }
            entry = new Entry { MinSpacingSeconds = spacing, RecordedStartUT = recordedStartUT, Launches = launches };
            return launches.Count > 0;
        }

        private static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        private static bool Whole(string text, out long value) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static bool TryRead(ConfigNode node, out StationCommittedLaunch launch)
        {
            launch = new StationCommittedLaunch { GridOriginUT = double.NaN };
            if (!Number(node.GetValue("ut"), out launch.LaunchUT))
                return false;
            Whole(node.GetValue("laps"), out launch.ShiftRevs);
            if (node.GetValue("rung") == null)
                return true;
            if (!Whole(node.GetValue("cycle"), out launch.Cycle) || !byte.TryParse(node.GetValue("rung"), out launch.Rung))
                return false;
            launch.GridOriginKnown = Number(node.GetValue("originUT"), out double originUT);
            if (launch.GridOriginKnown)
                launch.GridOriginUT = originUT;
            Number(node.GetValue("lap"), out launch.CoastLapSeconds);
            ConfigNode[] waits = node.GetNodes(WaitNode);
            if (waits.Length > 0)
                launch.Later = new LadderWait[waits.Length];
            for (int i = 0; i < waits.Length; i++)
            {
                var wait = new LadderWait { Turned = waits[i].GetValue("turned") == "True" };
                if (!Enum.TryParse(waits[i].GetValue("kind"), out wait.Kind) || !Number(waits[i].GetValue("at"), out wait.AtUT)
                    || !Whole(waits[i].GetValue("steps"), out wait.Steps) || !Number(waits[i].GetValue("step"), out wait.StepSeconds))
                    return false;
                launch.Later[i] = wait;
            }
            string[] circling = node.GetValue("circling")?.Split(',');
            if (circling != null)
            {
                if (circling.Length != 4 || !Number(circling[0], out double atUT) || !Whole(circling[1], out long laps)
                    || !Number(circling[2], out double lapSeconds) || !Number(circling[3], out double deltaV) || !LadderCircling.IsValid(atUT, laps, lapSeconds))
                    return false;
                launch.Circling = new LadderCircling(atUT, laps, lapSeconds, deltaV);
            }
            string undocks = node.GetValue("undockWaits");
            if (undocks != null)
            {
                string[] each = undocks.Length == 0 ? new string[0] : undocks.Split(',');
                launch.UndockWaits = new double[each.Length];
                for (int i = 0; i < each.Length; i++)
                    if (!Number(each[i], out launch.UndockWaits[i]))
                        return false;
            }
            return true;
        }
    }
}
