using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The live half of the ground-science spawn fix (pure half and the stock facts:
    /// <see cref="GroundScienceClusterCopy"/>). <see cref="NoteSpawn"/> runs inside every
    /// identity-regenerating Parsek spawn (<c>VesselSpawner.RegenerateVesselIdentity</c>): it
    /// unlinks the spawned parts, remembers each part's copy (recorded vessel guid, old pid ->
    /// new pid and new vessel guid), and queues the station (controller pid and recorded vessel
    /// guid) of every controller it touched. <see cref="Tick"/> (from
    /// <c>ParsekScenario.Update</c>) registers a queued cluster once the spawns have been quiet
    /// for <see cref="QuietSeconds"/> of real time and stock's DeployedScience scenario has
    /// finished its own load, so a station whose parts spawn in one wave registers whole; a
    /// part that spawns later is merged into the cluster Parsek registered, keeping the live
    /// parts' progress. A cluster stock already holds and Parsek did not register is left
    /// alone (the restored save's own; SCI-1 covers its re-earn). No ledger row moves:
    /// deployed-experiment science is an untagged row the merge never retires. A placed part's
    /// pid is baked into the craft (<see cref="GroundSciencePartLink"/>), so every link and
    /// queue entry names the recorded vessel too, and two stations of one craft never borrow
    /// each other's parts. The links and the queue live for the save the spawns made them in:
    /// a scene change, an F9 or pause-menu load and a stock revert keep them (a link resolves
    /// only to a copy that is in the world, so a load that lacks a spawn's parts resolves none
    /// of them), so a station whose parts spawn in different scenes, or whose queued restore a
    /// load cut short, still resolves through the spawns that made it; a cold load (game start,
    /// main menu, another save folder) and a restored-world load, whose own capture and carry
    /// bring its clusters, drop them (<see cref="OnScenarioLoad"/>).
    /// </summary>
    internal static class GroundScienceClusterRestore
    {
        private const string Tag = GroundScienceClusterCopy.Tag;
        internal const float QuietSeconds = 1.0f;
        internal const float GiveUpSeconds = 30.0f;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        // Old (recorded) part id -> every copy a Parsek spawn made of it while these links
        // live; more than one when a recording was spawned twice or two recorded vessels share
        // the craft-baked pid.
        private static readonly Dictionary<uint, List<GroundSciencePartLink>> partLinks =
            new Dictionary<uint, List<GroundSciencePartLink>>();
        private static readonly Dictionary<ClusterStationKey, ConfigNode> recordingCopies =
            new Dictionary<ClusterStationKey, ConfigNode>();
        // Queued stations; a part spawn names only its controller pid (unknown vessel), resolved
        // to the stations a controller spawn made at the pass (ExpandQueuedStations).
        private static readonly HashSet<ClusterStationKey> pendingStations = new HashSet<ClusterStationKey>();
        // Stations whose controller a Parsek spawn made while these links live.
        private static readonly HashSet<ClusterStationKey> spawnedStations = new HashSet<ClusterStationKey>();
        private static readonly Dictionary<uint, ClusterStationKey> registeredByParsek =
            new Dictionary<uint, ClusterStationKey>();
        // New controller part ids the Parsek spawns made while these links live (a live cluster
        // under one that Parsek did not register is stock's own fresh one, registered first).
        private static readonly HashSet<uint> controllersSpawnedByParsek = new HashSet<uint>();
        private static float lastSpawnRealtime = -1f;

        internal static int PendingCountForTesting => pendingStations.Count;

        /// <summary>
        /// Called by a spawn after its part pids were regenerated. Rewrites the spawn node's
        /// controller links and queues the stations it touched. Never throws.
        /// </summary>
        internal static void NoteSpawn(
            ConfigNode spawnNode, IDictionary<uint, uint> pidMap,
            string oldVesselGuid, string newVesselGuid, Recording source, float realtimeNow)
        {
            List<GroundSciencePartSpawn> parts;
            try
            {
                parts = GroundScienceClusterCopy.RemapControlUnitsInSpawnNode(spawnNode, pidMap);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ground-science link remap threw: " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (parts.Count == 0)
                return;
            Guid oldGuid = ClusterStationKey.ParseGuid(oldVesselGuid);
            Guid newGuid = ClusterStationKey.ParseGuid(newVesselGuid);
            int controllers = 0, cleared = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                GroundSciencePartSpawn p = parts[i];
                AddPartLink(p.OldPartPid, oldGuid, p.NewPartPid, newGuid);
                if (p.IsController)
                {
                    controllers++;
                    var station = new ClusterStationKey(p.OldPartPid, oldGuid);
                    if (p.NewPartPid != 0)
                        controllersSpawnedByParsek.Add(p.NewPartPid);
                    if (source?.GroundScienceClusterNode != null)
                        recordingCopies[station] = source.GroundScienceClusterNode;
                    if (p.OldPartPid != 0)
                    {
                        spawnedStations.Add(station);
                        pendingStations.Add(station);
                    }
                }
                else if (p.OldControlUnitId != 0)
                {
                    cleared++;
                    QueueStationsOfController(p.OldControlUnitId);
                }
            }
            lastSpawnRealtime = realtimeNow;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Ground-science links reset at spawn: rec={0} parts={1} controllers={2} unlinked={3} pending={4}",
                source?.RecordingId ?? "(none)", parts.Count, controllers, cleared, pendingStations.Count));
        }

        /// <summary>A part spawn names its controller by pid only: queues every station a
        /// controller spawn made with that pid, or the pid with an unknown vessel when none did
        /// yet (<see cref="ExpandQueuedStations"/> resolves it at the pass).</summary>
        private static void QueueStationsOfController(uint controllerPid)
        {
            bool known = false;
            foreach (ClusterStationKey s in spawnedStations)
                if (s.ControllerPid == controllerPid)
                {
                    known = true;
                    pendingStations.Add(s);
                }
            if (!known)
                pendingStations.Add(new ClusterStationKey(controllerPid, Guid.Empty));
        }

        private static void AddPartLink(uint oldPid, Guid oldGuid, uint newPid, Guid newGuid)
        {
            if (oldPid == 0 || newPid == 0)
                return;
            if (!partLinks.TryGetValue(oldPid, out List<GroundSciencePartLink> links))
            {
                links = new List<GroundSciencePartLink>();
                partLinks[oldPid] = links;
            }
            for (int i = 0; i < links.Count; i++)
                if (links[i].NewPid == newPid)
                    return;
            links.Add(new GroundSciencePartLink { OldVesselGuid = oldGuid, NewPid = newPid, NewVesselGuid = newGuid });
        }

        /// <summary>
        /// Pure: the stations a pass processes. A station a part spawn queued by controller pid
        /// alone (unknown vessel) becomes every station a controller spawn made with that pid,
        /// else stays as it is (its stored copy is then found by pid when only one exists).
        /// </summary>
        internal static List<ClusterStationKey> ExpandQueuedStations(
            IEnumerable<ClusterStationKey> pending, ICollection<ClusterStationKey> spawned)
        {
            var result = new List<ClusterStationKey>();
            var seen = new HashSet<ClusterStationKey>();
            if (pending == null)
                return result;
            foreach (ClusterStationKey key in pending)
            {
                bool expanded = false;
                if (key.VesselGuid == Guid.Empty && spawned != null)
                    foreach (ClusterStationKey s in spawned)
                        if (s.ControllerPid == key.ControllerPid)
                        {
                            expanded = true;
                            if (seen.Add(s))
                                result.Add(s);
                        }
                if (!expanded && seen.Add(key))
                    result.Add(key);
            }
            result.Sort(ClusterStationKey.Compare);
            return result;
        }

        /// <summary>Per-frame driver; cheap when nothing is queued.</summary>
        internal static void Tick(double nowUT, float realtimeNow)
        {
            if (pendingStations.Count == 0)
                return;
            if (realtimeNow - lastSpawnRealtime < QuietSeconds)
                return;
            bool active;
            try
            {
                active = IsDeployedScienceActiveCore();
            }
            catch (Exception)
            {
                active = false;
            }
            if (!active)
            {
                if (realtimeNow - lastSpawnRealtime > GiveUpSeconds)
                {
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Ground-science clusters not restored: stock DeployedScience is not active here; " +
                        "pending={0} left for stock to re-form on the next landed visit", pendingStations.Count));
                    pendingStations.Clear();
                }
                return;
            }
            List<ClusterStationKey> keys = ExpandQueuedStations(pendingStations, spawnedStations);
            pendingStations.Clear();
            int registered = 0, merged = 0, refused = 0, noCopy = 0, leftAlone = 0, replaced = 0, unchanged = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                try
                {
                    switch (ProcessController(keys[i], nowUT))
                    {
                        case ClusterRestoreOutcome.Registered: registered++; break;
                        case ClusterRestoreOutcome.Merged: merged++; break;
                        case ClusterRestoreOutcome.ControllerMissing: refused++; break;
                        case ClusterRestoreOutcome.NoStoredCopy: noCopy++; break;
                        case ClusterRestoreOutcome.LeftAlone: leftAlone++; break;
                        case ClusterRestoreOutcome.Replaced: replaced++; break;
                        case ClusterRestoreOutcome.Unchanged: unchanged++; break;
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Ground-science cluster restore threw for station={0}: {1}: {2}",
                        keys[i], ex.GetType().Name, ex.Message));
                }
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Ground-science cluster pass: controllers={0} registered={1} merged={2} controllerMissing={3} " +
                "noStoredCopy={4} leftAlone={5} replaced={6} unchanged={7}",
                keys.Count, registered, merged, refused, noCopy, leftAlone, replaced, unchanged));
        }

        internal enum ClusterRestoreOutcome
        {
            Unchanged,
            Registered,
            Merged,
            ControllerMissing,
            NoStoredCopy,
            LeftAlone,
            Replaced
        }

        /// <summary>What the restore does with the stored copy, given the controller's live cluster.</summary>
        internal enum LiveClusterAction
        {
            /// <summary>No live cluster: register the stored copy.</summary>
            Register,
            /// <summary>A cluster Parsek registered: add the stored parts it lacks, and give a
            /// part stock connected by itself its stored progress.</summary>
            Merge,
            /// <summary>A cluster stock registered for a controller a Parsek spawn made:
            /// stock's controller scan (<c>ModuleGroundExpControl.ScanAndAddControlUnit</c>, 2 s of
            /// game time after the landed controller starts in FLIGHT) adopted the unlinked parts
            /// into a fresh cluster with no progress before the restore ran; replaced by the
            /// stored copy so the station keeps its progress.</summary>
            Replace,
            /// <summary>A cluster of a controller no Parsek spawn made while the links live: the
            /// restored save's own, left alone.</summary>
            LeaveAlone
        }

        /// <summary>Pure: the action for a controller's live cluster.</summary>
        internal static LiveClusterAction DecideLiveClusterAction(
            bool liveClusterExists, bool registeredByParsek, bool controllerSpawnedThisLoad)
        {
            if (!liveClusterExists)
                return LiveClusterAction.Register;
            if (registeredByParsek)
                return LiveClusterAction.Merge;
            return controllerSpawnedThisLoad ? LiveClusterAction.Replace : LiveClusterAction.LeaveAlone;
        }

        internal delegate bool TryGetClusterNode(uint controllerPid, Guid vesselGuid, out ConfigNode node);

        /// <summary>
        /// Pure: the stored cluster a restored station gets, and where it comes from. The real
        /// progress wins (owner ruling 2026-12-11: no stretch is ever generated twice): "prewind"
        /// (the capture of the restored-world load in force), then "carried" (that world's carry,
        /// in a later scene), and only then "recording" (the commit-time copy, for a station the
        /// pre-rewind world never held). Null when none holds it. Every store is asked for the
        /// station (<paramref name="oldController"/> on the vessel recorded as
        /// <paramref name="oldVesselGuid"/>), so a station of another vessel with the same baked
        /// controller pid never lends its counters. The carry holds no spawn lineage: in a later
        /// scene a carried cluster's ids resolve through the spawn links, which a scene change
        /// keeps (<see cref="ResolvePart"/>), so a controller the rewind's own scene spawned
        /// still takes the cluster an experiment spawned later belongs to.
        /// </summary>
        internal static string ResolveStoredCluster(
            uint oldController, Guid oldVesselGuid, TryGetClusterNode capture, TryGetClusterNode carried,
            IDictionary<ClusterStationKey, ConfigNode> recordingCopyByStation, out ConfigNode stored)
        {
            stored = null;
            if (capture != null && capture(oldController, oldVesselGuid, out stored) && stored != null)
                return "prewind";
            stored = null;
            if (carried != null && carried(oldController, oldVesselGuid, out stored) && stored != null)
                return "carried";
            stored = null;
            if (ClusterStationKey.TryFind(recordingCopyByStation, new ClusterStationKey(oldController, oldVesselGuid),
                    out stored) && stored != null)
                return "recording";
            stored = null;
            return null;
        }

        /// <summary>
        /// The stored cluster a queued station gets (<see cref="ResolveStoredCluster"/>) and that
        /// copy made ready for the world now (<see cref="RemapStored"/>; null when the controller
        /// is not in the world). Returns the source, null when no stored copy holds the station.
        /// </summary>
        internal static string ResolveQueuedCluster(
            ClusterStationKey station, double nowUT, Func<uint, bool> worldHas, Func<uint, uint, double?> distance,
            out ConfigNode stored, out ConfigNode remapped)
        {
            remapped = null;
            string source = ResolveStoredCluster(station.ControllerPid, station.VesselGuid,
                PreRewindWorldCapture.TryGetCluster, RestoredWorldCarry.TryGetCluster, recordingCopies,
                out stored);
            if (source != null)
                remapped = RemapStored(stored, station, nowUT, worldHas, distance, out _, out _);
            return source;
        }

        private static ClusterRestoreOutcome ProcessController(ClusterStationKey station, double nowUT)
        {
            uint oldController = station.ControllerPid;
            string source = ResolveQueuedCluster(station, nowUT, WorldHasPartCore, MeasureDistanceCore,
                out ConfigNode stored, out ConfigNode remapped);
            if (source == null)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "DeployedScience cluster not restored: station={0} (old) has no stored copy; its parts " +
                    "are left unlinked so stock re-forms the cluster on the next landed visit",
                    station));
                return ClusterRestoreOutcome.NoStoredCopy;
            }

            int total = GroundScienceClusterCopy.ClusterPartIds(stored).Count;
            if (remapped == null)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "DeployedScience cluster not registered: station={0} (old) is not in the world source={1}",
                    station, source));
                return ClusterRestoreOutcome.ControllerMissing;
            }
            uint newController = uint.Parse(remapped.GetValue(GroundScienceClusterCopy.ControlModulePartIdKey), ic);

            ConfigNode toRegister = remapped;
            bool merge = false;
            bool replace = false;
            ConfigNode live = GroundScienceClusterCopy.ReadLiveClusterNodeCore(newController);
            switch (DecideLiveClusterAction(
                live != null, registeredByParsek.ContainsKey(newController),
                controllersSpawnedByParsek.Contains(newController)))
            {
                case LiveClusterAction.LeaveAlone:
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "DeployedScience cluster left alone: controller={0} already holds stock's own cluster",
                        newController));
                    return ClusterRestoreOutcome.LeftAlone;
                case LiveClusterAction.Merge:
                {
                    if (!GroundScienceClusterCopy.MergeStoredClusterParts(
                            live, remapped, out int added, out int progressRestored))
                    {
                        ParsekLog.Verbose(Tag, string.Format(ic,
                            "DeployedScience cluster already up to date: controller={0} parts={1} stored={2} (in the world)",
                            newController, GroundScienceClusterCopy.ClusterPartIds(live).Count,
                            GroundScienceClusterCopy.ClusterPartIds(remapped).Count));
                        return ClusterRestoreOutcome.Unchanged;
                    }
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "DeployedScience cluster merge: controller={0} added={1} progressRestored={2}",
                        newController, added, progressRestored));
                    toRegister = live;
                    merge = true;
                    break;
                }
                case LiveClusterAction.Replace:
                    replace = true;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "DeployedScience cluster of controller={0} (old {1}) was registered by stock with generated={2} " +
                        "before the restore ran; replaced with the stored copy (source={3})",
                        newController, oldController,
                        GroundScienceClusterCopy.SumScienceGenerated(live).ToString("R", ic), source));
                    break;
            }

            ReplaceClusterCore(newController, toRegister);
            registeredByParsek[newController] = station;
            List<uint> ids = GroundScienceClusterCopy.ClusterPartIds(toRegister);
            int linked = 0;
            for (int i = 0; i < ids.Count; i++)
                if (LinkPartCore(ids[i], newController))
                    linked++;
            ClusterStationKey.TryFind(recordingCopies, station, out ConfigNode atCommit);
            ParsekLog.Info(Tag, string.Format(ic,
                "DeployedScience cluster restored: controller={0} oldController={1} parts={2}/{3} linked={4} " +
                "source={5} mode={6} clock={7} (progress kept) generated={8} atCommit={9} station={10}",
                newController, oldController, ids.Count, total, linked, source,
                merge ? "merged" : replace ? "replaced" : "registered", nowUT.ToString("F1", ic),
                GroundScienceClusterCopy.SumScienceGenerated(toRegister).ToString("R", ic),
                atCommit != null ? GroundScienceClusterCopy.SumScienceGenerated(atCommit).ToString("R", ic) : "none",
                station));
            if (replace)
                return ClusterRestoreOutcome.Replaced;
            return merge ? ClusterRestoreOutcome.Merged : ClusterRestoreOutcome.Registered;
        }

        /// <summary>
        /// A stored cluster made ready for the world now
        /// (<see cref="GroundScienceClusterCopy.RemapScienceClusterNode"/>): the controller
        /// resolves as the station's (its recorded vessel), every other part through
        /// <see cref="ResolvePart"/> with the vessel its experiment names, ties between stations
        /// of one craft broken by the distance to that controller. Null when the controller is
        /// not in the world. <paramref name="worldHas"/> answers whether a part id is in the
        /// world, <paramref name="distance"/> how far apart two parts are (null when unknown).
        /// </summary>
        internal static ConfigNode RemapStored(
            ConfigNode stored, ClusterStationKey station, double nowUT, Func<uint, bool> worldHas,
            Func<uint, uint, double?> distance, out int kept, out int dropped)
        {
            kept = 0;
            dropped = 0;
            GroundPartResolution? controller = ResolvePart(station.ControllerPid, station.VesselGuid, worldHas);
            if (!controller.HasValue)
                return null;
            uint newController = controller.Value.Pid;
            return GroundScienceClusterCopy.RemapScienceClusterNode(
                stored,
                (oldPid, oldGuidText) => oldPid == station.ControllerPid
                    ? controller
                    : ResolvePart(oldPid, ClusterStationKey.ParseGuid(oldGuidText), worldHas, newController, distance),
                nowUT, out kept, out dropped);
        }

        /// <summary>
        /// Where a stored (recorded) part of the recorded vessel <paramref name="oldVesselGuid"/>
        /// (<see cref="Guid.Empty"/> when the stored cluster does not name it) is in the world
        /// now, with the guid of the vessel holding it, both from one copy. A part a Parsek spawn
        /// made of that vessel while the links live resolves only through those copies
        /// (<see cref="GroundScienceClusterCopy.PickPartLink"/>: the one copy in the world; never
        /// the old id, which then names another vessel). A part no spawn made of that vessel
        /// resolves to the id itself (the restored save's own part, its vessel left for stock to
        /// find), else to the copy a pre-rewind Parsek spawn made (a station part spawned before
        /// the rewind point stays in the restored world under that id). Null when none is in
        /// the world.
        /// </summary>
        internal static GroundPartResolution? ResolvePart(
            uint oldPid, Guid oldVesselGuid, Func<uint, bool> worldHas,
            uint nearController = 0, Func<uint, uint, double?> distance = null)
        {
            if (worldHas == null || oldPid == 0)
                return null;
            if (partLinks.TryGetValue(oldPid, out List<GroundSciencePartLink> spawned))
            {
                GroundSciencePartLink? pick = GroundScienceClusterCopy.PickPartLink(
                    spawned, oldVesselGuid, worldHas, nearController, distance, out bool inScope);
                if (inScope)
                    return ToResolution(pick);
            }
            if (worldHas(oldPid))
                return new GroundPartResolution { Pid = oldPid };
            if (PreRewindWorldCapture.TryGetLivePartsForRecorded(oldPid, out List<GroundSciencePartLink> earlier))
                return ToResolution(GroundScienceClusterCopy.PickPartLink(
                    earlier, oldVesselGuid, worldHas, nearController, distance, out _));
            return null;
        }

        private static GroundPartResolution? ToResolution(GroundSciencePartLink? link)
        {
            if (!link.HasValue)
                return null;
            return new GroundPartResolution
            {
                Pid = link.Value.NewPid,
                VesselGuid = link.Value.NewVesselGuid == Guid.Empty ? null : link.Value.NewVesselGuid.ToString(),
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsDeployedScienceActiveCore()
        {
            return Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance != null
                && Expansions.Serenity.DeployedScience.Runtime.DeployedScience.IsActive;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool WorldHasPartCore(uint pid)
        {
            if (pid == 0)
                return false;
            if (FlightGlobals.FindLoadedPart(pid, out Part part) && part != null)
                return true;
            return FlightGlobals.FindUnloadedPart(pid, out ProtoPartSnapshot pps) && pps != null;
        }

        /// <summary>Loads <paramref name="node"/> through stock the way
        /// <c>DeployedScience.OnLoad</c> does, replacing a cluster Parsek registered under the
        /// same controller (destroyed the way <c>OnGameStateLoad</c> drops one).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReplaceClusterCore(uint controllerPid, ConfigNode node)
        {
            var ds = Expansions.Serenity.DeployedScience.Runtime.DeployedScience.Instance;
            if (ds == null)
                return;
            if (ds.DeployedScienceClusters.TryGetValue(controllerPid, out var old) && old != null)
            {
                ds.DeployedScienceClusters.Remove(controllerPid);
                UnityEngine.Object.Destroy(old.gameObject);
            }
            var cluster = Expansions.Serenity.DeployedScience.Runtime.DeployedScienceCluster.SpawnandLoad(node);
            ds.DeployedScienceClusters.Add(cluster.ControlModulePartId, cluster);
        }

        /// <summary>
        /// Pure: the <c>DistanceToController</c> a linked part gets. Stock writes the distance
        /// from the controller part to the part when it links one
        /// (<c>ModuleGroundExpControl</c>, <c>Vector3.Distance</c> of the two transforms); an
        /// unmeasurable distance (positions not resolvable) falls back to 0, the controller's
        /// own value, never stock's unlinked <c>float.MaxValue</c>.
        /// </summary>
        internal static float LinkedDistance(double? measuredMeters)
        {
            if (!measuredMeters.HasValue)
                return 0f;
            double d = measuredMeters.Value;
            if (double.IsNaN(d) || double.IsInfinity(d) || d < 0 || d > float.MaxValue)
                return 0f;
            return (float)d;
        }

        /// <summary>
        /// Pure: whether linking a part gives its vessel stock's linked type. Stock types a
        /// landed part with no controller <c>DeployedScienceController</c> when its module starts
        /// (<c>ModuleGroundSciencePart.OnStart</c>), which gives it a map marker of its own, and
        /// types it back to <c>DeployedSciencePart</c> when its controller links it
        /// (<c>ModuleGroundExpControl.SetDeployedSciencePartVesselType</c>). Stock's scan skips a
        /// part that already names a controller, so a part this restore links needs the same
        /// step. The controller's own vessel keeps its type, and so does any other type.
        /// </summary>
        internal static bool ShouldRetypeLinkedPart(uint partPid, uint controllerPid, VesselType current)
        {
            return partPid != controllerPid && current == VesselType.DeployedScienceController;
        }

        /// <summary>Stock's own steps for a linked part's vessel, on a loaded or unloaded one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RetypeLinkedPartVesselCore(uint partPid, uint controllerPid, Vessel v)
        {
            if (v == null || !ShouldRetypeLinkedPart(partPid, controllerPid, v.vesselType))
                return;
            v.vesselType = VesselType.DeployedSciencePart;
            if (!v.loaded && v.protoVessel != null)
                v.protoVessel.vesselType = VesselType.DeployedSciencePart;
            if (v.orbitRenderer != null)
                v.orbitRenderer.RefreshMapObject();
            if (KSP.UI.Screens.KSCVesselMarkers.fetch != null)
                KSP.UI.Screens.KSCVesselMarkers.fetch.RefreshMarkers();
            GameEvents.onVesselRename.Fire(
                new GameEvents.HostedFromToAction<Vessel, string>(v, v.vesselName, v.vesselName));
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Linked part's vessel typed as a station part: part={0} controller={1} vessel='{2}' pid={3} loaded={4}",
                partPid, controllerPid, v.vesselName, v.persistentId, v.loaded));
        }

        /// <summary>Points a part's ground-science module at <paramref name="controllerPid"/>
        /// with the distance stock writes for a linked part: the live module when the part is
        /// loaded, its stored module values otherwise.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LinkPartCore(uint partPid, uint controllerPid)
        {
            bool linked = false;
            float distance = LinkedDistance(MeasureDistanceCore(partPid, controllerPid));
            if (FlightGlobals.FindLoadedPart(partPid, out Part part) && part != null)
            {
                ModuleGroundSciencePart module = part.FindModuleImplementing<ModuleGroundSciencePart>();
                if (module != null)
                {
                    module.ControlUnitId = controllerPid;
                    module.DistanceToController = distance;
                    linked = true;
                    RetypeLinkedPartVesselCore(partPid, controllerPid, part.vessel);
                }
            }
            if (FlightGlobals.FindUnloadedPart(partPid, out ProtoPartSnapshot pps) && pps?.modules != null)
            {
                string text = controllerPid.ToString(ic);
                string distanceText = distance.ToString("R", ic);
                for (int i = 0; i < pps.modules.Count; i++)
                {
                    ConfigNode values = pps.modules[i]?.moduleValues;
                    if (values == null || !values.HasValue(GroundScienceClusterCopy.ControlUnitIdKey))
                        continue;
                    values.SetValue(GroundScienceClusterCopy.ControlUnitIdKey, text, true);
                    values.SetValue(GroundScienceClusterCopy.DistanceToControllerKey, distanceText, true);
                    linked = true;
                    RetypeLinkedPartVesselCore(partPid, controllerPid, pps.pVesselRef?.vesselRef);
                }
            }
            return linked;
        }

        /// <summary>Live: metres between two parts' world positions (a loaded part's transform,
        /// else its vessel's position), null when either cannot be resolved. The controller
        /// names itself at distance 0.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double? MeasureDistanceCore(uint partPid, uint controllerPid)
        {
            if (partPid == controllerPid)
                return 0.0;
            Vector3d? a = PartWorldPositionCore(partPid);
            Vector3d? b = PartWorldPositionCore(controllerPid);
            if (!a.HasValue || !b.HasValue)
                return null;
            return Vector3d.Distance(a.Value, b.Value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3d? PartWorldPositionCore(uint pid)
        {
            if (FlightGlobals.FindLoadedPart(pid, out Part part) && part != null && part.transform != null)
                return (Vector3d)part.transform.position;
            if (FlightGlobals.FindUnloadedPart(pid, out ProtoPartSnapshot pps) && pps?.pVesselRef?.vesselRef != null)
                return pps.pVesselRef.vesselRef.GetWorldPos3D();
            return null;
        }

        /// <summary>
        /// Pure: whether a load keeps the spawn links and the queue. A scene change, an F9 or
        /// pause-menu load and a stock revert stay in the save the spawns were made in, and a
        /// link resolves only to a copy that is in the world, so they keep them; a cold load
        /// (game start, main menu, another save folder) and a restored-world load (plain
        /// rewind, Re-Fly start, Discard Re-fly: its capture and carry bring its clusters)
        /// replace the world, so they start over.
        /// </summary>
        internal static bool KeepsSpawnLinksAcrossLoad(bool coldLoad, bool restoredWorldLoad)
        {
            return !coldLoad && !restoredWorldLoad;
        }

        /// <summary>Called by every <c>ParsekScenario.OnLoad</c>: keeps or drops the spawn links
        /// and the queue (<see cref="KeepsSpawnLinksAcrossLoad"/>), logged when any were held.</summary>
        internal static void OnScenarioLoad(bool coldLoad, bool restoredWorldLoad)
        {
            bool keep = KeepsSpawnLinksAcrossLoad(coldLoad, restoredWorldLoad);
            if (partLinks.Count > 0 || pendingStations.Count > 0 || registeredByParsek.Count > 0)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Ground-science spawn links {0}: partLinks={1} pending={2} registered={3} " +
                    "coldLoad={4} restoredWorldLoad={5}",
                    keep ? "kept across the load (same save)" : "dropped at the load",
                    partLinks.Count, pendingStations.Count, registeredByParsek.Count,
                    coldLoad, restoredWorldLoad));
            }
            if (!keep)
                ResetForLoad();
        }

        /// <summary>Drops every spawn link and queued cluster.</summary>
        internal static void ResetForLoad()
        {
            partLinks.Clear();
            recordingCopies.Clear();
            pendingStations.Clear();
            spawnedStations.Clear();
            registeredByParsek.Clear();
            controllersSpawnedByParsek.Clear();
            lastSpawnRealtime = -1f;
        }

        internal static void ResetForTesting() => ResetForLoad();
    }
}
