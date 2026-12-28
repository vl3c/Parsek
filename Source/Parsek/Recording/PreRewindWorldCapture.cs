using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The pre-rewind world, captured just before a restored-world load replaces it (todo
    /// REWIND-RESTORED-WORLD-PHASE-3, design note section 6): the stock ground-science
    /// clusters (keyed by station: controller part pid and the controller's vessel guid,
    /// <see cref="ClusterStationKey"/>), the roster's crew KERBAL nodes (keyed by
    /// name) and every vessel of the world with the KERBAL nodes of its crew (part B: the
    /// unrecorded vessels a restored world lacks, <c>UnrecordedWorldVessels</c>).
    /// Memory only: armed by the plain rewind (<c>RewindLauncher.ExecuteRewindSaveLoad</c>)
    /// and the Re-Fly start (<c>RewindInvoker</c>) right before their <c>LoadGame</c>, and by
    /// the Discard Re-fly (<c>RevertInterceptor</c>, vessels only), kept by
    /// the restored-world <c>ParsekScenario.OnLoad</c> it was armed for, and dropped by the
    /// next load of any other kind (a Cold load, F9 and the Load menu never see it). A
    /// failed <c>LoadGame</c> drops it at once.
    /// </summary>
    internal static class PreRewindWorldCapture
    {
        internal const string Tag = "RestoredWorld";

        private static Dictionary<ClusterStationKey, ConfigNode> clusters;
        private static Dictionary<string, ConfigNode> kerbals;
        // Recorded snapshot id -> every live copy a pre-rewind Parsek spawn made of it (with the
        // recorded and live vessel guids), for a station part the restored world does not spawn
        // again (it keeps its live id).
        private static Dictionary<uint, List<GroundSciencePartLink>> recordedToLiveParts;
        private static List<CapturedWorldVessel> vessels;
        private static Dictionary<string, ConfigNode> vesselKerbals;
        private static string captureContext;
        private static bool consumedByLoad;

        /// <summary>True while a capture is held (armed or kept by its restored-world load).</summary>
        internal static bool IsHeld => clusters != null || kerbals != null || vessels != null;

        /// <summary>True once the restored-world load the capture was armed for has started.</summary>
        internal static bool IsActive => IsHeld && consumedByLoad;

        /// <summary>
        /// Installs a capture (pure: no live reads). Replaces any held one. A cluster of a
        /// station a Parsek spawn made is keyed, and its ids written, in the recorded
        /// snapshot's ids through <paramref name="lineage"/>: the restored world's spawn of the
        /// same recording looks it up by those (<c>GroundScienceClusterRestore</c>), never by
        /// the ids the earlier spawn gave. <paramref name="controllerVesselGuids"/> names the live
        /// vessel of each cluster's controller part (by live controller pid); its guid, carried
        /// through the lineage like the ids, keys the station with the pid. A cluster whose
        /// controller vessel is not named is keyed with an unknown guid.
        /// </summary>
        internal static void Install(
            IDictionary<uint, ConfigNode> clusterNodes,
            IDictionary<string, ConfigNode> kerbalNodes,
            string context,
            GroundScienceSpawnLineage lineage = null,
            IDictionary<uint, Guid> controllerVesselGuids = null)
        {
            clusters = new Dictionary<ClusterStationKey, ConfigNode>();
            recordedToLiveParts = BuildRecordedToLiveParts(lineage);
            int onSpawnedStations = 0;
            int withVessel = 0;
            if (clusterNodes != null)
                foreach (KeyValuePair<uint, ConfigNode> kv in clusterNodes)
                {
                    if (kv.Key == 0 || kv.Value == null)
                        continue;
                    uint key = kv.Key;
                    ConfigNode node = GroundScienceClusterCopy.TranslateClusterToRecordedIds(kv.Value, lineage, out int translated);
                    if (lineage != null && lineage.LivePartToRecorded.TryGetValue(kv.Key, out uint recordedController))
                    {
                        key = recordedController;
                        onSpawnedStations++;
                    }
                    else if (translated > 0)
                    {
                        onSpawnedStations++;
                    }
                    Guid vesselGuid = Guid.Empty;
                    if (controllerVesselGuids != null && controllerVesselGuids.TryGetValue(kv.Key, out Guid liveGuid)
                        && liveGuid != Guid.Empty)
                    {
                        vesselGuid = lineage != null && lineage.LiveGuidToRecorded.TryGetValue(liveGuid, out Guid recordedGuid)
                            ? recordedGuid : liveGuid;
                        withVessel++;
                    }
                    clusters[new ClusterStationKey(key, vesselGuid)] = node;
                }
            kerbals = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            if (kerbalNodes != null)
                foreach (KeyValuePair<string, ConfigNode> kv in kerbalNodes)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                        kerbals[kv.Key] = kv.Value.CreateCopy();
            captureContext = context ?? "(none)";
            consumedByLoad = false;
            vessels = null;
            vesselKerbals = null;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Pre-rewind world captured ({0}): clusters={1} crew={2} clustersOnParsekSpawns={3} " +
                "spawnLineageVessels={4} spawnLineageRefused={5} clustersWithVessel={6}",
                captureContext, clusters.Count, kerbals.Count, onSpawnedStations,
                lineage != null ? lineage.Vessels : 0, lineage != null ? lineage.Refused : 0, withVessel));
        }

        /// <summary>
        /// Adds the pre-rewind world's vessels to the capture (pure: no live reads), with the
        /// KERBAL node of each kerbal aboard one. Installs an empty capture first when none is
        /// held (the Discard Re-fly captures vessels only).
        /// </summary>
        internal static void InstallVessels(
            IList<CapturedWorldVessel> captured,
            IDictionary<string, ConfigNode> crewNodes,
            string context)
        {
            if (!IsHeld || consumedByLoad)
            {
                clusters = new Dictionary<ClusterStationKey, ConfigNode>();
                kerbals = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
                recordedToLiveParts = new Dictionary<uint, List<GroundSciencePartLink>>();
                captureContext = context ?? "(none)";
                consumedByLoad = false;
            }
            vessels = new List<CapturedWorldVessel>();
            if (captured != null)
                for (int i = 0; i < captured.Count; i++)
                    if (captured[i] != null)
                        vessels.Add(captured[i]);
            vesselKerbals = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            if (crewNodes != null)
                foreach (KeyValuePair<string, ConfigNode> kv in crewNodes)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                        vesselKerbals[kv.Key] = kv.Value.CreateCopy();
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Pre-rewind world vessels captured ({0}): vessels={1} crewAboard={2}",
                captureContext, vessels.Count, vesselKerbals.Count));
        }

        /// <summary>
        /// Live: captures the current world's vessels (every one but those
        /// <paramref name="isGhostOrDrone"/> names: the Parsek ghost map vessels and the camera
        /// drone) and the roster entries of their crew. <paramref name="isParsekSpawn"/> marks a
        /// vessel a recording's end spawn made: the load's spawn-state resets zero every
        /// recording's spawned pid before the copy pass runs, so the capture is the last moment
        /// that pid still names it. Never throws.
        /// </summary>
        internal static void CaptureLiveVessels(
            string context, Func<uint, bool> isGhostOrDrone, Func<uint, bool> isParsekSpawn = null)
        {
            List<CapturedWorldVessel> captured = null;
            Dictionary<string, ConfigNode> crewNodes = null;
            try
            {
                captured = ReadLiveVesselsCore(isGhostOrDrone, isParsekSpawn);
                crewNodes = ReadLiveVesselCrewNodesCore(captured);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pre-rewind vessel capture failed (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message + " - no unrecorded vessel is copied back");
                captured = null;
                crewNodes = null;
            }
            InstallVessels(captured, crewNodes, context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<CapturedWorldVessel> ReadLiveVesselsCore(
            Func<uint, bool> isGhostOrDrone, Func<uint, bool> isParsekSpawn)
        {
            var result = new List<CapturedWorldVessel>();
            List<Vessel> live = FlightGlobals.Vessels;
            if (live != null && live.Count > 0)
            {
                for (int i = 0; i < live.Count; i++)
                {
                    Vessel v = live[i];
                    if (v == null || (isGhostOrDrone != null && isGhostOrDrone(v.persistentId)))
                        continue;
                    ProtoVessel pv = v.loaded ? v.BackupVessel() : v.protoVessel;
                    AddCapturedProtoVessel(pv, isParsekSpawn, result);
                }
                return result;
            }
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            for (int i = 0; protos != null && i < protos.Count; i++)
            {
                ProtoVessel pv = protos[i];
                if (pv == null || (isGhostOrDrone != null && isGhostOrDrone(pv.persistentId)))
                    continue;
                AddCapturedProtoVessel(pv, isParsekSpawn, result);
            }
            return result;
        }

        private static void AddCapturedProtoVessel(
            ProtoVessel pv, Func<uint, bool> isParsekSpawn, List<CapturedWorldVessel> into)
        {
            if (pv == null)
                return;
            var node = new ConfigNode("VESSEL");
            pv.Save(node);
            FrozenCrewReader.Capture(node, "pre-rewind world");
            CapturedWorldVessel c = CapturedWorldVessel.FromVesselNode(node, isGhost: false,
                isParsekSpawn: isParsekSpawn != null && pv.persistentId != 0u && isParsekSpawn(pv.persistentId));
            if (c != null)
                into.Add(c);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, ConfigNode> ReadLiveVesselCrewNodesCore(
            List<CapturedWorldVessel> captured)
        {
            var result = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || captured == null)
                return result;
            for (int i = 0; i < captured.Count; i++)
            {
                for (int k = 0; k < captured[i].Crew.Count; k++)
                {
                    string name = captured[i].Crew[k];
                    if (string.IsNullOrEmpty(name) || result.ContainsKey(name))
                        continue;
                    ProtoCrewMember pcm = roster[name];
                    if (pcm == null)
                        continue;
                    var node = new ConfigNode("KERBAL");
                    pcm.Save(node);
                    result[name] = node;
                }
            }
            return result;
        }

        /// <summary>
        /// Live: captures the current game's stock clusters and crew roster before a
        /// restored-world <c>LoadGame</c>. Never throws: a failed read captures less.
        /// </summary>
        internal static void CaptureLive(string context, Func<GroundScienceSpawnLineage> readSpawnLineage = null,
            Func<uint, bool> isGhostOrDrone = null, Func<uint, bool> isParsekSpawn = null)
        {
            Dictionary<uint, ConfigNode> clusterNodes = null;
            Dictionary<string, ConfigNode> kerbalNodes = null;
            GroundScienceSpawnLineage lineage = null;
            Dictionary<uint, Guid> controllerVessels = null;
            try
            {
                clusterNodes = GroundScienceClusterCopy.ReadAllLiveClusterNodesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pre-rewind cluster capture failed (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
            try
            {
                kerbalNodes = ReadLiveCrewNodesCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pre-rewind roster capture failed (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
            if (readSpawnLineage != null && clusterNodes != null && clusterNodes.Count > 0)
            {
                try
                {
                    lineage = readSpawnLineage();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Pre-rewind spawn lineage read failed (" + (context ?? "(none)") + "): "
                        + ex.GetType().Name + ": " + ex.Message + " - clusters keep their live ids");
                }
            }
            if (clusterNodes != null && clusterNodes.Count > 0)
            {
                try
                {
                    controllerVessels = ReadLiveControllerVesselGuidsCore(clusterNodes.Keys);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Pre-rewind controller vessel read failed (" + (context ?? "(none)") + "): "
                        + ex.GetType().Name + ": " + ex.Message + " - clusters keyed by controller pid alone");
                }
            }
            Install(clusterNodes, kerbalNodes, context, lineage, controllerVessels);
            CaptureLiveVessels(context, isGhostOrDrone, isParsekSpawn);
        }

        /// <summary>Live: the guid of the vessel holding each controller part (loaded or not).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<uint, Guid> ReadLiveControllerVesselGuidsCore(IEnumerable<uint> controllerPids)
        {
            var result = new Dictionary<uint, Guid>();
            foreach (uint pid in controllerPids)
            {
                if (pid == 0)
                    continue;
                if (FlightGlobals.FindLoadedPart(pid, out Part part) && part != null && part.vessel != null)
                    result[pid] = part.vessel.id;
                else if (FlightGlobals.FindUnloadedPart(pid, out ProtoPartSnapshot pps) && pps?.pVesselRef != null)
                    result[pid] = pps.pVesselRef.vesselID;
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, ConfigNode> ReadLiveCrewNodesCore()
        {
            var result = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
                return result;
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm == null || string.IsNullOrEmpty(pcm.name))
                    continue;
                var node = new ConfigNode("KERBAL");
                pcm.Save(node);
                result[pcm.name] = node;
            }
            return result;
        }

        /// <summary>
        /// Every <c>ParsekScenario.OnLoad</c> calls this first. The restored-world load the
        /// capture was armed for keeps it (marked active); any other load drops it.
        /// </summary>
        internal static void OnScenarioLoad(bool restoredWorldLoad, string context)
        {
            if (IsHeld && restoredWorldLoad && !consumedByLoad)
            {
                consumedByLoad = true;
                ParsekLog.Verbose(Tag, "Pre-rewind world capture kept by the restored-world load ("
                    + (captureContext ?? "(none)") + ")");
                return;
            }
            Drop(restoredWorldLoad ? "a second restored-world load" : (context ?? "next load"));
        }

        /// <summary>Drops a held capture.</summary>
        internal static void Drop(string reason)
        {
            if (IsHeld)
                ParsekLog.Verbose(Tag, "Pre-rewind world capture dropped (" + (captureContext ?? "(none)")
                    + "): " + (reason ?? "(none)"));
            clusters = null;
            kerbals = null;
            vessels = null;
            vesselKerbals = null;
            recordedToLiveParts = null;
            captureContext = null;
            consumedByLoad = false;
        }

        /// <summary>The captured cluster of the station whose recorded controller part pid is
        /// <paramref name="controllerPid"/> on the vessel recorded as <paramref name="vesselGuid"/>
        /// (<see cref="Guid.Empty"/> when unknown: matched only when the pid is unambiguous).</summary>
        internal static bool TryGetCluster(uint controllerPid, Guid vesselGuid, out ConfigNode node)
        {
            node = null;
            return IsActive && clusters != null
                && ClusterStationKey.TryFind(clusters, new ClusterStationKey(controllerPid, vesselGuid), out node)
                && node != null;
        }

        /// <summary>
        /// The live copies pre-rewind Parsek spawns made of the recorded part
        /// <paramref name="recordedPid"/>, while the restored-world load is in force. A station
        /// part the restored world does not spawn again keeps its live id, so the cluster
        /// restore tries these when the recorded id is not in the world.
        /// </summary>
        internal static bool TryGetLivePartsForRecorded(uint recordedPid, out List<GroundSciencePartLink> links)
        {
            links = null;
            return IsActive && recordedToLiveParts != null && recordedToLiveParts.TryGetValue(recordedPid, out links)
                && links != null && links.Count > 0;
        }

        /// <summary>Pure: the recorded part pid -> live copies map of a spawn lineage, each copy
        /// with its recorded vessel guid (unknown when the lineage lacks it) and live guid.</summary>
        internal static Dictionary<uint, List<GroundSciencePartLink>> BuildRecordedToLiveParts(
            GroundScienceSpawnLineage lineage)
        {
            var result = new Dictionary<uint, List<GroundSciencePartLink>>();
            if (lineage == null)
                return result;
            foreach (KeyValuePair<uint, uint> kv in lineage.LivePartToRecorded)
            {
                lineage.LivePartToLiveGuid.TryGetValue(kv.Key, out Guid liveGuid);
                Guid recordedGuid = Guid.Empty;
                if (liveGuid != Guid.Empty)
                    lineage.LiveGuidToRecorded.TryGetValue(liveGuid, out recordedGuid);
                if (!result.TryGetValue(kv.Value, out List<GroundSciencePartLink> list))
                {
                    list = new List<GroundSciencePartLink>();
                    result[kv.Value] = list;
                }
                list.Add(new GroundSciencePartLink
                {
                    OldVesselGuid = recordedGuid, NewPid = kv.Key, NewVesselGuid = liveGuid,
                });
            }
            return result;
        }

        /// <summary>The captured KERBAL node of <paramref name="name"/>, only while the
        /// restored-world load the capture was armed for is in force.</summary>
        internal static bool TryGetKerbal(string name, out ConfigNode node)
        {
            node = null;
            return IsActive && kerbals != null && !string.IsNullOrEmpty(name)
                && kerbals.TryGetValue(name, out node) && node != null;
        }

        /// <summary>
        /// The captured vessels, only while the restored-world load the capture was armed for
        /// is in force. False (and null) when no vessel capture is held.
        /// </summary>
        internal static bool TryGetVessels(out IReadOnlyList<CapturedWorldVessel> captured)
        {
            captured = null;
            if (!IsActive || vessels == null)
                return false;
            captured = vessels;
            return true;
        }

        /// <summary>The captured KERBAL node of a kerbal aboard a captured vessel, only while
        /// the restored-world load the capture was armed for is in force.</summary>
        internal static bool TryGetVesselKerbal(string name, out ConfigNode node)
        {
            node = null;
            return IsActive && vesselKerbals != null && !string.IsNullOrEmpty(name)
                && vesselKerbals.TryGetValue(name, out node) && node != null;
        }

        /// <summary>The captured kerbals of an armed or kept capture, for the restored-world
        /// carry (<see cref="RestoredWorldCarry"/>); empty while none is held.</summary>
        internal static IDictionary<string, ConfigNode> HeldKerbals()
            => kerbals ?? new Dictionary<string, ConfigNode>(StringComparer.Ordinal);

        /// <summary>The captured clusters (keyed by station) of an armed or kept capture, for the
        /// restored-world carry; empty while none is held.</summary>
        internal static IDictionary<ClusterStationKey, ConfigNode> HeldClusters()
            => clusters ?? new Dictionary<ClusterStationKey, ConfigNode>();

        internal static void ResetForTesting()
        {
            clusters = null;
            kerbals = null;
            vessels = null;
            vesselKerbals = null;
            recordedToLiveParts = null;
            captureContext = null;
            consumedByLoad = false;
        }
    }
}
