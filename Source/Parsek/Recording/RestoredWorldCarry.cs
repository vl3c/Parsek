using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The part of the pre-rewind world capture (<see cref="PreRewindWorldCapture"/>) a restored
    /// world still needs after the load's own scene (todo REWIND-RESTORED-WORLD-PHASE-3 follow-up,
    /// design note section 6.4). The capture lives for its restored-world load only, so a reached
    /// hire or a station end spawn in a later scene found nothing and fell back: the kerbal was
    /// not recreated, the station was rebuilt from its commit-time counters and generated its
    /// post-commit stretch a second time. Kept here, saved in the PARSEK node
    /// (<see cref="NodeName"/>, <see cref="LoadStateCategory.RestoredWorldCarry"/>):
    /// <list type="bullet">
    /// <item>the captured KERBAL node of every kerbal a committed hire row names and the restored
    /// roster lacks (the hire pass recreates him only when it makes that row, once per world, so
    /// he is never on offer early and never hired twice);</item>
    /// <item>the captured stock cluster of every station a committed recording carries, keyed by
    /// its recorded controller part id and the recorded guid of the controller's vessel
    /// (<see cref="ClusterStationKey"/>: a second station of the same craft, or a Re-Fly that
    /// deploys it again, shares the pid); owner ruling 2026-12-11: keep the real progress, so
    /// no stretch is ever generated twice.</item>
    /// </list>
    /// Updated at every restored-world load (plain rewind, Re-Fly start, Discard Re-fly): the
    /// fresh capture wins, an older entry is kept while it is still needed, the rest dropped.
    /// </summary>
    internal static class RestoredWorldCarry
    {
        internal const string Tag = "RestoredWorld";
        internal const string NodeName = "RESTORED_WORLD_CARRY";
        internal const string CrewNodeName = "CREW";
        internal const string ClusterEntryNodeName = "CLUSTER";
        internal const string NameKey = "name";
        internal const string ControllerKey = "controller";
        internal const string VesselKey = "vessel";
        internal const string KerbalNodeName = "KERBAL";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static readonly Dictionary<string, ConfigNode> kerbals =
            new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
        private static readonly Dictionary<ClusterStationKey, ConfigNode> clusters =
            new Dictionary<ClusterStationKey, ConfigNode>();

        internal static int KerbalCount => kerbals.Count;
        internal static int ClusterCount => clusters.Count;

        /// <summary>What one update kept and dropped, for its log line.</summary>
        internal struct SelectCounts
        {
            public int FromCapture;
            public int Carried;
            public int Dropped;
        }

        /// <summary>
        /// Pure: the kerbals to carry. Each name a committed hire row names
        /// (<paramref name="hireNames"/>) that the restored roster lacks
        /// (<paramref name="onRestoredRoster"/> false) keeps the captured node when the capture
        /// holds him, else the carried one. An entry for anyone else (on the roster now, or no
        /// longer named by a hire row) is dropped. Nodes are copied.
        /// </summary>
        internal static Dictionary<string, ConfigNode> SelectKerbals(
            IDictionary<string, ConfigNode> captured,
            IDictionary<string, ConfigNode> carried,
            ICollection<string> hireNames,
            Func<string, bool> onRestoredRoster,
            out SelectCounts counts)
        {
            counts = default(SelectCounts);
            var result = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            if (hireNames != null)
            {
                foreach (string name in hireNames)
                {
                    if (string.IsNullOrEmpty(name) || result.ContainsKey(name))
                        continue;
                    if (onRestoredRoster != null && onRestoredRoster(name))
                        continue;
                    if (captured != null && captured.TryGetValue(name, out ConfigNode c) && c != null)
                    {
                        result[name] = c.CreateCopy();
                        counts.FromCapture++;
                    }
                    else if (carried != null && carried.TryGetValue(name, out ConfigNode k) && k != null)
                    {
                        result[name] = k.CreateCopy();
                        counts.Carried++;
                    }
                }
            }
            if (carried != null)
                foreach (KeyValuePair<string, ConfigNode> kv in carried)
                    if (!result.ContainsKey(kv.Key))
                        counts.Dropped++;
            return result;
        }

        /// <summary>
        /// Pure: the clusters to carry. Each station a committed recording's cluster copy names
        /// (<paramref name="committedStations"/>) keeps the captured cluster when the capture
        /// holds that station (it was in the pre-rewind world: its progress now), else the
        /// carried one. A station is matched through <see cref="ClusterStationKey"/>, so a stored
        /// station of another vessel with the same controller pid (a second station of the craft,
        /// an attempt a Re-Fly superseded) is never taken. Any other entry is dropped. Nodes are
        /// copied, keyed by the stored entry's key.
        /// </summary>
        internal static Dictionary<ClusterStationKey, ConfigNode> SelectClusters(
            IDictionary<ClusterStationKey, ConfigNode> captured,
            IDictionary<ClusterStationKey, ConfigNode> carried,
            ICollection<ClusterStationKey> committedStations,
            out SelectCounts counts)
        {
            counts = default(SelectCounts);
            var result = new Dictionary<ClusterStationKey, ConfigNode>();
            if (committedStations != null)
            {
                foreach (ClusterStationKey wanted in committedStations)
                {
                    if (wanted.ControllerPid == 0)
                        continue;
                    if (ClusterStationKey.TryFind(captured, wanted, out ClusterStationKey ck, out ConfigNode c)
                        && c != null)
                    {
                        if (result.ContainsKey(ck))
                            continue;
                        result[ck] = c.CreateCopy();
                        counts.FromCapture++;
                    }
                    else if (ClusterStationKey.TryFind(carried, wanted, out ClusterStationKey kk, out ConfigNode k)
                        && k != null)
                    {
                        if (result.ContainsKey(kk))
                            continue;
                        result[kk] = k.CreateCopy();
                        counts.Carried++;
                    }
                }
            }
            if (carried != null)
                foreach (KeyValuePair<ClusterStationKey, ConfigNode> kv in carried)
                    if (!result.ContainsKey(kv.Key))
                        counts.Dropped++;
            return result;
        }

        /// <summary>
        /// Pure over its inputs: replaces the carry with the selection from the capture and the
        /// current carry, and logs one line. The inputs are the capture's kerbals and clusters
        /// (empty for a Discard Re-fly, which captures vessels only), the names of every committed
        /// hire row, the restored roster, and the station (<see cref="ClusterStationKey"/>) of every
        /// committed recording's cluster copy.
        /// </summary>
        internal static void Update(
            IDictionary<string, ConfigNode> capturedKerbals,
            IDictionary<ClusterStationKey, ConfigNode> capturedClusters,
            ICollection<string> hireNames,
            Func<string, bool> onRestoredRoster,
            ICollection<ClusterStationKey> committedStations,
            string context)
        {
            Dictionary<string, ConfigNode> nextKerbals = SelectKerbals(
                capturedKerbals, kerbals, hireNames, onRestoredRoster, out SelectCounts k);
            Dictionary<ClusterStationKey, ConfigNode> nextClusters = SelectClusters(
                capturedClusters, clusters, committedStations, out SelectCounts c);
            kerbals.Clear();
            foreach (KeyValuePair<string, ConfigNode> kv in nextKerbals)
                kerbals[kv.Key] = kv.Value;
            clusters.Clear();
            foreach (KeyValuePair<ClusterStationKey, ConfigNode> kv in nextClusters)
                clusters[kv.Key] = kv.Value;
            ParsekLog.Info(Tag, string.Format(ic,
                "Restored-world carry ({0}): kerbals={1} (capture={2} carried={3} dropped={4}) " +
                "clusters={5} (capture={6} carried={7} dropped={8})",
                context ?? "(none)", kerbals.Count, k.FromCapture, k.Carried, k.Dropped,
                clusters.Count, c.FromCapture, c.Carried, c.Dropped));
        }

        /// <summary>The carried KERBAL node of <paramref name="name"/>.</summary>
        internal static bool TryGetKerbal(string name, out ConfigNode node)
        {
            node = null;
            return !string.IsNullOrEmpty(name) && kerbals.TryGetValue(name, out node) && node != null;
        }

        /// <summary>The carried cluster of the station whose recorded controller part id is
        /// <paramref name="controllerPid"/> on the vessel recorded as <paramref name="vesselGuid"/>
        /// (<see cref="Guid.Empty"/> when unknown: matched only when the pid is unambiguous).</summary>
        internal static bool TryGetCluster(uint controllerPid, Guid vesselGuid, out ConfigNode node)
        {
            return ClusterStationKey.TryFind(clusters, new ClusterStationKey(controllerPid, vesselGuid), out node)
                && node != null;
        }

        /// <summary>Writes the carry as a <see cref="NodeName"/> child (nothing when empty).
        /// Returns the number of entries written.</summary>
        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            if (kerbals.Count == 0 && clusters.Count == 0)
                return 0;
            ConfigNode root = parsekNode.AddNode(NodeName);
            var names = new List<string>(kerbals.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                ConfigNode entry = root.AddNode(CrewNodeName);
                entry.AddValue(NameKey, names[i]);
                ConfigNode kerbal = kerbals[names[i]].CreateCopy();
                kerbal.name = KerbalNodeName;
                entry.AddNode(kerbal);
            }
            var keys = new List<ClusterStationKey>(clusters.Keys);
            keys.Sort(ClusterStationKey.Compare);
            for (int i = 0; i < keys.Count; i++)
            {
                ConfigNode entry = root.AddNode(ClusterEntryNodeName);
                entry.AddValue(ControllerKey, keys[i].ControllerPid.ToString(ic));
                if (keys[i].VesselGuid != Guid.Empty)
                    entry.AddValue(VesselKey, keys[i].VesselGuid.ToString("N", ic));
                ConfigNode cluster = clusters[keys[i]].CreateCopy();
                cluster.name = GroundScienceClusterCopy.ClusterNodeName;
                entry.AddNode(cluster);
            }
            return names.Count + keys.Count;
        }

        /// <summary>
        /// Reads a save's carry (pure). An entry without a name, a positive controller id or its
        /// node is skipped (counted in <paramref name="skipped"/>); a cluster entry without a
        /// readable vessel guid is kept with an unknown guid.
        /// </summary>
        internal static void LoadFrom(
            ConfigNode parsekNode,
            out Dictionary<string, ConfigNode> loadedKerbals,
            out Dictionary<ClusterStationKey, ConfigNode> loadedClusters,
            out int skipped)
        {
            loadedKerbals = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            loadedClusters = new Dictionary<ClusterStationKey, ConfigNode>();
            skipped = 0;
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return;
            ConfigNode[] crew = root.GetNodes(CrewNodeName);
            for (int i = 0; i < crew.Length; i++)
            {
                string name = crew[i].GetValue(NameKey);
                ConfigNode kerbal = crew[i].GetNode(KerbalNodeName);
                if (string.IsNullOrEmpty(name) || kerbal == null)
                {
                    skipped++;
                    continue;
                }
                loadedKerbals[name] = kerbal.CreateCopy();
            }
            ConfigNode[] cl = root.GetNodes(ClusterEntryNodeName);
            for (int i = 0; i < cl.Length; i++)
            {
                ConfigNode cluster = cl[i].GetNode(GroundScienceClusterCopy.ClusterNodeName);
                if (!uint.TryParse(cl[i].GetValue(ControllerKey), NumberStyles.Integer, ic, out uint key)
                    || key == 0 || cluster == null)
                {
                    skipped++;
                    continue;
                }
                loadedClusters[new ClusterStationKey(key, ClusterStationKey.ParseGuid(cl[i].GetValue(VesselKey)))] =
                    cluster.CreateCopy();
            }
        }

        /// <summary>Replaces the carry with a save's copy (a Cold load).</summary>
        internal static void Replace(
            IDictionary<string, ConfigNode> nextKerbals, IDictionary<ClusterStationKey, ConfigNode> nextClusters,
            string reason)
        {
            int before = kerbals.Count + clusters.Count;
            kerbals.Clear();
            clusters.Clear();
            if (nextKerbals != null)
                foreach (KeyValuePair<string, ConfigNode> kv in nextKerbals)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                        kerbals[kv.Key] = kv.Value;
            if (nextClusters != null)
                foreach (KeyValuePair<ClusterStationKey, ConfigNode> kv in nextClusters)
                    if (kv.Key.ControllerPid != 0 && kv.Value != null)
                        clusters[kv.Key] = kv.Value;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Restored-world carry replaced ({0}): before={1} kerbals={2} clusters={3}",
                reason ?? "unspecified", before, kerbals.Count, clusters.Count));
        }

        internal static void ResetForTesting()
        {
            kerbals.Clear();
            clusters.Clear();
        }
    }
}
