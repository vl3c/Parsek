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
    /// unlinks the spawned parts, remembers their old -> new part pids and vessel guid, and
    /// queues the cluster of every controller it touched. <see cref="Tick"/> (from
    /// <c>ParsekScenario.Update</c>) registers a queued cluster once the spawns have been quiet
    /// for <see cref="QuietSeconds"/> of real time and stock's DeployedScience scenario has
    /// finished its own load, so a station whose parts spawn in one wave registers whole; a
    /// part that spawns later is merged into the cluster Parsek registered, keeping the live
    /// parts' progress. A cluster stock already holds and Parsek did not register is left
    /// alone (the restored save's own; SCI-1 covers its re-earn). No ledger row moves:
    /// deployed-experiment science is an untagged row the merge never retires.
    /// </summary>
    internal static class GroundScienceClusterRestore
    {
        private const string Tag = GroundScienceClusterCopy.Tag;
        internal const float QuietSeconds = 1.0f;
        internal const float GiveUpSeconds = 30.0f;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static readonly Dictionary<uint, uint> partPidMap = new Dictionary<uint, uint>();
        private static readonly Dictionary<Guid, Guid> vesselGuidMap = new Dictionary<Guid, Guid>();
        private static readonly Dictionary<uint, ConfigNode> recordingCopies = new Dictionary<uint, ConfigNode>();
        private static readonly HashSet<uint> pendingControllers = new HashSet<uint>();
        // Old controller part id -> the recorded guid of the vessel that spawned it, so a stored
        // cluster is looked up by station (pid + vessel), never by the craft-baked pid alone.
        private static readonly Dictionary<uint, Guid> controllerVesselGuids = new Dictionary<uint, Guid>();
        private static readonly Dictionary<uint, uint> registeredByParsek = new Dictionary<uint, uint>();
        // New controller part ids the Parsek spawns of this load made (a live cluster under one
        // that Parsek did not register is stock's own fresh one, registered first).
        private static readonly HashSet<uint> controllersSpawnedThisLoad = new HashSet<uint>();
        private static float lastSpawnRealtime = -1f;

        internal static int PendingCountForTesting => pendingControllers.Count;

        /// <summary>
        /// Called by a spawn after its part pids were regenerated. Rewrites the spawn node's
        /// controller links and queues the clusters it touched. Never throws.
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
            if (Guid.TryParse(oldVesselGuid ?? "", out Guid oldGuid) && Guid.TryParse(newVesselGuid ?? "", out Guid newGuid)
                && oldGuid != Guid.Empty)
                vesselGuidMap[oldGuid] = newGuid;
            int controllers = 0, cleared = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                GroundSciencePartSpawn p = parts[i];
                partPidMap[p.OldPartPid] = p.NewPartPid;
                uint key = p.IsController ? p.OldPartPid : p.OldControlUnitId;
                if (p.IsController)
                {
                    controllers++;
                    if (p.NewPartPid != 0)
                        controllersSpawnedThisLoad.Add(p.NewPartPid);
                    if (source?.GroundScienceClusterNode != null)
                        recordingCopies[p.OldPartPid] = source.GroundScienceClusterNode;
                    controllerVesselGuids[p.OldPartPid] = ClusterStationKey.ParseGuid(oldVesselGuid);
                }
                else if (p.OldControlUnitId != 0)
                {
                    cleared++;
                }
                if (key != 0)
                    pendingControllers.Add(key);
            }
            lastSpawnRealtime = realtimeNow;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Ground-science links reset at spawn: rec={0} parts={1} controllers={2} unlinked={3} pending={4}",
                source?.RecordingId ?? "(none)", parts.Count, controllers, cleared, pendingControllers.Count));
        }

        /// <summary>Per-frame driver; cheap when nothing is queued.</summary>
        internal static void Tick(double nowUT, float realtimeNow)
        {
            if (pendingControllers.Count == 0)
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
                        "pending={0} left for stock to re-form on the next landed visit", pendingControllers.Count));
                    pendingControllers.Clear();
                }
                return;
            }
            var keys = new List<uint>(pendingControllers);
            pendingControllers.Clear();
            int registered = 0, merged = 0, refused = 0, noCopy = 0, leftAlone = 0, replaced = 0;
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
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Ground-science cluster restore threw for controller={0}: {1}: {2}",
                        keys[i], ex.GetType().Name, ex.Message));
                }
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Ground-science cluster pass: controllers={0} registered={1} merged={2} controllerMissing={3} " +
                "noStoredCopy={4} leftAlone={5} replaced={6}",
                keys.Count, registered, merged, refused, noCopy, leftAlone, replaced));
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
            /// <summary>A cluster Parsek registered: add the stored parts it lacks.</summary>
            Merge,
            /// <summary>A cluster stock registered for a controller this load's Parsek spawn made:
            /// stock's controller scan (<c>ModuleGroundExpControl.ScanAndAddControlUnit</c>, 2 s of
            /// game time after the landed controller starts in FLIGHT) adopted the unlinked parts
            /// into a fresh cluster with no progress before the restore ran; replaced by the
            /// stored copy so the station keeps its progress.</summary>
            Replace,
            /// <summary>A cluster of a controller no Parsek spawn of this load made: the restored
            /// save's own, left alone.</summary>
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
        /// pre-rewind world never held). Null when none holds it. The capture and the carry are
        /// asked for the station (<paramref name="oldController"/> on the vessel recorded as
        /// <paramref name="oldVesselGuid"/>), so a station of another vessel with the same baked
        /// controller pid never lends its counters. The carry holds no spawn lineage, so in a
        /// later scene a carried cluster's ids resolve through this load's spawns only
        /// (<see cref="ResolvePartPid"/>): a part an earlier scene spawned is dropped, and a
        /// controller an earlier scene spawned gives ControllerMissing; never a wrong restore.
        /// </summary>
        internal static string ResolveStoredCluster(
            uint oldController, Guid oldVesselGuid, TryGetClusterNode capture, TryGetClusterNode carried,
            IDictionary<uint, ConfigNode> recordingCopyByController, out ConfigNode stored)
        {
            stored = null;
            if (capture != null && capture(oldController, oldVesselGuid, out stored) && stored != null)
                return "prewind";
            stored = null;
            if (carried != null && carried(oldController, oldVesselGuid, out stored) && stored != null)
                return "carried";
            stored = null;
            if (recordingCopyByController != null
                && recordingCopyByController.TryGetValue(oldController, out stored) && stored != null)
                return "recording";
            stored = null;
            return null;
        }

        private static ClusterRestoreOutcome ProcessController(uint oldController, double nowUT)
        {
            controllerVesselGuids.TryGetValue(oldController, out Guid oldVesselGuid);
            string source = ResolveStoredCluster(oldController, oldVesselGuid,
                PreRewindWorldCapture.TryGetCluster, RestoredWorldCarry.TryGetCluster, recordingCopies,
                out ConfigNode stored);
            if (source == null)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "DeployedScience cluster not restored: controller={0} (old) has no stored copy; its parts " +
                    "are left unlinked so stock re-forms the cluster on the next landed visit",
                    oldController));
                return ClusterRestoreOutcome.NoStoredCopy;
            }

            int total = GroundScienceClusterCopy.ClusterPartIds(stored).Count;
            ConfigNode remapped = RemapStored(stored, nowUT, WorldHasPartCore, out int kept, out int dropped);
            if (remapped == null)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "DeployedScience cluster not registered: controller={0} (old) is not in the world source={1}",
                    oldController, source));
                return ClusterRestoreOutcome.ControllerMissing;
            }
            uint newController = uint.Parse(remapped.GetValue(GroundScienceClusterCopy.ControlModulePartIdKey), ic);

            ConfigNode toRegister = remapped;
            bool merge = false;
            bool replace = false;
            ConfigNode live = GroundScienceClusterCopy.ReadLiveClusterNodeCore(newController);
            switch (DecideLiveClusterAction(
                live != null, registeredByParsek.ContainsKey(newController),
                controllersSpawnedThisLoad.Contains(newController)))
            {
                case LiveClusterAction.LeaveAlone:
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "DeployedScience cluster left alone: controller={0} already holds stock's own cluster",
                        newController));
                    return ClusterRestoreOutcome.LeftAlone;
                case LiveClusterAction.Merge:
                {
                    int added = GroundScienceClusterCopy.MergeMissingClusterParts(live, remapped);
                    if (added == 0)
                        return ClusterRestoreOutcome.Unchanged;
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
            registeredByParsek[newController] = oldController;
            List<uint> ids = GroundScienceClusterCopy.ClusterPartIds(toRegister);
            int linked = 0;
            for (int i = 0; i < ids.Count; i++)
                if (LinkPartCore(ids[i], newController))
                    linked++;
            ConfigNode atCommit = null;
            recordingCopies.TryGetValue(oldController, out atCommit);
            ParsekLog.Info(Tag, string.Format(ic,
                "DeployedScience cluster restored: controller={0} oldController={1} parts={2}/{3} linked={4} " +
                "source={5} mode={6} clock={7} (progress kept) generated={8} atCommit={9}",
                newController, oldController, ids.Count, total, linked, source,
                merge ? "merged" : replace ? "replaced" : "registered", nowUT.ToString("F1", ic),
                GroundScienceClusterCopy.SumScienceGenerated(toRegister).ToString("R", ic),
                atCommit != null ? GroundScienceClusterCopy.SumScienceGenerated(atCommit).ToString("R", ic) : "none"));
            if (replace)
                return ClusterRestoreOutcome.Replaced;
            return merge ? ClusterRestoreOutcome.Merged : ClusterRestoreOutcome.Registered;
        }

        /// <summary>
        /// A stored cluster made ready for the world now: every id resolved through
        /// <see cref="ResolvePartPid"/> and <see cref="ResolveVesselGuid"/>
        /// (<see cref="GroundScienceClusterCopy.RemapScienceClusterNode"/>).
        /// <paramref name="worldHas"/> answers whether a part id is in the world.
        /// </summary>
        internal static ConfigNode RemapStored(
            ConfigNode stored, double nowUT, Func<uint, bool> worldHas, out int kept, out int dropped)
        {
            return GroundScienceClusterCopy.RemapScienceClusterNode(
                stored, oldPid => ResolvePartPid(oldPid, worldHas), ResolveVesselGuid, nowUT, out kept, out dropped);
        }

        /// <summary>
        /// The id a stored (recorded) part id has in the world now: the id this load's spawn
        /// gave it, else the id itself; and for a part this load did not spawn, the live id a
        /// pre-rewind Parsek spawn gave it (a station part spawned before the rewind point stays
        /// in the restored world under that id). Null when none is in the world.
        /// </summary>
        internal static uint? ResolvePartPid(uint oldPid, Func<uint, bool> worldHas)
        {
            if (worldHas == null)
                return null;
            bool spawnedNow = partPidMap.TryGetValue(oldPid, out uint mapped);
            uint candidate = spawnedNow ? mapped : oldPid;
            if (worldHas(candidate))
                return candidate;
            if (!spawnedNow && PreRewindWorldCapture.TryGetLivePartForRecorded(oldPid, out uint livePid)
                && livePid != 0 && worldHas(livePid))
                return livePid;
            return null;
        }

        private static string ResolveVesselGuid(string oldGuidText)
        {
            if (!Guid.TryParse(oldGuidText ?? "", out Guid oldGuid))
                return null;
            if (vesselGuidMap.TryGetValue(oldGuid, out Guid newGuid))
                return newGuid.ToString();
            if (PreRewindWorldCapture.TryGetLiveGuidForRecorded(oldGuid, out Guid liveGuid) && liveGuid != Guid.Empty)
                return liveGuid.ToString();
            return null;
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

        /// <summary>Every load starts over: the maps name the last scene's spawns.</summary>
        internal static void ResetForLoad()
        {
            partPidMap.Clear();
            vesselGuidMap.Clear();
            recordingCopies.Clear();
            pendingControllers.Clear();
            controllerVesselGuids.Clear();
            registeredByParsek.Clear();
            controllersSpawnedThisLoad.Clear();
            lastSpawnRealtime = -1f;
        }

        internal static void ResetForTesting() => ResetForLoad();
    }
}
