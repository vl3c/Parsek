using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What a spawn did to one ground-science part's controller link
    /// (<see cref="GroundScienceClusterCopy.RemapControlUnitsInSpawnNode"/>).
    /// </summary>
    internal struct GroundSciencePartSpawn
    {
        /// <summary>The part's persistentId in the recorded snapshot.</summary>
        public uint OldPartPid;
        /// <summary>The part's persistentId in the spawned vessel.</summary>
        public uint NewPartPid;
        /// <summary>The controller part pid the snapshot named (0 = none).</summary>
        public uint OldControlUnitId;
        /// <summary>The value written to the spawned part.</summary>
        public uint NewControlUnitId;
        /// <summary>True when the part is the cluster's controller (it names itself).</summary>
        public bool IsController;
    }

    /// <summary>
    /// One live vessel a Parsek spawn made, with the recorded snapshot it was spawned from
    /// (input of <see cref="GroundScienceClusterCopy.BuildSpawnLineage"/>).
    /// </summary>
    internal sealed class LiveSpawnedVessel
    {
        public Guid LiveGuid;
        /// <summary>The live parts in vessel order: persistentId and part name.</summary>
        public List<KeyValuePair<uint, string>> LiveParts = new List<KeyValuePair<uint, string>>();
        public ConfigNode RecordedSnapshot;
        public string RecordingId;
    }

    /// <summary>
    /// The ids a Parsek spawn gave a station, mapped back to the recorded snapshot's ids: the
    /// ids a later spawn of the same recording starts from
    /// (<see cref="GroundScienceClusterCopy.TranslateClusterToRecordedIds"/>).
    /// </summary>
    internal sealed class GroundScienceSpawnLineage
    {
        public readonly Dictionary<uint, uint> LivePartToRecorded = new Dictionary<uint, uint>();
        public readonly Dictionary<Guid, Guid> LiveGuidToRecorded = new Dictionary<Guid, Guid>();
        /// <summary>Live part pid -> the live guid of the vessel holding it.</summary>
        public readonly Dictionary<uint, Guid> LivePartToLiveGuid = new Dictionary<uint, Guid>();
        public int Vessels;
        public int Refused;
    }

    /// <summary>
    /// One copy a Parsek spawn made of a recorded ground part: the recorded vessel guid the
    /// part belonged to (<see cref="Guid.Empty"/> when unknown), and the part's new pid and
    /// its new vessel's guid. A placed ground part takes its persistentId from the stored
    /// inventory part (<c>ModuleInventoryPart</c> builds it from <c>storedPart.snapshot</c> and
    /// regenerates the id only on a collision with a loaded part), and the craft file bakes
    /// that id, so a pid alone never names one part: the recorded vessel guid does.
    /// </summary>
    internal struct GroundSciencePartLink
    {
        public Guid OldVesselGuid;
        public uint NewPid;
        public Guid NewVesselGuid;
    }

    /// <summary>Where a stored part is in the world now: its pid, and the guid of the vessel
    /// holding it, taken from the same link (null when not known).</summary>
    internal struct GroundPartResolution
    {
        public uint Pid;
        public string VesselGuid;
    }

    /// <summary>
    /// Stock Breaking Ground ground-science clusters across a Parsek spawn (todo
    /// REWIND-RESTORED-WORLD-PHASE-3 item 2; design note phase3-design.md section 1).
    /// <para>Stock facts (KSP 1.12.5 decompile, confirmed with ilspycmd on the dev
    /// install): a cluster is scenario state (<c>DeployedScience.OnLoad</c> builds one
    /// <c>DeployedScienceCluster</c> per <c>SCIENCECLUSTER</c> node, keyed by the controller
    /// PART persistentId); <c>FixedUpdate</c> runs every cluster in every game scene from the
    /// stored data alone. A cluster is formed only in FLIGHT, landed, when the controller
    /// loads (<c>ModuleGroundExpControl.OnStart</c> -> <c>ScanAndAddControlUnit</c>), and it
    /// adopts only loaded parts whose persistent <c>ModuleGroundSciencePart.ControlUnitId</c>
    /// is 0 and whose persistent <c>DistanceToController</c> exceeds the distance (stock's own
    /// unlink writes 0 and <c>float.MaxValue</c>). A Parsek spawn regenerates every part
    /// persistentId, so a part keeps pointing at the controller's OLD id, no cluster exists,
    /// and stock never re-adopts it: the station earns nothing, silently.</para>
    /// <para>The fix: at spawn every linked part is unlinked (0, max distance) and the
    /// controller names its own new id; the cluster is then registered from a stored copy
    /// (the pre-rewind world's, else the one stored with the controller's recording at its
    /// commit) with every id remapped, parts not in the world dropped, progress counters kept
    /// and the clocks set to now (owner rule: never earn twice). With no stored copy the
    /// unlinked parts let stock rebuild the cluster on the player's next landed visit.</para>
    /// </summary>
    internal static class GroundScienceClusterCopy
    {
        internal const string Tag = "GroundScience";
        internal const string RecordingNodeName = "GROUND_SCIENCE_CLUSTER";
        internal const string ClusterNodeName = "SCIENCECLUSTER";
        internal const string ControllerModuleName = "ModuleGroundExpControl";
        internal const string ControlUnitIdKey = "ControlUnitId";
        internal const string DistanceToControllerKey = "DistanceToController";
        internal const string ControlModulePartIdKey = "ControlModulePartId";
        internal const string PartsNodeName = "MANNEDSCIENCEPARTS";
        internal const string PartNodeName = "MANNEDSCIENCEPART";
        internal const string ExperimentNodeName = "EXPERIMENT";
        internal const string PartIdKey = "PartId";
        internal const string VesselIdKey = "VesselId";
        internal const string LastScienceGeneratedUTKey = "LastScienceGeneratedUT";
        /// <summary>A stock <c>DeployedScienceExperiment</c>'s running science total (decompiled
        /// <c>DeployedScienceExperiment.Save</c>, KSP 1.12.5): the progress a restore keeps.</summary>
        internal const string TotalScienceGeneratedKey = "TotalScienceGenerated";

        // Stock's unlinked distance (ModuleGroundSciencePart.OnAwake / RetrievePart /
        // OnGroundScienceDeregisterCluster write float.MaxValue), in the "R" form KSP reads.
        internal static readonly string UnlinkedDistanceText =
            float.MaxValue.ToString("R", CultureInfo.InvariantCulture);

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Reads the recording's stored cluster copy out of its wrapper node.</summary>
        internal static ConfigNode ReadRecordingNode(ConfigNode wrapper)
        {
            // The wrapper holds the one cluster node as written (stock names it SCIENCECLUSTER).
            if (wrapper == null || wrapper.nodes == null || wrapper.nodes.Count == 0)
                return null;
            return wrapper.nodes[0].CreateCopy();
        }

        /// <summary>
        /// Pure: the persistentId of the ground-science controller part in a vessel snapshot
        /// (the first PART carrying a <c>ModuleGroundExpControl</c> module); 0 when none.
        /// </summary>
        internal static uint FindControllerPartPid(ConfigNode vesselSnapshot)
        {
            if (vesselSnapshot == null)
                return 0;
            ConfigNode[] parts = vesselSnapshot.GetNodes("PART");
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    if (!string.Equals(modules[m].GetValue("name"), ControllerModuleName, StringComparison.Ordinal))
                        continue;
                    if (uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer, ic, out uint pid))
                        return pid;
                }
            }
            return 0;
        }

        /// <summary>
        /// Pure: the controller link a spawned ground-science part gets. A part that names
        /// itself is the controller and names its new id; any other link is cleared (0), so
        /// stock can adopt it again, until the cluster registration links the parts it
        /// includes; 0 stays 0.
        /// </summary>
        internal static uint RemapControlUnitId(uint oldControlUnitId, uint ownOldPid, uint ownNewPid)
        {
            if (oldControlUnitId == 0)
                return 0;
            if (oldControlUnitId == ownOldPid)
                return ownNewPid;
            return 0;
        }

        /// <summary>
        /// Pure: rewrites every ground-science module's <c>ControlUnitId</c> in a spawn node
        /// whose part persistentIds were regenerated (<paramref name="pidMap"/> old -> new).
        /// A cleared link also gets stock's unlinked distance. Returns one entry per part that
        /// carries a ground-science module; parts without one are untouched.
        /// </summary>
        internal static List<GroundSciencePartSpawn> RemapControlUnitsInSpawnNode(
            ConfigNode spawnNode, IDictionary<uint, uint> pidMap)
        {
            var result = new List<GroundSciencePartSpawn>();
            if (spawnNode == null)
                return result;
            var newToOld = new Dictionary<uint, uint>();
            if (pidMap != null)
                foreach (KeyValuePair<uint, uint> kv in pidMap)
                    newToOld[kv.Value] = kv.Key;
            ConfigNode[] parts = spawnNode.GetNodes("PART");
            for (int i = 0; i < parts.Length; i++)
            {
                if (!uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer, ic, out uint newPid))
                    continue;
                uint oldPid = newToOld.TryGetValue(newPid, out uint mappedOld) ? mappedOld : newPid;
                bool seen = false;
                var entry = new GroundSciencePartSpawn { OldPartPid = oldPid, NewPartPid = newPid };
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    string text = modules[m].GetValue(ControlUnitIdKey);
                    if (text == null || !uint.TryParse(text, NumberStyles.Integer, ic, out uint oldId))
                        continue;
                    uint newId = RemapControlUnitId(oldId, oldPid, newPid);
                    modules[m].SetValue(ControlUnitIdKey, newId.ToString(ic), true);
                    if (newId == 0 && oldId != 0)
                        modules[m].SetValue(DistanceToControllerKey, UnlinkedDistanceText, true);
                    if (!seen)
                    {
                        entry.OldControlUnitId = oldId;
                        entry.NewControlUnitId = newId;
                        entry.IsController = oldId != 0 && oldId == oldPid;
                        seen = true;
                    }
                }
                if (seen)
                    result.Add(entry);
            }
            return result;
        }

        /// <summary>
        /// Pure: a copy of a stored <c>SCIENCECLUSTER</c> node ready to register in the world
        /// now. Every part goes through <paramref name="resolvePart"/> (old pid and, for an
        /// experiment, its stored <c>VesselId</c> text; null for the controller and the other
        /// parts -> the pid in the world and the guid of the vessel holding it, from one link,
        /// or null when the part is not in the world); a part that does not resolve is
        /// dropped; the controller must resolve or the answer is null (never a cluster for a
        /// station that is not there). An experiment's <c>VesselId</c> becomes the resolved
        /// guid, and is dropped when none is known (stock then finds the experiment's vessel by
        /// its part id), so the part and its vessel always agree. Progress counters are kept as
        /// stored; the cluster's and every experiment's <c>LastScienceGeneratedUT</c> is set to
        /// <paramref name="nowUT"/>, so nothing is generated for the time before now.
        /// </summary>
        internal static ConfigNode RemapScienceClusterNode(
            ConfigNode stored,
            Func<uint, string, GroundPartResolution?> resolvePart,
            double nowUT,
            out int keptParts,
            out int droppedParts)
        {
            keptParts = 0;
            droppedParts = 0;
            if (stored == null || resolvePart == null)
                return null;
            if (!uint.TryParse(stored.GetValue(ControlModulePartIdKey), NumberStyles.Integer, ic, out uint oldController)
                || oldController == 0)
                return null;
            GroundPartResolution? newController = resolvePart(oldController, null);
            if (!newController.HasValue || newController.Value.Pid == 0)
                return null;

            ConfigNode copy = stored.CreateCopy();
            copy.name = ClusterNodeName;
            copy.SetValue(ControlModulePartIdKey, newController.Value.Pid.ToString(ic), true);
            string nowText = nowUT.ToString("R", ic);
            copy.SetValue(LastScienceGeneratedUTKey, nowText, true);
            ConfigNode partsNode = copy.GetNode(PartsNodeName);
            if (partsNode == null)
                return copy;
            ConfigNode[] partNodes = partsNode.GetNodes(PartNodeName);
            partsNode.RemoveNodes(PartNodeName);
            for (int i = 0; i < partNodes.Length; i++)
            {
                ConfigNode part = partNodes[i];
                ConfigNode experiment = part.GetNode(ExperimentNodeName);
                string oldGuid = experiment?.GetValue(VesselIdKey);
                GroundPartResolution? resolved = null;
                if (uint.TryParse(part.GetValue(PartIdKey), NumberStyles.Integer, ic, out uint oldPid) && oldPid != 0)
                    resolved = resolvePart(oldPid, oldGuid);
                if (!resolved.HasValue || resolved.Value.Pid == 0)
                {
                    droppedParts++;
                    continue;
                }
                string pidText = resolved.Value.Pid.ToString(ic);
                part.SetValue(PartIdKey, pidText, true);
                if (experiment != null)
                {
                    experiment.SetValue(PartIdKey, pidText, true);
                    experiment.SetValue(LastScienceGeneratedUTKey, nowText, true);
                    if (oldGuid != null)
                    {
                        if (string.IsNullOrEmpty(resolved.Value.VesselGuid))
                            experiment.RemoveValue(VesselIdKey);
                        else
                            experiment.SetValue(VesselIdKey, resolved.Value.VesselGuid, true);
                    }
                }
                partsNode.AddNode(part);
                keptParts++;
            }
            return copy;
        }

        /// <summary>Pure: whether two recorded vessel guids may name one vessel (either unknown,
        /// or equal).</summary>
        internal static bool MayBeSameVessel(Guid a, Guid b)
            => a == Guid.Empty || b == Guid.Empty || a == b;

        /// <summary>
        /// Pure: the copy of a recorded part that is in the world now, among the
        /// <paramref name="links"/> made of it. Only links of the recorded vessel
        /// <paramref name="oldVesselGuid"/> count (all of them when it is unknown);
        /// <paramref name="inScope"/> says whether any did. One copy present: that one. None:
        /// null. Several: null when two of them could be one recorded vessel spawned twice
        /// (never a guess); when each is a different recorded vessel (two stations of one craft
        /// share the baked part pid), the one nearest the station's controller
        /// <paramref name="nearController"/> (<paramref name="distance"/>), null on a tie or
        /// with no distance.
        /// </summary>
        internal static GroundSciencePartLink? PickPartLink(
            IList<GroundSciencePartLink> links, Guid oldVesselGuid, Func<uint, bool> worldHas,
            uint nearController, Func<uint, uint, double?> distance, out bool inScope)
        {
            inScope = false;
            if (links == null || worldHas == null)
                return null;
            var present = new List<GroundSciencePartLink>();
            for (int i = 0; i < links.Count; i++)
            {
                if (!MayBeSameVessel(links[i].OldVesselGuid, oldVesselGuid))
                    continue;
                inScope = true;
                if (links[i].NewPid != 0 && worldHas(links[i].NewPid))
                    present.Add(links[i]);
            }
            if (present.Count == 0)
                return null;
            if (present.Count == 1)
                return present[0];
            var vessels = new HashSet<Guid>();
            for (int i = 0; i < present.Count; i++)
                if (present[i].OldVesselGuid == Guid.Empty || !vessels.Add(present[i].OldVesselGuid))
                    return null;
            if (nearController == 0 || distance == null)
                return null;
            int best = -1;
            double bestDistance = double.PositiveInfinity;
            double secondDistance = double.PositiveInfinity;
            for (int i = 0; i < present.Count; i++)
            {
                double? d = distance(present[i].NewPid, nearController);
                if (!d.HasValue || double.IsNaN(d.Value) || double.IsInfinity(d.Value))
                    return null;
                if (d.Value < bestDistance)
                {
                    secondDistance = bestDistance;
                    bestDistance = d.Value;
                    best = i;
                }
                else if (d.Value < secondDistance)
                {
                    secondDistance = d.Value;
                }
            }
            if (best < 0 || secondDistance - bestDistance < ProximityTieMeters)
                return null;
            return present[best];
        }

        /// <summary>Two copies closer than this to the controller in distance are a tie.</summary>
        internal const double ProximityTieMeters = 0.5;

        /// <summary>
        /// Pure: maps every live Parsek-spawned vessel's part pids and launch guid back to the
        /// recorded snapshot it was spawned from. A spawn keeps the snapshot's PART order, so
        /// the parts pair up by position; a vessel whose part count or any part name differs
        /// from its snapshot (it changed since the spawn) is refused whole, never guessed.
        /// </summary>
        internal static GroundScienceSpawnLineage BuildSpawnLineage(IList<LiveSpawnedVessel> vessels)
        {
            var lineage = new GroundScienceSpawnLineage();
            if (vessels == null)
                return lineage;
            for (int i = 0; i < vessels.Count; i++)
            {
                LiveSpawnedVessel v = vessels[i];
                if (v == null || v.RecordedSnapshot == null || v.LiveParts == null)
                    continue;
                ConfigNode[] recordedParts = v.RecordedSnapshot.GetNodes("PART");
                if (recordedParts.Length == 0 || recordedParts.Length != v.LiveParts.Count)
                {
                    lineage.Refused++;
                    continue;
                }
                var pairs = new List<KeyValuePair<uint, uint>>(recordedParts.Length);
                bool ok = true;
                for (int p = 0; p < recordedParts.Length && ok; p++)
                {
                    ok = uint.TryParse(recordedParts[p].GetValue("persistentId"), NumberStyles.Integer, ic, out uint recordedPid)
                        && recordedPid != 0 && v.LiveParts[p].Key != 0
                        && SamePartName(recordedParts[p].GetValue("name"), v.LiveParts[p].Value);
                    if (ok)
                        pairs.Add(new KeyValuePair<uint, uint>(v.LiveParts[p].Key, recordedPid));
                }
                if (!ok)
                {
                    lineage.Refused++;
                    continue;
                }
                for (int p = 0; p < pairs.Count; p++)
                {
                    lineage.LivePartToRecorded[pairs[p].Key] = pairs[p].Value;
                    if (v.LiveGuid != Guid.Empty)
                        lineage.LivePartToLiveGuid[pairs[p].Key] = v.LiveGuid;
                }
                if (v.LiveGuid != Guid.Empty
                    && Guid.TryParse(VesselLaunchIdentity.TryReadVesselGuid(v.RecordedSnapshot) ?? "", out Guid recordedGuid)
                    && recordedGuid != Guid.Empty)
                    lineage.LiveGuidToRecorded[v.LiveGuid] = recordedGuid;
                lineage.Vessels++;
            }
            return lineage;
        }

        /// <summary>
        /// Pure: the recording a live Parsek-spawned vessel came from, when several effective
        /// recordings name its persistentId as their spawned vessel. The one whose
        /// <c>RecordedVesselGuid</c> is the launch the live vessel's spawn link names
        /// (<paramref name="linkedLaunchGuid"/>, the guid <c>RegenerateVesselIdentity</c> linked
        /// the fresh guid to) wins; otherwise the first. <paramref name="collision"/> is true when
        /// there was more than one candidate.
        /// </summary>
        internal static Recording PickSpawnSource(IList<Recording> candidates, string linkedLaunchGuid, out bool collision)
        {
            collision = candidates != null && candidates.Count > 1;
            if (candidates == null || candidates.Count == 0)
                return null;
            if (collision && Guid.TryParse(linkedLaunchGuid ?? "", out Guid linked) && linked != Guid.Empty)
            {
                for (int i = 0; i < candidates.Count; i++)
                    if (candidates[i] != null && Guid.TryParse(candidates[i].RecordedVesselGuid ?? "", out Guid g) && g == linked)
                        return candidates[i];
            }
            return candidates[0];
        }

        private static bool SamePartName(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
                return false;
            return string.Equals(a.Replace('_', '.'), b.Replace('_', '.'), StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: a copy of a live <c>SCIENCECLUSTER</c> node with every id a Parsek spawn gave
        /// (controller, part, experiment part and vessel) put back to the recorded snapshot's
        /// id, so a pre-rewind cluster of a station Parsek spawned before is found by the next
        /// spawn of the same recording, whose ids start from the snapshot. Ids the lineage does
        /// not name stay as they are. <paramref name="translated"/> counts the ids changed.
        /// </summary>
        internal static ConfigNode TranslateClusterToRecordedIds(
            ConfigNode cluster, GroundScienceSpawnLineage lineage, out int translated)
        {
            translated = 0;
            if (cluster == null)
                return null;
            ConfigNode copy = cluster.CreateCopy();
            if (lineage == null || (lineage.LivePartToRecorded.Count == 0 && lineage.LiveGuidToRecorded.Count == 0))
                return copy;
            translated += TranslatePidValue(copy, ControlModulePartIdKey, lineage);
            ConfigNode partsNode = copy.GetNode(PartsNodeName);
            if (partsNode == null)
                return copy;
            ConfigNode[] partNodes = partsNode.GetNodes(PartNodeName);
            for (int i = 0; i < partNodes.Length; i++)
            {
                translated += TranslatePidValue(partNodes[i], PartIdKey, lineage);
                ConfigNode experiment = partNodes[i].GetNode(ExperimentNodeName);
                if (experiment == null)
                    continue;
                translated += TranslatePidValue(experiment, PartIdKey, lineage);
                if (Guid.TryParse(experiment.GetValue(VesselIdKey) ?? "", out Guid liveGuid)
                    && lineage.LiveGuidToRecorded.TryGetValue(liveGuid, out Guid recordedGuid))
                {
                    experiment.SetValue(VesselIdKey, recordedGuid.ToString(), true);
                    translated++;
                }
            }
            return copy;
        }

        private static int TranslatePidValue(ConfigNode node, string key, GroundScienceSpawnLineage lineage)
        {
            if (uint.TryParse(node.GetValue(key), NumberStyles.Integer, ic, out uint livePid)
                && lineage.LivePartToRecorded.TryGetValue(livePid, out uint recordedPid))
            {
                node.SetValue(key, recordedPid.ToString(ic), true);
                return 1;
            }
            return 0;
        }

        /// <summary>
        /// Pure: the cluster's progress, the sum of every experiment's
        /// <see cref="TotalScienceGeneratedKey"/> (an unparsable or absent value counts 0). Null is 0.
        /// </summary>
        internal static double SumScienceGenerated(ConfigNode cluster)
        {
            double sum = 0;
            ConfigNode partsNode = cluster?.GetNode(PartsNodeName);
            if (partsNode == null)
                return 0;
            ConfigNode[] parts = partsNode.GetNodes(PartNodeName);
            for (int i = 0; i < parts.Length; i++)
                sum += PartScienceGenerated(parts[i]);
            return sum;
        }

        /// <summary>
        /// Pure: the part ids of a <c>SCIENCECLUSTER</c> node's parts, in order.
        /// </summary>
        internal static List<uint> ClusterPartIds(ConfigNode cluster)
        {
            var ids = new List<uint>();
            ConfigNode partsNode = cluster?.GetNode(PartsNodeName);
            if (partsNode == null)
                return ids;
            ConfigNode[] partNodes = partsNode.GetNodes(PartNodeName);
            for (int i = 0; i < partNodes.Length; i++)
            {
                if (uint.TryParse(partNodes[i].GetValue(PartIdKey), NumberStyles.Integer, ic, out uint pid) && pid != 0)
                    ids.Add(pid);
            }
            return ids;
        }

        /// <summary>
        /// Pure: brings <paramref name="live"/> (a registered cluster's current node) up to
        /// <paramref name="remapped"/> (the stored copy, for the parts in the world), by part id:
        /// a part it lacks is added (<paramref name="added"/>), and a part whose experiment made
        /// less science there than in the stored copy takes the stored entry
        /// (<paramref name="progressRestored"/>). The second case is stock's own entry: a part
        /// that starts loaded and unlinked beside a running station is connected by stock at once
        /// (<c>ModuleGroundSciencePart.OnStart</c> fires <c>onGroundSciencePartDeployed</c>, and
        /// <c>DeployedSciencePart.Spawn</c> makes a new experiment with no progress). Progress
        /// only ever rises, so a part that carries its own keeps it. True when the node changed.
        /// </summary>
        internal static bool MergeStoredClusterParts(
            ConfigNode live, ConfigNode remapped, out int added, out int progressRestored)
        {
            added = 0;
            progressRestored = 0;
            ConfigNode fromParts = remapped?.GetNode(PartsNodeName);
            if (live == null || fromParts == null)
                return false;
            ConfigNode liveParts = live.GetNode(PartsNodeName) ?? live.AddNode(PartsNodeName);
            var have = new Dictionary<uint, ConfigNode>();
            ConfigNode[] liveNodes = liveParts.GetNodes(PartNodeName);
            for (int i = 0; i < liveNodes.Length; i++)
                if (TryReadPartId(liveNodes[i], out uint livePid))
                    have[livePid] = liveNodes[i];
            ConfigNode[] partNodes = fromParts.GetNodes(PartNodeName);
            for (int i = 0; i < partNodes.Length; i++)
            {
                if (!TryReadPartId(partNodes[i], out uint pid))
                    continue;
                if (have.TryGetValue(pid, out ConfigNode own))
                {
                    if (!(PartScienceGenerated(partNodes[i]) > PartScienceGenerated(own)))
                        continue;
                    liveParts.RemoveNode(own);
                    progressRestored++;
                }
                else
                {
                    added++;
                }
                ConfigNode copy = partNodes[i].CreateCopy();
                liveParts.AddNode(copy);
                have[pid] = copy;
            }
            return added > 0 || progressRestored > 0;
        }

        private static bool TryReadPartId(ConfigNode part, out uint pid)
            => uint.TryParse(part.GetValue(PartIdKey), NumberStyles.Integer, ic, out pid) && pid != 0;

        /// <summary>The science a cluster part's experiment has generated; 0 with no experiment or
        /// an unreadable value.</summary>
        private static double PartScienceGenerated(ConfigNode part)
        {
            ConfigNode experiment = part.GetNode(ExperimentNodeName);
            return experiment != null
                && double.TryParse(experiment.GetValue(TotalScienceGeneratedKey), NumberStyles.Float, ic, out double v)
                && !double.IsNaN(v) && !double.IsInfinity(v)
                ? v : 0;
        }

        /// <summary>
        /// Stamps <paramref name="rec"/> with the stock cluster of the ground-science controller
        /// in its end vessel, at the tree commit. Written once: a recording that already holds a
        /// copy keeps it (recordings are immutable after their commit). Nothing is stamped when
        /// the end vessel holds no controller or stock holds no cluster for it.
        /// </summary>
        internal static bool StampAtCommit(Recording rec, string context)
        {
            if (rec == null || rec.GroundScienceClusterNode != null || rec.VesselSnapshot == null)
                return false;
            uint controllerPid = FindControllerPartPid(rec.VesselSnapshot);
            if (controllerPid == 0)
                return false;
            ConfigNode cluster;
            try
            {
                cluster = ReadLiveClusterNodeCore(controllerPid);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Cluster copy not stored ({0}): rec={1} controller={2}: {3}: {4}",
                    context ?? "(none)", rec.RecordingId ?? "(null)", controllerPid,
                    ex.GetType().Name, ex.Message));
                return false;
            }
            if (cluster == null)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Cluster copy not stored ({0}): rec={1} controller={2}: stock holds no cluster for it",
                    context ?? "(none)", rec.RecordingId ?? "(null)", controllerPid));
                return false;
            }
            rec.GroundScienceClusterNode = cluster;
            ParsekLog.Info(Tag, string.Format(ic,
                "Cluster copy stored with recording ({0}): rec={1} vessel='{2}' controller={3} parts={4}",
                context ?? "(none)", rec.RecordingId ?? "(null)", rec.VesselName ?? "(null)",
                controllerPid, ClusterPartIds(cluster).Count));
            return true;
        }

        /// <summary>Live: stock's saved node of the cluster keyed by <paramref name="controllerPid"/>,
        /// null when stock holds none (or the expansion is not loaded).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ConfigNode ReadLiveClusterNodeCore(uint controllerPid)
        {
            var ds = Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance;
            if (ds == null || ds.DeployedScienceClusters == null)
                return null;
            if (!ds.DeployedScienceClusters.TryGetValue(controllerPid, out var cluster) || cluster == null)
                return null;
            var node = new ConfigNode(ClusterNodeName);
            cluster.Save(node);
            return node;
        }

        /// <summary>Live: every stock cluster's saved node, keyed by controller part pid.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Dictionary<uint, ConfigNode> ReadAllLiveClusterNodesCore()
        {
            var result = new Dictionary<uint, ConfigNode>();
            var ds = Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance;
            if (ds == null || ds.DeployedScienceClusters == null)
                return result;
            var clusters = ds.DeployedScienceClusters;
            for (int i = 0; i < clusters.Count; i++)
            {
                var cluster = clusters.At(i);
                if (cluster == null)
                    continue;
                var node = new ConfigNode(ClusterNodeName);
                cluster.Save(node);
                result[cluster.ControlModulePartId] = node;
            }
            return result;
        }
    }
}
