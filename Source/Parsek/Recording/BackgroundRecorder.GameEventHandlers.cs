using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    // Part GameEvent subscriptions: part death, undock, decouple and joint-break handlers that queue background split checks.
    internal partial class BackgroundRecorder
    {
        #region GameEvent Subscriptions

        /// <summary>
        /// Subscribes to GameEvents for discrete part events (onPartDie, onPartJointBreak)
        /// that cannot be captured by per-frame polling. These events fire globally for all
        /// vessels; the handlers check if the part belongs to a background vessel.
        /// </summary>
        internal void SubscribePartEvents()
        {
            if (partEventsSubscribed) return;
            GameEvents.onPartWillDie.Add(OnPartWillDie);
            GameEvents.onPartDie.Add(OnBackgroundPartDie);
            GameEvents.onPartJointBreak.Add(OnBackgroundPartJointBreak);
            GameEvents.onPartUndock.Add(OnBackgroundPartUndock);
            GameEvents.onVesselsUndocking.Add(OnBackgroundVesselsUndocking);
            GameEvents.onPartDeCouple.Add(OnBackgroundPartDeCouple);
            GameEvents.onStageSeparation.Add(OnBackgroundStageSeparation);
            GameEvents.OnExperimentDeployed.Add(OnBackgroundExperimentDeployed);
            partEventsSubscribed = true;
            ParsekLog.Verbose("BgRecorder", "Subscribed to onPartWillDie, onPartDie, onPartJointBreak, onPartUndock, onVesselsUndocking, onPartDeCouple, onStageSeparation and OnExperimentDeployed for background vessels");
        }

        internal void UnsubscribePartEvents()
        {
            if (!partEventsSubscribed) return;
            GameEvents.onPartWillDie.Remove(OnPartWillDie);
            GameEvents.onPartDie.Remove(OnBackgroundPartDie);
            dyingPartVessels.Clear();
            dyingPartVesselsUT = double.NaN;
            GameEvents.onPartJointBreak.Remove(OnBackgroundPartJointBreak);
            GameEvents.onPartUndock.Remove(OnBackgroundPartUndock);
            GameEvents.onVesselsUndocking.Remove(OnBackgroundVesselsUndocking);
            undockOriginByNewPid.Clear();
            kerbalsWhoLeft.Clear();
            GameEvents.onPartDeCouple.Remove(OnBackgroundPartDeCouple);
            GameEvents.onStageSeparation.Remove(OnBackgroundStageSeparation);
            GameEvents.OnExperimentDeployed.Remove(OnBackgroundExperimentDeployed);
            decoupleFireWatch.Clear();
            partEventsSubscribed = false;
            pendingBackgroundUndockPartPid = 0;
            pendingBackgroundUndockUT = double.NaN;
            ParsekLog.Verbose("BgRecorder", "Unsubscribed from onPartWillDie, onPartDie, onPartJointBreak, onPartUndock, onVesselsUndocking, onPartDeCouple, onStageSeparation and OnExperimentDeployed");
        }

        /// <summary>
        /// Notes the vessel of a part stock is about to destroy, before a dying root part takes
        /// the whole vessel with it (<see cref="IsRemovalWithoutExplosion"/>). No log line: the
        /// part's death and the vessel's end each write their own.
        /// </summary>
        private void OnPartWillDie(Part p)
        {
            if (p == null || p.vessel == null) return;
            NotePartWillDie(p.vessel.persistentId, Planetarium.GetUniversalTime());
        }

        internal void NotePartWillDie(uint vesselPid, double ut)
        {
            if (ut != dyingPartVesselsUT)
            {
                dyingPartVessels.Clear();
                dyingPartVesselsUT = ut;
            }
            dyingPartVessels.Add(vesselPid);
        }

        internal bool IsPartOfVesselDyingNow(uint vesselPid, double ut)
        {
            return ut == dyingPartVesselsUT && dyingPartVessels.Contains(vesselPid);
        }

        /// <summary>
        /// Handles part death for background vessels. Looks up the dying part's vessel
        /// in the tree's BackgroundMap; if found and in loaded state, emits a Destroyed
        /// or ParachuteDestroyed event.
        /// </summary>
        internal void OnBackgroundPartDie(Part p)
        {
            if (tree == null) return;
            if (p?.vessel == null)
            {
                ParsekLog.VerboseRateLimited("BgRecorder", "bg-part-die-null",
                    "OnBackgroundPartDie: part or vessel is null");
                return;
            }
            if (GhostMapPresence.IsGhostOrDroneVessel(p.vessel.persistentId)) return;

            uint vesselPid = p.vessel.persistentId;

            // Only handle background vessels (not the active/focused vessel)
            string recordingId;
            if (!tree.BackgroundMap.TryGetValue(vesselPid, out recordingId)) return;

            // Destroyed-recording guard: do not append new part events to a sealed
            // recording. The recording's PartEvents list is part of its terminal
            // payload — appending here after destruction would shift playback events
            // past the identity-loss UT.
            if (IsBackgroundRecordingDestroyed(recordingId))
            {
                ParsekLog.VerboseRateLimited("BgRecorder",
                    $"destroyed-skip.part_die.{vesselPid}",
                    $"OnBackgroundPartDie: skipping destroyed recording pid={vesselPid} rec={recordingId}",
                    60.0);
                return;
            }

            // Must have loaded state (part events only meaningful for loaded vessels)
            BackgroundVesselState state;
            if (!loadedStates.TryGetValue(vesselPid, out state)) return;

            Recording treeRec;
            if (!tree.Recordings.TryGetValue(recordingId, out treeRec)) return;

            bool hasChute = p.FindModuleImplementing<ModuleParachute>() != null;
            bool hasRealChute = PartStatePoller.FindRealChuteModule(p) != null;
            var evtType = JointWeld.DeathEvent(p.persistentId, FlightRecorder.ClassifyPartDeathWithRealChute(
                p.persistentId, hasChute, state.parachuteStates,
                hasRealChute, state.realChuteCanopyStates));

            JointWeld.RecordSlide(p, null, treeRec.PartEvents, Planetarium.GetUniversalTime());
            treeRec.PartEvents.Add(FlightRecorder.BuildDestroyedPartEvent(
                p.persistentId, p.partInfo?.name, Planetarium.GetUniversalTime(), evtType));
            treeRec.MarkFilesDirty();

            ParsekLog.Verbose("BgRecorder",
                $"Part death on background vessel: {evtType} '{p.partInfo?.name}' " +
                $"pid={p.persistentId} vesselPid={vesselPid}");
            RefreshFinalizationCacheForVessel(p.vessel, recordingId, FinalizationCacheOwner.BackgroundLoaded,
                "background_part_die", force: true);
        }

        /// <summary>
        /// An experiment run on a part of a background vessel of the tree: a kerbal on EVA
        /// (the active vessel) running the lander's goo pod from outside. The run is the
        /// lander's, so it goes onto the lander's recording, the way its other part events do.
        /// </summary>
        internal void OnBackgroundExperimentDeployed(ScienceData data)
        {
            if (tree == null || data == null) return;
            Part p = FlightGlobals.FindPartByID(data.container);
            if (p?.vessel == null) return;
            if (GhostMapPresence.IsGhostOrDroneVessel(p.vessel.persistentId)) return;
            uint vesselPid = p.vessel.persistentId;
            if (!tree.BackgroundMap.TryGetValue(vesselPid, out string recordingId)) return;
            if (IsBackgroundRecordingDestroyed(recordingId)) return;
            if (!tree.Recordings.TryGetValue(recordingId, out Recording treeRec)) return;

            PartEvent pe = FlightRecorder.BuildScienceExperimentRunEventForPart(p, data.subjectID);
            treeRec.PartEvents.Add(pe);
            treeRec.MarkFilesDirty();
            ParsekLog.Info("BgRecorder",
                $"Part event on background vessel: ScienceExperimentRun '{pe.partName}' " +
                $"pid={p.persistentId} midx={pe.moduleIndex} situation={(int)pe.value} " +
                $"vesselPid={vesselPid} rec={recordingId} subject='{data.subjectID}' " +
                $"ut={pe.ut.ToString("F2", CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Stock's decoupler fire signal (<c>onStageSeparation</c>, inside the decoupler's own
        /// <c>OnDecouple</c>, after the joint break): the background events waiting on that joint
        /// read fired. The joint-break handler already marked the recording's files dirty in
        /// the same call.
        /// </summary>
        internal void OnBackgroundStageSeparation(EventReport data)
        {
            Part origin = data?.origin;
            if (origin == null || decoupleFireWatch.WaitingCount == 0) return;
            int marked = decoupleFireWatch.MarkFired(origin.persistentId, Planetarium.GetUniversalTime(),
                DecoupleFireWatch.ReadCallScope());
            if (marked > 0)
                ParsekLog.Verbose("BgRecorder",
                    $"Decouple fire recorded on background vessel: decoupler '{origin.partInfo?.name}' " +
                    $"pid={origin.persistentId} events={marked}");
        }

        /// <summary>
        /// Notes a docking-port undock on a background vessel. A player reaches this by
        /// clicking Undock on a docked vessel from EVA (ModuleDockingNode.Undock is
        /// guiActiveUnfocused, externalToEVAOnly, unfocusedRange = 2 m) while the kerbal is
        /// the active vessel and the docked vessel is background-recorded. The joint break
        /// that follows in the same Part.Undock call reads this to stamp SplitCause UNDOCK.
        /// </summary>
        internal void OnBackgroundPartUndock(Part undockedPart)
        {
            if (tree == null || undockedPart?.vessel == null) return;
            uint vesselPid = undockedPart.vessel.persistentId;
            // A piece still held by a separation window joins the background first, so its
            // undock is noted and classed UNDOCK.
            if (!tree.BackgroundMap.ContainsKey(vesselPid))
                EmitSeparationWindowHoldingChild(vesselPid, "held-piece-undock");
            if (!tree.BackgroundMap.ContainsKey(vesselPid)) return;
            NoteBackgroundUndock(undockedPart.persistentId, Planetarium.GetUniversalTime(), partsDockedPair: true);
            ParsekLog.Verbose("BgRecorder",
                $"OnBackgroundPartUndock: docking-port undock on background vessel " +
                $"part='{undockedPart.partInfo?.name}' pid={undockedPart.persistentId} vesselPid={vesselPid}");
        }

        /// <summary>
        /// Notes which vessel left a background vessel in this undock. Stock fires
        /// onVesselsUndocking last in <c>Part.Undock</c> (KSP 1.12.5), with both final pids; a claw's
        /// release (<c>ModuleGrappleNode.Release</c>) comes this way too.
        /// </summary>
        internal void OnBackgroundVesselsUndocking(Vessel oldVessel, Vessel newVessel)
        {
            if (tree == null || oldVessel == null || newVessel == null) return;
            uint oldPid = oldVessel.persistentId;
            uint newPid = newVessel.persistentId;
            if (oldPid == newPid || newPid == 0u || !tree.BackgroundMap.ContainsKey(oldPid)) return;
            undockOriginByNewPid[newPid] = oldPid;
            if (newVessel.isEVA)
                NoteKerbalWhoLeft(oldPid, newPid, newVessel.rootPart?.persistentId ?? 0u, ownBranch: false);
            ParsekLog.Verbose("BgRecorder",
                $"Undock on a background vessel: newPid={newPid} name='{newVessel.vesselName ?? "<unnamed>"}' " +
                $"type={newVessel.vesselType} left vesselPid={oldPid}");
        }

        /// <summary>
        /// Notes a clicked pre-attached docking-port Undock on a background vessel. Stock
        /// routes that Undock through Decouple() and Part.decouple, so no onPartUndock fires;
        /// onPartDeCouple(part) fires first, before the part's attachJoint is destroyed. The
        /// click itself is caught by DockingNodeUndockIntentPatch; staging the same port
        /// never arms it and stays DECOUPLE.
        /// </summary>
        internal void OnBackgroundPartDeCouple(Part decoupledPart)
        {
            if (tree == null || decoupledPart?.vessel == null) return;
            uint vesselPid = decoupledPart.vessel.persistentId;
            if (!tree.BackgroundMap.ContainsKey(vesselPid))
                EmitSeparationWindowHoldingChild(vesselPid, "held-piece-decouple");
            if (!tree.BackgroundMap.ContainsKey(vesselPid)) return;
            double ut = Planetarium.GetUniversalTime();
            if (!DockingPortSeparation.TryConsumePreAttachedUndock(
                    decoupledPart.persistentId, ut, "BgRecorder")) return;
            NoteBackgroundUndock(decoupledPart.persistentId, ut, partsDockedPair: false);
            ParsekLog.Verbose("BgRecorder",
                $"OnBackgroundPartDeCouple: pre-attached docking-port undock on background vessel " +
                $"part='{decoupledPart.partInfo?.name}' pid={decoupledPart.persistentId} vesselPid={vesselPid}");
        }

        internal void NoteBackgroundUndock(uint partPid, double ut, bool partsDockedPair)
        {
            pendingBackgroundUndockPartsDockedPair = partsDockedPair;
            pendingBackgroundUndockPartPid = partPid;
            pendingBackgroundUndockUT = ut;
        }

        /// <summary>
        /// Pure decision: the SplitCause of a background joint break.
        /// A joint that broke under force (breakForce &gt; 0: PartJoint.OnJointBreak, an
        /// overstress or impact) returns "BROKE_OFF", read as "Broke off". It is
        /// checked first because KSP's force path then calls Part.decouple too; the
        /// foreground marks the same break the same way. Otherwise the cause is "UNDOCK" when
        /// an undock note (onPartUndock, or onPartDeCouple of a pre-attached port) named the
        /// joint's child part at the same UT, else "DECOUPLE" (a decoupler, a dying part
        /// shedding its children, or a docking port's "Decouple Node").
        /// </summary>
        internal static string ClassifyBackgroundJointBreakCause(
            uint jointChildPartPid, double jointBreakUT, float breakForce,
            uint pendingUndockPartPid, double pendingUndockUT)
        {
            bool sameUT = pendingUndockUT == jointBreakUT;
            bool undock = pendingUndockPartPid != 0
                && jointChildPartPid == pendingUndockPartPid
                && sameUT;
            bool brokeUnderForce = breakForce > 0f;
            string cause = brokeUnderForce
                ? SegmentBoundaryLogic.BrokeOffSplitCause
                : (undock ? "UNDOCK" : "DECOUPLE");
            ParsekLog.Verbose("BgRecorder",
                $"ClassifyBackgroundJointBreakCause: partPid={jointChildPartPid} " +
                $"breakForce={breakForce.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"pendingUndockPartPid={pendingUndockPartPid} " +
                $"sameUT={(sameUT ? "true" : "false")} => cause={cause ?? "BROKE_OFF"}");
            return cause;
        }

        /// <summary>
        /// Handles part joint breaks for background vessels. Looks up the child part's
        /// vessel in the tree's BackgroundMap; if found and in loaded state, emits a
        /// Decoupled event (with structural-joint and dedup guards).
        /// </summary>
        internal void OnBackgroundPartJointBreak(PartJoint joint, float breakForce)
        {
            if (tree == null) return;
            if (joint?.Child?.vessel == null)
            {
                ParsekLog.VerboseRateLimited("BgRecorder", "bg-joint-break-null",
                    "OnBackgroundPartJointBreak: joint, child, or vessel is null");
                return;
            }

            uint vesselPid = joint.Child.vessel.persistentId;

            // A break whose child is the vessel's root part is not a separation (see
            // FlightRecorder.IsStructuralJointBreak): it must not emit a held piece's window,
            // write a Decoupled event, name a split cause or schedule a split check. Before the
            // window emit below because KSP re-cycles a fresh piece's autostruts right after
            // it splits off.
            if (joint.Child.parent == null)
            {
                LogBackgroundRootPartJointBreakSkip(joint, breakForce, vesselPid);
                return;
            }

            if (JointWeld.HangsAgain)
            {
                JointWeld.LogBreakSkipped("BgRecorder", joint.Child.persistentId, vesselPid);
                return;
            }
            if (DockedEndSwitchCall.IsRunningOn(vesselPid))
            {
                DockedEndSwitchCall.LogJointBreakSkipped("BgRecorder", joint.Child.persistentId, vesselPid);
                return;
            }

            // A piece still held by an open separation window is not a background member
            // yet: emit that window now so the piece's own separation is recorded.
            if (!tree.BackgroundMap.ContainsKey(vesselPid))
                EmitSeparationWindowHoldingChild(vesselPid, "child-separated-again");

            // Only handle background vessels
            string recordingId;
            if (!tree.BackgroundMap.TryGetValue(vesselPid, out recordingId)) return;

            // Destroyed-recording guard: a sealed recording must not accept new
            // joint-break / decouple events after destruction.
            if (IsBackgroundRecordingDestroyed(recordingId))
            {
                ParsekLog.VerboseRateLimited("BgRecorder",
                    $"destroyed-skip.part_joint_break.{vesselPid}",
                    $"OnBackgroundPartJointBreak: skipping destroyed recording pid={vesselPid} rec={recordingId}",
                    60.0);
                return;
            }

            BackgroundVesselState state;
            if (!loadedStates.TryGetValue(vesselPid, out state)) return;

            Recording treeRec;
            if (!tree.Recordings.TryGetValue(recordingId, out treeRec)) return;

            // Skip non-structural joint breaks (same logic as FlightRecorder)
            var childAttachJoint = joint.Child.attachJoint;
            if (!FlightRecorder.IsStructuralJointBreak(
                    joint == childAttachJoint, childAttachJoint != null, childIsRootPart: false))
            {
                ParsekLog.VerboseRateLimited("BgRecorder",
                    $"bg-joint-break-nonstructural-{joint.Child.persistentId}",
                    $"OnBackgroundPartJointBreak: non-structural joint break on " +
                    $"'{joint.Child.partInfo?.name}' pid={joint.Child.persistentId} " +
                    $"vesselPid={vesselPid} (breakForce={breakForce:F1}), skipping");
                return;
            }

            // Skip duplicate decoupled events for the same part
            if (state.decoupledPartIds.Contains(joint.Child.persistentId))
            {
                ParsekLog.VerboseRateLimited("BgRecorder",
                    $"bg-joint-break-dup-{joint.Child.persistentId}",
                    $"OnBackgroundPartJointBreak: duplicate for already-decoupled " +
                    $"'{joint.Child.partInfo?.name}' pid={joint.Child.persistentId} " +
                    $"vesselPid={vesselPid}, skipping");
                return;
            }
            state.decoupledPartIds.Add(joint.Child.persistentId);
            double jointBreakUT = Planetarium.GetUniversalTime();
            string splitCause = ClassifyBackgroundJointBreakCause(
                joint.Child.persistentId, jointBreakUT, breakForce,
                pendingBackgroundUndockPartPid, pendingBackgroundUndockUT);
            uint undockedPortPid = 0u;
            if (splitCause == "UNDOCK")
            {
                if (pendingBackgroundUndockPartsDockedPair)
                    undockedPortPid = joint.Child.persistentId;
                pendingBackgroundUndockPartPid = 0;
                pendingBackgroundUndockUT = double.NaN;
            }

            treeRec.PartEvents.Add(FlightRecorder.BuildDecoupledPartEvent(
                joint.Child.persistentId, joint.Child.partInfo?.name, jointBreakUT));
            decoupleFireWatch.Note(treeRec.PartEvents, treeRec.PartEvents.Count - 1,
                joint.Parent != null ? joint.Parent.persistentId : 0u, DecoupleFireWatch.ReadCallScope());
            treeRec.MarkFilesDirty();

            ParsekLog.Verbose("BgRecorder",
                $"Part joint break on background vessel: Decoupled " +
                $"'{joint.Child.partInfo?.name}' pid={joint.Child.persistentId} " +
                $"vesselPid={vesselPid} breakForce={breakForce:F1} cause={splitCause ?? "BROKE_OFF"}");

            var jointBreakInvolved = new List<Vessel>(2);
            if (joint.Child.vessel != null) jointBreakInvolved.Add(joint.Child.vessel);
            if (joint.Host?.vessel != null && joint.Host.vessel != joint.Child.vessel)
                jointBreakInvolved.Add(joint.Host.vessel);
            AppendStructuralEventSnapshot(
                jointBreakUT, jointBreakInvolved, "JointBreak", preferRootPartSurfacePose: true);

            RefreshFinalizationCacheForVessel(joint.Child.vessel, recordingId, FinalizationCacheOwner.BackgroundLoaded,
                "background_joint_break", force: true);

            // Schedule a deferred split check for this background vessel.
            // KSP needs one frame to finalize vessel splits after joint breaks.
            if (!pendingBackgroundSplitChecks.ContainsKey(vesselPid))
            {
                double branchUT = jointBreakUT;

                // Snapshot all current vessel PIDs so we can identify NEW ones next frame
                var snapshot = new HashSet<uint>();
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel v = FlightGlobals.Vessels[i];
                        if (v == null) continue;
                        if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                        snapshot.Add(v.persistentId);
                    }
                }
                preBreakVesselPidSnapshots[vesselPid] = snapshot;
                TrajectoryPoint? parentBoundaryPoint = joint.Child.vessel != null
                    ? (TrajectoryPoint?)CreateAbsoluteTrajectoryPointFromVessel(
                        joint.Child.vessel, branchUT, preferRootPartSurfacePose: true)
                    : null;
                if (parentBoundaryPoint.HasValue)
                    parentBoundaryPoint = FlightRecorder.ApplyStructuralEventFlag(parentBoundaryPoint.Value);
                pendingBackgroundSplitChecks[vesselPid] = (branchUT, recordingId, parentBoundaryPoint, splitCause, undockedPortPid);

                ParsekLog.Info("BgRecorder",
                    $"Scheduled deferred split check for background vessel: " +
                    $"parentPid={vesselPid} branchUT={branchUT:F1} " +
                    $"preBreakVesselCount={snapshot.Count} cause={splitCause ?? "BROKE_OFF"} " +
                    $"undockedPort={undockedPortPid}");
            }
        }

        /// <summary>
        /// A kerbal put this part back on the ship, so its next separation is a new one and not a
        /// repeat of the joint break his detach raised.
        /// </summary>
        internal void ForgetDetachedPart(uint vesselPid, uint partPid)
        {
            BackgroundVesselState state;
            if (!loadedStates.TryGetValue(vesselPid, out state)) return;
            if (state.decoupledPartIds.Remove(partPid))
                ParsekLog.Verbose("BgRecorder",
                    $"Part back on background vessel: pid={partPid} vesselPid={vesselPid}, " +
                    "its next separation counts again");
        }

        /// <summary>
        /// One Verbose line per skipped root-part joint break on a vessel this recorder tracks
        /// (a background member or a piece an open separation window holds). A break on any
        /// other vessel (the active one logs its own) is skipped silently.
        /// </summary>
        private void LogBackgroundRootPartJointBreakSkip(PartJoint joint, float breakForce, uint vesselPid)
        {
            uint holderPid;
            bool controlled;
            bool tracked = tree.BackgroundMap.ContainsKey(vesselPid)
                || TryFindSeparationWindowHolding(vesselPid, out holderPid, out controlled);
            if (!tracked) return;
            ParsekLog.Verbose("BgRecorder",
                $"OnBackgroundPartJointBreak: joint break on the vessel's root part " +
                $"'{joint.Child.partInfo?.name}' pid={joint.Child.persistentId} vesselPid={vesselPid} " +
                $"breakForce={breakForce.ToString("F1", CultureInfo.InvariantCulture)}, skipping " +
                $"(reason=root-part: the root has no parent to separate from)");
        }

        #endregion
    }
}
