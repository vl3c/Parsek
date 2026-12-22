using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Decides whether a background-tracked recording has lost its recorded
    /// controllable identity by the time the surviving vessel goes on rails.
    /// KSP sets <see cref="Vessel.Situations.LANDED"/> purely from terrain
    /// proximity, so a destructive breakup that leaves a tiny remnant (e.g. a
    /// 1-part decoupler) at non-trivial surface speed gets <c>situation=LANDED</c>
    /// for free. Without this check the BG cache refresh accepts that as a
    /// terminal "Landed" verdict, and the recording is permanently
    /// mis-classified (docs/dev/done/todo-and-known-bugs-v6.md, "BG-tracked vessel
    /// mis-classified as Landed after destructive crash").
    /// </summary>
    internal static class IdentityLossClassifier
    {
        /// <summary>
        /// Pure predicate, no Unity types. Returns <c>true</c> when the
        /// surviving remnant carries none of the recorded controller part PIDs
        /// AND is not classified by the live trackability contract as
        /// controllable in its own right (SpaceObject, EVA kerbal, or any
        /// surviving <c>ModuleCommand</c> part). Used by the BG go-on-rails
        /// seam to flip the recording to <see cref="TerminalState.Destroyed"/>
        /// before the FinalizerCache short-circuit can write a false Landed.
        ///
        /// <para>
        /// Forward-only on legacy: if a recording was captured before
        /// controller-identity tracking existed, <paramref name="recordedControllerPids"/>
        /// is empty/null and the predicate returns <c>false</c> — preserving
        /// today's behavior on pre-existing recordings. The fix is forward-only
        /// by design (same todo entry, "Forward-only by design").
        /// </para>
        /// </summary>
        /// <param name="isDebris">
        /// <see cref="Recording.IsDebris"/>: debris recordings opt out — they
        /// were never expected to carry controllable identity.
        /// </param>
        /// <param name="recordedControllerPids">
        /// Persistent IDs of the controller parts captured at recording-start
        /// time. <c>null</c> or empty disables the override.
        /// </param>
        /// <param name="liveIsTrackable">
        /// Result of <see cref="ParsekFlight.IsTrackableVessel(Vessel)"/>
        /// applied to the surviving vessel: <c>true</c> for SpaceObjects, EVA
        /// kerbals, or any vessel carrying at least one <see cref="ModuleCommand"/>
        /// part. When the live remnant is still trackable, the identity is
        /// preserved by the contract that already governs split classification
        /// elsewhere in the mod; the override does not fire.
        /// </param>
        /// <param name="livePartPids">
        /// Persistent IDs of the parts remaining on the surviving vessel.
        /// </param>
        internal static bool ShouldClassifyRecordedIdentityLost(
            bool isDebris,
            IReadOnlyList<uint> recordedControllerPids,
            bool liveIsTrackable,
            IReadOnlyList<uint> livePartPids)
        {
            if (isDebris) return false;
            if (recordedControllerPids == null || recordedControllerPids.Count == 0)
                return false;
            if (liveIsTrackable) return false;
            if (livePartPids == null || livePartPids.Count == 0)
                return true; // no parts survive at all → definitely no recorded identity

            for (int i = 0; i < recordedControllerPids.Count; i++)
            {
                uint cpid = recordedControllerPids[i];
                if (cpid == 0) continue;
                for (int j = 0; j < livePartPids.Count; j++)
                {
                    if (livePartPids[j] == cpid)
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Pure: does a remnant whose recorded identity is lost still exist as a vessel KSP
        /// keeps. A DEAD vessel does not, nor a loaded one with no live part (every part just
        /// died; the end-of-frame Destroy is pending). An unloaded vessel lives on its proto
        /// snapshots. A Destroyed ending sealed over a surviving remnant kills only the crew
        /// whose own part KSP destroyed (owner ruling Q6b).
        /// </summary>
        internal static bool RemnantSurvives(bool vesselDead, bool vesselLoaded, int loadedPartCount)
        {
            if (vesselDead) return false;
            if (vesselLoaded) return loadedPartCount > 0;
            return true;
        }

        /// <summary>Live wrapper of <see cref="RemnantSurvives(bool, bool, int)"/>; false for null.
        /// A vessel stock is unloading right now lives on its proto snapshots.</summary>
        internal static bool RemnantSurvives(Vessel v)
        {
            if (ReferenceEquals(v, null))
                return false;
            return RemnantSurvives(
                v.state == Vessel.State.DEAD,
                v.loaded && !VesselUnloadState.IsMidUnload(v),
                v.parts?.Count ?? 0);
        }

        /// <summary>Where the identity check read the surviving vessel's parts from.</summary>
        internal enum PartSource
        {
            /// <summary>The loaded vessel's live <c>Part</c> list (possibly empty).</summary>
            Loaded,
            /// <summary>An unloaded vessel's <c>ProtoVessel</c> part snapshots.</summary>
            Proto,
            /// <summary>The vessel is <c>Vessel.State.DEAD</c>: no part survives.</summary>
            Dead,
            /// <summary>Neither source holds a part: the parts cannot be read.</summary>
            Unreadable
        }

        /// <summary>
        /// Picks the part source for a found vessel. A DEAD vessel (killed on rails, e.g. in
        /// atmosphere) has no survivor whatever its snapshots list. A LOADED vessel reads only
        /// its live parts: zero live parts means every part just died (the end-of-frame
        /// Destroy is pending) and its protoVessel is a stale snapshot that still lists the
        /// recorded controller. An unloaded (on-rails, out of physics range) vessel has no
        /// live parts at all, only its proto snapshots, so reading <c>v.parts</c> for it reads
        /// "no part survived" off a living vessel (SURVIVOR-DESTROYED-AT-SCENE-EXIT).
        /// </summary>
        internal static PartSource SelectPartSource(
            bool vesselDead, bool vesselLoaded, int loadedPartCount, int protoPartCount)
        {
            if (vesselDead) return PartSource.Dead;
            if (vesselLoaded) return PartSource.Loaded;
            if (protoPartCount > 0) return PartSource.Proto;
            if (loadedPartCount > 0) return PartSource.Loaded;
            return PartSource.Unreadable;
        }

        /// <summary>
        /// Pure verdict over both part sources. <paramref name="typeTrackable"/> is the
        /// part-free half of <see cref="ParsekFlight.IsTrackableVessel"/> (space object, EVA
        /// kerbal); each source carries its own "has a command part" read. A dead vessel
        /// keeps no part (the predicate's "no parts survive" branch; the debris and
        /// no-controller opt-outs still apply). An unloaded vessel whose parts cannot be read
        /// is never sealed Destroyed: there is no evidence it lost anything.
        /// </summary>
        internal static bool ShouldClassifyRecordedIdentityLostFromSources(
            bool isDebris,
            IReadOnlyList<uint> recordedControllerPids,
            bool typeTrackable,
            bool vesselDead,
            bool vesselLoaded,
            IReadOnlyList<uint> loadedPartPids,
            bool loadedHasCommand,
            IReadOnlyList<uint> protoPartPids,
            bool protoHasCommand,
            out PartSource source)
        {
            source = SelectPartSource(
                vesselDead,
                vesselLoaded,
                loadedPartPids?.Count ?? 0,
                protoPartPids?.Count ?? 0);
            switch (source)
            {
                case PartSource.Dead:
                    return ShouldClassifyRecordedIdentityLost(
                        isDebris, recordedControllerPids, false, null);
                case PartSource.Loaded:
                    return ShouldClassifyRecordedIdentityLost(
                        isDebris, recordedControllerPids,
                        typeTrackable || loadedHasCommand, loadedPartPids);
                case PartSource.Proto:
                    return ShouldClassifyRecordedIdentityLost(
                        isDebris, recordedControllerPids,
                        typeTrackable || protoHasCommand, protoPartPids);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure: does one proto part carry a command module. The part prefab's verdict
        /// (<c>FindModuleImplementing&lt;ModuleCommand&gt;</c>, so a mod's ModuleCommand
        /// subclass counts, as on the loaded path) wins when it is known; with no prefab
        /// (headless, an unknown part) the stored module names are matched against
        /// <c>ModuleCommand</c>.
        /// </summary>
        internal static bool ProtoPartCarriesCommand(
            bool? prefabImplementsCommand, IList<ProtoPartModuleSnapshot> modules)
        {
            if (prefabImplementsCommand.HasValue)
                return prefabImplementsCommand.Value;
            if (modules == null) return false;
            for (int m = 0; m < modules.Count; m++)
            {
                ProtoPartModuleSnapshot mod = modules[m];
                if (mod != null && mod.moduleName == "ModuleCommand")
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Live core: whether the named part's prefab implements <c>ModuleCommand</c>, or
        /// null when no prefab resolves (headless, unknown part, PartLoader not ready).
        /// Part names are looked up in dot form.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool? ResolvePrefabImplementsCommand(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            try
            {
                AvailablePart ap = PartLoader.getPartInfoByName(partName.Replace('_', '.'));
                Part prefab = ap != null ? ap.partPrefab : null;
                if (prefab == null) return null;
                return prefab.FindModuleImplementing<ModuleCommand>() != null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Reads an unloaded vessel's part pids and whether any part carries a command module
        /// from its proto snapshots, resolving each part's modules through its prefab.
        /// </summary>
        internal static List<uint> CollectProtoPartIdentity(ProtoVessel pv, out bool hasCommand)
        {
            return CollectProtoPartIdentity(pv, ResolvePrefabImplementsCommand, out hasCommand);
        }

        /// <summary>
        /// Pure over the proto snapshots: part pids, and whether any part carries a command
        /// module per <see cref="ProtoPartCarriesCommand"/>, with
        /// <paramref name="prefabImplementsCommand"/> as the prefab read (null delegate or a
        /// null answer = no prefab). Null-safe.
        /// </summary>
        internal static List<uint> CollectProtoPartIdentity(
            ProtoVessel pv, Func<string, bool?> prefabImplementsCommand, out bool hasCommand)
        {
            hasCommand = false;
            if (pv == null || pv.protoPartSnapshots == null || pv.protoPartSnapshots.Count == 0)
                return null;
            var pids = new List<uint>(pv.protoPartSnapshots.Count);
            for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
            {
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null) continue;
                pids.Add(pps.persistentId);
                if (hasCommand) continue;
                bool? prefabVerdict = prefabImplementsCommand != null
                    ? prefabImplementsCommand(pps.partName)
                    : null;
                if (ProtoPartCarriesCommand(prefabVerdict, pps.modules))
                    hasCommand = true;
            }
            return pids;
        }

        /// <summary>
        /// Pure: did the recorded controllers leave this recording through recorded
        /// separations (<see cref="BranchPointType.Undock"/> or
        /// <see cref="BranchPointType.JointBreak"/> branches: a decouple, an undock, a pre-attached
        /// docking port letting go, a part that broke off) into non-debris child recordings that
        /// list them as their own controllers. Every recorded controller must have gone that way:
        /// the controllable identity then lives on in those children, and the part left behind
        /// under this recording is a surviving piece, not a wreck: it ends where KSP has it
        /// (Landed, Orbiting, ...) and spawns like any surviving debris, instead of being sealed
        /// Destroyed by the identity-loss check (a lander base that kept the vessel id when the
        /// cabin came off at touchdown). A controller that did not leave in a separation (one
        /// destroyed in a crash, or carried off in a crash <see cref="BranchPointType.Breakup"/>)
        /// keeps today's crash verdict. A branch counts when its parents name this recording or
        /// another piece of its chain. <paramref name="childRecordingId"/> /
        /// <paramref name="branchPointId"/> name the last matching separation. Null-safe; false
        /// without controllers.
        /// </summary>
        internal static bool ControllersHandedOffBySeparation(
            Recording rec,
            IList<BranchPoint> branchPoints,
            IReadOnlyDictionary<string, Recording> recordings,
            out string childRecordingId,
            out string branchPointId)
        {
            childRecordingId = null;
            branchPointId = null;
            if (rec == null || branchPoints == null || recordings == null)
                return false;
            if (rec.Controllers == null || rec.Controllers.Count == 0)
                return false;

            var unmatched = new HashSet<uint>();
            for (int i = 0; i < rec.Controllers.Count; i++)
            {
                uint pid = rec.Controllers[i].partPersistentId;
                if (pid != 0) unmatched.Add(pid);
            }
            if (unmatched.Count == 0)
                return false;

            for (int b = 0; b < branchPoints.Count && unmatched.Count > 0; b++)
            {
                BranchPoint bp = branchPoints[b];
                if (bp == null
                    || (bp.Type != BranchPointType.Undock && bp.Type != BranchPointType.JointBreak))
                    continue;
                if (!BranchHasParentInChainOf(bp, rec, recordings))
                    continue;
                if (bp.ChildRecordingIds == null)
                    continue;
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    if (string.IsNullOrEmpty(childId)
                        || string.Equals(childId, rec.RecordingId, StringComparison.Ordinal))
                        continue;
                    Recording child;
                    if (!recordings.TryGetValue(childId, out child) || child == null
                        || child.IsDebris || child.Controllers == null)
                        continue;
                    bool carried = false;
                    for (int j = 0; j < child.Controllers.Count; j++)
                    {
                        if (unmatched.Remove(child.Controllers[j].partPersistentId))
                            carried = true;
                    }
                    if (carried)
                    {
                        childRecordingId = childId;
                        branchPointId = bp.Id;
                    }
                }
            }
            if (unmatched.Count == 0)
                return true;
            childRecordingId = null;
            branchPointId = null;
            return false;
        }

        private static bool BranchHasParentInChainOf(
            BranchPoint bp, Recording rec, IReadOnlyDictionary<string, Recording> recordings)
        {
            if (bp.ParentRecordingIds == null)
                return false;
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
            {
                string parentId = bp.ParentRecordingIds[p];
                if (string.IsNullOrEmpty(parentId))
                    continue;
                if (string.Equals(parentId, rec.RecordingId, StringComparison.Ordinal))
                    return true;
                if (string.IsNullOrEmpty(rec.ChainId))
                    continue;
                Recording parent;
                if (recordings.TryGetValue(parentId, out parent) && parent != null
                    && string.Equals(parent.ChainId, rec.ChainId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Live wrapper for the BG go-on-rails seam and the finalization identity check.
        /// Adapts the live KSP types to the pure predicate: a dead vessel as no survivor, a
        /// loaded vessel through its live parts and <see cref="ParsekFlight.IsTrackableVessel"/>,
        /// an unloaded one through its proto part snapshots, and one stock is unloading right
        /// now as unloaded (it still reads loaded with no parts, which would seal a living
        /// craft Destroyed at its unload). Null-safe on both inputs.
        /// </summary>
        internal static bool IsRecordedIdentityLost(Recording rec, Vessel v)
        {
            if (rec == null || v == null)
                return false;

            List<uint> recordedPids = null;
            if (rec.Controllers != null && rec.Controllers.Count > 0)
            {
                recordedPids = new List<uint>(rec.Controllers.Count);
                for (int i = 0; i < rec.Controllers.Count; i++)
                    recordedPids.Add(rec.Controllers[i].partPersistentId);
            }

            bool vesselDead = v.state == Vessel.State.DEAD;
            bool midUnload = VesselUnloadState.IsMidUnload(v);
            bool vesselLoaded = v.loaded && !midUnload;
            List<uint> livePids = null;
            if (!vesselDead && vesselLoaded && v.parts != null && v.parts.Count > 0)
            {
                livePids = new List<uint>(v.parts.Count);
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p != null) livePids.Add(p.persistentId);
                }
            }
            bool loadedHasCommand = livePids != null && livePids.Count > 0
                && ParsekFlight.IsTrackableVessel(v);

            bool protoHasCommand = false;
            List<uint> protoPids = (!vesselDead && !vesselLoaded)
                ? CollectProtoPartIdentity(v.protoVessel, out protoHasCommand)
                : null;

            bool typeTrackable = v.vesselType == VesselType.SpaceObject
                || v.isEVA || v.vesselType == VesselType.EVA;

            PartSource source;
            bool lost = ShouldClassifyRecordedIdentityLostFromSources(
                rec.IsDebris,
                recordedPids,
                typeTrackable,
                vesselDead,
                vesselLoaded,
                livePids,
                loadedHasCommand,
                protoPids,
                protoHasCommand,
                out source);
            if (source != PartSource.Loaded || livePids == null || livePids.Count == 0)
            {
                ParsekLog.Verbose("Recording",
                    $"IsRecordedIdentityLost: rec={rec.RecordingId ?? "(null)"} pid={v.persistentId} " +
                    $"dead={vesselDead} loaded={vesselLoaded} midUnload={midUnload} partSource={source} " +
                    $"liveParts={livePids?.Count ?? 0} protoParts={protoPids?.Count ?? 0} " +
                    $"protoCommand={protoHasCommand} recordedControllers={recordedPids?.Count ?? 0} lost={lost}");
            }
            return lost;
        }
    }
}
