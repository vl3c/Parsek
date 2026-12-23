using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What was known of a vessel at the moment stock destroyed it, before anything reacted to its
    /// end (<c>VesselEndCapture.Gather</c>).
    /// </summary>
    internal sealed class VesselEndFacts
    {
        internal uint Pid;
        /// <summary><c>Vessel.id</c> in the "N" form; null when it is empty.</summary>
        internal string LaunchGuid;
        internal string Name;
        internal VesselType Type;
        internal double UT;
        /// <summary>A ghost map vessel, or the far watch camera drone.</summary>
        internal bool GhostOrDrone;
        internal bool Rewinding;
        /// <summary>Parsek itself is taking the vessel out of the world.</summary>
        internal bool ParsekRemoval;
        /// <summary>A Re-Fly loads, or its session runs.</summary>
        internal bool ReFlySession;
        /// <summary>The live recording covers the vessel, so its end belongs to that recording.</summary>
        internal bool RecordedNow;
        /// <summary>A piece of it with crew or a command part stands: the ship is damaged, and
        /// main files its loss when the last such piece goes.</summary>
        internal bool PieceStands;
    }

    /// <summary>
    /// The rules that decide whether a destroyed vessel is a committed flight's leftover that came
    /// to its end outside any recording (multiplayer design 6.2 and 7.7, addition A2, plan R3E-13).
    /// Pure. A false yes ends a leftover in every rival's world while it still stands in the
    /// owner's, and nothing takes it back; a false no leaves a ghost standing too long. So whatever
    /// is in doubt is a no.
    /// </summary>
    internal static class VesselEndCaptureDecision
    {
        internal const string NoPid = "no-pid";
        internal const string NoLaunchGuid = "no-launch-guid";
        internal const string GhostOrDrone = "ghost-or-drone";
        internal const string Rewinding = "rewinding";
        internal const string ParsekRemoval = "parsek-removal";
        internal const string ReFlySession = "re-fly-session";
        internal const string NotFlyable = "not-flyable";
        internal const string RecordedNow = "recorded-now";
        internal const string PieceStands = "a-piece-stands";
        internal const string ClockNotReady = "clock-not-ready";

        internal const string OwnerDebris = "owner-is-debris";
        internal const string OwnerLeftNoVessel = "owner-left-no-vessel";
        internal const string AlreadyEnded = "already-ended";
        internal const string FiledByFlight = "the-running-flight-files-it";
        internal const string FlownOn = "a-later-flight-covers-it";
        internal const string AnotherStands = "another-vessel-stands-for-it";
        internal const string PutBack = "parsek-puts-it-back";

        /// <summary>
        /// Pure: the types stock takes out of the world with <c>Vessel.Die</c> while nothing is
        /// lost (a boarding kerbal, a flag or a deployed part picked up, an asteroid nobody tracks
        /// that expires) and that no flight leaves behind as a leftover. Debris is not one of them
        /// here: a player may retype a ship, so a debris leftover is known by its recording
        /// (<see cref="OwnerSkipReason"/>).
        /// </summary>
        internal static bool IsFlyableType(VesselType type)
        {
            switch (type)
            {
                case VesselType.SpaceObject:
                case VesselType.EVA:
                case VesselType.Flag:
                case VesselType.DeployedScienceController:
                case VesselType.DeployedSciencePart:
                case VesselType.DeployedGroundPart:
                case VesselType.DroppedPart:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>Pure: why the end of this vessel is not looked at, or null to go on to its
        /// owners.</summary>
        internal static string VesselSkipReason(VesselEndFacts facts)
        {
            if (facts == null || facts.Pid == 0)
                return NoPid;
            if (facts.GhostOrDrone)
                return GhostOrDrone;
            if (facts.Rewinding)
                return Rewinding;
            if (facts.ParsekRemoval)
                return ParsekRemoval;
            if (facts.ReFlySession)
                return ReFlySession;
            if (!IsFlyableType(facts.Type))
                return NotFlyable;
            if (facts.RecordedNow)
                return RecordedNow;
            if (facts.PieceStands)
                return PieceStands;
            if (string.IsNullOrEmpty(facts.LaunchGuid))
                return NoLaunchGuid;
            if (double.IsNaN(facts.UT) || double.IsInfinity(facts.UT) || facts.UT <= 0.0)
                return ClockNotReady;
            return null;
        }

        /// <summary>
        /// Pure: why <paramref name="owner"/>, a committed recording this vessel continues
        /// (<see cref="CrewRecoveryReservationClose.SelectOwnerRecordings"/>), gets no row; null
        /// when it gets one. <paramref name="putBack"/>: Parsek spawns the vessel again after this
        /// loss, so it still stands.
        /// </summary>
        internal static string OwnerSkipReason(
            Recording owner, VesselEndFacts facts, IReadOnlyList<Recording> effectiveRecordings,
            IReadOnlyList<GameAction> effectiveLedger, IReadOnlyList<GameStateEvent> pendingEvents, bool putBack)
        {
            if (owner.IsDebris)
                return OwnerDebris;
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(owner.TerminalStateValue))
                return OwnerLeftNoVessel;
            if (HasEndRow(effectiveLedger, owner.RecordingId, facts.UT))
                return AlreadyEnded;
            if (HasPendingLoss(pendingEvents, owner.RecordingId, facts.UT))
                return FiledByFlight;
            if (IsCoveredByLaterFlight(owner, facts, effectiveRecordings))
                return FlownOn;
            if (owner.VesselSpawned && owner.SpawnedVesselPersistentId != 0
                && owner.SpawnedVesselPersistentId != facts.Pid)
                return AnotherStands;
            return putBack ? PutBack : null;
        }

        /// <summary>
        /// Pure: the ledger already says that this recording's vessel left the world by
        /// <paramref name="ut"/>. The tolerance takes in a mod that recovers a vessel inside its
        /// destruction (StageRecovery). A <see cref="GameActionType.VesselDestroyed"/> row, main's
        /// own for a loss outside a flight, names the lost ship in
        /// <see cref="GameAction.LostRecordingId"/>.
        /// </summary>
        internal static bool HasEndRow(IReadOnlyList<GameAction> ledger, string recordingId, double ut)
        {
            if (ledger == null || string.IsNullOrEmpty(recordingId))
                return false;
            for (int i = 0; i < ledger.Count; i++)
            {
                GameAction row = ledger[i];
                if (row == null || row.UT > ut + KerbalsModule.RecoveryClosureEndToleranceSeconds)
                    continue;
                if (RecoveredRecordingEvidence.IsVesselDestroyedRow(row, recordingId))
                    return true;
                if (row.RecordingId != recordingId)
                    continue;
                if (row.Type == GameActionType.VesselRecovered
                    || row.Type == GameActionType.VesselTerminated
                    || row.Type == GameActionType.VesselEnded)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: the running flight, or one awaiting its merge, holds main's own event of this loss;
        /// its commit turns the event into the row, and its discard gives the ship back.
        /// </summary>
        internal static bool HasPendingLoss(IReadOnlyList<GameStateEvent> events, string recordingId, double ut)
        {
            if (events == null || string.IsNullOrEmpty(recordingId))
                return false;
            for (int i = 0; i < events.Count; i++)
                if (events[i].eventType == GameStateEventType.VesselDestroyed && events[i].key == recordingId
                    && events[i].ut <= ut + KerbalsModule.RecoveryClosureEndToleranceSeconds)
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: after a rewind the committed future may still fly this vessel on, or dock it. The
        /// timeline keeps that flight whatever happens to the vessel before it, so the leftover
        /// ends where that flight begins and not here.
        /// </summary>
        internal static bool IsCoveredByLaterFlight(
            Recording owner, VesselEndFacts facts, IReadOnlyList<Recording> effectiveRecordings)
        {
            if (effectiveRecordings == null)
                return false;
            double after = facts.UT + KerbalsModule.RecoveryClosureEndToleranceSeconds;
            for (int i = 0; i < effectiveRecordings.Count; i++)
            {
                Recording rec = effectiveRecordings[i];
                if (rec == null || rec.IsDebris || !(CrewRecoveryReservationClose.OwnerEndUT(rec) > after))
                    continue;
                if (rec.RecordingId == owner.TerminalSpawnSupersededByRecordingId
                    || CrewRecoveryReservationClose.IsRecoveredVesselRecording(rec, facts.Pid, facts.LaunchGuid))
                    return true;
            }
            return false;
        }
    }
}
