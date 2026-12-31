using System;
using System.Collections.Generic;
using System.Globalization;
using KscActionExpectation = Parsek.KscActionExpectationClassifier.KscActionExpectation;

namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        /// <summary>
        /// KERBAL-XP-UNTAGGED-RECOVERY-HAS-NO-LEDGER-ROW: writes the crew's
        /// <see cref="GameActionType.KerbalExperience"/> rows for a recovery that reached
        /// the XP seam with no live recorder to tag it - the KSC / tracking-station
        /// recovery, and (measured) the ordinary FLIGHT recovery too, whose reward burst
        /// fires in SPACECENTER milliseconds AFTER the scene-exit auto-commit has already
        /// closed the tree.
        ///
        /// <para>
        /// <b>The correlation is the whole fix.</b> The carve-out this replaces refused to
        /// write anything because a null-<c>RecordingId</c> XP row could never be
        /// tombstoned (<see cref="TombstoneEligibility"/> is scoped by recording), so a
        /// re-fly could not take the XP back and the monotone career-log re-assert would
        /// put it on the roster forever. Resolving an owner through
        /// <see cref="PickRecoveryRecordingId"/> removes that objection: the row is scoped,
        /// so the merge retires it exactly like the recovery's funds row.
        /// </para>
        ///
        /// <para>
        /// <b>Why THIS correlator and no other.</b>
        /// <see cref="ResurrectionRetirementEligibility"/> bundles a recovery's
        /// <c>FundsEarning(Recovery)</c>, <c>ScienceEarning</c>, <c>KerbalAssignment</c> and
        /// <c>KerbalExperience</c> rows by SHARED <c>RecordingId</c>. The funds and science
        /// legs both resolve through <see cref="PickRecoveryRecordingId"/>; picking any
        /// other way here would scope the XP row to a different recording and split a
        /// bundle that is retired as a unit.
        /// </para>
        ///
        /// <para>
        /// <b>A null pick REFUSES the write</b> rather than falling back to an untagged
        /// row - that is the carve-out's fail-safe kept intact, not a regression. The
        /// refusal is logged with the kerbal count so an unowned recovery is visible as a
        /// positive fact rather than as silence.
        /// </para>
        ///
        /// <para>
        /// <b>KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY stage 2: an AMBIGUOUS pick refuses
        /// too</b>, with <c>reason=ambiguous-recovery-recording</c>. This is the only leg that
        /// does so. The predicate and its rationale live in <see cref="RecoveryPickAmbiguity"/>;
        /// the short form is that a funds or science row is re-derived idempotently on every
        /// recalc (wrong but revisable) while this row appends career-log entries through a
        /// facade with no remove counterpart (wrong and unreachable). Stage 1's guid filter
        /// runs first and is what turns "weak tier" into "weak tier AND genuinely ambiguous".
        /// </para>
        /// </summary>
        /// <returns>
        /// Number of input events that end the call WITH a ledger row - rows written plus
        /// rows an earlier pass had already written (dedup). 0 on refusal. Counting the
        /// deduped ones as covered is deliberate: the caller's summary counter names the
        /// events left WITHOUT a row, and a suppressed duplicate is not one of those.
        /// </returns>
        internal static int TryRecordRecoveryKerbalExperience(
            IList<GameStateEvent> experienceEvents,
            RecoveredVesselIdentity identity,
            double ut)
        {
            if (experienceEvents == null || experienceEvents.Count == 0)
                return 0;

            Initialize();

            string utText = ut.ToString("F1", CultureInfo.InvariantCulture);
            string countText = experienceEvents.Count.ToString(CultureInfo.InvariantCulture);

            var picked = PickRecoveryRecording(identity, ut);
            string recordingId = picked.RecordingId;
            if (string.IsNullOrEmpty(recordingId))
            {
                ParsekLog.Info(Tag,
                    $"Recovery kerbal XP refused: {identity.FormatForLog()} ut={utText} " +
                    $"kerbals={countText} reason=no-recovery-recording");
                return 0;
            }

            // KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY stage 2. The XP row is the
            // IRREVERSIBLE one, so it is the only leg that refuses a pick nothing
            // determines: more than one candidate survived the stage-1 launch-guid filter,
            // the winner was chosen by a weak EndUT-ordering tier, AND the survivors are
            // not positively corroborated as one launch. That third clause is what keeps
            // this from being the bare tier-strength refusal the entry's "What NOT to do"
            // paragraph forbids: most-recent-ended over TWO survivors is what the ordinary
            // single-launch career recovery measurably produces (its chained segments), and
            // refusing that would empty L4's KerbalXp facet. See RecoveryPickAmbiguity.
            //
            // ONCE PER RECOVERY, not once per recalc: this method is reached only from
            // GameStateRecorder.OnVesselRecoveryProcessingForExperience, which fires on the
            // stock recovery event. RecalculateAndPatch re-derives rows FROM the ledger and
            // never re-enters here, so the refusal cannot repeat for one recovery and needs
            // no rate limiting - the same reason the no-recovery-recording line above is a
            // plain Info. A LATER recovery whose ambiguity has resolved (a candidate
            // retired, or guids became known) writes its row normally: nothing here is
            // sticky.
            var ambiguity = RecoveryPickAmbiguity.Evaluate(picked.Survivors, picked.Tier);
            if (ambiguity.IsAmbiguous)
            {
                LogRecoveryXpAmbiguousRefusal(
                    identity, utText, countText, ambiguity, picked, recordingId);
                return 0;
            }

            int noAction;
            var actions = ConvertRecoveryExperienceEvents(experienceEvents, recordingId, out noAction);

            if (actions.Count == 0)
            {
                ParsekLog.Info(Tag,
                    $"Recovery kerbal XP refused: {identity.FormatForLog()} ut={utText} " +
                    $"kerbals={countText} reason=no-convertible-row");
                return 0;
            }

            int beforeDedup = actions.Count;
            actions = DeduplicateAgainstLedger(actions);
            if (actions.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Recovery kerbal XP: all {beforeDedup.ToString(CultureInfo.InvariantCulture)} " +
                    $"row(s) already in the ledger for {identity.FormatForLog()} ut={utText} " +
                    $"recordingId={recordingId}");
                return beforeDedup;
            }

            for (int i = 0; i < actions.Count; i++)
                actions[i].Sequence = AllocateKscSequence();

            Ledger.AddActions(actions, LedgerRowWriter.StockApplied);

            LogRecoveryXpRecorded(identity, utText, recordingId, actions, beforeDedup, noAction);

            RecalculateAndPatchForLiveTimelineEvent(ut, "recovery-kerbal-xp");
            return beforeDedup;
        }

        /// <summary>
        /// <see cref="TryRecordRecoveryKerbalExperience"/>'s ambiguous-pick refusal line
        /// (<c>reason=ambiguous-recovery-recording</c>), naming the survivors, the tier and
        /// the corroboration that left the pick undetermined.
        /// </summary>
        internal static void LogRecoveryXpAmbiguousRefusal(
            RecoveredVesselIdentity identity, string utText, string countText,
            RecoveryPickAmbiguityResult ambiguity, RecoveryPickResult picked, string recordingId)
        {
            ParsekLog.Info(Tag,
                $"Recovery kerbal XP refused: {identity.FormatForLog()} ut={utText} " +
                $"kerbals={countText} reason={RecoveryPickAmbiguity.AmbiguousReason} " +
                $"survivors={ambiguity.SurvivorCount.ToString(CultureInfo.InvariantCulture)} " +
                $"nameMatches={picked.NameMatchCount.ToString(CultureInfo.InvariantCulture)} " +
                $"guidDropped={picked.GuidDropped.ToString(CultureInfo.InvariantCulture)} " +
                $"tier={RecoveryPickAmbiguity.TierToken(ambiguity.Tier)} " +
                $"corroboration={RecoveryPickAmbiguity.CorroborationToken(ambiguity.Corroboration)} " +
                $"wouldHavePicked={recordingId} " +
                $"survivorIds={RecoveryPickAmbiguity.FormatSurvivorIds(picked.Survivors)}");
        }

        /// <summary>
        /// <see cref="TryRecordRecoveryKerbalExperience"/>'s conversion: each experience
        /// event converted with the picked owner, in order; an event with no row equivalent is
        /// counted in <paramref name="noAction"/> and skipped.
        /// </summary>
        internal static List<GameAction> ConvertRecoveryExperienceEvents(
            IList<GameStateEvent> experienceEvents, string recordingId, out int noAction)
        {
            var actions = new List<GameAction>(experienceEvents.Count);
            noAction = 0;
            for (int i = 0; i < experienceEvents.Count; i++)
            {
                var action = GameStateEventConverter.ConvertEvent(experienceEvents[i], recordingId);
                if (action == null)
                {
                    noAction++;
                    continue;
                }
                actions.Add(action);
            }
            return actions;
        }

        /// <summary>
        /// <see cref="TryRecordRecoveryKerbalExperience"/>'s recorded line: the rows written,
        /// the rows the dedup dropped, the events with no row and the kerbal names.
        /// </summary>
        internal static void LogRecoveryXpRecorded(
            RecoveredVesselIdentity identity, string utText, string recordingId,
            List<GameAction> actions, int beforeDedup, int noAction)
        {
            var names = new List<string>(actions.Count);
            for (int i = 0; i < actions.Count; i++)
                names.Add(actions[i].KerbalName ?? "");

            ParsekLog.Info(Tag,
                $"Recovery kerbal XP recorded: {identity.FormatForLog()} ut={utText} " +
                $"recordingId={recordingId} " +
                $"rows={actions.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"deduped={(beforeDedup - actions.Count).ToString(CultureInfo.InvariantCulture)} " +
                $"noAction={noAction.ToString(CultureInfo.InvariantCulture)} " +
                $"kerbals='{string.Join(",", names.ToArray())}'");
        }

        /// <summary>
        /// KERBAL-ABOARD-RESERVATION-OUTLIVES-THE-REAL-VESSEL: KSP recovered a real vessel
        /// with <paramref name="liveCrewNames"/> aboard. When the vessel continues a
        /// committed recording (<see cref="CrewRecoveryReservationClose.SelectOwnerRecordings"/>:
        /// the same launch by POSITIVE guid match, or the vessel Parsek spawned from it),
        /// write one <see cref="GameActionType.KerbalRecovered"/> row per recovered kerbal
        /// whose open-ended hold from that recording's tree the recovery ends, then
        /// recalculate so the hold becomes UT 0 -> <paramref name="ut"/> and the kerbal is
        /// free from now on (a rewind to before <paramref name="ut"/> holds him again,
        /// because the row is part of the committed timeline the walk re-derives from).
        ///
        /// <para>Why a row and not a re-stamp: the ordinary in-flight Recover with auto-merge
        /// on commits the flight at the scene change BEFORE stock recovers the vessel, and
        /// committed recordings are never modified by a terminal event
        /// (<c>ParsekScenario.UpdateRecordingsForTerminalEvent</c>). The ledger stays the
        /// single source the reservation is derived from.</para>
        ///
        /// <para>Deduplicated per (owner recording, kerbal) inside the 0.1 s dedup window
        /// (<see cref="GetActionKey"/>), so the same recovery delivered twice writes once.
        /// The caller filters Parsek's own programmatic recoveries (crew-suppressed) and
        /// rewind strips.</para>
        /// </summary>
        /// <returns>Rows written (0 when nothing was open-ended or all were duplicates).</returns>
        internal static int OnRealVesselCrewRecovered(
            double ut,
            uint vesselPid,
            string launchGuid,
            string vesselName,
            IList<string> liveCrewNames)
        {
            string utText = ut.ToString("F1", CultureInfo.InvariantCulture);
            string vesselText = vesselName ?? "(null)";
            if (liveCrewNames == null || liveCrewNames.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Recovery crew reservation close: vessel='{vesselText}' pid={vesselPid} " +
                    $"ut={utText} - no crew aboard, nothing to close");
                return 0;
            }

            Initialize();

            var ers = EffectiveState.ComputeERS();
            var owners = CrewRecoveryReservationClose.SelectOwnerRecordings(
                ers, vesselPid, launchGuid, ut);
            if (owners.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Recovery crew reservation close: vessel='{vesselText}' pid={vesselPid} " +
                    $"guid={launchGuid ?? "(null)"} ut={utText} - no committed recording continues " +
                    "this vessel, nothing to close");
                return 0;
            }

            var crewRows = KerbalsModule.RowsByWhoFlew(EffectiveState.ComputeELS(), ers);
            var rowNames = CrewRecoveryReservationClose.NamesInCrewRows(owners, liveCrewNames, crewRows, ers);

            var rows = CrewRecoveryReservationClose.BuildClosureRows(
                owners, rowNames, crewRows, ers, ut);
            if (rows.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Recovery crew reservation close: vessel='{vesselText}' ut={utText} " +
                    $"owners={owners.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"crew='{string.Join(",", rowNames.ToArray())}' - no open-ended hold in scope");
                return 0;
            }

            int written = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var single = DeduplicateAgainstLedger(new List<GameAction> { row.Action });
                if (single.Count == 0)
                {
                    ParsekLog.Verbose(Tag,
                        $"Recovery crew reservation close: '{row.Action.KerbalName}' " +
                        $"recordingId={row.Action.RecordingId} ut={utText} already in the ledger");
                    continue;
                }

                row.Action.Sequence = AllocateKscSequence();
                Ledger.AddAction(row.Action, LedgerRowWriter.StockApplied);
                written++;
                ParsekLog.Info(Tag,
                    $"Crew reservation closed by recovery: '{row.Action.KerbalName}' " +
                    $"recoveryUT={utText} recordingId={row.Action.RecordingId} " +
                    $"vessel='{vesselText}' openHolds={row.ClosedHolds.ToString(CultureInfo.InvariantCulture)}");
            }

            if (written > 0)
                RecalculateAndPatchForLiveTimelineEvent(ut, "recovery-crew-reservation-close");
            return written;
        }

        /// <summary>
        /// SPAWNED-VESSEL-RECOVERED-OUTSIDE-FLIGHT-RESPAWNS-ON-SANDBOX: the player recovered a
        /// real vessel. When it continues a committed recording
        /// (<see cref="CrewRecoveryReservationClose.SelectOwnerRecordings"/>: the same launch
        /// by POSITIVE guid match, or the vessel Parsek spawned from it; committed ERS only, one
        /// owner per tree, recordings ending after the recovery dropped), write one
        /// <see cref="GameActionType.VesselRecovered"/> row per owner at <paramref name="ut"/>.
        /// <see cref="RecoveredRecordingEvidence"/> reads it so the owner's vessel is never
        /// spawned again, in every game mode and with or without crew (the funds and
        /// crew-close rows are both conditional).
        ///
        /// <para>Player recoveries only: Parsek's own programmatic recoveries run under
        /// <c>SuppressionGuard.Crew()</c>, and this writer refuses while
        /// <see cref="GameStateRecorder.SuppressCrewEvents"/> is set (the caller filters the
        /// same flag, plus ghost-map vessels and rewind strips). A recording owned only by the
        /// pending tree gets no row: ERS excludes it and the pending tree's own terminal stamp
        /// records the recovery.</para>
        ///
        /// <para>Deduplicated per owner recording inside the 0.1 s dedup window
        /// (<see cref="GetActionKey"/>), so the same recovery delivered twice writes once.</para>
        /// </summary>
        /// <returns>Rows written (0 when no committed recording owns the vessel, the recovery
        /// was programmatic, or every row was a duplicate).</returns>
        internal static int OnRealVesselRecovered(
            double ut,
            uint vesselPid,
            string launchGuid,
            string vesselName)
        {
            var ic = CultureInfo.InvariantCulture;
            string utText = ut.ToString("F1", ic);
            string vesselText = vesselName ?? "(null)";
            if (GameStateRecorder.SuppressCrewEvents)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel recovery row skipped: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"ut={utText} - crew events suppressed (programmatic recovery)");
                return 0;
            }
            if (vesselPid == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel recovery row skipped: vessel='{vesselText}' ut={utText} - no vessel pid");
                return 0;
            }
            // A Re-Fly session owns its in-flight recovery: the Recovered stamp lands on the
            // session's provisional, and Merge / Discard decide the outcome. A row written here
            // would tag the committed origin (same launch guid) and survive a Discard.
            var scenarioForReFly = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenarioForReFly)
                && scenarioForReFly.ActiveReFlySessionMarker != null)
            {
                ParsekLog.Info(Tag,
                    $"Vessel recovery row skipped: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"ut={utText} - Re-Fly session " +
                    $"{scenarioForReFly.ActiveReFlySessionMarker.SessionId ?? "<no-id>"} active");
                return 0;
            }

            Initialize();

            var ers = EffectiveState.ComputeERS();
            var owners = CrewRecoveryReservationClose.SelectOwnerRecordings(
                ers, vesselPid, launchGuid, ut);
            if (owners.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel recovery row: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"guid={launchGuid ?? "(null)"} ut={utText} - no committed recording continues " +
                    "this vessel, nothing to write");
                return 0;
            }

            int written = 0;
            int deduped = 0;
            for (int i = 0; i < owners.Count; i++)
            {
                var owner = owners[i];
                var row = BuildVesselRecoveredRow(ut, owner, vesselName, vesselPid);
                var single = DeduplicateAgainstLedger(new List<GameAction> { row });
                if (single.Count == 0)
                {
                    deduped++;
                    ParsekLog.Verbose(Tag,
                        $"Vessel recovery row: recordingId={owner.RecordingId} ut={utText} " +
                        "already in the ledger");
                    continue;
                }

                row.Sequence = AllocateKscSequence();
                Ledger.AddAction(row, LedgerRowWriter.StockApplied);
                written++;
                LogVesselRecoveredRecorded(vesselText, vesselPid, utText, owner, ic);
            }

            LogVesselRecoveryRowsSummary(vesselText, vesselPid, utText, owners, written, deduped, ic);

            if (written > 0)
                RecalculateAndPatchForLiveTimelineEvent(ut, "vessel-recovered");
            return written;
        }

        /// <summary>
        /// A Re-Fly session that MERGED had skipped the live predicted-ending conversion for a
        /// recovery of the launch <paramref name="launchGuid"/> at <paramref name="recoveryUT"/>
        /// (todo ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY): write one
        /// <see cref="GameActionType.VesselRecovered"/> row per committed recording of that
        /// launch whose predicted ending the recovery overrides (the live conversion's own pick,
        /// <see cref="PredictedEndingRecovery.SelectRecoveryTargets"/>, launch guid only). The
        /// predicted-crash pass reads that row as the recovery and converts the ending. Only
        /// ever called on a merge, so a Discard leaves no such row. Deduplicated per recording;
        /// no recalculation (the row moves no resource).
        /// </summary>
        /// <returns>Rows written.</returns>
        internal static int RecordMergedSessionRecovery(
            string launchGuid, double recoveryUT, string vesselName, uint vesselPid, string context)
        {
            var ic = CultureInfo.InvariantCulture;
            if (string.IsNullOrEmpty(launchGuid) || double.IsNaN(recoveryUT) || double.IsInfinity(recoveryUT))
                return 0;
            Initialize();
            List<Recording> targets = PredictedEndingRecovery.SelectRecoveryTargets(
                EffectiveState.ComputeERS(), launchGuid, recoveryUT, null, context);
            int written = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                var row = BuildVesselRecoveredRow(recoveryUT, targets[i], vesselName, vesselPid);
                if (DeduplicateAgainstLedger(new List<GameAction> { row }).Count == 0)
                    continue;
                row.Sequence = AllocateKscSequence();
                Ledger.AddAction(row, LedgerRowWriter.StockApplied);
                written++;
                ParsekLog.Info(Tag,
                    $"Merged Re-Fly session recovery recorded: vessel='{vesselName ?? "(null)"}' " +
                    $"guid={launchGuid} recoveryUT={recoveryUT.ToString("F1", ic)} " +
                    $"recordingId={targets[i].RecordingId} context={context ?? "(none)"}");
            }
            ParsekLog.Verbose(Tag,
                $"Merged Re-Fly session recovery: guid={launchGuid} recoveryUT={recoveryUT.ToString("F1", ic)} " +
                $"targets={targets.Count.ToString(ic)} written={written.ToString(ic)} context={context ?? "(none)"}");
            return written;
        }

        /// <summary>
        /// The termination twin of <see cref="OnRealVesselRecovered"/>: the player terminated
        /// (Tracking Station Terminate / Delete) a real vessel. When it continues a committed
        /// recording (the same owner picker,
        /// <see cref="CrewRecoveryReservationClose.SelectOwnerRecordings"/>), write one
        /// <see cref="GameActionType.VesselTerminated"/> row per owner at <paramref name="ut"/>,
        /// so the owner's vessel is never spawned again: the next flight scene's spawn-death
        /// check clears the claim instead of counting a death, and the end-spawn gate refuses
        /// (<see cref="RecoveredRecordingEvidence.IsTerminatedByLedgerRow"/>). Refused under the
        /// same filters as the recovery row (crew events suppressed, a Re-Fly session active,
        /// no pid); deduplicated per owner recording.
        /// </summary>
        /// <param name="crewAboard">The kerbals aboard, whom stock makes Missing.</param>
        /// <returns>Rows written.</returns>
        internal static int OnRealVesselTerminated(
            double ut,
            uint vesselPid,
            string launchGuid,
            string vesselName,
            IReadOnlyList<string> crewAboard = null)
        {
            var ic = CultureInfo.InvariantCulture;
            string utText = ut.ToString("F1", ic);
            string vesselText = vesselName ?? "(null)";
            if (GameStateRecorder.SuppressCrewEvents)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel termination row skipped: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"ut={utText} - crew events suppressed (programmatic removal)");
                return 0;
            }
            if (vesselPid == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel termination row skipped: vessel='{vesselText}' ut={utText} - no vessel pid");
                return 0;
            }
            var scenarioForReFly = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenarioForReFly)
                && scenarioForReFly.ActiveReFlySessionMarker != null)
            {
                ParsekLog.Info(Tag,
                    $"Vessel termination row skipped: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"ut={utText} - Re-Fly session " +
                    $"{scenarioForReFly.ActiveReFlySessionMarker.SessionId ?? "<no-id>"} active");
                return 0;
            }

            Initialize();

            var ers = EffectiveState.ComputeERS();
            var owners = CrewRecoveryReservationClose.SelectOwnerRecordings(
                ers, vesselPid, launchGuid, ut);
            if (owners.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Vessel termination row: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"guid={launchGuid ?? "(null)"} ut={utText} - no committed recording continues " +
                    "this vessel, nothing to write");
                return 0;
            }

            // The crew follows the respawn policy as it stands now, like a recorded death (S8).
            bool crewLost = crewAboard != null && crewAboard.Count > 0;
            bool crewRespawns = false;
            double crewRespawnSeconds = double.NaN;
            bool policyRead = crewLost && KerbalsModule.TryReadStockCrewRespawnPolicy(
                out crewRespawns, out crewRespawnSeconds);
            string lostCrew = policyRead ? string.Join("|", crewAboard) : null;
            string policyText = policyRead
                ? $"{crewRespawns} timer={crewRespawnSeconds.ToString("R", ic)} lostCrew=[{lostCrew}]"
                : crewLost ? "(not readable)" : "(nobody aboard)";
            int written = 0;
            int deduped = 0;
            for (int i = 0; i < owners.Count; i++)
            {
                var owner = owners[i];
                var row = BuildVesselRecoveredRow(ut, owner, vesselName, vesselPid);
                row.Type = GameActionType.VesselTerminated;
                if (policyRead)
                {
                    row.CrewRespawns = crewRespawns;
                    row.CrewRespawnSeconds = crewRespawnSeconds;
                    row.LostCrew = lostCrew;
                }
                var single = DeduplicateAgainstLedger(new List<GameAction> { row });
                if (single.Count == 0)
                {
                    deduped++;
                    continue;
                }

                row.Sequence = AllocateKscSequence();
                Ledger.AddAction(row, LedgerRowWriter.StockApplied);
                written++;
                ParsekLog.Info(Tag,
                    $"Vessel terminated recorded: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                    $"terminateUT={utText} recordingId={owner.RecordingId} " +
                    $"terminal={(owner.TerminalStateValue.HasValue ? owner.TerminalStateValue.Value.ToString() : "<none>")} " +
                    $"spawnedPid={owner.SpawnedVesselPersistentId.ToString(ic)} crewRespawn={policyText}");
            }

            ParsekLog.Info(Tag,
                $"Vessel termination rows: vessel='{vesselText}' pid={vesselPid.ToString(ic)} ut={utText} " +
                $"owners={owners.Count.ToString(ic)} written={written.ToString(ic)} " +
                $"deduped={deduped.ToString(ic)}");

            if (written > 0)
                RecalculateAndPatchForLiveTimelineEvent(ut, "vessel-terminated");
            return written;
        }

        /// <summary>
        /// The <see cref="GameActionType.VesselDestroyed"/> or
        /// <see cref="GameActionType.VesselDamaged"/> row of a loss no flight records
        /// (<paramref name="evt"/> is untagged and no live recorder will claim it), written at
        /// once like a termination; a recorded flight's losses are filed by its commit. No pool
        /// moves, so nothing is recalculated.
        /// </summary>
        internal static void OnUnrecordedFlightDestroyedVessel(GameStateEvent evt)
        {
            Initialize();
            GameAction row = GameStateEventConverter.ConvertEvent(evt, null);
            if (row == null)
                return;
            row.Sequence = AllocateKscSequence();
            Ledger.AddAction(row, LedgerRowWriter.StockApplied);
        }

        /// <summary>
        /// <see cref="OnRealVesselRecovered"/>'s row: the
        /// <see cref="GameActionType.VesselRecovered"/> action for one owner recording at the
        /// recovery UT, naming the recovered vessel. Pure; the caller dedups, sequences and writes it.
        /// </summary>
        internal static GameAction BuildVesselRecoveredRow(
            double ut, Recording owner, string vesselName, uint vesselPid)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.VesselRecovered,
                RecordingId = owner.RecordingId,
                RecoveredVesselName = vesselName,
                RecoveredVesselPid = vesselPid,
            };
        }

        /// <summary>
        /// <see cref="OnRealVesselRecovered"/>'s per-row line: the row written for
        /// <paramref name="owner"/>, with its terminal state and spawned pid.
        /// </summary>
        internal static void LogVesselRecoveredRecorded(
            string vesselText, uint vesselPid, string utText, Recording owner, CultureInfo ic)
        {
            ParsekLog.Info(Tag,
                $"Vessel recovered recorded: vessel='{vesselText}' pid={vesselPid.ToString(ic)} " +
                $"recoveryUT={utText} recordingId={owner.RecordingId} " +
                $"terminal={(owner.TerminalStateValue.HasValue ? owner.TerminalStateValue.Value.ToString() : "<none>")} " +
                $"spawnedPid={owner.SpawnedVesselPersistentId.ToString(ic)}");
        }

        /// <summary>
        /// <see cref="OnRealVesselRecovered"/>'s summary line: the owners found and how many
        /// rows were written and deduplicated.
        /// </summary>
        internal static void LogVesselRecoveryRowsSummary(
            string vesselText, uint vesselPid, string utText, List<Recording> owners,
            int written, int deduped, CultureInfo ic)
        {
            ParsekLog.Info(Tag,
                $"Vessel recovery rows: vessel='{vesselText}' pid={vesselPid.ToString(ic)} ut={utText} " +
                $"owners={owners.Count.ToString(ic)} written={written.ToString(ic)} " +
                $"deduped={deduped.ToString(ic)}");
        }

        /// <summary>
        /// Stable fingerprint for a FundsChanged(VesselRecovery) event. Internal for
        /// direct testability.
        /// </summary>
        internal static string BuildRecoveryEventDedupKey(GameStateEvent e)
        {
            return LedgerRecoveryFundsPairing.BuildRecoveryEventDedupKey(e);
        }

        /// <summary>
        /// Locates the latest FundsChanged(VesselRecovery) event within the recovery
        /// epsilon window. When <paramref name="skipConsumed"/> is true, events whose
        /// dedup fingerprint is already consumed are ignored by
        /// <see cref="LedgerRecoveryFundsPairing"/>, and so is one whose fingerprint
        /// <paramref name="skipKey"/> names.
        /// </summary>
        private static bool TryFindRecoveryFundsEvent(
            IReadOnlyList<GameStateEvent> events,
            double ut,
            bool skipConsumed,
            RecoveredVesselIdentity preferredIdentity,
            out GameStateEvent matched,
            out string dedupKey,
            Func<string, bool> skipKey = null)
        {
            return LedgerRecoveryFundsPairing.TryFindRecoveryFundsEvent(
                events,
                ut,
                skipConsumed,
                preferredIdentity,
                out matched,
                out dedupKey,
                skipKey);
        }

        internal static int PendingRecoveryFundsCountForTesting =>
            LedgerRecoveryFundsPairing.PendingRecoveryFundsCountForTesting;

        /// <param name="outsideTheFlight">The open recovery scope's
        /// <c>CurrentIsOutsideTheFlight</c>, passed in so the ledger does not call up into the scope.</param>
        internal static void OnRecoveryFundsEventRecorded(GameStateEvent evt, bool outsideTheFlight = false)
        {
            if (evt.eventType != GameStateEventType.FundsChanged)
                return;
            if (evt.key != VesselRecoveryReasonKey)
                return;

            // Initialize() is idempotent: it short-circuits on the `initialized` flag so
            // repeated calls cost one branch. See LedgerOrchestrator.Initialize().
            Initialize();

            LedgerRecoveryFundsPairing.OnRecoveryFundsEventRecorded(
                evt,
                (ut, identity, quick) => TryAddVesselRecoveryFundsAction(ut, identity, quick, outsideTheFlight));
        }

        /// <summary>
        /// Drains unclaimed pending recovery-funds entries at a lifecycle
        /// boundary (scene switch, rewind end, load). Any entry still waiting for a
        /// paired FundsChanged(VesselRecovery) event past the boundary cannot pair
        /// afterward — the funds event would have arrived by now if stock was going to
        /// fire it. The WARN lists every unclaimed entry so a missing-payout bug stays
        /// visible instead of silently leaking into the next session's pending list.
        /// </summary>
        /// <param name="reason">Human-readable reason for the flush (e.g., "scene switch",
        /// "rewind end", "KSP load"). Appears in the WARN log line for diagnostics.</param>
        internal static void FlushStalePendingRecoveryFunds(string reason)
        {
            LedgerRecoveryFundsPairing.FlushStalePendingRecoveryFunds(reason);
        }

        /// <summary>
        /// Compatibility repair for saves written before recovery FundsEarning actions
        /// persisted <see cref="GameAction.DedupKey"/>. Rebuilds the missing key from
        /// the matching loaded FundsChanged(VesselRecovery) event.
        /// </summary>
        private static void RepairMissingRecoveryDedupKeys()
        {
            LedgerRecoveryFundsPairing.RepairMissingRecoveryDedupKeys(
                Ledger.Actions,
                GameStateStore.Events);
        }

        /// <summary>
        /// #444: Called from <see cref="ParsekScenario"/>'s <c>onVesselRecovered</c> handler
        /// when a vessel is recovered from outside the Flight scene (tracking station or the
        /// post-flight summary at KSC). KSP emits <c>FundsChanged(VesselRecovery)</c> at the
        /// recovery UT, but that event lies between recording windows for any committed
        /// recording — <see cref="CreateVesselCostActions"/> only emits <see cref="FundsEarningSource.Recovery"/>
        /// when the recording's <see cref="TerminalState"/> is <see cref="TerminalState.Recovered"/>
        /// AND the funds delta falls inside its <see cref="Recording.Points"/> window. Recovery
        /// performed after the recording has already ended misses both gates and the funds were
        /// silently dropped from the ledger.
        ///
        /// <para>This routes the recovery payout into the ledger as a real-time
        /// <see cref="GameActionType.FundsEarning"/> action with <see cref="FundsEarningSource.Recovery"/>.
        /// The amount comes from the matching <see cref="GameStateEventType.FundsChanged"/> event
        /// in <see cref="GameStateStore"/>. If stock fires <c>onVesselRecovered</c> before
        /// the funds event, the request is deferred and paired when
        /// <see cref="OnRecoveryFundsEventRecorded"/> sees the event. The recording tag is the committed recording whose
        /// <c>[StartUT, EndUT]</c> brackets <paramref name="ut"/> (preferred), then the most
        /// recent same-named flight that ended at or before <paramref name="ut"/>, then the
        /// global latest by EndUT. Falls back to <c>null</c> when no real recording matches.</para>
        ///
        /// <para>Each <see cref="GameStateStore.Events"/> entry can pair to at most one
        /// recovery call: consumed recovery-event fingerprints are tracked in
        /// the recovery pairing helper so a bulk-recovery burst (two
        /// <c>onVesselRecovered</c> callbacks within the epsilon window) routes each call
        /// to its own funds delta instead of double-latching the most recent event.</para>
        ///
        /// <para>The missing-pair <see cref="VesselType.Debris"/> case is handled before
        /// the deferred queue: once immediate pairing fails, debris callbacks return
        /// without entering the pending recovery-funds queue. Other vessel types,
        /// including <see cref="VesselType.SpaceObject"/>, keep the deferred-pair path.</para>
        ///
        /// <para>In-flight recovery is handled by the existing terminal-state path:
        /// <see cref="ParsekScenario.UpdateRecordingsForTerminalEvent"/> sets
        /// <see cref="TerminalState.Recovered"/> on the live recording, and the subsequent
        /// commit invokes <see cref="CreateVesselCostActions"/> which emits the same action.
        /// <see cref="ParsekScenario"/> only calls this helper when no pending-tree
        /// recording still owns the vessel, avoiding overlap with the commit-time path. In the
        /// flight scene it calls it only inside stock's recovery dispatch of a vessel no recording
        /// of the flight owns (its launch clamps, todo LAUNCH-CLAMP-REFUND-UNLEDGERED); that
        /// payout's event is filed untagged, so the flight's commit check does not see it.</para>
        ///
        /// <para><b>Known false-positive in <see cref="ReconcileEarningsWindow"/>:</b> a future
        /// recording-commit whose <c>[startUT, endUT]</c> overlaps <paramref name="ut"/> will
        /// see this <c>FundsChanged(VesselRecovery)</c> event in-window but the matching
        /// <c>FundsEarning(Recovery)</c> action lives in the pre-existing ledger (added here),
        /// not in <c>newActions</c>. The reconciliation walk only sums <c>newActions</c>, so
        /// it will WARN about a missing earning channel of magnitude
        /// <c>delta</c>. Acceptable: the WARN is informational, the ledger is correct, and
        /// folding pre-existing in-window recovery actions into the comparison would also
        /// require accounting for in-window non-recovery deletions — out of scope for #444.</para>
        /// </summary>
        /// <param name="ut">UT at which <c>onVesselRecovered</c> fired.</param>
        /// <param name="vesselName">Recovered vessel name (used to tag the action with the matching recording).</param>
        /// <param name="quick">Stock's <c>onVesselRecovered</c> quick flag (true only from
        /// <c>ProtoVessel.Clean</c>); a pass-through diagnostic for the log line.</param>
        /// <param name="vesselType">Recovered vessel type; debris without an immediate
        /// pair is not deferred because debris-only recoveries can lack a ledger-worthy
        /// paired FundsChanged(VesselRecovery) event, except inside stock's own recovery
        /// dispatch for the vessel (the overload's <c>dispatchPersistentId</c>).</param>
        internal static void OnVesselRecoveryFunds(
            double ut,
            string vesselName,
            bool quick,
            VesselType vesselType = VesselType.Unknown)
        {
            OnVesselRecoveryFunds(
                ut,
                RecoveredVesselIdentity.FromRawName(vesselName),
                quick,
                vesselType,
                payoutContext: null);
        }

        internal static void OnVesselRecoveryFunds(
            double ut,
            RecoveredVesselIdentity identity,
            bool quick,
            VesselType vesselType = VesselType.Unknown,
            RecoveryPayoutContext payoutContext = null,
            uint dispatchPersistentId = 0,
            bool outsideTheFlight = false)
        {
            Initialize();

            PostWalkActionReconciler.GetResourceTrackingAvailability(out bool fundsTracked, out _, out _);
            LedgerRecoveryFundsPairing.OnVesselRecoveryFunds(
                ut,
                identity,
                quick,
                vesselType,
                payoutContext,
                fundsTracked,
                (actionUt, vessel, isQuick) =>
                    TryAddVesselRecoveryFundsAction(actionUt, vessel, isQuick, outsideTheFlight),
                dispatchPersistentId);
        }

        private static bool TryAddVesselRecoveryFundsAction(
            double ut,
            RecoveredVesselIdentity identity,
            bool quick,
            bool outsideTheFlight)
        {
            // Inside stock's recovery of a vessel the flight does not record (its launch clamps),
            // the row goes to a recording only on a positive identity: clamps are named
            // "<ship> Debris", so the name fallback could hand them to an older flight. Stock
            // cleans the clamps up one call each, all in one frame: the deferred walk serves them all.
            return LedgerRecoveryFundsPairing.TryAddVesselRecoveryFundsAction(
                ut,
                identity,
                quick,
                outsideTheFlight
                    ? (Func<RecoveredVesselIdentity, double, string>)PickIdentifiedRecoveryRecordingId
                    : PickRecoveryRecordingId,
                AllocateKscSequence,
                Ledger.Actions,
                actionUt =>
                {
                    var deferHost = outsideTheFlight ? ResolveKscDeferHost() : null;
                    if (deferHost != null)
                        deferHost(() => RunDeferredLiveEventRecalc(actionUt, "vessel-recovery"));
                    else
                        RecalculateAndPatchForLiveTimelineEvent(actionUt, "vessel-recovery");
                });
        }

        /// <summary>
        /// <see cref="PickRecoveryRecordingId(RecoveredVesselIdentity, double)"/> without its
        /// name fallback: the committed recording that carries the vessel's launch guid or
        /// spawned it, else null (an untagged row).
        /// </summary>
        internal static string PickIdentifiedRecoveryRecordingId(RecoveredVesselIdentity identity, double ut)
        {
            RecoveryPickResult pick = PickRecoveryRecording(identity, ut);
            return pick.Path == RecoveryPickPath.NameFallback ? null : pick.RecordingId;
        }

        /// <summary>
        /// #444 review item 2: pick the committed recording id that best matches a
        /// vessel-recovery payout at <paramref name="ut"/>. Selection priority:
        /// <list type="number">
        ///   <item>Recording whose <c>[StartUT, EndUT]</c> brackets <paramref name="ut"/>
        ///   (the flight that actually covers the recovery moment). If multiple bracket,
        ///   pick the one with the largest EndUT — EXCEPT that the live Re-Fly session's
        ///   admitted provisional wins outright when it is among the bracketing set (see
        ///   the bracket-tie note below).</item>
        ///   <item>Most recent flight that ended at or before <paramref name="ut"/>
        ///   (largest EndUT with EndUT &lt;= ut).</item>
        ///   <item>Global latest by EndUT (preserved fallback for recoveries whose metadata
        ///   has drifted, e.g., manual EndUT trim).</item>
        /// </list>
        /// Skips ZOMBIE <see cref="MergeState.NotCommitted"/> recordings.
        /// <para>
        /// The NotCommitted rule is SESSION-AWARE, deliberately not a blanket skip.
        /// <c>RewindInvoker.BuildProvisionalRecording</c> is the only production creator of a
        /// NotCommitted recording, and it copies the origin child's <c>VesselName</c>, so such
        /// a recording always matches this picker's vessel-name filter and — being newest —
        /// normally wins the bracketing and global-latest tiers. Two populations wear that
        /// state and they need OPPOSITE treatment:
        /// </para>
        /// <list type="bullet">
        ///   <item><description>
        ///     The ACTIVE session's provisional is ELIGIBLE. A payout earned mid-session
        ///     (recovery UT past the origin child's EndUT — the ordinary successful re-fly)
        ///     belongs to the provisional, which becomes the surviving fork at merge and is
        ///     NOT in the supersede subtree, so the attribution becomes valid on commit.
        ///     Skipping it would redirect the payout to the origin child, whose post-rewind
        ///     actions <c>RecordingTreeSplitter</c> retags to the superseded TIP — and
        ///     <c>CommitTombstones</c> would then tombstone a REAL payout away.
        ///     <c>RecordingId</c> is the tombstone SCOPING KEY
        ///     (<c>TombstoneAttributionHelper.InSupersedeScope</c>, no UT guard of its own),
        ///     not a cosmetic label. The write-set's separate pre-rewind screen does NOT
        ///     save this case: a mid-session payout's UT is at or after the rewind point
        ///     by construction, so it passes that screen and is tombstoned.
        ///   </description></item>
        ///   <item><description>
        ///     Any OTHER NotCommitted recording is a zombie awaiting <c>LoadTimeSweep</c> and
        ///     is SKIPPED: it is going away, so its id would dangle. That is the
        ///     phantom-attribution route this closes.
        ///   </description></item>
        /// </list>
        /// <para>
        /// <b>Bracket ties prefer the admitted session provisional</b>
        /// (TOMBSTONE-BRACKET-TIE-MID-SESSION-PAYOUT). A payout earned DURING the re-fly at
        /// <c>rewindUT &lt;= ut &lt;= origin.EndUT</c> is bracketed by BOTH the origin child
        /// and the provisional (whose StartUT is ~<c>rewindUT</c>). While the provisional has
        /// not yet flown past where the original flight ended, largest-EndUT hands the tie to
        /// the ORIGIN CHILD — whose post-rewind rows <c>RecordingTreeSplitter</c> retags to
        /// the superseded TIP, so <c>CommitTombstones</c> retires a payout that really was
        /// earned on the surviving fork. The row's UT is <c>&gt;= rewindUT</c> by
        /// construction, so the write-set's pre-rewind screen
        /// (<c>TombstoneAttributionHelper.IsPreRewindAttributedAction</c>) cannot save it:
        /// the defect is the ATTRIBUTION, not the retirement, so the fix belongs here.
        /// </para>
        /// <para>
        /// The override is scoped to tier 1 only and is inert whenever no session is armed
        /// (<c>sessionProvisionalId</c> is null, so nothing can be admitted). An unbound /
        /// trajectory-less provisional degrades to the status quo on its own: with no
        /// trajectory bounds and no <c>ExplicitStartUT</c>/<c>ExplicitEndUT</c>,
        /// <see cref="Recording.StartUT"/> and <see cref="Recording.EndUT"/> both resolve to
        /// <c>0.0</c>, so it brackets nothing but a <c>ut == 0.0</c> recovery. Tiers 2 and 3
        /// keep their existing max-EndUT semantics untouched.
        /// </para>
        /// <para>
        /// <b>The tie-break's identity test is DELIBERATELY WIDER than the NotCommitted
        /// eligibility rule above:</b> it asks only "is this the marker's provisional?", with
        /// no <c>MergeState</c> qualifier. That is not an accident of the hoist. On the
        /// <c>preserveMarker: true</c> merge paths there is a real window in which the
        /// provisional has already flipped to <c>CommittedProvisional</c> / <c>Immutable</c>
        /// while the session marker is STILL armed, and preferring it there is correct for
        /// the same reason as before the flip: it is the fork that survives, and past
        /// <c>SupersedeCommit.AppendRelations</c> it is provably not in the supersede
        /// subtree. Narrowing this test back to <c>NotCommitted</c> would reopen the bracket
        /// tie for exactly that window.
        /// </para>
        /// <para>
        /// <b>What this override does NOT decide, and what now narrows it:</b> the tie-break
        /// is name-blind - it inherits whatever candidate set reaches the tier walk. A
        /// same-name DIFFERENT-LAUNCH recovery during an armed session (an unrelated earlier
        /// launch of the same craft, still flying and recovered mid-session) would tag to
        /// the provisional where max-EndUT picked another recording; no career value is lost
        /// on either outcome, and the misattribution is the pre-existing name-identity class
        /// (<see cref="VesselLaunchIdentity"/>), not something this override introduced.
        /// <see cref="RecoveryRecordingPicker.FilterRecoveryCandidatesByLaunchGuid"/> now narrows exactly that class
        /// AHEAD of the tier walk, and the two COMPOSE rather than fight: the origin child
        /// and the provisional share the same inherited launch guid, so the filter never
        /// separates the two sides of this tie, while a foreign launch it drops is one this
        /// tie-break can then never see. Filter first, then tiers.
        /// </para>
        /// Returns null when no eligible recording matches <paramref name="vesselName"/>;
        /// no-candidate is preferred over a doomed one.
        /// <para>
        /// KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY stage 1: the name-matching candidate
        /// set is passed through <see cref="RecoveryRecordingPicker.FilterRecoveryCandidatesByLaunchGuid"/> BEFORE
        /// the tier walk, so a candidate whose recorded launch guid conclusively differs from
        /// the recovering vessel's never reaches the tiers. This overload carries no live
        /// guid (its callers only have a name), so for it the filter is inert by
        /// construction; the identity overload is where a seam with a <c>ProtoVessel</c>
        /// supplies one.
        /// </para>
        /// Internal static for testability.
        /// </summary>
        internal static string PickRecoveryRecordingId(string vesselName, double ut)
        {
            return PickRecoveryRecordingId(RecoveredVesselIdentity.FromRawName(vesselName), ut);
        }

        /// <summary>
        /// The live Re-Fly session's provisional recording id, or null when no session is
        /// armed. <c>ReferenceEquals</c> bypasses Unity's <c>Object ==</c> override so the
        /// no-scenario case (unit tests, non-flight callers) resolves to null instead of
        /// throwing.
        /// </summary>
        private static string ResolveActiveReFlyProvisionalRecordingId()
        {
            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario))
                return null;
            return scenario.ActiveReFlySessionMarker?.ActiveReFlyRecordingId;
        }

        /// <summary>
        /// The recording ids a recovery may be credited to: the Effective Recording Set
        /// (<see cref="EffectiveState.ComputeERS"/> - committed, not superseded, not
        /// rewind-retired) plus, during a live Re-Fly session, the members of the session's
        /// suppressed subtree that are themselves neither superseded nor retired.
        ///
        /// <para>
        /// [ERS-exempt file, ERS read here on purpose] This file is allowlisted for raw
        /// committed-list reads, but the recovery picker must not credit a recording that
        /// left the effective timeline: after a Re-Fly merge the superseded origin and its
        /// TIP still carry the fork's launch guid. ERS alone is not quite the set, because
        /// it also hides the live session's suppressed subtree - the origin being re-flown,
        /// which is not superseded until the merge. That subtree is re-admitted so the
        /// pre-existing mid-session behaviour holds, including the
        /// TOMBSTONE-BRACKET-TIE-MID-SESSION-PAYOUT tie-break in which the session
        /// provisional beats a bracketing origin. The provisional itself is NotCommitted and
        /// so never in ERS; the caller admits it by id.
        /// </para>
        /// </summary>
        internal static HashSet<string> ResolveRecoveryAdmissibleRecordingIds()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var ers = EffectiveState.ComputeERS();
            for (int i = 0; i < ers.Count; i++)
            {
                var rec = ers[i];
                if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                    ids.Add(rec.RecordingId);
            }

            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario)) return ids;
            var marker = scenario.ActiveReFlySessionMarker;
            if (marker == null) return ids;

            var suppressed = EffectiveState.ComputeSessionSuppressedSubtree(marker);
            if (suppressed.Count == 0) return ids;
            var recordings = RecordingStore.CommittedRecordings;
            if (recordings == null) return ids;
            var retired = EffectiveState.ComputeRewindRetiredRecordingIds(
                recordings, scenario.RecordingRewindRetirements);
            var suppressedSet = suppressed as HashSet<string>
                ?? new HashSet<string>(suppressed, StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (!suppressedSet.Contains(rec.RecordingId)) continue;
                if (rec.MergeState == MergeState.NotCommitted) continue;
                if (!EffectiveState.IsVisible(rec, scenario.RecordingSupersedes)) continue;
                if (retired.Contains(rec.RecordingId)) continue;
                ids.Add(rec.RecordingId);
            }
            return ids;
        }

        internal static string PickRecoveryRecordingId(RecoveredVesselIdentity identity, double ut)
        {
            return PickRecoveryRecording(identity, ut).RecordingId;
        }

        /// <summary>
        /// The picker's FULL result: the chosen recording id plus the two facts only the
        /// KERBAL XP leg consumes - the post-filter survivor set and the tier that chose
        /// among it.
        ///
        /// <para>
        /// KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY stage 2 needs both, because "the pick
        /// is genuinely ambiguous" is a statement about the SET the tier walked, not about
        /// the winner alone. The funds and science legs keep calling
        /// <see cref="PickRecoveryRecordingId"/> and see no behavior change whatever: their
        /// rows are re-derived idempotently from the effective ledger on every recalc, so a
        /// mis-scoped one is wrong but REVISABLE, and refusing them would drop a real payout
        /// to buy safety they do not need. That asymmetry is the whole argument of the entry.
        /// </para>
        ///
        /// <para>
        /// <see cref="RecoveryPickResult.Survivors"/> is the POST-filter list by
        /// construction - the same list the tier walk below iterates. Handing out the
        /// name-match set instead would let a consumer reason about candidates
        /// <see cref="RecoveryRecordingPicker.FilterRecoveryCandidatesByLaunchGuid"/> dropped, which is exactly the
        /// monotonicity break the filter's safety argument forbids.
        /// </para>
        ///
        /// <para>
        /// STAGE 3 - IDENTITY FIRST. The candidate set the tiers walk is chosen by identity
        /// before names are consulted: (1) every eligible recording that POSITIVELY carries
        /// the recovering vessel's launch guid (<see cref="RecoveryPickPath.LaunchGuid"/>;
        /// names ignored, so a renamed vessel still reaches its own recordings and a
        /// same-name launch never enters); else (2) the recording a genuine Parsek spawn came
        /// from, by its KSP-unique spawn pid (<see cref="RecoveryPickPath.SpawnPid"/>) or, once a
        /// rewind cleared that, by the spawn's link row (<see cref="RecoveryPickPath.SpawnLink"/>); else
        /// (3) the stage-1 name walk plus guid filter (<see cref="RecoveryPickPath.NameFallback"/>),
        /// for legacy id-less data and vessels no recording knows. The UT tiers below then
        /// choose the segment exactly as before, so chained segments of one launch still
        /// resolve to the bracketing segment, else the last one ended. On the launch-guid
        /// path every identity match carries one known guid, so stage 2's corroboration
        /// clause reads one-known-launch and its refusal cannot fire there. The single
        /// exception is deliberate: an active Re-Fly provisional whose own guid is still
        /// unknown is admitted on name, and stage 2 then reads that id-less member as
        /// uncorroborated - the safe direction for the irreversible row.
        /// </para>
        /// </summary>
        internal static RecoveryPickResult PickRecoveryRecording(
            RecoveredVesselIdentity identity, double ut)
        {
            var recordings = RecordingStore.CommittedRecordings;
            if (recordings == null)
            {
                return new RecoveryPickResult
                {
                    RecordingId = null,
                    Tier = RecoveryPickTier.None,
                    Survivors = new List<Recording>(),
                    NameMatchCount = 0,
                    GuidDropped = 0
                };
            }

            // The ACTIVE session's provisional is a legitimate target (it survives the
            // merge as the fork); every other NotCommitted recording is a zombie whose
            // id would dangle. Resolved once, outside the loop.
            string sessionProvisionalId = ResolveActiveReFlyProvisionalRecordingId();

            List<Recording> nameMatches, guidMatches, spawnMatches;
            Recording unknownGuidSessionProvisional;
            int zombieByName, zombieByGuid, zombieBySpawn;
            RecoveryRecordingPicker.ScanRecoveryCandidates(
                recordings, identity, ut, sessionProvisionalId,
                ResolveRecoveryAdmissibleRecordingIds(),
                out nameMatches, out guidMatches, out spawnMatches,
                out unknownGuidSessionProvisional,
                out zombieByName, out zombieByGuid, out zombieBySpawn);

            List<Recording> candidates;
            int guidDropped;
            int skippedZombieNotCommitted;
            string utLog = ut.ToString("F1", CultureInfo.InvariantCulture);
            RecoveryPickPath path = RecoveryRecordingPicker.SelectRecoveryCandidatePath(
                identity, utLog, nameMatches, guidMatches, spawnMatches,
                unknownGuidSessionProvisional, zombieByName, zombieByGuid, zombieBySpawn,
                out candidates, out guidDropped, out skippedZombieNotCommitted);
            int candidateCount = candidates.Count;

            // THE SESSION PROVISIONAL IS RESOLVED FROM THE CANDIDATE SET THE TIER WALK
            // WALKS, NOT PASS 1. Anything reading this - the summary line, and the tier-1
            // tie-break below - must see that set. Deriving it from the name-match set
            // instead would let a tie-break resurrect a candidate the stage-1 filter (or the
            // identity path) excluded, silently breaking the monotone property that is the
            // whole safety argument for the filter.
            // The TOMBSTONE-BRACKET-TIE-MID-SESSION-PAYOUT tie-break in the tier-1 body
            // below consumes THIS reference by identity (ReferenceEquals against a member of
            // `candidates`). It does NOT re-derive the provisional from `nameMatches`, from a
            // raw store walk, or from a per-iteration id comparison - all three would
            // reinstate an excluded candidate. Keep it that way.
            Recording admittedSessionProvisional =
                RecoveryRecordingPicker.FindSessionProvisionalAmong(candidates, sessionProvisionalId);

            RecoveryRecordingPicker.LogRecoveryGuidFilterOutcome(
                identity, utLog, path, guidDropped, candidateCount, nameMatches.Count);

            Recording bracketing;
            Recording bracketingSessionProvisional;
            Recording mostRecentEnded;
            Recording globalLatest;
            RecoveryRecordingPicker.WalkRecoveryPickTiers(
                candidates, ut, admittedSessionProvisional,
                out bracketing, out bracketingSessionProvisional,
                out mostRecentEnded, out globalLatest);

            // Tier-1 resolution: the admitted session provisional wins the bracket tie.
            Recording bracketPick = bracketingSessionProvisional ?? bracketing;

            Recording pick = bracketPick ?? mostRecentEnded ?? globalLatest;
            if (pick == null)
            {
                // Worth a positive trace: when the only name matches were zombie
                // provisionals, this untagged payout is the zombie skip working, not a
                // missing recording. Without this line the two are indistinguishable in a log.
                if (skippedZombieNotCommitted > 0)
                {
                    ParsekLog.Verbose(Tag,
                        $"PickRecoveryRecordingId: {identity.FormatForLog()} " +
                        $"ut={utLog} path={RecoveryPickAmbiguity.PathToken(path)} " +
                        $"nameMatches={nameMatches.Count.ToString(CultureInfo.InvariantCulture)} survivors=0 " +
                        $"skippedZombieNotCommitted={skippedZombieNotCommitted} tier=none " +
                        $"pick=<null> (only zombie provisionals matched; payout left untagged)");
                }
                return new RecoveryPickResult
                {
                    RecordingId = null,
                    Tier = RecoveryPickTier.None,
                    Survivors = candidates,
                    NameMatchCount = nameMatches.Count,
                    GuidDropped = guidDropped,
                    Path = path
                };
            }

            RecoveryPickTier pickTier = bracketPick != null ? RecoveryPickTier.Bracketing
                                      : mostRecentEnded != null ? RecoveryPickTier.MostRecentEnded
                                      : RecoveryPickTier.GlobalLatest;
            // ONE spelling of the tier tokens, shared with the stage-2 refusal line, so a
            // rename cannot desynchronize the two greps a live proof reads.
            string tier = RecoveryPickAmbiguity.TierToken(pickTier);
            // The tie decision rides the existing tier line rather than a second line:
            // one grep per pick, and the token is meaningless off tier 1 by construction.
            string bracketTie = bracketingSessionProvisional != null ? "session-provisional"
                              : bracketPick != null ? "max-end-ut"
                              : "n/a";
            // `candidates=` is deliberately NOT reused here: it used to mean the name-match
            // count and would now silently mean the survivor count. Both are logged under
            // unambiguous names instead, and nothing pinned the old token. On the identity
            // paths `nameMatches` is diagnostic only and the stage-1 filter did not run, so
            // `guidDropped` reads n/a rather than a misleading 0.
            string guidDroppedText = path == RecoveryPickPath.NameFallback
                ? guidDropped.ToString(CultureInfo.InvariantCulture)
                : "n/a";
            ParsekLog.Verbose(Tag,
                $"PickRecoveryRecordingId: {identity.FormatForLog()} ut={utLog} " +
                $"path={RecoveryPickAmbiguity.PathToken(path)} " +
                $"nameMatches={nameMatches.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"survivors={candidateCount.ToString(CultureInfo.InvariantCulture)} " +
                $"guidDropped={guidDroppedText} " +
                $"skippedZombieNotCommitted={skippedZombieNotCommitted} " +
                $"sessionProvisionalAdmitted={admittedSessionProvisional != null} " +
                $"tier={tier} bracketTie={bracketTie} pick={pick.RecordingId}");

            return new RecoveryPickResult
            {
                RecordingId = pick.RecordingId,
                Tier = pickTier,
                Survivors = candidates,
                NameMatchCount = nameMatches.Count,
                GuidDropped = guidDropped,
                Path = path
            };
        }
    }
}
