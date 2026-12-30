using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Reads the live game for <see cref="VesselEndCaptureDecision"/> when stock destroys a vessel
    /// (plan R3E-13), picks the committed recordings it ends and says which losses Parsek makes good
    /// itself. Only the patch calls in here, so the ledger and the scenario do not come to depend on
    /// the flight scene through it.
    /// </summary>
    internal static class VesselEndCapture
    {
        /// <summary>
        /// What is known of <paramref name="vessel"/> before stock's <c>Vessel.Die</c> runs, or null
        /// when it is dead already. Read before the body, because the recorders let go of the
        /// vessel inside it (<c>onVesselWillDestroy</c>). Never inlined: Harmony compiles the
        /// patched method with its patches, and these are Unity and scene reads.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static VesselEndFacts Gather(Vessel vessel)
        {
            if (vessel.state == Vessel.State.DEAD)
                return null;
            uint pid = vessel.persistentId;
            ParsekScenario scenario = ParsekScenario.Instance;
            return new VesselEndFacts
            {
                Pid = pid,
                LaunchGuid = vessel.id != Guid.Empty ? vessel.id.ToString("N") : null,
                Name = vessel.vesselName,
                Type = vessel.vesselType,
                UT = Planetarium.GetUniversalTime(),
                GhostOrDrone = GhostMapPresence.IsGhostOrDroneVessel(pid),
                Rewinding = RewindContext.IsRewinding,
                ParsekRemoval = RemovedReplayFlags.ParsekRemovalInProgress
                    || GameStateRecorder.SuppressCrewEvents
                    || ParsekRemovalContractGuard.IsParsekRemoval(vessel, vessel.id),
                ReFlySession = RewindInvokeContext.Pending
                    || (!ReferenceEquals(null, scenario) && scenario.ActiveReFlySessionMarker != null),
                RecordedNow = IsRecordedNow(ParsekFlight.Instance, pid),
            };
        }

        /// <summary>
        /// Stock's <c>Vessel.Die</c> ran to its end for the vessel of <paramref name="facts"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Report(Vessel vessel, VesselEndFacts facts)
        {
            // Another mod's prefix may have kept the vessel alive by skipping the body.
            if (vessel.state != Vessel.State.DEAD)
                return;
            facts.PieceStands = ParsekFlight.Instance?.policy?.ShipLosses?.PieceStands(facts.Pid, facts.LaunchGuid) == true;
            OnVesselEnded(facts, VesselEndCause.Destroyed,
                owner => IsPutBackAfterLoss(owner, facts.Pid, PlaybackScopeTracker.IsHistoricalNeverReplayed(
                    owner.RecordingId, facts.UT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(owner))));
        }

        /// <summary>
        /// The destruction twin of <see cref="LedgerOrchestrator.OnRealVesselTerminated"/>, in a race save only
        /// (<see cref="FactCapture.Armed"/>): a vessel stock destroyed outside any recording. One
        /// <see cref="GameActionType.VesselEnded"/> row per committed recording the vessel
        /// continues, unless <see cref="VesselEndCaptureDecision"/> says no. The row moves no pool,
        /// so nothing is recalculated. A loss main files itself
        /// (<see cref="GameActionType.VesselDestroyed"/>, written before this runs) gets no second
        /// row, which leaves the ones main reads as a spawn death that is not made good. <paramref name="parsekPutsItBack"/> answers whether Parsek
        /// spawns that recording's vessel again after this loss.
        /// </summary>
        /// <returns>Rows written.</returns>
        internal static int OnVesselEnded(
            VesselEndFacts facts, VesselEndCause cause, Func<Recording, bool> parsekPutsItBack)
        {
            if (!FactCapture.Armed || facts == null)
                return 0;
            var ic = CultureInfo.InvariantCulture;
            string what = "vessel='" + (facts.Name ?? "(null)") + "' pid=" + facts.Pid.ToString(ic)
                + " type=" + facts.Type + " ut=" + facts.UT.ToString("F1", ic) + " cause=" + cause;
            string skip = VesselEndCaptureDecision.VesselSkipReason(facts);
            if (skip != null)
            {
                ParsekLog.VerboseRateLimited(FactCapture.Tag, "vessel-end-skip|" + skip,
                    "Vessel end not recorded: " + what + " reason=" + skip);
                return 0;
            }

            LedgerOrchestrator.Initialize();

            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            List<Recording> owners = CrewRecoveryReservationClose.SelectOwnerRecordings(
                ers, facts.Pid, facts.LaunchGuid, facts.UT);
            if (owners.Count == 0)
            {
                ParsekLog.VerboseRateLimited(FactCapture.Tag, "vessel-end-skip|no-owner",
                    "Vessel end not recorded: " + what + " reason=no-committed-recording");
                return 0;
            }

            int written = 0;
            for (int i = 0; i < owners.Count; i++)
            {
                Recording owner = owners[i];
                string ownerSkip = VesselEndCaptureDecision.OwnerSkipReason(owner, facts, ers,
                    EffectiveState.ComputeELS(), GameStateStore.Events, parsekPutsItBack != null && parsekPutsItBack(owner));
                if (ownerSkip != null)
                {
                    ParsekLog.Info(FactCapture.Tag, "Vessel end not recorded: " + what + " recordingId=" + owner.RecordingId
                        + " reason=" + ownerSkip);
                    continue;
                }
                LedgerOrchestrator.AddVesselEndedRow(facts.UT, owner.RecordingId, facts.Name, cause);
                written++;
                ParsekLog.Info(FactCapture.Tag, "Vessel end recorded: " + what + " recordingId=" + owner.RecordingId
                    + " terminal=" + (owner.TerminalStateValue.HasValue ? owner.TerminalStateValue.Value.ToString() : "<none>"));
            }
            return written;
        }

        /// <summary>The same of the live flight scene; false in every other.</summary>
        internal static bool IsRecordedNow(ParsekFlight flight, uint pid)
        {
            if (ReferenceEquals(null, flight))
                return false;
            return ParsekFlight.restoringActiveTree
                || IsRecordedNow(pid, RecordedPid(flight.recorder), RecordedPid(flight.pendingSplitRecorder),
                    flight.activeTree);
        }

        private static uint RecordedPid(FlightRecorder recorder)
        {
            return recorder != null && recorder.IsRecording ? recorder.RecordingVesselId : 0u;
        }

        /// <summary>
        /// Pure: a recorder runs on the vessel, or the live tree's active or background recording
        /// is of it. The active recording counts with its recorder stopped too: a crash stops the
        /// recorder part by part, before the root part takes the vessel with it.
        /// </summary>
        internal static bool IsRecordedNow(uint pid, uint recorderPid, uint parkedPid, RecordingTree activeTree)
        {
            if (pid == 0)
                return false;
            if (pid == recorderPid || pid == parkedPid)
                return true;
            if (activeTree == null)
                return false;
            if (activeTree.BackgroundMap != null && activeTree.BackgroundMap.ContainsKey(pid))
                return true;
            return !string.IsNullOrEmpty(activeTree.ActiveRecordingId)
                && activeTree.Recordings.TryGetValue(activeTree.ActiveRecordingId, out Recording active)
                && active != null && active.VesselPersistentId == pid;
        }

        /// <summary>
        /// Pure: Parsek spawns this recording's vessel again after the loss of
        /// <paramref name="lostPid"/>, so the leftover still stands. The rule is that of
        /// <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/>, read one loss ahead: a claimed
        /// spawn is put back until its deaths reach the cap, but never one in orbit, never one a
        /// later recording took over, and only while the recording is in replay scope
        /// (<paramref name="historical"/> false: the player rewound to before it).
        /// </summary>
        internal static bool IsPutBackAfterLoss(Recording rec, uint lostPid, bool historical)
        {
            if (historical || rec.SpawnedVesselPersistentId != lostPid
                || !GhostPlaybackLogic.ShouldCheckForSpawnDeath(
                    rec.VesselSpawned, rec.SpawnedVesselPersistentId, rec.SpawnAbandoned))
                return false;
            if (!string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId))
                return false;
            if ((rec.TerminalStateValue == TerminalState.Orbiting && VesselSpawner.HasRecordedTerminalOrbit(rec))
                || Recording.IsEscapeTrajectoryTerminal(rec))
                return false;
            return !VesselSpawner.ShouldAbandonSpawnDeathLoop(
                rec.SpawnDeathCount + 1, VesselSpawner.MaxSpawnDeathCycles);
        }
    }
}
