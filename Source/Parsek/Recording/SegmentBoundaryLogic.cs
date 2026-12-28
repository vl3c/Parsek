using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Result of classifying a joint break event.
    /// </summary>
    internal enum JointBreakResult
    {
        /// <summary>Parts broke off but the vessel stayed as one connected assembly.</summary>
        WithinSegment,

        /// <summary>Vessel physically split and the new vessel has a controller (command pod/probe core).</summary>
        StructuralSplit,

        /// <summary>Vessel physically split but the new vessel is uncontrolled debris.</summary>
        DebrisSplit
    }

    /// <summary>
    /// Outcome of classifying a docking-port undock (<c>GameEvents.onVesselsUndocking</c>).
    /// The undock fires authoritatively at the END of <c>Part.Undock()</c> with both
    /// vessels already split and carrying their final persistentIds, so the recorder
    /// can map the recorded side directly without deferring for a pid to settle.
    /// </summary>
    internal enum UndockSplitDecision
    {
        /// <summary>
        /// The recorded vessel is KSP's <c>oldVessel</c>, which keeps its persistentId across
        /// the undock; the freshly created vessel is the other side. Create an Undock branch.
        /// (The recorder always maps to <c>oldVessel</c> because the new vessel is always
        /// assigned a brand-new persistentId in <c>Part.Undock()</c>, so the recorder's id can
        /// never equal the new vessel's id.)
        /// </summary>
        SplitRecordedStaysActive,

        /// <summary>
        /// Neither side of the undock matches the recorded vessel; the undock is unrelated
        /// to what we are recording. Ignore it and let the recorder continue.
        /// </summary>
        NotRecordedVessel
    }

    /// <summary>
    /// What an undock (<c>GameEvents.onVesselsUndocking</c>) produced, read from the two end
    /// vessels before any recorder decision.
    /// </summary>
    internal enum UndockShape
    {
        /// <summary>Two vehicles: a docking-port undock. Recorded as an Undock branch.</summary>
        VehicleSplit,

        /// <summary>
        /// A vehicle and an EVA kerbal: a kerbal leaving an external command seat (stock
        /// <c>KerbalEVA.EjectFromSeat</c> undocks the kerbal's own part) or a claw releasing a
        /// grabbed kerbal (<c>ModuleGrappleNode.Release</c> undocks the grabbed part). Owner
        /// ruling 2026-10-24: this is an EVA, recorded as an EVA branch, never an Undock.
        /// </summary>
        KerbalLeftVehicle
    }

    /// <summary>
    /// Pure static logic for the segment boundary rule: only physical structural
    /// separation creates new tree events. Non-splitting breakage emits SegmentEvents instead.
    /// All methods are internal static for direct testability.
    /// </summary>
    internal static class SegmentBoundaryLogic
    {
        /// <summary>
        /// Classifies the result of a joint break: did the vessel actually split into
        /// separate vessels, or did parts just break off while staying connected?
        /// </summary>
        /// <param name="originalVesselPid">The persistentId of the vessel being recorded before the break.</param>
        /// <param name="postBreakVesselPids">PersistentIds of all vessels present after the break event.</param>
        /// <param name="anyNewVesselHasController">Whether any newly-created vessel has a command module.</param>
        /// <returns>Classification of the joint break outcome.</returns>
        internal static JointBreakResult ClassifyJointBreakResult(
            uint originalVesselPid,
            List<uint> postBreakVesselPids,
            bool anyNewVesselHasController)
        {
            // No new vessel appeared -- parts broke but vessel stayed connected
            if (postBreakVesselPids == null || postBreakVesselPids.Count == 0)
            {
                ParsekLog.Info("Boundary",
                    $"ClassifyJointBreakResult: no new vessels detected after break " +
                    $"(originalPid={originalVesselPid}) => WithinSegment");
                return JointBreakResult.WithinSegment;
            }

            // Only the original vessel is in the list -- no split occurred
            if (postBreakVesselPids.Count == 1 && postBreakVesselPids[0] == originalVesselPid)
            {
                ParsekLog.Info("Boundary",
                    $"ClassifyJointBreakResult: only original vessel pid={originalVesselPid} " +
                    $"remains after break => WithinSegment");
                return JointBreakResult.WithinSegment;
            }

            // New vessel appeared -- classify by controller presence
            if (anyNewVesselHasController)
            {
                ParsekLog.Info("Boundary",
                    $"ClassifyJointBreakResult: new controlled vessel detected after break " +
                    $"(originalPid={originalVesselPid}, postBreakCount={postBreakVesselPids.Count}) " +
                    $"=> StructuralSplit");
                return JointBreakResult.StructuralSplit;
            }

            ParsekLog.Info("Boundary",
                $"ClassifyJointBreakResult: new debris vessel detected after break " +
                $"(originalPid={originalVesselPid}, postBreakCount={postBreakVesselPids.Count}) " +
                $"=> DebrisSplit");
            return JointBreakResult.DebrisSplit;
        }

        /// <summary>
        /// Classifies a single foreground vessel-split child: a decoupler-initiated
        /// separation (<c>"DECOUPLE"</c>), a pre-attached docking port's Undock
        /// (<c>"UNDOCK"</c>), a part whose joint broke under force (<see cref="BrokeOffSplitCause"/>),
        /// or a child with no decouple signal at all (<c>"CRASH"</c>).
        ///
        /// <para>The decouple signal is whether the child vessel was caught by
        /// <c>GameEvents.onPartDeCoupleNewVesselComplete</c> during the split window
        /// (<paramref name="childWasDecoupleCreated"/>). KSP raises that event from
        /// <c>Part.decouple()</c>: a decoupler firing, but also a force-driven joint break
        /// (which calls <c>Part.decouple</c> after the break) and a dying part shedding its
        /// children, so the force refinement below is what separates a broken-off part from a
        /// decouple. A <paramref name="triggerWasDecoupleOnly"/>
        /// split was detected purely through that decouple callback with no joint-break
        /// callback reaching the recorder at all, so it is decoupler-initiated by
        /// construction.</para>
        ///
        /// <para>Conservative by design: a child is only labelled <c>"DECOUPLE"</c> when there
        /// is a positive decouple signal. Anything else stays <c>"CRASH"</c>, so a genuine
        /// structural failure is never relabelled as an intentional decouple.</para>
        /// </summary>
        /// <param name="childWasDecoupleCreated">True if this child vessel's persistentId was
        /// captured by <c>onPartDeCoupleNewVesselComplete</c> during the split window.</param>
        /// <param name="triggerWasDecoupleOnly">True if the deferred split check was armed by a
        /// decouple callback rather than a force joint-break callback.</param>
        /// <returns><c>"DECOUPLE"</c> for a decoupler-initiated split child, otherwise <c>"CRASH"</c>.</returns>
        /// <remarks>
        /// A decouple-caught child is refined by how its root part came off. KSP's force
        /// path (PartJoint.OnJointBreak -&gt; Part.OnPartJointBreak -&gt; Part.decouple) also
        /// raises <c>onPartDeCoupleNewVesselComplete</c>, so a joint that broke under force
        /// (<paramref name="childBrokeUnderForce"/>) is <see cref="BrokeOffSplitCause"/>, and
        /// a pre-attached docking port's Undock (<paramref name="childWasPreAttachedUndock"/>,
        /// also routed through Part.decouple) is <c>"UNDOCK"</c>. Both keep the coalescer's
        /// JointBreak type.
        /// </remarks>
        internal static string ClassifyForegroundSplitChildCause(
            bool childWasDecoupleCreated,
            bool triggerWasDecoupleOnly,
            bool childBrokeUnderForce = false,
            bool childWasPreAttachedUndock = false,
            uint childRootPartPid = 0)
        {
            string cause;
            if (!(childWasDecoupleCreated || triggerWasDecoupleOnly)) cause = "CRASH";
            else if (childBrokeUnderForce) cause = BrokeOffSplitCause;
            else if (childWasPreAttachedUndock) cause = "UNDOCK";
            else cause = "DECOUPLE";
            ParsekLog.Verbose("Boundary",
                $"ClassifyForegroundSplitChildCause: rootPartPid={childRootPartPid} " +
                $"decoupleCreated={childWasDecoupleCreated} " +
                $"triggerDecoupleOnly={triggerWasDecoupleOnly} brokeUnderForce={childBrokeUnderForce} " +
                $"preAttachedUndock={childWasPreAttachedUndock} => {cause}");
            return cause;
        }

        /// <summary>
        /// Split cause of a part whose joint broke under force, persisted on a JointBreak
        /// (both recorders) and read as "Broke off". An additive value: an older build
        /// matches no cause arm and reads the JointBreak type, also "Broke off". A null
        /// SplitCause keeps its old meaning (a staging decouple in the Missions steps).
        /// </summary>
        internal const string BrokeOffSplitCause = CrashCoalescer.BrokeOffSplitCause;

        /// <summary>
        /// Classifies a docking-port undock (<c>GameEvents.onVesselsUndocking</c>) against the
        /// recorded vessel. The undock fires at the end of <c>Part.Undock()</c> with
        /// <paramref name="oldVesselPid"/> = the vessel that keeps the active focus (its
        /// persistentId is unchanged across the undock) and <paramref name="newVesselPid"/> =
        /// the freshly created split-off vessel.
        ///
        /// <para>
        /// Unlike a stack/radial decoupler, a docking-port undock does NOT fire
        /// <c>onPartDeCoupleNewVesselComplete</c>, so the joint-break fallback path cannot see
        /// the new vessel and misclassifies the event as within-segment part loss; this
        /// handler is the authoritative split signal for undocks.
        /// </para>
        ///
        /// This helper is pure: no Unity / KSP / <c>ParsekLog</c> calls. The caller logs the
        /// decision and the trackability of the new vessel.
        ///
        /// <para>
        /// Only two outcomes are reachable. KSP's <c>Part.Undock()</c> always allocates a
        /// brand-new <c>persistentId</c> for the split-off vessel (it does an
        /// <c>AddComponent&lt;Vessel&gt;()</c> + <c>Guid.NewGuid()</c> for the new vessel while
        /// the recorder's vessel keeps its existing id on <c>oldVessel</c>), so
        /// <c>recordedVesselPid == newVesselPid</c> can never hold at runtime. A caller that
        /// passes it anyway gets <see cref="UndockSplitDecision.NotRecordedVessel"/> (the
        /// recorder follows <c>oldVessel</c> by definition, so a "new vessel matches recorder"
        /// claim is treated as unrelated rather than branched on).
        /// </para>
        /// </summary>
        /// <param name="recordedVesselPid">PersistentId of the vessel currently being recorded.</param>
        /// <param name="oldVesselPid">PersistentId of the vessel that keeps active focus (KSP's <c>oldVessel</c>).</param>
        /// <param name="newVesselPid">PersistentId of the newly split-off vessel (KSP's <c>vessel</c>).</param>
        /// <returns>
        /// <see cref="UndockSplitDecision.SplitRecordedStaysActive"/> when the recorded vessel is
        /// <c>oldVessel</c>; otherwise <see cref="UndockSplitDecision.NotRecordedVessel"/> (any pid
        /// zero, the two sides report the same pid, or the recorder is not <c>oldVessel</c>).
        /// </returns>
        internal static UndockSplitDecision ClassifyUndockSplit(
            uint recordedVesselPid,
            uint oldVesselPid,
            uint newVesselPid)
        {
            if (recordedVesselPid == 0u || oldVesselPid == 0u || newVesselPid == 0u)
                return UndockSplitDecision.NotRecordedVessel;

            // Defensive: a degenerate undock that reports the same pid on both sides is
            // not a real split, so treat it as unrelated and never branch on noise.
            if (oldVesselPid == newVesselPid)
                return UndockSplitDecision.NotRecordedVessel;

            // The recorder always maps to oldVessel: the new vessel is allocated a fresh
            // persistentId in Part.Undock(), so recordedVesselPid can only equal oldVesselPid.
            if (recordedVesselPid == oldVesselPid)
                return UndockSplitDecision.SplitRecordedStaysActive;

            return UndockSplitDecision.NotRecordedVessel;
        }

        /// <summary>
        /// Picks which side of an undock pair goes to the background tree child, given the
        /// vessel that has active focus AFTER the deferred-branch frame. The recorder follows
        /// the focused side (active child), so the OTHER side is backgrounded.
        ///
        /// <para>
        /// KSP keeps focus on <paramref name="oldVesselPid"/> for a normal undock, but moves
        /// focus to the freshly split vessel one frame later (<c>Vessel.WaitAndSwitchFocus</c>)
        /// when the player kept controlling the pod that departed into the new vessel. Reading
        /// the post-yield focus and backgrounding the other side keeps the recorder on the
        /// focused vessel regardless of which side KSP chose, and prevents the active vessel
        /// and the backgrounded pid from collapsing onto the same vessel.
        /// </para>
        ///
        /// When the focused pid is neither undock side (an unexpected mid-undock focus jump to
        /// a third vessel), this defaults to backgrounding the new vessel: the recorder stays
        /// on whatever is currently focused and the freshly split vessel is captured as the
        /// tree child, which is the correct outcome for the only realistic case (the recorded
        /// old vessel briefly being non-focused). This helper is pure: no Unity / KSP calls.
        /// </summary>
        /// <param name="activeVesselPid">PersistentId of the vessel that has active focus after the deferral.</param>
        /// <param name="oldVesselPid">PersistentId of KSP's <c>oldVessel</c> (recorder side for a normal undock).</param>
        /// <param name="newVesselPid">PersistentId of the freshly split-off vessel.</param>
        /// <returns>The persistentId of the vessel to background (the non-focused undock side).</returns>
        internal static uint ResolveUndockBackgroundPid(
            uint activeVesselPid,
            uint oldVesselPid,
            uint newVesselPid)
        {
            if (activeVesselPid == newVesselPid)
                return oldVesselPid;
            if (activeVesselPid == oldVesselPid)
                return newVesselPid;
            // Ambiguous focus (neither undock side is focused): background the new vessel.
            return newVesselPid;
        }

        /// <summary>
        /// Names the shape of an undock from the EVA flags of its two end vessels. Owner ruling
        /// 2026-10-24: "a kerbal leaving an external seat is an EVA, as we get a vehicle and a
        /// kerbal; undock is between vehicles, as we get two vehicles at the end". So exactly one
        /// EVA side is <see cref="UndockShape.KerbalLeftVehicle"/>; anything else (two vehicles,
        /// or the unreachable two-kerbal case) stays <see cref="UndockShape.VehicleSplit"/>.
        /// Pure: no Unity / KSP calls.
        /// </summary>
        internal static UndockShape ClassifyUndockShape(bool oldVesselIsEva, bool newVesselIsEva)
        {
            return oldVesselIsEva != newVesselIsEva
                ? UndockShape.KerbalLeftVehicle
                : UndockShape.VehicleSplit;
        }

        /// <summary>
        /// Emits PART_DESTROYED and optionally CONTROLLER_CHANGE SegmentEvents
        /// when parts break off but the vessel stays connected (within-segment breakage).
        /// </summary>
        /// <param name="segmentEvents">The list to append events to.</param>
        /// <param name="ut">Universal time of the breakage event.</param>
        /// <param name="destroyedPartName">Display name of the destroyed part.</param>
        /// <param name="destroyedPartPid">PersistentId of the destroyed part.</param>
        /// <param name="wasController">Whether the destroyed part had ModuleCommand.</param>
        /// <param name="controllerDetails">Details string for CONTROLLER_CHANGE event (e.g. lost/remaining info).</param>
        internal static void EmitBreakageSegmentEvents(
            List<SegmentEvent> segmentEvents,
            double ut,
            string destroyedPartName,
            uint destroyedPartPid,
            bool wasController,
            string controllerDetails)
        {
            if (segmentEvents == null)
            {
                ParsekLog.Warn("Boundary",
                    $"EmitBreakageSegmentEvents: segmentEvents list is null, cannot emit events " +
                    $"for part={destroyedPartName} pid={destroyedPartPid}");
                return;
            }

            segmentEvents.Add(new SegmentEvent
            {
                ut = ut,
                type = SegmentEventType.PartDestroyed,
                details = $"part={destroyedPartName} pid={destroyedPartPid}"
            });

            ParsekLog.Info("Boundary",
                $"Emitted PartDestroyed segment event: part={destroyedPartName} " +
                $"pid={destroyedPartPid} at UT={ut:F2}");

            if (wasController)
            {
                segmentEvents.Add(new SegmentEvent
                {
                    ut = ut,
                    type = SegmentEventType.ControllerChange,
                    details = controllerDetails ?? ""
                });

                ParsekLog.Info("Boundary",
                    $"Emitted ControllerChange segment event: part={destroyedPartName} " +
                    $"pid={destroyedPartPid} details={controllerDetails ?? "(none)"} at UT={ut:F2}");
            }

            ParsekLog.Info("Boundary",
                $"Within-segment breakage: part={destroyedPartName} pid={destroyedPartPid} " +
                $"wasController={wasController} at UT={ut:F2}");
        }

        /// <summary>
        /// Collects PIDs of new vessels that were captured synchronously by
        /// <c>onPartDeCoupleNewVesselComplete</c> during recording, reading them from a
        /// PID-keyed controller-status dictionary instead of from a <c>List&lt;Vessel&gt;</c>.
        ///
        /// Iterating the original <c>List&lt;Vessel&gt;</c> is unsafe at terminal crash time:
        /// KSP has already destroyed the fragment <c>GameObject</c>s, so Unity's overloaded
        /// <c>UnityEngine.Object ==</c> returns <c>true</c> when compared against <c>null</c>
        /// for every fragment, the filter drops them all, and the classifier collapses to
        /// <see cref="JointBreakResult.WithinSegment"/> with zero new vessels. See bug #362.
        ///
        /// The PID-keyed dictionary's keys are plain managed <c>uint</c>s, so it survives
        /// terminal destruction and gives us an authoritative list of the synchronously
        /// captured fragments to feed into <see cref="ClassifyJointBreakResult"/>.
        ///
        /// This helper is pure — it does not call into Unity, KSP, or <c>ParsekLog</c>.
        /// </summary>
        /// <param name="recordedPid">PersistentId of the vessel being recorded (skipped if present).</param>
        /// <param name="decoupleControllerStatus">PID-keyed controller-status dict captured synchronously during recording.</param>
        /// <param name="backgroundMap">Optional background-map of tree-tracked PIDs to skip; may be null.</param>
        /// <param name="newVesselPids">In/out list: PIDs collected by this helper are appended to it (dedup against existing entries).</param>
        /// <param name="newVesselHasController">In/out dict: controller status is written for each collected PID.</param>
        /// <param name="anyNewVesselHasController">Output flag: true if any newly collected PID has a controller.</param>
        internal static void CollectSynchronouslyCapturedNewVesselPids(
            uint recordedPid,
            IReadOnlyDictionary<uint, bool> decoupleControllerStatus,
            IReadOnlyDictionary<uint, string> backgroundMap,
            List<uint> newVesselPids,
            Dictionary<uint, bool> newVesselHasController,
            out bool anyNewVesselHasController)
        {
            anyNewVesselHasController = false;

            if (decoupleControllerStatus == null || decoupleControllerStatus.Count == 0)
                return;
            if (newVesselPids == null || newVesselHasController == null)
                return;

            foreach (var kvp in decoupleControllerStatus)
            {
                uint pid = kvp.Key;

                if (pid == recordedPid) continue;
                if (backgroundMap != null && backgroundMap.ContainsKey(pid)) continue;
                if (newVesselPids.Contains(pid)) continue;

                newVesselPids.Add(pid);

                bool hasController = kvp.Value;
                newVesselHasController[pid] = hasController;
                if (hasController)
                    anyNewVesselHasController = true;
            }
        }

        /// <summary>
        /// True when the deferred joint-break scan's candidate <paramref name="candidatePid"/>
        /// provably came off ANOTHER vessel: <c>onPartDeCoupleNewVesselComplete</c> named its
        /// origin, and walking that origin through <paramref name="decoupleOriginByNewPid"/>
        /// (each fragment's own origin) never reaches <paramref name="recordedPid"/>. Such a
        /// fragment broke off a different vessel in the same window (a spawned copy breaking
        /// on its first unpacked frame, todo REFLY-FORK-SELF-SPAWN-AFTER-QUICKSAVE), so it is
        /// not a child of the recording and must not feed the coalescer or the fallback
        /// Decoupled event. A candidate with no recorded origin stays in the scan (a joint
        /// break that never reached the decouple callback is what the scan exists for).
        /// Pure; cycle-safe.
        /// </summary>
        internal static bool IsForeignDecoupleOrigin(
            uint candidatePid,
            uint recordedPid,
            IReadOnlyDictionary<uint, uint> decoupleOriginByNewPid)
        {
            if (decoupleOriginByNewPid == null || recordedPid == 0u)
                return false;
            uint origin;
            if (!decoupleOriginByNewPid.TryGetValue(candidatePid, out origin))
                return false;
            var visited = new HashSet<uint> { candidatePid };
            while (true)
            {
                if (origin == recordedPid)
                    return false;
                if (origin == 0u)
                    return false;
                if (!visited.Add(origin))
                    return true;
                uint next;
                if (!decoupleOriginByNewPid.TryGetValue(origin, out next))
                    return true;
                origin = next;
            }
        }

        /// <summary>
        /// The recording a separated piece already got from this same separation, or null. The
        /// flown ship and a background ship that break in the same instant (a collision) can both
        /// collect one new vessel, and their coalescing windows close in either order; the side
        /// that emits second must not give the piece a second recording. A recording counts when
        /// it records <paramref name="pid"/>, was made by a separation (it has a parent branch
        /// point other than <paramref name="currentBranchPointId"/>), starts within one coalescing
        /// window (<see cref="CrashCoalescer.DefaultCoalesceWindow"/>) of
        /// <paramref name="splitUT"/>, and its launch guid does not conclusively differ from
        /// <paramref name="liveGuid"/>. The BackgroundMap entry is asked first; one that fails
        /// the test is stale (a recording gone from the tree, another vessel, one that is no
        /// split piece, or one from an earlier time with the pid reused) and its reason is
        /// returned in <paramref name="staleMapReason"/>, so the caller makes the recording and
        /// the map entry is replaced. A piece whose vessel was destroyed in the window has no map
        /// entry; the tree is searched for it too. Pure.
        /// </summary>
        internal static string FindRecordingOfPieceFromThisSplit(
            RecordingTree tree, uint pid, double splitUT, string currentBranchPointId,
            string liveGuid, out string staleMapReason)
        {
            staleMapReason = null;
            if (tree?.Recordings == null || pid == 0u)
                return null;

            string mappedId = null;
            if (tree.BackgroundMap != null && tree.BackgroundMap.TryGetValue(pid, out mappedId))
            {
                Recording mapped;
                if (string.IsNullOrEmpty(mappedId)
                    || !tree.Recordings.TryGetValue(mappedId, out mapped) || mapped == null)
                    staleMapReason = "mapped-recording-missing";
                else
                {
                    staleMapReason = WhyNotPieceFromThisSplit(
                        mapped, pid, splitUT, currentBranchPointId, liveGuid);
                    if (staleMapReason == null)
                        return mapped.RecordingId;
                }
            }

            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || rec.VesselPersistentId != pid) continue;
                if (string.Equals(rec.RecordingId, mappedId, StringComparison.Ordinal)) continue;
                if (WhyNotPieceFromThisSplit(rec, pid, splitUT, currentBranchPointId, liveGuid) == null)
                    return rec.RecordingId;
            }
            return null;
        }

        /// <summary>
        /// Why <paramref name="rec"/> is not the recording this separation already made for
        /// <paramref name="pid"/>, or null when it is (see <see cref="FindRecordingOfPieceFromThisSplit"/>).
        /// Pure.
        /// </summary>
        internal static string WhyNotPieceFromThisSplit(
            Recording rec, uint pid, double splitUT, string currentBranchPointId, string liveGuid)
        {
            if (rec.VesselPersistentId != pid)
                return "mapped-recording-other-vessel";
            if (string.IsNullOrEmpty(rec.ParentBranchPointId))
                return "mapped-recording-not-a-split-piece";
            if (string.Equals(rec.ParentBranchPointId, currentBranchPointId, StringComparison.Ordinal))
                return "same-branch-point";
            double startUT = rec.StartUT;
            if (double.IsNaN(splitUT) || double.IsNaN(startUT)
                || Math.Abs(startUT - splitUT) > CrashCoalescer.DefaultCoalesceWindow)
                return "mapped-recording-from-another-time";
            if (VesselLaunchIdentity.GuidsConclusivelyDiffer(liveGuid, rec.RecordedVesselGuid))
                return "mapped-recording-other-launch";
            return null;
        }

        /// <summary>
        /// Rewind-to-Staging (Phase 4, design §5.1 + §7.19): filters
        /// <paramref name="postBreakVesselPids"/> to the subset whose live
        /// <c>Vessel</c> passes the <c>IsReFlyControllableVessel</c> predicate
        /// (EVA kerbal OR has <c>ModuleCommand</c>; never an asteroid or comet,
        /// owner ruling 2026-11-15). The result is the list of
        /// controllable children of a split event; a list of length >= 2 means
        /// the split is multi-controllable (see <see cref="IsMultiControllableSplit"/>)
        /// and requires a <see cref="RewindPoint"/>.
        ///
        /// <para>
        /// The <paramref name="isControllable"/> delegate defaults to
        /// <see cref="ParsekFlight.IsReFlyControllableVessel"/> but is injected so
        /// unit tests can exercise the classifier without a live
        /// <c>FlightGlobals</c>. Vessels that cannot be resolved from
        /// <c>FlightGlobals.Vessels</c> are logged and skipped (they are treated
        /// as non-controllable).
        /// </para>
        /// </summary>
        /// <param name="originalVesselPid">The parent vessel's PID (for logging).</param>
        /// <param name="postBreakVesselPids">PIDs of vessels produced by the split (children only; do NOT include the parent).</param>
        /// <param name="isControllable">Predicate mapping vessel PID -> controllable. Null uses the default that reads <c>FlightGlobals.Vessels</c> + <see cref="ParsekFlight.IsReFlyControllableVessel"/>.</param>
        /// <returns>List of controllable child PIDs (subset of <paramref name="postBreakVesselPids"/>).</returns>
        internal static List<uint> IdentifyControllableChildren(
            uint originalVesselPid,
            List<uint> postBreakVesselPids,
            Func<uint, bool?> isControllable = null)
        {
            var result = new List<uint>();
            if (postBreakVesselPids == null || postBreakVesselPids.Count == 0)
            {
                ParsekLog.Info("Rewind",
                    $"Controllable split children: (none) (orig={originalVesselPid})");
                return result;
            }

            var predicate = isControllable ?? DefaultIsControllable;

            int unresolved = 0;
            for (int i = 0; i < postBreakVesselPids.Count; i++)
            {
                uint pid = postBreakVesselPids[i];
                bool? controllable = predicate(pid);
                if (controllable == null)
                {
                    unresolved++;
                    continue;
                }
                if (controllable.Value)
                    result.Add(pid);
            }

            string joined = string.Join(",", ListToStrings(result));
            ParsekLog.Info("Rewind",
                $"Controllable split children: [{joined}] (orig={originalVesselPid}, " +
                $"checked={postBreakVesselPids.Count}, unresolved={unresolved})");

            return result;
        }

        private static readonly Func<uint, bool?> DefaultIsControllable = pid =>
        {
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            if (v == null) return null;
            return ParsekFlight.IsReFlyControllableVessel(v);
        };

        private static string[] ListToStrings(List<uint> pids)
        {
            if (pids == null) return Array.Empty<string>();
            var arr = new string[pids.Count];
            for (int i = 0; i < pids.Count; i++)
                arr[i] = pids[i].ToString(CultureInfo.InvariantCulture);
            return arr;
        }

        /// <summary>
        /// Rewind-to-Staging (Phase 4, design §5.1 / §7.2 / §7.19): true iff the
        /// split has at least 2 controllable outputs. A multi-controllable split
        /// is the trigger for writing a <see cref="RewindPoint"/>.
        /// </summary>
        internal static bool IsMultiControllableSplit(int controllableCount) => controllableCount >= 2;
    }

    /// <summary>
    /// Capture-time snapshot of a live vessel's identity fields. Test seam for
    /// <see cref="RewindPointAuthor"/>: the deferred body only needs the vessel's
    /// <c>persistentId</c> and its root part's <c>persistentId</c> to build
    /// <see cref="RewindPoint.PidSlotMap"/> / <see cref="RewindPoint.RootPartPidMap"/>,
    /// so the provider returns this struct instead of a live <c>Vessel</c>.
    /// Production reads both fields from <c>FlightGlobals.Vessels</c>.
    /// </summary>
    internal readonly struct VesselSnapshot
    {
        public readonly uint VesselPersistentId;
        public readonly uint RootPartPersistentId;
        public readonly bool HasRootPart;

        public VesselSnapshot(uint vesselPid, uint rootPartPid, bool hasRootPart)
        {
            VesselPersistentId = vesselPid;
            RootPartPersistentId = rootPartPid;
            HasRootPart = hasRootPart;
        }
    }

    /// <summary>
    /// Test seam for <see cref="SegmentBoundaryLogic.IdentifyControllableChildren"/>
    /// and <see cref="RewindPointAuthor"/>. The default implementation reads
    /// <c>FlightGlobals.Vessels</c>; unit tests install a mock so they can exercise
    /// live-vessel lookup paths without KSP's scene state.
    /// </summary>
    internal interface IFlightGlobalsProvider
    {
        /// <summary>
        /// Returns an identity <see cref="VesselSnapshot"/> for the vessel whose
        /// <c>persistentId</c> equals <paramref name="pid"/>. False when no such
        /// vessel is known. It lets tests drive the RewindPointAuthor capture path
        /// without constructing a live <c>Vessel</c>.
        /// </summary>
        bool TryGetVesselSnapshot(uint pid, out VesselSnapshot snapshot);

        /// <summary>
        /// Returns the currently focused vessel's persistentId, or null when
        /// there is no active vessel/focus signal.
        /// </summary>
        uint? GetActiveVesselPid();
    }

    /// <summary>
    /// Default <see cref="IFlightGlobalsProvider"/>. Reads <c>FlightGlobals.Vessels</c>
    /// via <see cref="FlightRecorder.FindVesselByPid"/>, which is the shared vessel
    /// lookup used across the rest of the mod.
    /// </summary>
    internal sealed class FlightGlobalsProvider : IFlightGlobalsProvider
    {
        public static readonly IFlightGlobalsProvider Default = new FlightGlobalsProvider();

        private FlightGlobalsProvider() { }

        public bool TryGetVesselSnapshot(uint pid, out VesselSnapshot snapshot)
        {
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            if (v == null)
            {
                snapshot = default;
                return false;
            }
            Part root = v.rootPart;
            snapshot = new VesselSnapshot(
                vesselPid: v.persistentId,
                rootPartPid: root != null ? root.persistentId : 0u,
                hasRootPart: root != null);
            return true;
        }

        public uint? GetActiveVesselPid()
        {
            Vessel active = null;
            try { active = BorrowedFocus.FlownVessel(); }
            catch (NullReferenceException) { active = null; }
            catch (TypeInitializationException) { active = null; }
            if (active == null) return null;
            return active.persistentId;
        }
    }
}
