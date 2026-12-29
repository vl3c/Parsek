using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Per-row Seal action for Unfinished Flights. Seal permanently closes the
    /// slot by flipping its effective chain+supersede tip recording's
    /// MergeState from CommittedProvisional to Immutable (the single
    /// open/closed source of truth). A slot whose ship ended safely is closed
    /// already, so the seal is also recorded on the slot
    /// (<see cref="MarkSealedForGood"/>), which ends the offer of Fly on its row.
    /// This cannot be undone.
    /// </summary>
    internal static class UnfinishedFlightSealHandler
    {
        internal const string DialogName = "ParsekUFSealDialog";
        internal const string DialogLockId = "ParsekUFSealDialog";

        internal static Func<DateTime> UtcNowForTesting;
        internal static Func<bool> SavePersistentForTesting;
        internal static bool DialogLockActiveForTesting { get; private set; }

        internal static void ResetForTesting()
        {
            UtcNowForTesting = null;
            SavePersistentForTesting = null;
            DialogLockActiveForTesting = false;
        }

        internal static bool TrySeal(Recording rec, out string reason)
        {
            reason = null;
            if (rec == null)
            {
                reason = "recording-null";
                ParsekLog.Error("UnfinishedFlights",
                    "Seal could not resolve slot for rec=<null> reason=recording-null");
                return false;
            }

            // A rewatch puts the save folder back when it ends, so a seal made during it
            // would be lost (design-mission-rewatch.md 12 item 11).
            if (RewatchHooks.CallIsRunning())
            {
                reason = "rewatch-running";
                ParsekLog.Info("UnfinishedFlights",
                    $"Seal refused rec={rec.RecordingId ?? "<no-id>"} reason=rewatch-running");
                return false;
            }

            RewindPoint rp;
            int slotListIndex;
            string rejectReason;
            if (!UnfinishedFlightClassifier.TryResolveRewindPointForRecording(
                    rec, out rp, out slotListIndex, out rejectReason)
                || rp?.ChildSlots == null
                || slotListIndex < 0
                || slotListIndex >= rp.ChildSlots.Count)
            {
                reason = rejectReason ?? "slot-index-invalid";
                ParsekLog.Error("UnfinishedFlights",
                    $"Seal could not resolve slot for rec={rec.RecordingId ?? "<no-id>"} reason={reason}");
                return false;
            }

            var slot = rp.ChildSlots[slotListIndex];
            if (slot == null)
            {
                reason = "slot-null";
                ParsekLog.Error("UnfinishedFlights",
                    $"Seal could not resolve slot for rec={rec.RecordingId ?? "<no-id>"} reason=slot-null");
                return false;
            }

            // Seal is a permanent CommittedProvisional -> Immutable transition
            // on the slot's effective chain+supersede tip. Open/closed is read
            // from the tip MergeState (the single source of truth), so closing
            // the slot just means flipping the tip to Immutable. Idempotent: a
            // tip already Immutable is a no-op. Tips are disjoint across slots
            // (distinct origins -> distinct tips) so this cannot cross-close a
            // sibling slot.
            var scenarioForSupersedes = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> sealSupersedes =
                !object.ReferenceEquals(null, scenarioForSupersedes)
                    ? scenarioForSupersedes.RecordingSupersedes
                    : null;
            string tipId = slot.EffectiveRecordingId(sealSupersedes);
            Recording tipRec = FindCommittedRecordingById(tipId);
            if (tipRec == null)
            {
                // The slot resolved to an RP child slot, but its effective
                // chain+supersede tip recording is not in the committed store
                // (dangling supersede edge, or the tip was reaped out from
                // under the slot). Open/closed is read from the tip MergeState,
                // so with no tip there is nothing to flip to Immutable. Report a
                // hard failure instead of silently returning success: otherwise
                // the slot keeps reading as open while the UI claims "Sealed".
                reason = "tip-unresolvable";
                ParsekLog.Error("UnfinishedFlights",
                    $"Seal could not resolve effective tip for rec={rec.RecordingId ?? "<no-id>"} " +
                    $"tip={tipId ?? "<no-tip>"} reason=tip-unresolvable");
                return false;
            }
            MergeState oldState = tipRec.MergeState;
            if (tipRec.MergeState != MergeState.Immutable)
            {
                // .sfs metadata only: not FilesDirty, which would advance the sidecar epoch a
                // supply route built from this recording compares (as TreeCommitService does).
                tipRec.MergeState = MergeState.Immutable;
            }
            // Before the save below writes the slot.
            int marked = MarkSealedForGood(slot, scenarioForSupersedes);

            var scenario = ParsekScenario.Instance;
            bool persistedBeforeReap = true;
            if (!object.ReferenceEquals(null, scenario))
            {
                // Live variant (route-timeline events): Seal is a player click
                // in the Unfinished Flights UI; the tip flip changes ERS.
                scenario.BumpSupersedeStateVersionLive();
                persistedBeforeReap = PersistSealBeforeReap();
            }

            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                !object.ReferenceEquals(null, scenario)
                    ? scenario.RecordingSupersedes
                    : null;
            bool reapEligible = RewindPointReaper.IsReapEligible(rp, supersedes);
            bool willReap = persistedBeforeReap && reapEligible;
            int reaped = 0;
            if (willReap)
                reaped = RewindPointReaper.ReapOrphanedRPs();
            else if (reapEligible && !persistedBeforeReap)
            {
                ParsekLog.Warn("UnfinishedFlights",
                    $"Seal deferred RP reap until persistent save succeeds " +
                    $"rec={rec.RecordingId ?? "<no-id>"} rp={rp.RewindPointId ?? "<no-rp>"}");
            }

            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: the seal above applies to the
            // slot's effective tip, which now hops VesselSwitchContinuation branch
            // points, so the terminal this line reports must be read over the same
            // recording or the log names a terminal the seal was not taken on.
            Recording tip = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(
                rec, null);
            string terminal = tip?.TerminalStateValue.HasValue == true
                ? tip.TerminalStateValue.Value.ToString()
                : "<none>";
            string impact = willReap
                ? "willReap"
                : (reapEligible ? "deferredPersistence" : "stillBlocked");
            MergeState newState = tipRec.MergeState;

            ParsekLog.Info("UnfinishedFlights",
                $"Sealed slot={slotListIndex} rec={rec.RecordingId ?? "<no-id>"} " +
                $"bp={rp.BranchPointId ?? "<no-bp>"} rp={rp.RewindPointId ?? "<no-rp>"} " +
                $"tip={tipId ?? "<no-tip>"} mergeState={oldState}->{newState} " +
                $"terminal={terminal} reaperImpact={impact} reaped={reaped} " +
                $"slotsMarked={marked}");
            return true;
        }

        /// <summary>
        /// Writes <see cref="ChildSlot.SealedForGood"/> on <paramref name="slot"/> and on every
        /// other slot with the same effective tip, and returns how many slots carry it. A ship
        /// that dropped two controllable parts has one slot in each of the two rewind points: a
        /// row resolves to the newest point, and falls back to the older one when that is reaped.
        /// </summary>
        internal static int MarkSealedForGood(ChildSlot slot, ParsekScenario scenario)
        {
            if (slot == null) return 0;
            slot.SealedForGood = true;
            int marked = 1;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return marked;

            string tipId = slot.EffectiveRecordingId(scenario.RecordingSupersedes);
            if (string.IsNullOrEmpty(tipId)) return marked;
            foreach (RewindPoint point in scenario.RewindPoints)
            {
                if (point?.ChildSlots == null) continue;
                foreach (ChildSlot other in point.ChildSlots)
                {
                    if (other == null || object.ReferenceEquals(other, slot)
                        || !string.Equals(other.EffectiveRecordingId(scenario.RecordingSupersedes),
                            tipId, StringComparison.Ordinal))
                        continue;
                    other.SealedForGood = true;
                    marked++;
                }
            }
            return marked;
        }

        private static Recording FindCommittedRecordingById(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            // Open/closed is read from the slot's effective tip MergeState;
            // EffectiveState owns the raw committed-list read (allowlisted for
            // the ERS/ELS grep gate). The tip may be NotCommitted, which ERS
            // would filter out, so route through the raw-by-id helper.
            return EffectiveState.FindCommittedRecordingByIdRaw(recordingId);
        }

        private static bool PersistSealBeforeReap()
        {
            var saveHook = SavePersistentForTesting;
            if (saveHook != null)
            {
                bool saved = saveHook();
                ParsekLog.Info("UnfinishedFlights",
                    $"Seal persisted before RP reap via test hook saved={saved}");
                return saved;
            }

            if (HighLogic.CurrentGame != null
                && !string.IsNullOrEmpty(HighLogic.SaveFolder))
            {
                string result = GamePersistence.SaveGame(
                    "persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                if (string.IsNullOrEmpty(result))
                {
                    ParsekLog.Warn("UnfinishedFlights",
                        "Seal persistent save before RP reap returned empty result");
                    return false;
                }
                else
                {
                    ParsekLog.Info("UnfinishedFlights",
                        "Seal persisted to persistent.sfs before RP reap");
                }
                return true;
            }

            ParsekLog.Verbose("UnfinishedFlights",
                "Seal skipped persistent save before RP reap " +
                "(no HighLogic.CurrentGame / SaveFolder — test harness or pre-scene path)");
            return true;
        }

        /// <summary>
        /// Builds the player-facing seal confirmation text. Pure over the recording
        /// graph so the terminal it names can be asserted headless.
        /// REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: PLAYER-FACING. TrySeal flips the
        /// slot's EFFECTIVE TIP, which hops VesselSwitchContinuation branch points,
        /// so the terminal is read over the same walk. Reading the origin's own
        /// terminal here would show "Unknown" (or a stale pre-switch terminal) in the
        /// one dialog that asks the player to approve a permanent, undoable action.
        /// </summary>
        /// <param name="formatDate">Writes a game time as a calendar date.</param>
        internal static string BuildConfirmationBody(Recording rec, Func<double, string> formatDate)
        {
            if (rec == null) return null;

            string vesselName = string.IsNullOrEmpty(rec.VesselName)
                ? rec.RecordingId ?? "<unnamed>"
                : rec.VesselName;
            Recording tip = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(
                rec, null);
            string ending = FormatEnding(tip?.TerminalStateValue,
                formatDate?.Invoke((tip ?? rec).EndUT));

            return
                $"Seal \"{vesselName}\"{ending}?\n\n" +
                "This cannot be undone. After sealing, this flight is permanently merged to timeline in its current state.\n\n" +
                "If you might want to re-fly this flight later, click Cancel.";
        }

        /// <summary>
        /// The seal question's parenthesis: how the flight ended in a plain word, and the game
        /// date of that same ending (owner, 2026-12-29). Empty when neither is known. Pure.
        /// </summary>
        internal static string FormatEnding(TerminalState? terminal, string dateText)
        {
            string word = EndingWord(terminal);
            bool dated = !string.IsNullOrEmpty(dateText);
            if (word == null && !dated)
                return "";
            return " (" + (word ?? "ended") + (dated ? " on " + dateText : "") + ")";
        }

        /// <summary>The player's word for an ending, or null when the ending is not known. Pure.</summary>
        internal static string EndingWord(TerminalState? terminal)
        {
            switch (terminal)
            {
                case TerminalState.Orbiting: return "in orbit";
                case TerminalState.Landed: return "landed";
                case TerminalState.Splashed: return "splashed down";
                case TerminalState.SubOrbital: return "still in flight";
                case TerminalState.Destroyed: return "crashed";
                case TerminalState.Recovered: return "recovered";
                case TerminalState.Docked: return "docked";
                case TerminalState.Boarded: return "boarded";
                case TerminalState.Disassembled: return "dismantled";
                default: return null;
            }
        }

        internal static void ShowConfirmation(Recording rec, Func<double, string> formatDate)
        {
            if (rec == null)
            {
                ParsekLog.Warn("UnfinishedFlights", "Seal confirmation requested for null recording");
                return;
            }

            string body = BuildConfirmationBody(rec, formatDate);

            var captured = rec;

            PopupDialog.DismissPopup(DialogName);
            LockInput();
            PopupDialog popup = PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(
                    DialogName,
                    body,
                    "Confirm: Seal Unfinished Flight",
                    HighLogic.UISkin,
                    new DialogGUIButton("Seal Permanently", () =>
                    {
                        try
                        {
                            TrySeal(captured, out string sealReason);
                        }
                        finally
                        {
                            ClearLock();
                        }
                    }),
                    new DialogGUIButton("Cancel", () => CancelConfirmation(captured, "button"))
                ),
                false,
                HighLogic.UISkin);
            if (popup != null)
            {
                // Stock closes a popup on Esc whatever controls are locked, and runs no button:
                // OnDismiss is the only call it makes. A button's own dismiss does not make it.
                popup.OnDismiss += () => CancelConfirmation(captured, "escape");
            }
            else
            {
                ClearLock();
                ParsekLog.Warn("UnfinishedFlights",
                    $"Seal confirmation did not open rec={captured.RecordingId ?? "<no-id>"} - input lock cleared");
            }
        }

        /// <summary>The player backs out of the confirmation (Cancel or Esc): nothing is sealed.</summary>
        internal static void CancelConfirmation(Recording rec, string via)
        {
            ParsekLog.Info("UnfinishedFlights",
                $"Seal cancelled rec={rec?.RecordingId ?? "<no-id>"} via={via}");
            ClearLock();
        }

        internal static void LockInput()
        {
            InputLockManager.SetControlLock(ControlTypes.All, DialogLockId);
            DialogLockActiveForTesting = true;
            ParsekLog.Verbose("UnfinishedFlights", $"Seal dialog input lock set ({DialogLockId})");
        }

        internal static void ClearLock()
        {
            InputLockManager.RemoveControlLock(DialogLockId);
            DialogLockActiveForTesting = false;
            ParsekLog.Verbose("UnfinishedFlights", $"Seal dialog input lock cleared ({DialogLockId})");
        }
    }
}
