using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What <see cref="PredictedTouchdownStockFate.Decide"/> concluded for one committed
    /// recording that ends in a chute touchdown Parsek predicted (Landed / Splashed with
    /// <see cref="Recording.TerminalPredicted"/>).
    /// </summary>
    internal enum PredictedTouchdownOutcome
    {
        // Not a predicted Landed / Splashed ending: nothing to reconcile.
        NotPredictedTouchdown,
        // The recording carries no launch guid; a bare pid never identifies the vessel.
        NoLaunchGuid,
        // A live session owns the recording (its tree is the active or pending tree, a Re-Fly
        // runs, or a live tree docked / boarded the vessel): that session's commit decides.
        OwnedElsewhere,
        // The replay already spawned the recording's vessel (a Parsek spawn, not the adoption
        // of the recorded vessel): the spawned vessel's fate is its own.
        MaterializedBySpawn,
        // The scene has not run long enough for stock's deletion check to have had its chance.
        SceneNotSettled,
        // The player flies the vessel: the takeover path (owner ruling Q1b) owns it.
        VesselIsActive,
        // (a) The vessel is down (landed or splashed): the prediction agrees with stock.
        Consistent,
        // Still in the air before the predicted touchdown (plus the margin): stock decides.
        StockStillDeciding,
        // In the air past the touchdown, loaded and unpacked: stock physics decides right now.
        StockStillSimulating,
        // A predicted final orbit (owner ruling Q8) whose vessel stock still holds where the
        // prediction says (HeldFinalOrbitComparison agrees): left as committed.
        FinalOrbitHeld,
        // A predicted final orbit stock still holds, but nothing the recording claims now can be
        // compared with stock's orbit (no live orbit, before the prediction, past the final
        // conic's horizon): left as committed.
        FinalOrbitNotCompared,
        // In the air past the touchdown, on rails, still falling toward stock's deletion line.
        StockMayStillRemove,
        // Gone, and the player recovered or terminated it (a ledger row says so, Q13).
        RemovedByPlayer,
        // Gone, because another ship absorbed it in a dock or a grab, or its kerbal boarded
        // (Recording.MergedAwayUT), in a flight no committed tree records: it flies on under
        // another guid, so nothing here says how it ended. Left as committed.
        MergedIntoAnotherShip,
        // Gone, but stock was never seen holding it in this timeline (a rewind to before it,
        // an older recording): the replay materializes it at the touchdown as usual.
        NotInThisTimeline,
        // Contradicted on this pass; acted on once a later pass sees the same again.
        AwaitingConfirmation,
        // (b) Stock held the vessel in this timeline and it is gone with no recovery, merge or
        // termination: stock deleted it (Vessel.CheckKill, crew killed). Owner ruling Q4d.
        StockDeleted,
        // (c) Stock kept the vessel in the air past the touchdown, or holds a predicted final
        // orbit on another body or orbit: the prediction was wrong.
        Contradicted,
    }

    /// <summary>The recording half of a predicted-touchdown decision (no live reads).</summary>
    internal struct PredictedTouchdownCandidateFacts
    {
        public bool IsPredictedTouchdown;
        // A predicted final orbit (Orbiting / SubOrbital, owner ruling Q8): only its
        // disappearance is reconciled.
        public bool IsPredictedFinalOrbit;
        public bool HasLaunchGuid;
        public bool OwnedElsewhere;
        public bool MaterializedBySpawn;
        public bool RemovedByPlayer;
        public double TouchdownUT;
        public double StockHeldUT;
        // The vessel was merged into another ship (Recording.MergedAwayUT).
        public bool MergedAway;
    }

    /// <summary>One <see cref="PredictedTouchdownStockFate.EvaluatePass"/> pass.</summary>
    internal sealed class PredictedTouchdownPassResult
    {
        public readonly List<Recording> StockDeleted = new List<Recording>();
        public readonly List<Recording> Contradicted = new List<Recording>();
        // Predicted touchdowns gone with a recovery or termination row (Q13): the host converts
        // the ones a Re-Fly Merge recorded as recovered before the touchdown (todo
        // ABANDONED-STAGE-REFLY-RECOVERY-TOUCHDOWN). A final orbit is never listed: no recovery
        // converts one (PredictedEndingRecovery.DecideRecovery).
        public readonly List<Recording> RemovedByPlayer = new List<Recording>();
        // Candidates whose vessel stock holds right now (the host stamps StockHeldVesselUT).
        public readonly List<Recording> Sighted = new List<Recording>();
        // The earliest UT at which a held final orbit's prediction changes conic: worth a pass then.
        public double NextDueUT = double.PositiveInfinity;
        public readonly Dictionary<PredictedTouchdownOutcome, int> Counts =
            new Dictionary<PredictedTouchdownOutcome, int>();
        public int Candidates;
        // Predicted touchdowns / final orbits on a linked old tip (split rule v4 5.4), never
        // candidates: the later flight continued the vessel from the old tip's commit end.
        public int LinkedOldTips;
        // A vessel still in the air, or a sighting awaiting confirmation: look again soon.
        public bool NeedsRecheck;
        public bool AwaitingConfirmation;

        internal int Count(PredictedTouchdownOutcome outcome)
        {
            return Counts.TryGetValue(outcome, out int n) ? n : 0;
        }
    }

    /// <summary>
    /// Owner rulings P-STOCK / Q4c / Q4d: a chute descent Parsek predicted to a touchdown while
    /// the craft was still in the game is only a forecast; stock decides in the background.
    /// When stock deletes the craft (<c>Vessel.CheckKill</c>: packed, in the air, above 1 kPa
    /// outside the active vessel's pack range; MurderCrew + Die; no <c>onVesselTerminated</c>)
    /// the committed recording must say what stock did (Destroyed, crew dead, the ghost comes
    /// down under its canopies and ends quietly, nothing spawns), and the end-of-recording
    /// spawn must never bring the deleted craft back.
    /// <para>The discriminator between "stock deleted it" and "this timeline has not reached
    /// it yet" (a rewind to before the flight, whose replay must still spawn the craft at its
    /// touchdown) is <see cref="Recording.StockHeldVesselUT"/>: stamped only from a live read
    /// of the current stock state (the commit while the craft is in the game, and every
    /// reconciler pass that finds it), and cleared by every time-travel load that loads a
    /// stock state from before the stamp (<see cref="ForgetStockHeldAfterTimeTravel"/>). A
    /// stamp therefore means "stock held this vessel in the timeline the game is in now", so
    /// its absence from stock is stock's decision unless a recovery / termination row or a
    /// live merge explains it.</para>
    /// <para>A final orbit a predicted tail reached (owner ruling Q8, <see cref="IsPredictedFinalOrbit"/>)
    /// runs through the same pass with the same "gone" rules (two sightings, the stock-held
    /// stamp): gone from stock in this timeline with no recovery, termination or merge, stock
    /// destroyed it (an encounter or a deletion the predictor missed) and it ends Destroyed,
    /// crew dead, quietly. A vessel stock still holds is compared with the prediction
    /// (<see cref="HeldFinalOrbitComparison"/>): held on another body or orbit (or on the
    /// ground) on two passes, the prediction is contradicted and dropped as a contradicted
    /// touchdown is, and the ending follows the live vessel; held where predicted, or not
    /// comparable, it is left as committed.</para>
    /// <para>Pure decisions plus two guarded live reads (the guid lookup and the clock), each
    /// behind a test override; the committed-history change is
    /// <c>PredictedCrashReconciler.ApplyStockDeletion</c>, the scene host is
    /// <c>PredictedCrashReconcilerHost</c>.</para>
    /// </summary>
    internal static class PredictedTouchdownStockFate
    {
        internal const string LogTag = "PredictedTouchdownReconcile";

        /// <summary>Game seconds past the predicted touchdown before a craft still in the air
        /// can contradict it (the crash rule's margin).</summary>
        internal const double TouchdownMarginSeconds = 10.0;

        /// <summary>Real seconds between the two passes that must both see the same verdict.</summary>
        internal const double ConfirmRealSeconds = 2.0;

        private const double UtEpsilon = 1e-6;

        /// <summary>Test seam replacing the live lookup: guid (N form) -> live (true), gone
        /// (false) or unknown (null).</summary>
        internal static Func<string, bool?> LiveVesselByGuidOverrideForTesting;

        /// <summary>Test seam replacing the live clock (NaN = unknown).</summary>
        internal static Func<double> NowUTOverrideForTesting;

        internal static void ResetForTesting()
        {
            LiveVesselByGuidOverrideForTesting = null;
            NowUTOverrideForTesting = null;
        }

        /// <summary>Pure: a Landed / Splashed ending that is Parsek's own prediction.</summary>
        internal static bool IsPredictedTouchdown(Recording rec)
        {
            return rec != null
                && rec.TerminalPredicted
                && (rec.TerminalStateValue == TerminalState.Landed
                    || rec.TerminalStateValue == TerminalState.Splashed);
        }

        /// <summary>
        /// Pure: an Orbiting / SubOrbital ending a predicted tail reached (owner ruling Q8,
        /// <see cref="RecordingFinalizationCacheApplier.MarkPredictedFinalOrbit"/>). Stock holds
        /// the vessel on rails meanwhile; when it is gone from stock in this timeline with no
        /// recovery, termination or merge, stock destroyed it (an encounter or a deletion the
        /// predictor did not foresee) and the recording follows (P-STOCK).
        /// </summary>
        internal static bool IsPredictedFinalOrbit(Recording rec)
        {
            return rec != null
                && rec.TerminalPredicted
                && (rec.TerminalStateValue == TerminalState.Orbiting
                    || rec.TerminalStateValue == TerminalState.SubOrbital);
        }

        /// <summary>Pure: a predicted ending whose fate this reconciler reads from stock: a
        /// chute touchdown or a final orbit.</summary>
        internal static bool IsStockFatePrediction(Recording rec)
        {
            return IsPredictedTouchdown(rec) || IsPredictedFinalOrbit(rec);
        }

        /// <summary>
        /// Pure: a crash Parsek predicted for a whole vessel (a surviving breakup remnant is no
        /// prediction, owner ruling Q6b).
        /// </summary>
        internal static bool IsPredictedCrash(Recording rec)
        {
            return rec != null
                && rec.TerminalStateValue == TerminalState.Destroyed
                && rec.TerminalPredicted
                && !PredictedEndingTakeover.IsSurvivingBreakupRemnant(rec);
        }

        /// <summary>
        /// Pure: a predicted crash that did not happen because another ship took the craft along
        /// first (<see cref="Recording.MergedAwayUT"/>), in a flight no committed tree records. The
        /// committed ending stays as it is; what reads it (crew rows, status, tail) asks here. A
        /// load of a world from before the merge clears the stamp, and the crash counts again.
        /// </summary>
        internal static bool IsMergedAwayCrash(Recording rec)
        {
            return rec != null && IsFinite(rec.MergedAwayUT) && IsPredictedCrash(rec);
        }

        /// <summary>Pure: the recording's launch guid in N form, null when unknown or empty.</summary>
        internal static string UsableLaunchGuid(Recording rec)
        {
            string guid = VesselLaunchIdentity.NormalizeGuid(rec?.RecordedVesselGuid);
            if (guid == null
                || string.Equals(guid, Guid.Empty.ToString("N", CultureInfo.InvariantCulture),
                    StringComparison.OrdinalIgnoreCase))
                return null;
            return guid;
        }

        /// <summary>
        /// Pure: the replay spawned a vessel for this recording (a Parsek spawn pid). The
        /// adoption of the recorded vessel itself (<c>SpawnedVesselPersistentId ==
        /// VesselPersistentId</c>) is not a spawn: the adopted vessel is the one stock decides
        /// about.
        /// </summary>
        internal static bool IsMaterializedBySpawn(Recording rec)
        {
            return rec != null
                && rec.SpawnedVesselPersistentId != 0
                && rec.SpawnedVesselPersistentId != rec.VesselPersistentId;
        }

        /// <summary>Pure: the recording half of the decision.</summary>
        internal static PredictedTouchdownCandidateFacts BuildCandidate(
            Recording rec, Func<Recording, bool> isOwnedElsewhere, Func<Recording, bool> isRemovedByPlayer)
        {
            var facts = new PredictedTouchdownCandidateFacts
            {
                TouchdownUT = double.NaN,
                StockHeldUT = double.NaN,
            };
            facts.IsPredictedTouchdown = IsPredictedTouchdown(rec);
            facts.IsPredictedFinalOrbit = !facts.IsPredictedTouchdown && IsPredictedFinalOrbit(rec);
            if (!facts.IsPredictedTouchdown && !facts.IsPredictedFinalOrbit)
                return facts;
            facts.HasLaunchGuid = UsableLaunchGuid(rec) != null;
            facts.OwnedElsewhere = isOwnedElsewhere != null && isOwnedElsewhere(rec);
            facts.MaterializedBySpawn = IsMaterializedBySpawn(rec);
            facts.RemovedByPlayer = isRemovedByPlayer != null && isRemovedByPlayer(rec);
            facts.TouchdownUT = rec.EndUT;
            facts.StockHeldUT = rec.StockHeldVesselUT;
            facts.MergedAway = IsFinite(rec.MergedAwayUT);
            return facts;
        }

        /// <summary>
        /// Pure: the decision for one recording, rows checked in the order of
        /// <see cref="PredictedTouchdownOutcome"/>. A vanished vessel needs no clock: stock
        /// decides at the deletion, which is before the predicted touchdown.
        /// </summary>
        internal static PredictedTouchdownOutcome Decide(
            PredictedTouchdownCandidateFacts candidate,
            PredictedCrashLiveFacts live,
            double nowUT,
            bool sceneSettled,
            bool observedBefore,
            double secondsSinceFirstObservation,
            HeldFinalOrbitResult finalOrbit = default(HeldFinalOrbitResult))
        {
            if (!candidate.IsPredictedTouchdown && !candidate.IsPredictedFinalOrbit)
                return PredictedTouchdownOutcome.NotPredictedTouchdown;
            if (!candidate.HasLaunchGuid)
                return PredictedTouchdownOutcome.NoLaunchGuid;
            if (candidate.OwnedElsewhere)
                return PredictedTouchdownOutcome.OwnedElsewhere;
            if (candidate.MaterializedBySpawn)
                return PredictedTouchdownOutcome.MaterializedBySpawn;
            if (!sceneSettled)
                return PredictedTouchdownOutcome.SceneNotSettled;

            bool confirmed = observedBefore && secondsSinceFirstObservation >= ConfirmRealSeconds;
            if (live.Found)
            {
                if (live.IsActiveVessel)
                    return PredictedTouchdownOutcome.VesselIsActive;
                if (candidate.IsPredictedFinalOrbit)
                    return DecideHeldFinalOrbit(live, finalOrbit, confirmed);
                if (live.LandedOrSplashed)
                    return PredictedTouchdownOutcome.Consistent;
                if (!IsFinite(candidate.TouchdownUT) || !IsFinite(nowUT)
                    || nowUT <= candidate.TouchdownUT + TouchdownMarginSeconds)
                    return PredictedTouchdownOutcome.StockStillDeciding;
                if (live.InPhysics)
                    return PredictedTouchdownOutcome.StockStillSimulating;
                if (TrajectoryReachesStockRemoval(
                        live.Eccentricity, live.PeriapsisAltitude, live.Descending, live.StockRemovalAltitude))
                    return PredictedTouchdownOutcome.StockMayStillRemove;
                return confirmed
                    ? PredictedTouchdownOutcome.Contradicted
                    : PredictedTouchdownOutcome.AwaitingConfirmation;
            }

            if (candidate.RemovedByPlayer)
                return PredictedTouchdownOutcome.RemovedByPlayer;
            if (candidate.MergedAway)
                return PredictedTouchdownOutcome.MergedIntoAnotherShip;
            if (!IsFinite(candidate.StockHeldUT))
                return PredictedTouchdownOutcome.NotInThisTimeline;
            return confirmed
                ? PredictedTouchdownOutcome.StockDeleted
                : PredictedTouchdownOutcome.AwaitingConfirmation;
        }

        /// <summary>
        /// Pure: a predicted final orbit whose vessel stock holds. In physics stock is still
        /// moving it (drag, the player nearby); otherwise the comparison decides: another body
        /// or orbit, or the ground, contradicts the prediction once confirmed.
        /// </summary>
        internal static PredictedTouchdownOutcome DecideHeldFinalOrbit(
            PredictedCrashLiveFacts live, HeldFinalOrbitResult finalOrbit, bool confirmed)
        {
            if (live.InPhysics)
                return PredictedTouchdownOutcome.StockStillSimulating;
            switch (finalOrbit.Verdict)
            {
                case HeldFinalOrbitVerdict.Agrees:
                    return PredictedTouchdownOutcome.FinalOrbitHeld;
                case HeldFinalOrbitVerdict.Differs:
                    return confirmed
                        ? PredictedTouchdownOutcome.Contradicted
                        : PredictedTouchdownOutcome.AwaitingConfirmation;
                default:
                    return PredictedTouchdownOutcome.FinalOrbitNotCompared;
            }
        }

        /// <summary>
        /// Pure over its inputs: one pass over <paramref name="recordings"/> (the effective
        /// committed set). <paramref name="liveLookup"/> is called once per settled, identified
        /// candidate no session owns. <paramref name="firstObserved"/> holds, per recording and
        /// verdict kind, the real time a pass first saw it; a verdict acts on a later pass at
        /// least <see cref="ConfirmRealSeconds"/> on, and a sighting no longer seen is dropped.
        /// Recordings in <paramref name="skipIds"/> (failed to apply this scene) are left alone.
        /// A held final orbit is compared with <see cref="PredictedCrashLiveFacts.LiveOrbit"/>
        /// (<see cref="HeldFinalOrbitComparison.Compare"/>; <paramref name="gravParameterOfBody"/>
        /// bounds a closed final conic around another body).
        /// </summary>
        internal static PredictedTouchdownPassResult EvaluatePass(
            IReadOnlyList<Recording> recordings,
            Func<Recording, bool> isOwnedElsewhere,
            Func<Recording, bool> isRemovedByPlayer,
            Func<Recording, PredictedCrashLiveFacts> liveLookup,
            double nowUT,
            bool sceneSettled,
            double realtimeNow,
            Dictionary<string, double> firstObserved,
            ICollection<string> skipIds = null,
            Func<string, double> gravParameterOfBody = null)
        {
            var result = new PredictedTouchdownPassResult();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (recordings != null)
            {
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                        continue;
                    if (skipIds != null && skipIds.Contains(rec.RecordingId))
                        continue;
                    PredictedTouchdownCandidateFacts candidate =
                        BuildCandidate(rec, isOwnedElsewhere, isRemovedByPlayer);
                    if (!candidate.IsPredictedTouchdown && !candidate.IsPredictedFinalOrbit)
                        continue;
                    if (LinkedOldTip.Is(rec, recordings))
                    {
                        result.LinkedOldTips++;
                        continue;
                    }
                    result.Candidates++;

                    bool lookupDue = sceneSettled && candidate.HasLaunchGuid && !candidate.OwnedElsewhere
                        && !candidate.MaterializedBySpawn && liveLookup != null;
                    PredictedCrashLiveFacts live = lookupDue ? liveLookup(rec) : default(PredictedCrashLiveFacts);
                    string key = rec.RecordingId + (live.Found ? "|contradicted" : "|gone");
                    bool observed = firstObserved != null && firstObserved.ContainsKey(key);
                    double since = observed ? realtimeNow - firstObserved[key] : double.NaN;

                    HeldFinalOrbitResult finalOrbit = candidate.IsPredictedFinalOrbit && live.Found
                        ? HeldFinalOrbitComparison.Compare(
                            rec, nowUT, live.LandedOrSplashed, live.LiveOrbit, gravParameterOfBody)
                        : default(HeldFinalOrbitResult);
                    PredictedTouchdownOutcome outcome = Decide(
                        candidate, live, nowUT, sceneSettled, observed, since, finalOrbit);
                    result.Counts[outcome] = result.Count(outcome) + 1;
                    NoteHeldFinalOrbit(result, rec, outcome, finalOrbit);
                    if (live.Found)
                        result.Sighted.Add(rec);

                    switch (outcome)
                    {
                        case PredictedTouchdownOutcome.StockStillDeciding:
                        case PredictedTouchdownOutcome.StockStillSimulating:
                        case PredictedTouchdownOutcome.StockMayStillRemove:
                            result.NeedsRecheck = true;
                            break;
                        case PredictedTouchdownOutcome.AwaitingConfirmation:
                            result.NeedsRecheck = true;
                            result.AwaitingConfirmation = true;
                            seen.Add(key);
                            if (firstObserved != null && !observed)
                                firstObserved[key] = realtimeNow;
                            break;
                        case PredictedTouchdownOutcome.StockDeleted:
                            seen.Add(key);
                            result.StockDeleted.Add(rec);
                            break;
                        case PredictedTouchdownOutcome.Contradicted:
                            seen.Add(key);
                            result.Contradicted.Add(rec);
                            break;
                        case PredictedTouchdownOutcome.RemovedByPlayer:
                            if (candidate.IsPredictedTouchdown)
                                result.RemovedByPlayer.Add(rec);
                            break;
                    }
                }
            }

            if (firstObserved != null && firstObserved.Count > 0)
            {
                var stale = new List<string>();
                foreach (string k in firstObserved.Keys)
                    if (!seen.Contains(k))
                        stale.Add(k);
                for (int i = 0; i < stale.Count; i++)
                    firstObserved.Remove(stale[i]);
            }
            return result;
        }

        /// <summary>
        /// The final-orbit half of one pass entry: schedules the next look at a predicted conic
        /// change and logs a disagreement (a standing condition on a polled pass, so rate-limited
        /// per recording and reason).
        /// </summary>
        private static void NoteHeldFinalOrbit(
            PredictedTouchdownPassResult result, Recording rec, PredictedTouchdownOutcome outcome,
            HeldFinalOrbitResult finalOrbit)
        {
            if (outcome == PredictedTouchdownOutcome.FinalOrbitHeld
                || outcome == PredictedTouchdownOutcome.FinalOrbitNotCompared)
            {
                if (finalOrbit.NextCheckUT < result.NextDueUT)
                    result.NextDueUT = finalOrbit.NextCheckUT;
                return;
            }
            if (finalOrbit.Verdict != HeldFinalOrbitVerdict.Differs
                || (outcome != PredictedTouchdownOutcome.AwaitingConfirmation
                    && outcome != PredictedTouchdownOutcome.Contradicted))
                return;
            ParsekLog.InfoRateLimited(LogTag,
                "final-orbit-differs|" + rec.RecordingId + "|" + (finalOrbit.Reason ?? ""),
                "Held final orbit differs from stock: rec=" + rec.RecordingId
                + " vessel='" + (rec.VesselName ?? "") + "' outcome=" + outcome + " "
                + HeldFinalOrbitComparison.Format(finalOrbit)
                + " - stock holds the vessel elsewhere; a confirmed difference drops the prediction");
        }

        /// <summary>One summary line for a pass.</summary>
        internal static string FormatPassSummary(
            PredictedTouchdownPassResult pass, string scene, double nowUT, int deleted, int contradicted, int failed)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Touchdown pass: scene={0} nowUT={1} candidates={2} stockDeleted={3} contradicted={4} " +
                "failed={5} consistent={6} stillDeciding={7} stillSimulating={8} mayStillRemove={9} " +
                "awaitingConfirmation={10} removedByPlayer={11} notInThisTimeline={12} spawned={13} " +
                "active={14} ownedElsewhere={15} noLaunchGuid={16} recheck={17} finalOrbitHeld={18} " +
                "finalOrbitNotCompared={19} linkedOldTips={20} mergedAway={21}",
                scene ?? "(none)",
                FormatUT(nowUT),
                pass.Candidates,
                deleted,
                contradicted,
                failed,
                pass.Count(PredictedTouchdownOutcome.Consistent),
                pass.Count(PredictedTouchdownOutcome.StockStillDeciding),
                pass.Count(PredictedTouchdownOutcome.StockStillSimulating),
                pass.Count(PredictedTouchdownOutcome.StockMayStillRemove),
                pass.Count(PredictedTouchdownOutcome.AwaitingConfirmation),
                pass.Count(PredictedTouchdownOutcome.RemovedByPlayer),
                pass.Count(PredictedTouchdownOutcome.NotInThisTimeline),
                pass.Count(PredictedTouchdownOutcome.MaterializedBySpawn),
                pass.Count(PredictedTouchdownOutcome.VesselIsActive),
                pass.Count(PredictedTouchdownOutcome.OwnedElsewhere),
                pass.Count(PredictedTouchdownOutcome.NoLaunchGuid),
                pass.NeedsRecheck ? "true" : "false",
                pass.Count(PredictedTouchdownOutcome.FinalOrbitHeld),
                pass.Count(PredictedTouchdownOutcome.FinalOrbitNotCompared),
                pass.LinkedOldTips,
                pass.Count(PredictedTouchdownOutcome.MergedIntoAnotherShip));
        }

        /// <summary>
        /// Pure: does a vessel on this orbit still reach the altitude under which stock deletes
        /// it? A low point at or under the line does on a bound orbit (it comes round again) and
        /// on an unbound one before its periapsis; an unreadable orbit counts as reaching it, so
        /// a prediction stays until the evidence is clear. Shared with the crash reconciler.
        /// </summary>
        internal static bool TrajectoryReachesStockRemoval(
            double eccentricity, double periapsisAltitude, bool descending, double stockRemovalAltitude)
        {
            if (!IsFinite(eccentricity) || !IsFinite(periapsisAltitude))
                return true;
            double line = IsFinite(stockRemovalAltitude) && stockRemovalAltitude > 0.0
                ? stockRemovalAltitude
                : 0.0;
            if (periapsisAltitude > line)
                return false;
            return eccentricity < 1.0 || descending;
        }

        // ------------------------------------------------------------------ the stamp

        /// <summary>
        /// Records that stock held the recording's vessel at <paramref name="ut"/> in the
        /// current timeline (keeps the later of the two). Returns true when it moved. A vessel
        /// held after its merge stamp is one of its own again (the world went back to before the
        /// merge), so the merge stamp goes.
        /// </summary>
        internal static bool NoteStockHeld(Recording rec, double ut)
        {
            if (rec == null || !IsFinite(ut))
                return false;
            if (IsFinite(rec.StockHeldVesselUT) && rec.StockHeldVesselUT >= ut)
                return false;
            rec.StockHeldVesselUT = ut;
            if (IsFinite(rec.MergedAwayUT) && rec.MergedAwayUT < ut)
                rec.MergedAwayUT = double.NaN;
            return true;
        }

        /// <summary>
        /// The vessel with launch guid <paramref name="guid"/> is being merged into another ship
        /// right now (<c>onPartCouple</c>: stock destroys the <c>from</c> vessel and its
        /// <c>Vessel.id</c> with it; or its kerbal boarded). Every predicted touchdown or final
        /// orbit of that vessel notes it, so neither a later pass nor the spawn gate takes its
        /// absence for a stock deletion once nothing else explains it (the flight that docked was
        /// discarded, or never recorded). Stock held it until this moment, so the stock-held stamp
        /// moves too: the end spawn must not make a second copy beside the merged ship. A
        /// predicted crash is stamped as well (<see cref="IsMergedAwayCrash"/>: it never happened,
        /// the crew live on in that ship); it spawns nothing and takes no stock-held stamp. A
        /// recording whose vessel the replay spawned is skipped, as in <see cref="Decide"/>, and
        /// so is the crash of a linked old tip, whose ending is commit evidence only.
        /// Returns the number stamped; one Info line when any was. Every crash stamped is added to
        /// <paramref name="crashesCalledOff"/>: what the rows, the crew and the reconciler read from
        /// it changed with no change of the committed list, so the caller bumps the store's version.
        /// </summary>
        internal static int NoteMergedAway(
            IEnumerable<Recording> recordings, string guid, double ut, string how, string intoVesselName,
            ICollection<Recording> crashesCalledOff = null)
        {
            string key = VesselLaunchIdentity.NormalizeGuid(guid);
            if (recordings == null || key == null || !IsFinite(ut))
                return 0;
            int stamped = 0, crashes = 0;
            string firstId = null;
            var seen = new HashSet<Recording>();
            foreach (Recording rec in recordings)
            {
                if (rec == null || !seen.Add(rec) || IsMaterializedBySpawn(rec)
                    || !string.Equals(UsableLaunchGuid(rec), key, StringComparison.OrdinalIgnoreCase))
                    continue;
                bool crash = IsPredictedCrash(rec) && !LinkedOldTip.Is(rec, recordings);
                if (!crash && !IsStockFatePrediction(rec))
                    continue;
                if (crash)
                {
                    crashes++;
                    crashesCalledOff?.Add(rec);
                }
                else
                    NoteStockHeld(rec, ut);
                rec.MergedAwayUT = ut;
                stamped++;
                firstId = firstId ?? rec.RecordingId;
            }
            if (stamped > 0)
                ParsekLog.Info(LogTag,
                    $"Vessel of a predicted ending merged into another ship: guid={key} how={how ?? "(none)"} " +
                    $"into='{intoVesselName ?? ""}' ut={FormatUT(ut)} recordings=" +
                    stamped.ToString(CultureInfo.InvariantCulture) + " predictedCrashes=" +
                    crashes.ToString(CultureInfo.InvariantCulture) + $" first={firstId ?? "(null)"}" +
                    " - its absence is no stock deletion");
            return stamped;
        }

        /// <summary>
        /// Commit-time stamp: a predicted touchdown whose vessel stock holds right now (the
        /// craft was still in the game when the player committed, exited or abandoned) records
        /// that fact at the current UT. A commit after a revert finds no vessel and stamps
        /// nothing, so the reverted flight's replay spawns the craft at its touchdown. Returns
        /// true when it stamped.
        /// </summary>
        internal static bool StampIfStockHoldsVesselNow(Recording rec, string context)
        {
            if (!IsStockFatePrediction(rec))
                return false;
            string guid = UsableLaunchGuid(rec);
            if (guid == null)
                return false;
            bool? live = IsVesselWithGuidLive(guid);
            if (live != true)
            {
                ParsekLog.Verbose(LogTag,
                    $"{context ?? "(none)"}: predicted {KindLabel(rec)} rec={rec.RecordingId ?? "(null)"} " +
                    $"vessel='{rec.VesselName ?? ""}' not stamped (live={(live.HasValue ? live.Value.ToString() : "unknown")}): " +
                    "stock does not hold the vessel now");
                return false;
            }
            double now = ReadNowUT();
            if (!NoteStockHeld(rec, now))
                return false;
            ParsekLog.Info(LogTag,
                $"{context ?? "(none)"}: predicted {KindLabel(rec)} rec={rec.RecordingId ?? "(null)"} " +
                $"vessel='{rec.VesselName ?? ""}' committed while stock holds the vessel: " +
                $"stockHeldUT={FormatUT(now)} touchdownUT={FormatUT(rec.EndUT)}");
            return true;
        }

        /// <summary>
        /// A time-travel load (rewind, Re-Fly start or discard, stock revert, quickload) put
        /// stock back at <paramref name="loadedUT"/>: every stamp later than that describes a
        /// stock state the game no longer holds, so it is cleared (the replay then spawns the
        /// vessel at its touchdown as for any recording of the future). Returns the number
        /// cleared; one Info line when any was. Every predicted crash whose merge stamp went is
        /// added to <paramref name="crashesAgain"/>: it counts again, and so do its deaths
        /// (the caller bumps the store's version).
        /// </summary>
        internal static int ForgetStockHeldAfterTimeTravel(
            IEnumerable<Recording> recordings, double loadedUT, string kind,
            ICollection<Recording> crashesAgain = null)
        {
            if (recordings == null || !IsFinite(loadedUT))
                return 0;
            int cleared = 0, unmerged = 0, crashes = 0;
            var seen = new HashSet<Recording>();
            foreach (Recording rec in recordings)
            {
                if (rec == null || !seen.Add(rec))
                    continue;
                if (IsFinite(rec.MergedAwayUT) && rec.MergedAwayUT > loadedUT + UtEpsilon)
                {
                    if (IsMergedAwayCrash(rec))
                    {
                        crashes++;
                        crashesAgain?.Add(rec);
                    }
                    rec.MergedAwayUT = double.NaN;
                    unmerged++;
                }
                if (!IsFinite(rec.StockHeldVesselUT) || rec.StockHeldVesselUT <= loadedUT + UtEpsilon)
                    continue;
                rec.StockHeldVesselUT = double.NaN;
                cleared++;
            }
            if (cleared > 0 || unmerged > 0)
                ParsekLog.Info(LogTag,
                    $"Time-travel load kind={kind ?? "(none)"} loadedUT={FormatUT(loadedUT)}: cleared " +
                    $"{cleared.ToString(CultureInfo.InvariantCulture)} stock-held and " +
                    $"{unmerged.ToString(CultureInfo.InvariantCulture)} merged-away stamp(s) (" +
                    $"{crashes.ToString(CultureInfo.InvariantCulture)} of predicted crashes) newer than the " +
                    "loaded state (those vessels are not in this timeline yet)");
            return cleared;
        }

        // ------------------------------------------------------------------ the spawn gate

        /// <summary>
        /// The end-of-recording spawn gate: true (refuse) for a predicted touchdown whose
        /// vessel stock held in this timeline and no longer holds. Recovery and termination
        /// are refused by the gates before this one. The reconciler converts the recording to
        /// stock's verdict; until then nothing may spawn or re-spawn the craft stock deleted.
        /// An unknown live answer never refuses.
        /// </summary>
        internal static bool ShouldRefuseSpawnAsStockDeleted(Recording rec, out string reason)
        {
            if (!IsStockDeletedTouchdown(rec, out reason))
                return false;
            ParsekLog.InfoRateLimited(LogTag, "spawn-refused|" + (rec.RecordingId ?? "(null)"),
                $"Spawn refused: rec={rec.RecordingId ?? "(null)"} vessel='{rec.VesselName ?? ""}' - " + reason +
                (IsFinite(rec.MergedAwayUT)
                    ? "; it flies on in that ship"
                    : "; the reconciler records stock's verdict (Destroyed, crew dead)"));
            return true;
        }

        /// <summary>
        /// The question behind <see cref="ShouldRefuseSpawnAsStockDeleted"/>, without its log
        /// line: a predicted touchdown whose vessel stock held in this timeline
        /// (<see cref="Recording.StockHeldVesselUT"/>) and no longer holds. The spawn-death check
        /// asks it before counting a death, so an adopted craft stock deleted is never counted
        /// (or reset for a re-spawn the gate would refuse). A vessel merged into another ship
        /// answers true with its own reason: it is no loss, and a spawn would double it. An
        /// unknown live answer is false.
        /// </summary>
        internal static bool IsStockDeletedTouchdown(Recording rec, out string reason)
        {
            reason = null;
            if (!IsStockFatePrediction(rec) || !IsFinite(rec.StockHeldVesselUT))
                return false;
            string guid = UsableLaunchGuid(rec);
            if (guid == null)
                return false;
            if (IsVesselWithGuidLive(guid) != false)
                return false;
            if (IsFinite(rec.MergedAwayUT))
            {
                reason = "predicted " + KindLabel(rec) + " of a vessel merged into another ship (at ut=" +
                    FormatUT(rec.MergedAwayUT) + ")";
                return true;
            }
            reason = "predicted " + KindLabel(rec) + " of a vessel stock deleted (held at ut=" +
                FormatUT(rec.StockHeldVesselUT) + ", now gone with no recovery)";
            return true;
        }

        // ------------------------------------------------------------------ the conversion

        /// <summary>
        /// Pure over the recording: turns a predicted touchdown into what stock decided when
        /// it deleted the craft (owner ruling Q4d): Destroyed, not predicted (stock confirmed
        /// it), crew dead through the terminal stamp, and, when the recording carries the
        /// predicted chute descent, a quiet end (the ghost comes down under its canopies to the
        /// touchdown and ends with no explosion). The end UT and the descent stay. Returns
        /// false (untouched) when the recording is not a predicted touchdown.
        /// </summary>
        internal static bool ConvertToStockDeleted(Recording rec, string context)
        {
            bool finalOrbit = IsPredictedFinalOrbit(rec);
            if (!IsPredictedTouchdown(rec) && !finalOrbit)
                return false;
            bool descent = HasPredictedDescentSection(rec);
            // A final orbit stock destroyed somewhere unknown after the last sighting ends
            // quietly too: no explosion at an invented place, nothing spawns.
            rec.StampTerminalState(TerminalState.Destroyed, context ?? "PredictedTouchdownStockFate",
                predicted: false, quietEnd: descent || finalOrbit);
            rec.TerminalPosition = null;
            rec.ClearEndFacts();
            rec.TerrainHeightAtEnd = double.NaN;
            if (finalOrbit)
            {
                // A Destroyed ending keeps no terminal orbit (the codec gates the block on the body).
                rec.TerminalOrbitBody = null;
                rec.TerminalOrbitInclination = 0.0;
                rec.TerminalOrbitEccentricity = 0.0;
                rec.TerminalOrbitSemiMajorAxis = 0.0;
                rec.TerminalOrbitLAN = 0.0;
                rec.TerminalOrbitArgumentOfPeriapsis = 0.0;
                rec.TerminalOrbitMeanAnomalyAtEpoch = 0.0;
                rec.TerminalOrbitEpoch = 0.0;
            }
            RecordingEndpointResolver.RefreshEndpointDecision(rec, context, logDecision: false);
            rec.MarkFilesDirty();
            return true;
        }

        internal static bool HasPredictedDescentSection(Recording rec)
        {
            if (rec?.TrackSections == null)
                return false;
            for (int i = 0; i < rec.TrackSections.Count; i++)
                if (rec.TrackSections[i].source == TrackSectionSource.Predicted)
                    return true;
            return false;
        }

        // ------------------------------------------------------------------ leaving the flight scene

        internal const string SceneExitChuteLogPrefix = "Chute descent at scene exit:";
        internal const string SceneExitChuteLogTag = "Extrapolator";

        /// <summary>
        /// Owner ruling Q14: a commit that takes the player out of the flight scene (a scene
        /// exit to the Space Center, the Tracking Station or the main menu, or the far Switch-To
        /// that reloads FLIGHT) decides every chuted craft still in the air as stock's "mission
        /// will be lost" case: each predicted touchdown in <paramref name="recordings"/> (the
        /// finalized tree's) becomes
        /// Destroyed, not predicted, crew dead, ending quietly after its descent
        /// (<see cref="ConvertToStockDeleted"/>), whatever the player does next. A craft whose
        /// live vessel is already on the surface (<paramref name="liveVesselOnSurface"/>) keeps
        /// its ending. A real landing is never a predicted touchdown, and a too-fast descent is
        /// already a Destroyed crash, so neither is touched. Returns the number converted.
        /// </summary>
        internal static int ApplyFlightSceneLeave(
            IEnumerable<Recording> recordings,
            double commitUT,
            string exitKind,
            Func<Recording, bool> liveVesselOnSurface)
        {
            if (recordings == null)
                return 0;
            int converted = 0;
            foreach (Recording rec in recordings)
            {
                if (!IsPredictedTouchdown(rec))
                    continue;
                TerminalState before = rec.TerminalStateValue.Value;
                if (liveVesselOnSurface != null && liveVesselOnSurface(rec))
                {
                    ParsekLog.Info(SceneExitChuteLogTag,
                        SceneExitChuteLogPrefix + " rec=" + (rec.RecordingId ?? "(null)")
                        + " pid=" + rec.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                        + " outcome=kept-touched-down terminal=" + before
                        + " exit=" + (exitKind ?? "(none)")
                        + " - the craft is already on the surface; it keeps its ending");
                    continue;
                }
                double touchdownUT = rec.EndUT;
                if (!ConvertToStockDeleted(rec, "SceneExitChuteDescent"))
                    continue;
                converted++;
                ParsekLog.Info(SceneExitChuteLogTag,
                    SceneExitChuteLogPrefix + " rec=" + (rec.RecordingId ?? "(null)")
                    + " pid=" + rec.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                    + " vessel='" + (rec.VesselName ?? "") + "'"
                    + " outcome=mission-lost terminal=" + before + "->Destroyed"
                    + " touchdownUT=" + FormatUT(touchdownUT)
                    + " commitUT=" + FormatUT(commitUT)
                    + " predicted=False quietEnd=" + (rec.QuietDestroyedEnd ? "True" : "False")
                    + " exit=" + (exitKind ?? "(none)")
                    + " - the player left the flight scene with the craft under its chutes "
                    + "(stock: the mission will be lost); crew dead, no spawn");
            }
            return converted;
        }

        // ------------------------------------------------------------------ live reads

        /// <summary>
        /// Is a vessel (or a stored proto vessel) with this launch guid in the current stock
        /// game? Null when the game cannot be read (no game loaded, a headless host).
        /// </summary>
        internal static bool? IsVesselWithGuidLive(string guid)
        {
            if (string.IsNullOrEmpty(guid))
                return null;
            Func<string, bool?> over = LiveVesselByGuidOverrideForTesting;
            if (over != null)
                return over(guid);
            try
            {
                return IsVesselWithGuidLiveCore(guid);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(LogTag, "live-read-failed",
                    $"Live vessel lookup unavailable ({ex.GetType().Name}); treated as unknown");
                return null;
            }
        }

        internal static double ReadNowUT()
        {
            Func<double> over = NowUTOverrideForTesting;
            if (over != null)
                return over();
            try
            {
                return ReadNowUTCore();
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        /// <summary>
        /// Pure: the live answer from the two stock lists. <paramref name="liveVesselGuids"/>
        /// are the launch guids (N form) of <c>FlightGlobals.Vessels</c> not marked dead,
        /// <paramref name="storedVesselGuids"/> those of <c>flightState.protoVessels</c>; null
        /// = the list could not be read.
        /// <para>In FLIGHT only the live list counts: <c>Vessel.Die</c> (a <c>CheckKill</c>
        /// deletion included) removes the vessel from <c>FlightGlobals.Vessels</c> at once but
        /// never touches <c>flightState.protoVessels</c>, which stock rebuilds only at a save
        /// (<c>Game.Updated</c>), so a craft deleted since the last save is still "stored"
        /// there. An empty live list in FLIGHT is a scene transient (the active vessel is always
        /// in it), so it answers unknown. Elsewhere (Space Center, Tracking Station, editor)
        /// a vessel in either list is live. By stock's code one that goes under the terrain is
        /// deleted there too (<c>CheckKill</c>'s second half) and reads live until the next save
        /// rebuilds the stored list.</para>
        /// <para>Ghost map vessels never match: <c>ProtoVessel.CreateVesselNode</c> gives each a
        /// fresh guid, never a recorded launch guid.</para>
        /// </summary>
        internal static bool? DecideVesselWithGuidLive(
            string guid, bool flightScene, IList<string> liveVesselGuids, IList<string> storedVesselGuids)
        {
            if (string.IsNullOrEmpty(guid))
                return null;
            if (flightScene)
            {
                if (liveVesselGuids == null || liveVesselGuids.Count == 0)
                    return null;
                return ContainsGuid(liveVesselGuids, guid);
            }
            if (liveVesselGuids == null && storedVesselGuids == null)
                return null;
            return ContainsGuid(liveVesselGuids, guid) || ContainsGuid(storedVesselGuids, guid);
        }

        private static bool ContainsGuid(IList<string> guids, string guid)
        {
            if (guids == null)
                return false;
            for (int i = 0; i < guids.Count; i++)
                if (string.Equals(guids[i], guid, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? IsVesselWithGuidLiveCore(string guid)
        {
            if (HighLogic.CurrentGame == null)
                return null;
            bool flightScene = HighLogic.LoadedSceneIsFlight;
            List<string> live = null;
            var vessels = FlightGlobals.Vessels;
            if (vessels != null)
            {
                live = new List<string>(vessels.Count);
                for (int i = 0; i < vessels.Count; i++)
                {
                    Vessel v = vessels[i];
                    if (v != null && v.state != Vessel.State.DEAD && v.id != Guid.Empty)
                        live.Add(v.id.ToString("N", CultureInfo.InvariantCulture));
                }
            }
            List<string> stored = null;
            var protos = flightScene ? null : HighLogic.CurrentGame.flightState?.protoVessels;
            if (protos != null)
            {
                stored = new List<string>(protos.Count);
                for (int i = 0; i < protos.Count; i++)
                {
                    ProtoVessel pv = protos[i];
                    if (pv != null && pv.vesselID != Guid.Empty)
                        stored.Add(pv.vesselID.ToString("N", CultureInfo.InvariantCulture));
                }
            }
            return DecideVesselWithGuidLive(guid, flightScene, live, stored);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadNowUTCore()
        {
            return Planetarium.GetUniversalTime();
        }

        /// <summary>"touchdown" or "final orbit", for log lines and reasons.</summary>
        internal static string KindLabel(Recording rec)
        {
            return IsPredictedFinalOrbit(rec) ? "final orbit" : "touchdown";
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        private static string FormatUT(double v)
        {
            return IsFinite(v) ? v.ToString("F3", CultureInfo.InvariantCulture) : "NaN";
        }
    }
}
