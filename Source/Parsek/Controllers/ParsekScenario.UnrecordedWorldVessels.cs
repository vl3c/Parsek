using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// Installs the unrecorded departures the loaded node carries when the policy cell says
        /// the save owns them (a cold load). See <see cref="LoadStateCategory.UnrecordedDepartures"/>.
        /// </summary>
        private static void LoadUnrecordedDepartures(ConfigNode node, LoadKind kind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.UnrecordedDepartures);
            if (decision.Action == LoadReconcileAction.Save)
            {
                UnrecordedDepartures.Replace(UnrecordedDepartures.LoadFrom(node),
                    UnrecordedDepartures.LoadAbsorptionsFrom(node), "load " + kind);
                return;
            }
            ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Load ({0}): unrecorded departures kept from memory ({1}): departures={2} absorptions={3}",
                kind, decision.Action, UnrecordedDepartures.Count, UnrecordedDepartures.Absorptions.Count));
        }

        /// <summary>
        /// A stock revert (the policy cell's <see cref="LoadReconcileAction.MemoryUndoRevertedFlight"/>)
        /// puts the departures back to the set its target held at the flight entry: the reverted
        /// flight's departures, like its untagged ledger rows, never happened, and every older
        /// one stays whatever its UT, as the ledger keeps the rows its target held (owner ruling
        /// O2, <see cref="PruneRevertedFlightLedgerRows"/>).
        /// </summary>
        internal static void ReconcileUnrecordedDeparturesAtLoad(
            LoadKind kind, double loadedWorldUT, RevertKind revertKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.Decide(kind, LoadStateCategory.UnrecordedDepartures);
            if (decision.Action != LoadReconcileAction.MemoryUndoRevertedFlight)
                return;
            UnrecordedDepartures.RevertToFlightEntry(
                revertKind == RevertKind.Prelaunch, loadedWorldUT, "load " + kind + " " + revertKind);
        }

        // ---- departure writers ----

        /// <summary>The player recovered or terminated an unloaded vessel, or stock recovered one.</summary>
        internal static void NoteUnrecordedProtoDeparture(ProtoVessel pv, string kind, string source)
        {
            if (pv == null)
                return;
            try
            {
                string guid = VesselLaunchIdentity.ReadLaunchGuid(pv);
                NoteUnrecordedDeparture(pv.persistentId, guid, pv.vesselName, pv.vesselType.ToString(),
                    vesselInstance: null, vesselId: pv.vesselID, kind: kind, source: source,
                    partUIds: CollectPartUIds(null, pv),
                    crewLost: string.Equals(kind, UnrecordedDepartures.KindTerminated, StringComparison.Ordinal)
                        ? CrewAboard(null, pv) : null);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Unrecorded departure not recorded ({source}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// A vessel is about to be destroyed, in flight or outside it, or a clock jump made outside
        /// flight has just lost it (<c>TimeJumpManager.ApplyShipLoss</c>, with the clock at the
        /// loss). An asteroid or comet nobody tracks is left out: stock's spawner expires it by the
        /// lifetime its own save node carries, so a restored world loses it again by itself.
        /// </summary>
        internal static void NoteUnrecordedVesselDestroyed(Vessel v, string source)
        {
            if (v == null)
                return;
            try
            {
                if (v.vesselType == VesselType.SpaceObject && v.DiscoveryInfo != null
                    && !v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.StateVectors))
                {
                    ParsekLog.VerboseRateLimited(UnrecordedDepartures.Tag, "departure-skip-untracked-space-object",
                        string.Format(CultureInfo.InvariantCulture,
                            "Departure of pid={0} ('{1}') destroyed ({2}) not noted: untracked-space-object",
                            v.persistentId, v.vesselName ?? "", source ?? "?"));
                    return;
                }
                string guid = v.id != Guid.Empty ? v.id.ToString("N", CultureInfo.InvariantCulture) : null;
                NoteUnrecordedDeparture(v.persistentId, guid, v.vesselName, v.vesselType.ToString(),
                    vesselInstance: v, vesselId: v.id, kind: UnrecordedDepartures.KindDestroyed, source: source,
                    partUIds: CollectPartUIds(v, v.protoVessel), crewLost: CrewAboard(v, null));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Unrecorded departure not recorded ({source}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>The kerbals aboard a departing vessel. A crew that can't be read costs its names,
        /// never the departure.</summary>
        private static List<string> CrewAboard(Vessel v, ProtoVessel pv)
        {
            var names = new List<string>();
            try
            {
                List<ProtoCrewMember> crew = v != null ? v.GetVesselCrew() : pv.GetVesselCrew();
                for (int i = 0; crew != null && i < crew.Count; i++)
                    if (crew[i] != null) names.Add(crew[i].name);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Crew of a departing vessel not read: {ex.GetType().Name}: {ex.Message}");
            }
            return names;
        }

        /// <summary>The part flightIDs of a departing vessel: its loaded parts, else its proto parts.</summary>
        private static HashSet<uint> CollectPartUIds(Vessel v, ProtoVessel pv)
        {
            var uids = new HashSet<uint>();
            List<Part> parts = v != null ? v.parts : null;
            for (int i = 0; parts != null && i < parts.Count; i++)
                if (parts[i] != null && parts[i].flightID != 0u)
                    uids.Add(parts[i].flightID);
            if (uids.Count == 0 && pv != null && pv.protoPartSnapshots != null)
                for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
                    if (pv.protoPartSnapshots[i] != null && pv.protoPartSnapshots[i].flightID != 0u)
                        uids.Add(pv.protoPartSnapshots[i].flightID);
            return uids;
        }

        /// <summary>
        /// Live: is (<paramref name="pid"/>, <paramref name="guid"/>) a vessel of its own in the
        /// current world (a loaded or unloaded vessel, or a ProtoVessel of the flight state)?
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsOwnVesselInWorld(uint pid, string guid)
        {
            string g = VesselLaunchIdentity.NormalizeGuid(guid);
            if (pid == 0u || g == null)
                return false;
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.persistentId != pid || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                if (string.Equals(v.id.ToString("N", CultureInfo.InvariantCulture), g, StringComparison.Ordinal))
                    return true;
            }
            List<ProtoVessel> protos = HighLogic.CurrentGame != null && HighLogic.CurrentGame.flightState != null
                ? HighLogic.CurrentGame.flightState.protoVessels : null;
            for (int i = 0; protos != null && i < protos.Count; i++)
            {
                ProtoVessel pv = protos[i];
                if (pv == null || pv.persistentId != pid || GhostMapPresence.IsGhostOrDroneVessel(pv.persistentId))
                    continue;
                if (string.Equals(VesselLaunchIdentity.NormalizeGuid(VesselLaunchIdentity.ReadLaunchGuid(pv)), g,
                        StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static void NoteUnrecordedDeparture(
            uint pid, string guid, string name, string typeName, object vesselInstance, Guid vesselId,
            string kind, string source, ICollection<uint> partUIds, IReadOnlyList<string> crewLost)
        {
            bool parsekRemoving = IsParsekRemovingVessel(vesselInstance, vesselId);
            NoteDepartureCore(pid, guid, name, typeName, kind, source,
                GhostMapPresence.IsGhostOrDroneVessel(pid), RewindContext.IsRewinding, parsekRemoving,
                Planetarium.GetUniversalTime(), partUIds, IsOwnVesselInWorld, IsFreshSpawnNow,
                ParsekFlight.Instance?.policy?.ShipLosses, crewLost: crewLost);
        }

        /// <summary>Is Parsek itself taking this vessel (null: unknown) out of the world?</summary>
        internal static bool IsParsekRemovingVessel(object vesselInstance, Guid vesselId)
            => RemovedReplayFlags.ParsekRemovalInProgress
                || GameStateRecorder.SuppressCrewEvents
                || (vesselInstance != null && ParsekRemovalContractGuard.IsParsekRemoval(vesselInstance, vesselId));

        /// <summary>
        /// Live <c>isFreshSpawn</c>: <see cref="ParsekPlaybackPolicy.IsFreshSpawn"/> of the running
        /// flight, <see cref="PutBackShips.IsFresh(uint, double)"/> outside flight.
        /// </summary>
        internal static bool IsFreshSpawnNow(uint pid, double ut)
        {
            ParsekPlaybackPolicy policy = ParsekFlight.Instance?.policy;
            return policy != null ? policy.IsFreshSpawn(pid, ut) : PutBackShips.IsFresh(pid, ut);
        }

        /// <summary>
        /// The departure of one vessel at <paramref name="ut"/>, and of every ship a dock absorbed
        /// whose root part is among <paramref name="departingPartUIds"/> and that is no vessel of
        /// its own in the world (<paramref name="isOwnVesselInWorld"/>), each judged as its own
        /// vessel (skip reasons, the recorded predicate). An absorption whose ship's departure is
        /// then noted is pruned. <paramref name="isFreshSpawn"/> is
        /// <see cref="NoteRecordedVesselLost"/>'s; null means no vessel is one.
        /// <paramref name="losses"/> is the running flight's; null outside flight.
        /// <paramref name="crewLost"/>: who is aboard a vessel that is destroyed or terminated; stock
        /// reports its end before it takes the crew. Null for a recovery.
        /// </summary>
        internal static void NoteDepartureCore(
            uint pid, string guid, string name, string typeName, string kind, string source,
            bool ghost, bool rewinding, bool parsekRemoving, double ut,
            ICollection<uint> departingPartUIds, Func<uint, string, bool> isOwnVesselInWorld,
            Func<uint, double, bool> isFreshSpawn = null, RecordedShipLosses losses = null,
            Func<ICollection<uint>, uint, bool> anyPartStands = null, IReadOnlyList<string> crewLost = null)
        {
            anyPartStands = anyPartStands ?? DamagedShips.AnyPartStandsInWorld;
            Func<uint, string, bool> isRecorded = null;
            NoteOneDeparture(pid, guid, name, typeName, kind, source, ghost, rewinding, parsekRemoving, ut,
                isFreshSpawn, losses, pid, crewLost, ref isRecorded);
            if (ghost || rewinding || parsekRemoving)
                return;

            List<UnrecordedDepartures.Absorption> absorbed = UnrecordedDepartures.SelectAbsorbedLeaving(
                UnrecordedDepartures.Absorptions, pid, guid, departingPartUIds, isOwnVesselInWorld);
            for (int i = 0; i < absorbed.Count; i++)
            {
                UnrecordedDepartures.Absorption a = absorbed[i];
                NoteOneDeparture(a.Pid, a.Guid, a.Name, a.TypeName, kind,
                    (source ?? "?") + ", absorbed into pid=" + pid.ToString(CultureInfo.InvariantCulture),
                    GhostMapPresence.IsGhostOrDroneVessel(a.Pid), rewinding, false, ut,
                    isFreshSpawn, losses, pid, crewLost, ref isRecorded);
            }
            UnrecordedDepartures.PruneDepartedAbsorptions("departure of pid=" + pid.ToString(CultureInfo.InvariantCulture));

            // A flight settles its damaged ships every frame. Outside flight a piece leaves only
            // through here: destroyed, recovered or terminated.
            if (losses == null && DamagedShips.Any)
                DamagedShips.Settle(ut, parts => anyPartStands(parts, pid),
                    (ship, lostUT) => NoteDamagedShipLost(ship, lostUT, crewLost));
        }

        private static void NoteOneDeparture(
            uint pid, string guid, string name, string typeName, string kind, string source,
            bool ghost, bool rewinding, bool parsekRemoving, double ut,
            Func<uint, double, bool> isFreshSpawn, RecordedShipLosses losses, uint leavingPid,
            IReadOnlyList<string> crewLost, ref Func<uint, string, bool> isRecorded)
        {
            string skip = UnrecordedDepartures.SkipReason(pid, guid, typeName, ghost, rewinding, parsekRemoving,
                recorded: false);
            if (skip != null)
            {
                // A crash cascade reports many vessels in one frame: one line per vessel and reason.
                ParsekLog.VerboseRateLimited(UnrecordedDepartures.Tag,
                    "departure-skip-" + skip + "-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Departure of pid={0} ('{1}') {2} ({3}) not noted: {4}",
                        pid, name ?? "", kind, source ?? "?", skip));
                return;
            }
            if (isRecorded == null)
                isRecorded = BuildLiveRecordedPredicate();
            if (isRecorded(pid, guid))
            {
                if (string.Equals(kind, UnrecordedDepartures.KindDestroyed, StringComparison.Ordinal))
                {
                    NoteRecordedVesselLost(pid, guid, name, typeName, ut, source, isFreshSpawn,
                        () => losses != null && losses.HoldWhilePieceStands(leavingPid,
                            new DamagedShip
                            {
                                Pid = pid, Guid = guid, Name = name, TypeName = typeName, Source = source,
                            }, ut),
                        () => losses?.CauseTag(leavingPid, ut), crewLost);
                    return;
                }
                ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Departure of pid={0} ('{1}') {2} ({3}) not noted: a recording covers it, the ledger owns it",
                    pid, name ?? "", kind, source ?? "?"));
                return;
            }
            UnrecordedDepartures.Record(new UnrecordedDepartures.Entry
            {
                Pid = pid,
                Guid = guid,
                Name = name,
                UT = ut,
                Kind = kind,
            });
        }

        /// <summary>
        /// A ship a committed recording left in the world is destroyed at <paramref name="ut"/>:
        /// one <see cref="GameStateEventType.VesselDestroyed"/> event per recording it continues
        /// (<see cref="CrewRecoveryReservationClose.SelectOwnerRecordings"/>, the pick of the
        /// recovery and termination rows), tagged to the recording of the flight's ship that did it
        /// (<paramref name="causeTag"/>), else to the recording the player controls, else to a
        /// flight awaiting its merge; that flight's commit turns it into the row that keeps the ship
        /// destroyed. With no flight at all, the row is written at once, except in a Re-Fly
        /// session, which would leave it behind on a discard.
        /// No loss: a ship a piece of which stands (<paramref name="pieceStands"/>), a ship the
        /// running flight records itself (its recording ends Destroyed), a placed ground part, a
        /// debris recording, an ending that left no ship, and a ship Parsek put back that
        /// <paramref name="isFreshSpawn"/> names (pid, UT): that is a spawn death, retried by
        /// <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/>. It is one for every flight that
        /// recorded the ship, whichever of them put it back, and it leaves no damaged ship behind.
        /// The event carries who died with the ship (<paramref name="crewAboard"/> and whoever died in
        /// a part that went first) and the respawn setting of the moment, which ends the crew's holds.
        /// </summary>
        private static void NoteRecordedVesselLost(
            uint pid, string guid, string name, string typeName, double ut, string source,
            Func<uint, double, bool> isFreshSpawn, Func<bool> pieceStands, Func<string> causeTag,
            IReadOnlyList<string> crewAboard, Func<Recording, double, bool> lossSaved = null)
        {
            string skip = typeName != null && typeName.StartsWith("Deployed", StringComparison.Ordinal)
                ? "type-" + typeName
                : GameStateRecorder.IsLiveFlightVessel(pid) ? "the running flight records it" : null;
            IReadOnlyList<Recording> effective = skip == null ? EffectiveState.ComputeERS() : null;
            List<Recording> owners = skip == null
                ? CrewRecoveryReservationClose.SelectOwnerRecordings(effective, pid, guid, ut,
                    VesselLaunchIdentity.LiveVesselIsShipOfRecording)
                : new List<Recording>();
            bool spawnDeath = owners.Count > 0 && isFreshSpawn != null
                && effective.Any(r => r != null && r.VesselSpawned && r.SpawnedVesselPersistentId == pid)
                && isFreshSpawn(pid, ut);
            if (skip == null && owners.Count == 0)
                skip = "no committed recording that ended by then left it";
            for (int i = 0; i < owners.Count; i++)
            {
                Recording owner = owners[i];
                string ownerSkip = owner.IsDebris ? "debris"
                    : !ResurrectionRetirementEligibility.VesselOutlivedTerminal(owner.TerminalStateValue)
                        ? "its recording left no ship"
                    : spawnDeath ? "spawn death"
                    : lossSaved != null && lossSaved(owner, ut) ? "its loss is saved already"
                    : pieceStands != null && pieceStands()
                        ? "damaged only, a piece with crew or a command part stands" : null;
                string written = null;
                if (ownerSkip == null)
                {
                    bool policyRead = KerbalsModule.TryReadStockCrewRespawnPolicy(
                        out bool crewRespawns, out double crewRespawnSeconds);
                    string lostCrew = policyRead
                        ? KerbalsModule.LostCrewNames(owner, crewAboard, KerbalsModule.IsLostInRoster) : null;
                    GameStateEvent evt = GameStateEventConverter.BuildVesselDestroyedEvent(
                        ut, owner.RecordingId, pid, guid, name,
                        policyRead ? crewRespawns : (bool?)null, crewRespawnSeconds, lostCrew);
                    evt.recordingId = causeTag() ?? RecordedShipLosses.TagOfFlightAwaitingMerge();
                    GameStateRecorder.Emit(ref evt, "VesselDestroyed");
                    written = FileShipEvent(evt) + (policyRead
                        ? $" crewRespawn={crewRespawns} timer={crewRespawnSeconds.ToString("R", CultureInfo.InvariantCulture)} lostCrew=[{lostCrew}]"
                        : " crewRespawn=(not readable)");
                }
                ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recorded ship destroyed: pid={0} ('{1}') guid={2} ut={3:F1} rec={4} putBack={5} ({6}): {7}",
                    pid, name ?? "", guid ?? "(none)", ut, owner.RecordingId, owner.VesselSpawned,
                    source ?? "?", ownerSkip != null ? "not noted: " + ownerSkip : written));
            }
            if (skip != null)
                ParsekLog.VerboseRateLimited(UnrecordedDepartures.Tag,
                    "recorded-loss-skip-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Recorded ship destroyed: pid={0} ('{1}') ut={2:F1} ({3}) not noted: {4}",
                        pid, name ?? "", ut, source ?? "?", skip));
        }

        /// <summary>
        /// The committed recordings whose ship lost parts at <paramref name="ut"/>: those
        /// <see cref="NoteRecordedVesselLost"/> would file its loss under, skipped for the same
        /// reasons. <paramref name="skip"/>: why there is none, null when there is.
        /// </summary>
        internal static List<Recording> OwnersOfHitShip(
            uint pid, string guid, double ut, Func<uint, double, bool> isFreshSpawn, out string skip)
        {
            IReadOnlyList<Recording> effective = EffectiveState.ComputeERS();
            List<Recording> owners = CrewRecoveryReservationClose.SelectOwnerRecordings(effective, pid, guid, ut,
                VesselLaunchIdentity.LiveVesselIsShipOfRecording);
            skip = owners.Count == 0 ? "no committed recording that ended by then left it" : null;
            if (skip == null && owners.RemoveAll(o => o.IsDebris) > 0 && owners.Count == 0)
                skip = "debris";
            if (skip == null && owners.RemoveAll(o =>
                    !ResurrectionRetirementEligibility.VesselOutlivedTerminal(o.TerminalStateValue)) > 0
                && owners.Count == 0)
                skip = "its recording left no ship";
            if (skip == null && isFreshSpawn != null
                && effective.Any(r => r != null && r.VesselSpawned && r.SpawnedVesselPersistentId == pid)
                && isFreshSpawn(pid, ut))
                skip = RecordedShipDamage.FreshSpawnSkip;
            return owners;
        }

        /// <summary>
        /// A ship a committed recording left in the world has lost <paramref name="parts"/> and stands
        /// on: one <see cref="GameStateEventType.VesselDamaged"/> event per recording it continues, at
        /// the UT of the first lost part, filed like a loss (<see cref="NoteRecordedVesselLost"/>). It
        /// names those of <paramref name="crewAboard"/>, the kerbals in the lost parts, who died.
        /// </summary>
        internal static void NoteRecordedVesselDamaged(ShipHit hit, List<uint> parts, List<string> crewAboard)
        {
            List<uint> lostPartUids = RecordedShipDamage.WithOriginals(parts, SpawnIdentityMap.OriginalPartUid);
            bool policyRead = KerbalsModule.TryReadStockCrewRespawnPolicy(
                out bool crewRespawns, out double crewRespawnSeconds);
            string lostCrew = policyRead ? string.Join("|", crewAboard.Where(KerbalsModule.IsLostInRoster)) : null;
            for (int i = 0; i < hit.Owners.Count; i++)
            {
                GameStateEvent evt = GameStateEventConverter.BuildVesselDamagedEvent(
                    hit.UT, hit.Owners[i].RecordingId, hit.Pid, hit.Guid, hit.Name, lostPartUids,
                    policyRead ? crewRespawns : (bool?)null, crewRespawnSeconds, lostCrew);
                evt.recordingId = hit.FlightId;
                GameStateRecorder.Emit(ref evt, "VesselDamaged");
                string written = FileShipEvent(evt);
                ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recorded ship damaged: pid={0} ('{1}') guid={2} ut={3:F1} rec={4} putBack={5}: {6} " +
                    "lostParts={7} uids={8} lostCrew=[{9}] crewRespawn={10}",
                    hit.Pid, hit.Name ?? "", hit.Guid ?? "(none)", hit.UT, hit.Owners[i].RecordingId,
                    hit.Owners[i].VesselSpawned, written, parts.Count, lostPartUids.Count, lostCrew ?? "",
                    policyRead ? crewRespawns.ToString() : "(not readable)"));
            }
        }

        /// <summary>
        /// The parts gathered so far become events before a commit converts the flight's, before a
        /// save and before the scene goes (<see cref="RecordedShipLosses.FlushDamage"/>).
        /// </summary>
        internal static void FlushRecordedShipDamage(string reason)
            => ParsekFlight.Instance?.policy?.ShipLosses.FlushDamage(reason);

        /// <summary>
        /// The row at once for a loss or damage no flight records; a flight's is filed by its commit.
        /// Says which, for the log.
        /// </summary>
        private static string FileShipEvent(GameStateEvent evt)
        {
            if (!GameStateRecorder.ShouldForwardDirectLedgerEvent(
                    evt.recordingId, GameStateRecorder.HasClaimingLiveRecorder()))
                return "event of flight " + (evt.recordingId ?? "");
            if (Instance?.ActiveReFlySessionMarker != null)
                return "no row: Re-Fly session, nothing recording";
            LedgerOrchestrator.OnUnrecordedFlightDestroyedVessel(evt);
            return "row, nothing recording";
        }

        /// <summary>The last piece of a damaged ship is gone too: the ship is lost now.</summary>
        internal static void NoteDamagedShipLost(DamagedShip ship, double ut) => NoteDamagedShipLost(ship, ut, null);

        private static void NoteDamagedShipLost(DamagedShip ship, double ut, IReadOnlyList<string> crewLost)
            => NoteRecordedVesselLost(ship.Pid, ship.Guid, ship.Name, ship.TypeName, ut,
                (ship.Source ?? "?") + ", its last piece", null, null, () => RecordedShipLosses.TagOf(ship.Cause), crewLost,
                IsLossSavedAlready);

        /// <summary>
        /// Does a saved flight, or none, already have the loss of the ship <paramref name="owner"/> left, by
        /// <paramref name="ut"/>? After a rewind its held piece goes at that very loss. The loss of a flight
        /// that is being flown again does not count: it may not happen.
        /// </summary>
        private static bool IsLossSavedAlready(Recording owner, double ut)
            => EffectiveState.ComputeELS().Any(a => a != null && a.Type == GameActionType.VesselDestroyed
                && a.LostRecordingId == owner.RecordingId && a.UT <= ut
                && !SessionSuppressionState.IsSuppressed(a.RecordingId));

        /// <summary>
        /// <c>onPartCouple</c>, whatever the recorder state: the absorbed vessel now leaves the
        /// world with whatever vessel holds its root part (<see cref="UnrecordedDepartures.RecordAbsorption"/>).
        /// A ghost map vessel on either side is skipped. Never throws.
        /// </summary>
        internal static void NoteUnrecordedDockAbsorption(Vessel absorbed, Vessel dominant)
        {
            if (absorbed == null || dominant == null || ReferenceEquals(absorbed, dominant))
                return;
            try
            {
                if (GhostMapPresence.IsGhostOrDroneVessel(absorbed.persistentId)
                    || GhostMapPresence.IsGhostOrDroneVessel(dominant.persistentId))
                {
                    ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Dock absorption of pid={0} into pid={1} not kept: a ghost map vessel or the camera drone",
                        absorbed.persistentId, dominant.persistentId));
                    return;
                }
                Part root = absorbed.rootPart;
                UnrecordedDepartures.RecordAbsorption(new UnrecordedDepartures.Absorption
                {
                    Pid = absorbed.persistentId,
                    Guid = absorbed.id != Guid.Empty ? absorbed.id.ToString("N", CultureInfo.InvariantCulture) : null,
                    Name = absorbed.vesselName,
                    TypeName = absorbed.vesselType.ToString(),
                    RootPartUId = root != null ? root.flightID : 0u,
                }, dominant.persistentId);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedDepartures.Tag,
                    $"Dock absorption not recorded: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ---- the restored-world pass ----

        /// <summary>
        /// Every recording Parsek holds, committed, pending or live, with its tree's loose
        /// recordings, for the "a recording covers it" predicate.
        /// </summary>
        internal static Func<uint, string, bool> BuildLiveRecordedPredicate()
        {
            List<RecordingTree> trees = VesselNameStore.GatherTrees();
            List<Recording> recordings = RecordingStore.CollectAllCommittedRecordings();
            var seen = new HashSet<Recording>(recordings);
            for (int t = 0; t < trees.Count; t++)
            {
                if (trees[t]?.Recordings == null)
                    continue;
                foreach (Recording r in trees[t].Recordings.Values)
                    if (r != null && seen.Add(r))
                        recordings.Add(r);
            }
            VesselIdentity.Resolution resolution =
                VesselNameStore.ResolveUniverse(trees, VesselNameStore.GatherLoose(trees));
            Func<uint, string, List<Recording>> legsOf = RewindSpawnScope.BuildIdentityLegLookup(resolution, recordings);
            // A guid the resolver reaches (a recording's own, or one its Spawn / Resume / undock
            // link rows reach) needs no pid: a vessel a recording's end spawn made keeps its
            // link row after the load's spawn-state resets zero the spawned pid.
            Func<string, bool> guidResolves = guid => resolution?.ResolveLiveVessel(guid, 0u, null) != null;
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaimsInWindow(
                RecordingStore.CommittedTrees, double.NegativeInfinity, double.PositiveInfinity, null, out int _);
            var claimIds = new List<(uint pid, string guid)>(claims != null ? claims.Count : 0);
            for (int i = 0; claims != null && i < claims.Count; i++)
                if (claims[i] != null)
                    claimIds.Add((claims[i].Pid, claims[i].LaunchGuid));
            var inertNodes = new List<ConfigNode>();
            IReadOnlyList<InertRecordingTrees.Entry> inert = InertRecordingTrees.Entries;
            for (int i = 0; inert != null && i < inert.Count; i++)
            {
                ConfigNode[] recs = inert[i]?.Node?.GetNodes("RECORDING");
                for (int k = 0; recs != null && k < recs.Length; k++)
                    inertNodes.Add(recs[k]);
            }
            return UnrecordedWorldVessels.BuildRecordedPredicate(
                legsOf, UnrecordedWorldVessels.CollectRecordedIdentities(recordings, claimIds, inertNodes), guidResolves);
        }

        /// <summary>
        /// The restored-world reconcile for vessels no recording covers (todo
        /// REWIND-RESTORED-WORLD-PHASE-3 part B, owner ruling 2026-12-11 10:25Z), run after the
        /// stale-vessel pass and before the orphaned-crew rescue and the ledger recalc of a plain
        /// rewind, a Re-Fly start and a Discard Re-fly. First the mirror: an unrecorded vessel of
        /// the restored world that left the world (<see cref="UnrecordedDepartures"/>) at or before
        /// <paramref name="landingUT"/> is removed (no ledger row, no payout), one that leaves
        /// after it is held until then. Then the copy: every vessel of the pre-rewind world
        /// (<see cref="PreRewindWorldCapture"/>) no recording covers, that existed by the landing
        /// and that the restored world lacks, comes back as it was just before the rewind, its
        /// identity and crew kept (a kerbal the restored world has elsewhere stays there). One whose place
        /// another vessel has now, or that could not be put back, is held until it can be
        /// (<see cref="RewindVesselHold.HoldForItsPlace"/>).
        /// <paramref name="liveWorld"/>: the Re-Fly start's loaded flight (a copy is spawned, a
        /// hold goes on the session marker); otherwise only the flight state is edited (a Space
        /// Center or editor landing). Returns the number of vessels the world gained or lost.
        /// Never throws.
        /// </summary>
        internal static int ApplyUnrecordedWorldVessels(
            double landingUT, ICollection<uint> excludedPids, bool liveWorld, string context)
        {
            try
            {
                var flightState = HighLogic.CurrentGame?.flightState;
                if (flightState == null || flightState.protoVessels == null
                    || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                {
                    ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Restored-world unrecorded vessels ({0}): skipped (flightState={1} landingUT={2})",
                        context, flightState != null, landingUT.ToString("R", CultureInfo.InvariantCulture)));
                    return 0;
                }
                Func<uint, string, bool> isRecorded = BuildLiveRecordedPredicate();
                return RunUnrecordedWorldHalves(
                    () => ApplyUnrecordedDepartures(
                        flightState.protoVessels, landingUT, excludedPids, isRecorded, liveWorld, context),
                    () => ApplyUnrecordedCopies(
                        flightState, landingUT, excludedPids, isRecorded, liveWorld, context),
                    context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedWorldVessels.Tag, "Restored-world unrecorded vessels (" + context
                    + ") threw (non-fatal): " + ex.GetType().Name + ": " + ex.Message);
                return 0;
            }
        }

        /// <summary>
        /// Runs the two halves of the unrecorded-vessel pass, the departures (remove or hold) and
        /// then the copies, each under its own guard: a throw in one is logged with its own Warn
        /// and the other still runs. Returns the vessels the two halves changed.
        /// </summary>
        internal static int RunUnrecordedWorldHalves(Func<int> departures, Func<int> copies, string context)
        {
            int departed = 0, copied = 0;
            try
            {
                departed = departures != null ? departures() : 0;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedWorldVessels.Tag, "Restored-world unrecorded departures (" + context
                    + ") threw (non-fatal): " + ex.GetType().Name + ": " + ex.Message + "; the copies still run");
            }
            try
            {
                copied = copies != null ? copies() : 0;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(UnrecordedWorldVessels.Tag, "Restored-world unrecorded copies (" + context
                    + ") threw (non-fatal): " + ex.GetType().Name + ": " + ex.Message);
            }
            return departed + copied;
        }

        private static int ApplyUnrecordedDepartures(
            List<ProtoVessel> protoVessels, double landingUT, ICollection<uint> excludedPids,
            Func<uint, string, bool> isRecorded, bool liveWorld, string context)
        {
            List<UnrecordedWorldVessels.DepartureDecision> plan = UnrecordedWorldVessels.ResolveDeparturePlan(
                CollectSurvivingVesselIdentities(protoVessels), excludedPids, landingUT,
                UnrecordedDepartures.Entries, isRecorded, context);
            int removed = 0, notInWorld = 0, failed = 0;
            var holdEntries = new List<ReFlyHoldEntry>();
            for (int i = 0; i < plan.Count; i++)
            {
                UnrecordedWorldVessels.DepartureDecision d = plan[i];
                if (d.Verdict == UnrecordedWorldVessels.DepartureVerdict.HoldUntilDeparture)
                {
                    holdEntries.Add(new ReFlyHoldEntry
                    {
                        Pid = d.Pid,
                        LaunchGuid = d.Guid,
                        FirstClaimUT = d.Departure.UT,
                        Evidence = string.Equals(d.Departure.Kind, UnrecordedDepartures.KindRecovered, StringComparison.Ordinal)
                            ? ReFlyInvokeHold.EvidenceRecovery : ReFlyInvokeHold.EvidenceTerminated,
                    });
                    continue;
                }
                int index = FindHeldProtoVesselIndex(protoVessels, d.Pid, d.Guid);
                if (index < 0)
                {
                    notInWorld++;
                    continue;
                }
                ProtoVessel proto = protoVessels[index];
                Vessel live = liveWorld ? FindLiveStaleWorldVessel(d.Pid, d.Guid) : null;
                try
                {
                    ClaimedVesselRemoval.Remove(new LiveClaimedVesselRemovalTarget(live, proto, protoVessels),
                        "restored-world-unrecorded-departure " + context);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    ParsekLog.Warn(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Restored-world unrecorded vessel ({0}): removing pid={1} threw {2}: {3}; kept",
                        context, d.Pid, ex.GetType().Name, ex.Message));
                }
            }
            int held = ApplyUnrecordedDepartureHolds(protoVessels, holdEntries, landingUT, liveWorld, context);
            if (plan.Count > 0 || UnrecordedDepartures.Count > 0)
                ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Restored-world unrecorded departures ({0}): departures={1} decided={2} removed={3} held={4} " +
                    "notInWorld={5} removeFailed={6} landingUT={7}",
                    context, UnrecordedDepartures.Count, plan.Count, removed, held, notInWorld, failed,
                    landingUT.ToString("F1", CultureInfo.InvariantCulture)));
            return removed + held;
        }

        private static int ApplyUnrecordedDepartureHolds(
            List<ProtoVessel> protoVessels, List<ReFlyHoldEntry> entries, double landingUT, bool liveWorld, string context)
        {
            if (entries.Count == 0)
                return 0;
            if (liveWorld)
            {
                var flight = ParsekFlight.Instance;
                if (object.ReferenceEquals(null, flight))
                {
                    ParsekLog.Warn(UnrecordedWorldVessels.Tag,
                        "Restored-world unrecorded departures (" + context + "): no flight to hold "
                        + entries.Count + " vessel(s) in; they stay");
                    return 0;
                }
                List<ReFlyHoldEntry> heldLive = flight.HoldReFlyInvokeVessels(
                    entries, out int _, out int _, landingUT);
                ReFlySessionMarker marker = Instance?.ActiveReFlySessionMarker;
                if (marker != null)
                {
                    if (marker.InvokeHolds == null)
                        marker.InvokeHolds = new List<ReFlyHoldEntry>();
                    marker.InvokeHolds.AddRange(heldLive);
                }
                return heldLive.Count;
            }
            List<RewindVesselHold.Hold> held = HoldWorldVessels(
                protoVessels, entries, "unrecorded-departure " + context, out int _, out int _, heldAtUT: landingUT);
            RewindVesselHold.AddHolds(held, "unrecorded-departure " + context);
            return held.Count;
        }

        /// <summary>
        /// The ships held out of the restored world, by the rewind and by the running Re-Fly. What stood in the
        /// world before the rewind can be the same ship later, for a piece of a base its wreck, and no recording
        /// need be of it.
        /// </summary>
        internal static List<(uint pid, string guid)> CollectHeldShips()
        {
            var held = new List<(uint pid, string guid)>();
            foreach (RewindVesselHold.Hold hold in RewindVesselHold.Holds)
                if (hold?.Entry != null)
                    held.Add((hold.Entry.Pid, hold.Entry.LaunchGuid));
            List<ReFlyHoldEntry> invoke = Instance?.ActiveReFlySessionMarker?.InvokeHolds;
            for (int i = 0; invoke != null && i < invoke.Count; i++)
                if (invoke[i] != null)
                    held.Add((invoke[i].Pid, invoke[i].LaunchGuid));
            return held;
        }

        private static int ApplyUnrecordedCopies(
            FlightState flightState, double landingUT, ICollection<uint> excludedPids,
            Func<uint, string, bool> isRecorded, bool liveWorld, string context)
        {
            if (!PreRewindWorldCapture.TryGetVessels(out IReadOnlyList<CapturedWorldVessel> captured))
            {
                ParsekLog.Info(UnrecordedWorldVessels.Tag,
                    "Restored-world unrecorded vessels (" + context + "): no pre-rewind vessel capture; nothing copied");
                return 0;
            }
            List<ProtoVessel> protoVessels = flightState.protoVessels;
            List<(uint pid, string guid, IList<string> crew)> worldCrew = ReadVesselCrews(protoVessels);
            var aboard = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < worldCrew.Count; i++)
                for (int k = 0; worldCrew[i].crew != null && k < worldCrew[i].crew.Count; k++)
                    aboard.Add(worldCrew[i].crew[k]);
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            IReadOnlyList<GameAction> effectiveRows = EffectiveState.ComputeELS();
            int withRollout = UnrecordedWorldVessels.StampRolloutEvidence(captured,
                (pid, guid) => LedgerRolloutAdoption.FindRolloutUTForLaunch(effectiveRows, pid, guid));
            List<UnrecordedWorldVessels.SurfacePresence> surface = ReadSurfacePresence(protoVessels);
            ParsekLog.Verbose(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                "Restored-world unrecorded vessels ({0}): creation evidence: captured={1} withRolloutRow={2} " +
                "prelaunch={3} surfaceVessels={4}",
                context, captured.Count, withRollout, UnrecordedWorldVessels.CountPrelaunch(captured), surface.Count));
            UnrecordedWorldVessels.CopyPlan plan = UnrecordedWorldVessels.ResolveCopyPlan(
                captured, CollectSurvivingVesselIdentities(protoVessels), landingUT, isRecorded, excludedPids,
                name => ReadCrewFact(roster, name, aboard.Contains(name), landingUT),
                name => PreRewindWorldCapture.TryGetVesselKerbal(name, out ConfigNode _),
                context, surface, ReadBodyRadiusCore, CollectHeldShips(),
                v => VesselSpawner.FindOrbitBlockerOfCopy(v, protoVessels, captured, landingUT));
            int copied = 0, failed = 0;
            var waiting = new List<RewindVesselHold.Hold>();
            for (int i = 0; i < plan.Decisions.Count; i++)
            {
                UnrecordedWorldVessels.CopyDecision d = plan.Decisions[i];
                if (d.Verdict == UnrecordedWorldVessels.CopyVerdict.AfterLanding && d.Vessel.IsPrelaunch)
                    LedgerRolloutAdoption.DropRolloutOfUnflownShip(d.Vessel.Pid, d.Vessel.Guid, d.Vessel.Name, context);
                if (d.Verdict == UnrecordedWorldVessels.CopyVerdict.BringBack)
                {
                    if (CopyUnrecordedVessel(d, roster, flightState, liveWorld, context))
                    {
                        copied++;
                        continue;
                    }
                    failed++;
                }
                else if (d.Verdict != UnrecordedWorldVessels.CopyVerdict.SpotOccupied)
                    continue;
                // The capture of the world before the rewind is gone when the ship comes back: its kerbals
                // the restored roster lacks are added now, and wait at the complex like those of any held ship.
                for (int k = 0; k < d.CreatedCrew.Count; k++)
                    if (CreateKerbalFromCapture(roster, d.CreatedCrew[k], context))
                        roster[d.CreatedCrew[k]].rosterStatus = ProtoCrewMember.RosterStatus.Available;
                waiting.Add(RewindVesselHold.HoldForItsPlace(d, landingUT, captured));
            }
            RewindVesselHold.AddHolds(waiting, "unrecorded-waits-for-place " + context);
            ParsekLog.Info(UnrecordedWorldVessels.Tag, FormatCopySummary(plan, copied, failed, landingUT, context));
            return copied + waiting.Count;
        }

        internal static string FormatCopySummary(
            UnrecordedWorldVessels.CopyPlan plan, int copied, int failed, double landingUT, string context)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Restored-world unrecorded vessels ({0}): captured={1} copied={2} copyFailed={3} inSave={4} " +
                "recorded={5} afterLanding={6} unknownCreation={7} untrackedSpaceObject={8} debris={9} flag={10} " +
                "ghost={11} noIdentity={12} excluded={13} pidInUse={14} evaKerbalElsewhere={15} landingUT={16} " +
                "parsekSpawn={17} spotOccupied={18} held={19}",
                context, plan.Captured, copied, failed,
                plan.Count(UnrecordedWorldVessels.CopyVerdict.InSave),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Recorded),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.AfterLanding),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.UnknownCreation),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.UntrackedSpaceObject),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Debris),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Flag),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Ghost),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.NoIdentity),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Excluded),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.PidInUse),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.EvaKerbalElsewhere),
                landingUT.ToString("F1", CultureInfo.InvariantCulture),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.ParsekSpawn),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.SpotOccupied),
                plan.Count(UnrecordedWorldVessels.CopyVerdict.Held));
        }

        /// <summary>The vessels of the restored world standing on a surface (landed, splashed
        /// or on a launch site), flags and Parsek ghost map vessels left out.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<UnrecordedWorldVessels.SurfacePresence> ReadSurfacePresence(List<ProtoVessel> protoVessels)
        {
            var result = new List<UnrecordedWorldVessels.SurfacePresence>();
            for (int i = 0; protoVessels != null && i < protoVessels.Count; i++)
            {
                ProtoVessel pv = protoVessels[i];
                if (pv == null || pv.vesselType == VesselType.Flag || UnrecordedWorldVessels.IsGhostName(pv.vesselName))
                    continue;
                if (pv.situation != Vessel.Situations.LANDED && pv.situation != Vessel.Situations.SPLASHED
                    && pv.situation != Vessel.Situations.PRELAUNCH)
                    continue;
                result.Add(new UnrecordedWorldVessels.SurfacePresence
                {
                    Pid = pv.persistentId,
                    Guid = pv.vesselID.ToString(),
                    Name = pv.vesselName,
                    BodyIndex = pv.orbitSnapShot != null ? pv.orbitSnapShot.ReferenceBodyIndex : -1,
                    Latitude = pv.latitude,
                    Longitude = pv.longitude,
                });
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadBodyRadiusCore(int bodyIndex)
        {
            var bodies = FlightGlobals.Bodies;
            if (bodies == null || bodyIndex < 0 || bodyIndex >= bodies.Count || bodies[bodyIndex] == null)
                return double.NaN;
            return bodies[bodyIndex].Radius;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static UnrecordedWorldVessels.CrewFact ReadCrewFact(
            KerbalRoster roster, string name, bool aboardRestored, double landingUT)
        {
            ProtoCrewMember pcm = roster != null && !string.IsNullOrEmpty(name) ? roster[name] : null;
            bool reserved = pcm != null && (LedgerOrchestrator.Kerbals?.IsReservedAt(name, landingUT) ?? false);
            return UnrecordedWorldVessels.ClassifyCrewFact(
                pcm != null, pcm != null ? pcm.type.ToString() : null,
                pcm != null ? pcm.rosterStatus.ToString() : null, aboardRestored, reserved);
        }

        /// <summary>
        /// Copies one decided vessel into the restored world: the kerbals the plan adds are
        /// made from the pre-rewind roster's copy of them, the ones it strips are taken out of
        /// the copy, the rest are seated (Assigned). Returns true when the vessel is in the world.
        /// </summary>
        private static bool CopyUnrecordedVessel(
            UnrecordedWorldVessels.CopyDecision d, KerbalRoster roster, FlightState flightState,
            bool liveWorld, string context)
        {
            CapturedWorldVessel v = d.Vessel;
            var strip = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < d.StrippedCrew.Count; i++)
                strip.Add(d.StrippedCrew[i].Key);
            var seatCrew = new List<string>();
            for (int i = 0; i < v.Crew.Count; i++)
                if (!strip.Contains(v.Crew[i]))
                    seatCrew.Add(v.Crew[i]);
            // Both branches (the live world of a Re-Fly start and the loaded game of a plain
            // rewind or Discard Re-fly) run inside the rollback: a failed copy leaves no kerbal
            // Assigned to nothing.
            return UnrecordedWorldVessels.CopyWithCrewRollback<ProtoCrewMember.RosterStatus>(
                d.CreatedCrew, seatCrew,
                name => CreateKerbalFromCapture(roster, name, context),
                name => RemoveCreatedKerbal(roster, name),
                name => SeatCopiedKerbal(roster, name),
                (name, prior) => RestoreSeatedKerbal(roster, name, prior),
                () =>
                {
                    ConfigNode node = v.Node.CreateCopy();
                    UnrecordedWorldVessels.TakeOut(node, d.StrippedCrew);
                    uint copiedPid;
                    if (liveWorld)
                    {
                        copiedPid = VesselSpawner.RespawnVessel(node, strip, preserveIdentity: true);
                        if (copiedPid == 0u)
                            return false;
                    }
                    else
                    {
                        FrozenCrewSnapshot.WriteCryoTanks(node);
                        var pv = new ProtoVessel(node, HighLogic.CurrentGame);
                        flightState.protoVessels.Add(pv);
                        FrozenCrewKeeper.Restore(node, pv.vesselID, pv.vesselName, context);
                        copiedPid = pv.persistentId;
                    }
                    string line = UnrecordedWorldVessels.FormatCopiedPidCheck(context, v.Pid, copiedPid, v.Name, out bool kept);
                    if (kept)
                        ParsekLog.Info(UnrecordedWorldVessels.Tag, line);
                    else
                        ParsekLog.Warn(UnrecordedWorldVessels.Tag, line);
                    return true;
                },
                context, v.Pid, v.Name);
        }

        private static (bool changed, ProtoCrewMember.RosterStatus prior) SeatCopiedKerbal(KerbalRoster roster, string name)
        {
            ProtoCrewMember pcm = roster != null ? roster[name] : null;
            if (pcm == null || pcm.rosterStatus == ProtoCrewMember.RosterStatus.Assigned)
                return (false, ProtoCrewMember.RosterStatus.Assigned);
            ProtoCrewMember.RosterStatus prior = pcm.rosterStatus;
            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            return (true, prior);
        }

        private static void RestoreSeatedKerbal(KerbalRoster roster, string name, ProtoCrewMember.RosterStatus prior)
        {
            ProtoCrewMember pcm = roster != null ? roster[name] : null;
            if (pcm != null)
                pcm.rosterStatus = prior;
        }

        private static void RemoveCreatedKerbal(KerbalRoster roster, string name)
        {
            ProtoCrewMember pcm = roster != null ? roster[name] : null;
            if (pcm == null)
                return;
            // Undoing a copy that failed is no roster event the ledger should see.
            using (SuppressionGuard.Crew())
                roster.Remove(pcm);
            ParsekLog.Info(UnrecordedWorldVessels.Tag,
                "Restored-world unrecorded vessel: kerbal '" + name + "' removed again (the copy failed)");
        }

        private static bool CreateKerbalFromCapture(KerbalRoster roster, string name, string context)
        {
            if (roster == null || !PreRewindWorldCapture.TryGetVesselKerbal(name, out ConfigNode captured))
                return false;
            ProtoCrewMember.KerbalType type = ProtoCrewMember.KerbalType.Crew;
            string rawType = captured.GetValue("type");
            if (!string.IsNullOrEmpty(rawType))
            {
                try { type = (ProtoCrewMember.KerbalType)Enum.Parse(typeof(ProtoCrewMember.KerbalType), rawType); }
                catch (ArgumentException) { type = ProtoCrewMember.KerbalType.Crew; }
            }
            // Frozen by DeepFreeze when he was captured.
            if (type == ProtoCrewMember.KerbalType.Unowned
                && captured.GetValue("state") == ProtoCrewMember.RosterStatus.Dead.ToString())
                type = FrozenCrewReader.TypeOf(captured.GetValue("trait"));
            Game.Modes mode = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Mode : Game.Modes.CAREER;
            var pcm = new ProtoCrewMember(mode, captured.CreateCopy(), type);
            pcm.type = type;
            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            pcm.seatIdx = -1;
            bool added = roster.AddCrewMember(pcm);
            ParsekLog.Info(UnrecordedWorldVessels.Tag, string.Format(CultureInfo.InvariantCulture,
                "Restored-world unrecorded vessel ({0}): kerbal '{1}' ({2}) added from the pre-rewind roster: {3}",
                context, name, type, added ? "added" : "refused by the roster"));
            return added;
        }
    }
}
