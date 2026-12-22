using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The carried shroud on the piece that falls away (todo GHOST-DEBRIS-LACKS-CARRIED-FAIRING).
    /// Stock ModuleJettison.SetupJettisonState (flight, KSP 1.12.5) re-parents an intact
    /// isFairing + decoupleEnabled shroud under the part on its bottom node with the Transform.parent
    /// setter, which keeps the world pose, so from the part's start the shroud is a child of that
    /// part at the pose it had on the owner. When the two parts end up on different vessels the
    /// shroud is on the carrier's vessel: Jettison() of an isFairing shroud only sets the flag and
    /// never touches the transform. The carrier's own snapshot cannot show it (the shroud is part
    /// of the owner's model), so a parent-anchored ghost reads its parent recording's snapshot:
    /// every part there that is not on this ghost and whose carried shroud's bottom-node part is on
    /// this ghost lends that shroud, drawn under the carrier's ghost part at the owner's pose
    /// relative to the carrier. Derived from data every 1.0 recording already has; nothing new is
    /// recorded.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        internal const string InheritedShroudCarried = "carried";

        /// <summary>The prefab ModuleJettison fields the lend decision reads, in module order.</summary>
        internal struct JettisonModuleFacts
        {
            public bool isFairing;
            public bool decoupleEnabled;
            public bool ignoreNodes;
            public string bottomNodeName;
        }

        /// <summary>One parent part whose carried shroud this ghost draws.</summary>
        internal struct InheritedShroudLend
        {
            public int ownerIndex;
            public uint ownerPid;
            public string partName;
            public uint carrierPid;
            public int carrierParentIndex;
            public Vector3 localPos;
            public Quaternion localRot;
        }

        /// <summary>
        /// Pure: the pid of the part on this ghost that carries <paramref name="ownerNode"/>'s
        /// ModuleJettison shroud, or 0 with the reason it does not. The owner and its bottom-node
        /// part are read from the PARENT snapshot (<paramref name="parentParts"/>); the shroud is
        /// lent only when the owner is not on this ghost and the carrier is. Stock's start rule is
        /// the same one the owner's own ghost applies (ResolveJettisonSpawnHideReason,
        /// ResolveStockShroudCarrierIndex), so a shroud the owner started without is never lent.
        /// </summary>
        internal static uint ResolveInheritedShroudCarrierPid(
            ConfigNode ownerNode, ConfigNode[] parentParts, HashSet<uint> ghostPids,
            bool isFairing, bool decoupleEnabled, bool ignoreNodes, string bottomNodeName,
            ConfigNode snapJettison, out string reason)
        {
            uint ownerPid = ReadSnapshotPartPid(ownerNode);
            if (ownerPid == 0) { reason = "owner-unresolved"; return 0; }
            if (ghostPids == null || ghostPids.Count == 0) { reason = "no-ghost-parts"; return 0; }
            if (ghostPids.Contains(ownerPid)) { reason = "owner-on-ghost"; return 0; }
            if (IsJettisonedInSnapshot(ownerNode)) { reason = "owner-jettisoned"; return 0; }
            JettisonSpawnHideReason hide = ResolveJettisonSpawnHideReason(
                ignoreNodes, bottomNodeName, ownerNode, snapJettison);
            int carrierIndex = ResolveStockShroudCarrierIndex(
                isFairing, decoupleEnabled, hide, bottomNodeName, ownerNode);
            if (carrierIndex < 0)
            {
                reason = hide != JettisonSpawnHideReason.None ? "hidden-at-start-" + hide : "not-carried";
                return 0;
            }
            uint carrierPid = ResolveSnapshotPartPidAtIndex(parentParts, carrierIndex);
            if (carrierPid == 0 || carrierPid == ownerPid) { reason = "carrier-unresolved"; return 0; }
            if (!ghostPids.Contains(carrierPid)) { reason = "carrier-not-on-ghost"; return 0; }
            reason = InheritedShroudCarried;
            return carrierPid;
        }

        /// <summary>
        /// Pure: the owner part's pose in the carrier part's frame, from the two parts' vessel-
        /// relative snapshot poses: inverse(carrierRot) * (ownerPos - carrierPos) and
        /// inverse(carrierRot) * ownerRot. A ghost part root sits at its snapshot pose, so the
        /// owner's model built at this local pose under the carrier's ghost part puts the shroud
        /// where stock's re-parent left it.
        /// </summary>
        internal static void ComputePoseInCarrierFrame(
            Vector3 ownerPos, Quaternion ownerRot, Vector3 carrierPos, Quaternion carrierRot,
            out Vector3 localPos, out Quaternion localRot)
        {
            // Managed math only (Quaternion.Inverse is a Unity internalcall the test host cannot run).
            Quaternion c = NormalizeManaged(carrierRot);
            var inverse = new Quaternion(-c.x, -c.y, -c.z, c.w);
            float vx = ownerPos.x - carrierPos.x, vy = ownerPos.y - carrierPos.y, vz = ownerPos.z - carrierPos.z;
            float tx = 2f * (inverse.y * vz - inverse.z * vy);
            float ty = 2f * (inverse.z * vx - inverse.x * vz);
            float tz = 2f * (inverse.x * vy - inverse.y * vx);
            localPos = new Vector3(
                vx + inverse.w * tx + (inverse.y * tz - inverse.z * ty),
                vy + inverse.w * ty + (inverse.z * tx - inverse.x * tz),
                vz + inverse.w * tz + (inverse.x * ty - inverse.y * tx));
            Quaternion o = ownerRot;
            localRot = NormalizeManaged(new Quaternion(
                inverse.w * o.x + inverse.x * o.w + inverse.y * o.z - inverse.z * o.y,
                inverse.w * o.y - inverse.x * o.z + inverse.y * o.w + inverse.z * o.x,
                inverse.w * o.z + inverse.x * o.y - inverse.y * o.x + inverse.z * o.w,
                inverse.w * o.w - inverse.x * o.x - inverse.y * o.y - inverse.z * o.z));
        }

        private static Quaternion NormalizeManaged(Quaternion q)
        {
            float mag = (float)System.Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (mag < 1e-6f) return Quaternion.identity;
            return new Quaternion(q.x / mag, q.y / mag, q.z / mag, q.w / mag);
        }

        /// <summary>
        /// Pure: reads both parts' snapshot poses and returns the owner's pose in the carrier's
        /// frame. False when either pose is missing (no evidence: the shroud is not lent).
        /// </summary>
        internal static bool TryResolveInheritedOwnerPose(
            ConfigNode ownerNode, ConfigNode carrierNode, out Vector3 localPos, out Quaternion localRot)
        {
            localPos = Vector3.zero;
            localRot = Quaternion.identity;
            Vector3 ownerPos, carrierPos;
            Quaternion ownerRot, carrierRot;
            if (!TryParseVector3(GetPartPositionRaw(ownerNode), out ownerPos)
                || !TryParseVector3(GetPartPositionRaw(carrierNode), out carrierPos)
                || !TryParseQuaternion(GetPartRotationRaw(ownerNode), out ownerRot)
                || !TryParseQuaternion(GetPartRotationRaw(carrierNode), out carrierRot))
                return false;
            ComputePoseInCarrierFrame(ownerPos, ownerRot, carrierPos, carrierRot, out localPos, out localRot);
            return true;
        }

        /// <summary>Pure: the snapshot PART's persistentId, 0 when absent or unreadable.</summary>
        internal static uint ReadSnapshotPartPid(ConfigNode partNode)
        {
            if (partNode == null) return 0;
            uint pid;
            string raw = partNode.GetValue("persistentId");
            return raw != null && uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid)
                ? pid : 0;
        }

        /// <summary>Pure: the pids of a snapshot's PART nodes (0 skipped).</summary>
        internal static HashSet<uint> CollectSnapshotPartPids(ConfigNode[] partNodes)
        {
            var pids = new HashSet<uint>();
            if (partNodes == null) return pids;
            for (int i = 0; i < partNodes.Length; i++)
            {
                uint pid = ReadSnapshotPartPid(partNodes[i]);
                if (pid != 0) pids.Add(pid);
            }
            return pids;
        }

        /// <summary>Pure: the index of the PART with <paramref name="pid"/>, or -1.</summary>
        internal static int FindSnapshotPartIndexByPid(ConfigNode[] partNodes, uint pid)
        {
            if (partNodes == null || pid == 0) return -1;
            for (int i = 0; i < partNodes.Length; i++)
                if (ReadSnapshotPartPid(partNodes[i]) == pid) return i;
            return -1;
        }

        /// <summary>
        /// Pure: the carrier of the ONE module whose shroud the owner's build carries. The build
        /// (ResolveJettisonTransforms) takes the first module stock carries at all and drops any
        /// later module with another carrier, so the lend reads that same module: when its
        /// carrier is not on this ghost the part lends nothing, and a later module whose carrier
        /// is on the ghost is refused as "carrier-module-mismatch" (its shroud is not the one the
        /// donor build would hand over).
        /// </summary>
        internal static uint ResolveBuildCarriedModuleCarrierPid(
            ConfigNode ownerNode, ConfigNode[] parentParts, HashSet<uint> ghostPids,
            List<JettisonModuleFacts> facts, out string reason)
        {
            reason = "no-jettison-module";
            if (facts == null) return 0;
            List<ConfigNode> snapshotJettisons = SnapshotModulesNamed(ownerNode, "ModuleJettison");
            for (int m = 0; m < facts.Count; m++)
            {
                uint carrierPid = ResolveModuleCarrier(ownerNode, parentParts, ghostPids, facts, snapshotJettisons, m, out reason);
                if (carrierPid != 0) return carrierPid;
                // Only a module stock does not carry (or starts hidden) lets the next one decide.
                if (reason == "not-carried" || reason.StartsWith("hidden-at-start-", System.StringComparison.Ordinal))
                    continue;
                if (reason == "carrier-not-on-ghost" || reason == "carrier-unresolved")
                {
                    for (int later = m + 1; later < facts.Count; later++)
                    {
                        if (ResolveModuleCarrier(ownerNode, parentParts, ghostPids, facts, snapshotJettisons, later, out string _) != 0)
                        {
                            reason = "carrier-module-mismatch";
                            break;
                        }
                    }
                }
                return 0;
            }
            return 0;
        }

        private static uint ResolveModuleCarrier(ConfigNode ownerNode, ConfigNode[] parentParts,
            HashSet<uint> ghostPids, List<JettisonModuleFacts> facts, List<ConfigNode> snapshotJettisons,
            int m, out string reason)
        {
            ConfigNode snapJettison = m < snapshotJettisons.Count ? snapshotJettisons[m] : null;
            return ResolveInheritedShroudCarrierPid(ownerNode, parentParts, ghostPids,
                facts[m].isFairing, facts[m].decoupleEnabled, facts[m].ignoreNodes,
                facts[m].bottomNodeName, snapJettison, out reason);
        }

        /// <summary>
        /// Pure apart from the log: which parent parts lend a carried shroud to this ghost, with
        /// the owner's pose in the carrier's frame. <paramref name="jettisonFactsByPartName"/>
        /// returns the part's ModuleJettison facts in module order (null or empty for a part
        /// with none or no prefab); snapshot MODULE nodes are matched by ordinal, as the owner's
        /// own build does. One Verbose line per refused candidate whose reason is worth reading
        /// (a shroud that is simply not carried, or carried to a part on another vessel, is not
        /// logged), one summary line per scan.
        /// </summary>
        internal static List<InheritedShroudLend> PlanInheritedShroudLends(
            string recordingId, string vesselName, string parentId,
            ConfigNode[] ghostParts, ConfigNode[] parentParts,
            System.Func<string, List<JettisonModuleFacts>> jettisonFactsByPartName)
        {
            var lends = new List<InheritedShroudLend>();
            HashSet<uint> ghostPids = CollectSnapshotPartPids(ghostParts);
            int candidates = 0, refused = 0;
            int parentCount = parentParts != null ? parentParts.Length : 0;
            for (int i = 0; i < parentCount; i++)
            {
                ConfigNode ownerNode = parentParts[i];
                uint ownerPid = ReadSnapshotPartPid(ownerNode);
                // Cheap filter before any prefab read: the owner is off this ghost.
                if (ownerPid == 0 || ghostPids.Contains(ownerPid)) continue;
                string partName = TryExtractPartName(ownerNode.GetValue("name") ?? ownerNode.GetValue("part"));
                if (string.IsNullOrEmpty(partName) || jettisonFactsByPartName == null) continue;
                List<JettisonModuleFacts> facts = jettisonFactsByPartName(partName);
                if (facts == null || facts.Count == 0) continue;
                candidates++;

                uint carrierPid = ResolveBuildCarriedModuleCarrierPid(
                    ownerNode, parentParts, ghostPids, facts, out string reason);
                int carrierIndex = carrierPid != 0 ? FindSnapshotPartIndexByPid(parentParts, carrierPid) : -1;
                Vector3 localPos = Vector3.zero;
                Quaternion localRot = Quaternion.identity;
                if (carrierPid != 0
                    && (carrierIndex < 0
                        || !TryResolveInheritedOwnerPose(ownerNode, parentParts[carrierIndex], out localPos, out localRot)))
                {
                    carrierPid = 0;
                    reason = "no-snapshot-pose";
                }
                if (carrierPid == 0)
                {
                    refused++;
                    if (reason != "not-carried" && reason != "carrier-not-on-ghost")
                        ParsekLog.VerboseRateLimited("GhostVisual", $"inherited-shroud-skip-{recordingId}-{ownerPid}",
                            $"  Inherited shroud: part '{partName}' pid={ownerPid} of parent {parentId} lends " +
                            $"nothing to rec={recordingId} (reason={reason})", 60.0);
                    continue;
                }
                lends.Add(new InheritedShroudLend
                {
                    ownerIndex = i,
                    ownerPid = ownerPid,
                    partName = partName,
                    carrierPid = carrierPid,
                    carrierParentIndex = carrierIndex,
                    localPos = localPos,
                    localRot = localRot,
                });
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"inherited-shroud-scan-{recordingId}",
                $"Inherited shroud scan '{vesselName}' rec={recordingId}: parent {parentId} " +
                $"parts={parentCount} ghostParts={ghostPids.Count} jettisonCandidates={candidates} " +
                $"refused={refused} lends={lends.Count}", 60.0);
            return lends;
        }

        /// <summary>
        /// Draws every shroud this parent-anchored ghost's parts carried away from the parent
        /// (see the class comment). Runs once per build after every part exists; a ghost with no
        /// parent anchor, or whose parent is not committed, is left as built.
        /// </summary>
        private static void BuildInheritedCarriedShrouds(PendingGhostVisualBuild build, IPlaybackTrajectory rec)
        {
            string parentId = rec != null ? rec.ParentAnchorRecordingId : null;
            if (build == null || build.visualsRoot == null || string.IsNullOrEmpty(parentId))
                return;
            ConfigNode parentSnapshot = GhostMapPresence.TryGetCommittedRecordingGhostSnapshot(parentId);
            ConfigNode[] parentParts = parentSnapshot != null ? parentSnapshot.GetNodes("PART") : null;
            if (parentParts == null || parentParts.Length == 0)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"inherited-shroud-noparent-{rec.RecordingId}",
                    $"Inherited shroud scan '{rec.VesselName}' rec={rec.RecordingId}: parent {parentId} " +
                    "has no committed snapshot; none lent", 60.0);
                return;
            }

            List<InheritedShroudLend> lends = PlanInheritedShroudLends(
                rec.RecordingId, rec.VesselName, parentId, build.partNodes, parentParts,
                ReadPrefabJettisonFacts);
            for (int i = 0; i < lends.Count; i++)
            {
                InheritedShroudLend lend = lends[i];
                Transform carrierPart = build.visualsRoot.Find($"ghost_part_{lend.carrierPid}");
                AvailablePart ap = ResolveAvailablePart(lend.partName);
                Part prefab = ap != null ? ap.partPrefab : null;
                if (carrierPart == null || prefab == null)
                {
                    ParsekLog.VerboseRateLimited("GhostVisual",
                        $"inherited-shroud-nocarrier-{rec.RecordingId}-{lend.ownerPid}",
                        $"  Inherited shroud: part '{lend.partName}' pid={lend.ownerPid} carrier " +
                        $"pid={lend.carrierPid} on rec={rec.RecordingId}: " +
                        (carrierPart == null ? "carrier has no ghost part" : "owner has no prefab") +
                        "; not drawn", 60.0);
                    continue;
                }
                AttachLentShroud(rec, parentParts[lend.ownerIndex], prefab, lend, carrierPart, build.dressing);
            }
        }

        private static List<JettisonModuleFacts> ReadPrefabJettisonFacts(string partName)
        {
            AvailablePart ap = ResolveAvailablePart(partName);
            Part prefab = ap != null ? ap.partPrefab : null;
            if (prefab == null) return null;
            List<JettisonModuleFacts> facts = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                var jettison = prefab.Modules[m] as ModuleJettison;
                if (jettison == null) continue;
                if (facts == null) facts = new List<JettisonModuleFacts>();
                facts.Add(new JettisonModuleFacts
                {
                    isFairing = jettison.isFairing,
                    decoupleEnabled = jettison.decoupleEnabled,
                    ignoreNodes = jettison.ignoreNodes,
                    bottomNodeName = jettison.bottomNodeName,
                });
            }
            return facts;
        }

        private static void AttachLentShroud(IPlaybackTrajectory rec, ConfigNode ownerNode, Part prefab,
            InheritedShroudLend lend, Transform carrierPart, GhostPartDressing dressing)
        {
            // The owner's model is built once, meshes and jettison transforms only, in an
            // inactive holder under the carrier; the carried shroud moves to the carrier part
            // with its world pose kept, and the holder with the rest of the owner is destroyed.
            var holder = new GameObject("ghost_inherited_shroud_donor");
            holder.SetActive(false);
            holder.transform.SetParent(carrierPart, false);
            int moved = 0;
            string names = null;
            try
            {
                int meshCount;
                List<ParachuteGhostInfo> parachuteInfos; JettisonGhostInfo jettisonInfo;
                List<EngineGhostInfo> engineInfos; DeployableGhostInfo deployableInfo;
                WheelDamageGhostInfo wheelDamageInfo; HeatGhostInfo heatInfo;
                LightGhostInfo lightInfo; FairingGhostInfo fairingInfo;
                List<RcsGhostInfo> rcsInfos; List<RoboticGhostInfo> roboticInfos;
                SynthesizedMotionGhostInfos synthesizedMotionInfos;
                List<ColorChangerGhostInfo> colorChangerInfos; CompoundPartGhostInfo compoundPartInfo;
                GhostAppliedSkin appliedSkin;
                AddPartVisuals(holder.transform, ownerNode, prefab, lend.ownerPid, lend.partName, dressing, out meshCount,
                    out parachuteInfos, out jettisonInfo, out engineInfos, out deployableInfo,
                    out wheelDamageInfo, out heatInfo, out lightInfo, out fairingInfo, out rcsInfos,
                    out roboticInfos, out synthesizedMotionInfos, out colorChangerInfos,
                    out compoundPartInfo, out appliedSkin,
                    raiseLightVisualOnly: false, raiseRcsVisualOnly: false, meshesAndJettisonOnly: true);
                Transform donorPart = holder.transform.Find($"ghost_part_{lend.ownerPid}");
                if (donorPart != null && jettisonInfo != null && jettisonInfo.carriedTransforms != null)
                {
                    donorPart.localPosition = lend.localPos;
                    donorPart.localRotation = lend.localRot;
                    for (int i = 0; i < jettisonInfo.carriedTransforms.Count; i++)
                    {
                        Transform shroud = jettisonInfo.carriedTransforms[i];
                        if (shroud == null) continue;
                        shroud.SetParent(carrierPart, true);
                        shroud.gameObject.SetActive(true);
                        moved++;
                    }
                    names = jettisonInfo.carriedShroudNames;
                }
            }
            finally
            {
                holder.transform.SetParent(null, false);
                Object.Destroy(holder);
            }

            ParsekLog.VerboseRateLimited("GhostVisual", $"inherited-shroud-{rec.RecordingId}-{lend.ownerPid}",
                $"  Inherited shroud: part '{lend.partName}' pid={lend.ownerPid} of parent " +
                $"{rec.ParentAnchorRecordingId} lends shroud '{names ?? "(none)"}' ({moved} transform(s)) " +
                $"to carrier pid={lend.carrierPid} on '{rec.VesselName}' rec={rec.RecordingId} at local pos=(" +
                lend.localPos.x.ToString("0.###", CultureInfo.InvariantCulture) + "," +
                lend.localPos.y.ToString("0.###", CultureInfo.InvariantCulture) + "," +
                lend.localPos.z.ToString("0.###", CultureInfo.InvariantCulture) +
                ") (stock re-parents an isFairing + decoupleEnabled shroud onto its bottom-node part)", 60.0);
        }
    }
}
