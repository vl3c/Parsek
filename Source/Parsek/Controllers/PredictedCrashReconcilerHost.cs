using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live shell of <see cref="PredictedCrashReconciler"/> (owner rulings P-STOCK /
    /// P-LEAVE / Q1b): in FLIGHT, the one scene where all of stock's <c>Vessel.CheckKill</c> runs, once
    /// the scene has settled, it compares the committed recordings that end in a predicted crash,
    /// touchdown or final orbit with the live vessel list and moves each toward what stock did.
    /// <para>FLIGHT only (decompiled): <c>FlightGlobals.FixedUpdate</c> sets
    /// <c>FlightGlobals.ready</c> only with an active vessel, and this host gates on it, so a
    /// host in the Tracking Station or at the Space Center would never run a pass. Of
    /// <c>Vessel.CheckKill</c> only the half for air over 1 kPa needs <c>ready</c>; the
    /// terrain half also deletes a ship in those two scenes (flown at the Space Center, lane
    /// SOI-4's cell <c>impact</c>). A vessel stock deleted anywhere is reconciled on the
    /// next FLIGHT entry.</para>
    /// <para>Cost: one pass at the settle, then a pass only when the committed list changed,
    /// the clock passed the earliest predicted crash still ahead, a candidate needs a second
    /// look (awaiting confirmation, or still falling toward stock's deletion line), or the live
    /// flight that owns committed vessels changed (dropping it moves no list). A pass walks
    /// the effective recordings once and the live vessel list at most once.</para>
    /// <para>Nothing in the type knot references this host (it is reached only by stock's addon
    /// loader), so it never joins the knot.</para>
    /// </summary>
    internal abstract class PredictedCrashReconcilerHost : MonoBehaviour
    {
        private const string Tag = PredictedCrashReconciler.LogTag;

        /// <summary>Real seconds after FlightGlobals is ready before the first pass.</summary>
        internal const float SettleRealSeconds = 5f;

        /// <summary>Real seconds before a candidate stock may still remove is looked at again.</summary>
        internal const float PendingRecheckRealSeconds = 10f;

        private bool inert;
        private float readySince = -1f;
        private bool evaluatedOnce;
        // The owners the last tick saw: a pass skips what they own and schedules nothing for it.
        private string lastActiveTreeId;
        private string lastPendingTreeId;
        private bool lastReFlyLive;
        private int lastStateVersion = int.MinValue;
        private double nextDueUT = double.PositiveInfinity;
        private float nextRecheckRealtime = float.PositiveInfinity;
        // After a pass that threw: no trigger runs a pass before this real time (todo PAT-7).
        private float retryAfterRealtime = float.NegativeInfinity;
        private bool loggedPassStack;
        private readonly Dictionary<string, double> firstObserved =
            new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> failedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> goneLogged = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> touchdownFirstObserved =
            new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> touchdownFailedIds = new HashSet<string>(StringComparer.Ordinal);

        protected abstract string SceneName { get; }

        private void Start()
        {
            inert = ParsekGameModeGate.CheckInert("PredictedCrashReconcilerHost.Start");
            ParsekLog.Verbose(Tag,
                $"Host started: scene={SceneName} inert={inert} settleSeconds=" +
                SettleRealSeconds.ToString("F0", CultureInfo.InvariantCulture));
        }

        private void Update()
        {
            if (inert)
                return;
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                // A broken pass must never take the scene with it. It waits its full retry time
                // whatever else would make a pass due (the committed list moving, the clock
                // passing a predicted crash), then the recheck trigger tries again.
                float now = ReadRealtimeCore();
                retryAfterRealtime = RetryAfterFailedPass(now);
                nextRecheckRealtime = retryAfterRealtime;
                string line = $"Pass threw {ex.GetType().Name}: {ex.Message} (scene={SceneName}); next try in "
                    + PendingRecheckRealSeconds.ToString("F0", CultureInfo.InvariantCulture) + "s real time";
                if (!loggedPassStack)
                {
                    loggedPassStack = true;
                    ParsekLog.Warn(Tag, line + "\n" + ex.StackTrace);
                }
                else
                {
                    ParsekLog.WarnRateLimited(Tag, "tick-threw-" + SceneName, line);
                }
            }
        }

        /// <summary>
        /// Pure: is a pass due now? A pass that threw blocks every trigger until
        /// <paramref name="retryAfterRealtime"/> (todo PAT-7); otherwise a pass runs at the first
        /// settled tick, when the committed list moved, when the clock reached the earliest
        /// predicted end still ahead, or when a candidate's real-time recheck came.
        /// </summary>
        internal static bool IsPassDue(
            bool evaluatedOnce, int stateVersion, int lastStateVersion,
            double ut, double nextDueUT,
            float nowRealtime, float nextRecheckRealtime, float retryAfterRealtime)
        {
            if (nowRealtime < retryAfterRealtime)
                return false;
            return !evaluatedOnce
                || stateVersion != lastStateVersion
                || ut >= nextDueUT
                || nowRealtime >= nextRecheckRealtime;
        }

        /// <summary>
        /// Pure: did a tree a live flight or the merge dialog holds, or a running Re-Fly, come or
        /// go? A pass leaves the vessels they own alone and schedules no later look at them, and
        /// dropping a flight does not move the committed list, so this must wake the next pass.
        /// </summary>
        internal static bool LiveOwnerChanged(
            string activeTreeId, string lastActiveTreeId,
            string pendingTreeId, string lastPendingTreeId,
            bool reFlyLive, bool lastReFlyLive)
        {
            return reFlyLive != lastReFlyLive
                || !string.Equals(activeTreeId, lastActiveTreeId, StringComparison.Ordinal)
                || !string.Equals(pendingTreeId, lastPendingTreeId, StringComparison.Ordinal);
        }

        /// <summary>Pure: the real time before which no pass runs after one threw at <paramref name="nowRealtime"/>.</summary>
        internal static float RetryAfterFailedPass(float nowRealtime)
        {
            return nowRealtime + PendingRecheckRealSeconds;
        }

        private void Tick()
        {
            float now = ReadRealtimeCore();
            if (!ReadFlightGlobalsReadyCore())
            {
                readySince = -1f;
                return;
            }
            if (readySince < 0f)
                readySince = now;
            if (now - readySince < SettleRealSeconds)
                return;

            double ut = ReadUniversalTimeCore();
            int stateVersion = RecordingStore.StateVersion;
            ReadLiveOwners(out string activeTreeId, out string pendingTreeId, out bool reFlyLive);
            if (LiveOwnerChanged(activeTreeId, lastActiveTreeId, pendingTreeId, lastPendingTreeId,
                    reFlyLive, lastReFlyLive))
            {
                if (evaluatedOnce)
                    ParsekLog.Verbose(Tag,
                        $"Live owner changed: scene={SceneName} activeTree={lastActiveTreeId ?? "none"}->" +
                        $"{activeTreeId ?? "none"} pendingTree={lastPendingTreeId ?? "none"}->" +
                        $"{pendingTreeId ?? "none"} reFly={lastReFlyLive}->{reFlyLive} - a pass is due");
                lastActiveTreeId = activeTreeId;
                lastPendingTreeId = pendingTreeId;
                lastReFlyLive = reFlyLive;
                evaluatedOnce = false;
            }
            bool due = IsPassDue(evaluatedOnce, stateVersion, lastStateVersion, ut, nextDueUT,
                now, nextRecheckRealtime, retryAfterRealtime);
            if (!due)
                return;

            evaluatedOnce = true;
            RunPass(ut, now);
            // Read after the pass: its own commit moves the version and needs no second pass.
            lastStateVersion = RecordingStore.StateVersion;
        }

        private static void ReadLiveOwners(out string activeTreeId, out string pendingTreeId, out bool reFlyLive)
        {
            activeTreeId = ParsekFlight.Instance != null
                ? ParsekFlight.Instance.ActiveTreeForSerialization?.Id
                : null;
            pendingTreeId = PendingTreeSlot.PendingTree?.Id;
            reFlyLive = ParsekScenario.Instance != null
                && ParsekScenario.Instance.ActiveReFlySessionMarker != null;
        }

        private void RunPass(double ut, float now)
        {
            ReadLiveOwners(out string activeTreeId, out string pendingTreeId, out bool reFlyLive);
            // A vessel a ghost chain holds out of the world is Parsek's despawn, never stock's
            // verdict (todo TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT).
            Func<Recording, bool> ownedElsewhere = rec =>
                reFlyLive
                || (activeTreeId != null && string.Equals(rec.TreeId, activeTreeId, StringComparison.Ordinal))
                || (pendingTreeId != null && string.Equals(rec.TreeId, pendingTreeId, StringComparison.Ordinal))
                || GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(rec);

            Dictionary<string, Vessel> liveByGuid = null;
            Func<Recording, PredictedCrashLiveFacts> lookup = rec =>
            {
                if (liveByGuid == null)
                    liveByGuid = BuildLiveVesselsByGuid();
                return ReadLiveFacts(rec, liveByGuid, ut);
            };

            // Q13b: the crash pass reads the touchdown pass's evidence too. A live tree that
            // docked with or boarded the vessel owns it (its commit takes the predicted ending
            // over), and a recovery or termination row explains its absence: neither is stock
            // confirming the crash.
            RecordingTree activeTreeForMerge = ParsekFlight.Instance != null
                ? ParsekFlight.Instance.ActiveTreeForSerialization
                : null;
            RecordingTree pendingTreeForMerge = PendingTreeSlot.PendingTree;
            Func<Recording, bool> crashOwnedElsewhere = rec =>
                ownedElsewhere(rec)
                || IsMergePartnerOfLiveTree(rec, activeTreeForMerge)
                || IsMergePartnerOfLiveTree(rec, pendingTreeForMerge);
            Func<Recording, bool> crashRemovedByPlayer = EffectiveState.HasRecoveryOrTerminationRowLive;

            PredictedCrashReconcilePassResult pass = PredictedCrashReconciler.EvaluatePass(
                EffectiveState.ComputeERS(), crashOwnedElsewhere, lookup, ut, sceneSettled: true,
                realtimeNow: now, firstObserved: firstObserved, skipIds: failedIds,
                isRemovedByPlayer: crashRemovedByPlayer);

            int applied = 0, failed = 0;
            for (int i = 0; i < pass.Contradicted.Count; i++)
            {
                Recording rec = pass.Contradicted[i];
                if (ApplyOne(rec, liveByGuid, ut))
                    applied++;
                else
                {
                    failed++;
                    failedIds.Add(rec.RecordingId);
                }
                firstObserved.Remove(rec.RecordingId);
            }

            // Q13b late: a recovery the live handler skipped (a Re-Fly session was running) and
            // the session's Merge recorded as a VesselRecovered row is converted here (todo
            // ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY).
            int recovered = 0;
            if (pass.RemovedByPlayer.Count > 0)
            {
                recovered = ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                    pass.RemovedByPlayer, EffectiveState.EarliestVesselRecoveredRowUTLive, crashOwnedElsewhere,
                    "PredictedCrashReconcile:" + SceneName, out List<string> notConverted);
                for (int i = 0; i < notConverted.Count; i++)
                    failedIds.Add(notConverted[i]);
                applied += recovered;
            }

            // A dock with no recorder running files no ledger event, so the crew rows of a crash it
            // called off are read again here (a dropped flight's own recalculation did it already).
            if (pass.Count(PredictedCrashReconcileOutcome.MergedIntoAnotherShip) > 0
                && LedgerOrchestrator.RefreshMergedAwayCrashCrewRows("PredictedCrashReconcile:" + SceneName) > 0)
                LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent(ut, "merged-away-crew");

            int newlyGone = 0;
            for (int i = 0; i < pass.Gone.Count; i++)
            {
                Recording rec = pass.Gone[i];
                if (!goneLogged.Add(rec.RecordingId))
                    continue;
                newlyGone++;
                if (newlyGone <= 20)
                    ParsekLog.Verbose(Tag,
                        $"Predicted crash confirmed by stock: rec={rec.RecordingId} vessel='{rec.VesselName}' " +
                        $"predictedCrashUT={rec.EndUT.ToString("F3", CultureInfo.InvariantCulture)} - no vessel " +
                        "with its launch guid remains; the predicted Destroyed (crew dead) already says what " +
                        "stock did, nothing changes");
            }

            PredictedTouchdownPassResult touchdown = RunTouchdownPass(
                ut, now, ownedElsewhere, lookup, () => liveByGuid, out int tdDeleted, out int tdContradicted,
                out int tdFailed);

            // A held final orbit is worth a look again when its prediction changes conic.
            nextDueUT = Math.Min(pass.NextDueUT, touchdown.NextDueUT);
            bool awaiting = pass.Count(PredictedCrashReconcileOutcome.AwaitingConfirmation) > 0
                || touchdown.AwaitingConfirmation;
            nextRecheckRealtime = pass.NeedsRecheck || touchdown.NeedsRecheck
                ? now + (awaiting
                    ? (float)PredictedCrashReconciler.ConfirmRealSeconds + 0.5f
                    : PendingRecheckRealSeconds)
                : float.PositiveInfinity;

            string summary = PredictedCrashReconciler.FormatPassSummary(pass, SceneName, ut, applied, failed);
            if (applied > 0 || failed > 0 || newlyGone > 0)
                ParsekLog.Info(Tag, summary);
            else
                // The count of called-off crashes is in the key: a change prints at once.
                ParsekLog.VerboseRateLimited(Tag, "pass-" + SceneName + "-merged-"
                    + pass.Count(PredictedCrashReconcileOutcome.MergedIntoAnotherShip).ToString(CultureInfo.InvariantCulture),
                    summary);
        }

        /// <summary>
        /// The predicted-touchdown and final-orbit half of a pass (owner rulings P-STOCK / Q4c / Q4d / Q8,
        /// <see cref="PredictedTouchdownStockFate"/>): stamps every candidate stock holds now,
        /// records stock's deletion of a craft it held in this timeline, and drops a touchdown or
        /// a final orbit stock contradicted (held on another body or orbit). A live tree that docked with or boarded the craft owns it (the
        /// commit takes the predicted ending over); a recovery or termination row explains a
        /// disappearance (Q13), and a touchdown gone with a VesselRecovered row before its
        /// touchdown UT (a recovery a Re-Fly Merge recorded) is converted to Recovered there.
        /// </summary>
        private PredictedTouchdownPassResult RunTouchdownPass(
            double ut, float now, Func<Recording, bool> ownedBySession,
            Func<Recording, PredictedCrashLiveFacts> lookup, Func<Dictionary<string, Vessel>> liveMap,
            out int deleted, out int contradicted, out int failed)
        {
            deleted = 0;
            contradicted = 0;
            failed = 0;
            RecordingTree activeTree = ParsekFlight.Instance != null
                ? ParsekFlight.Instance.ActiveTreeForSerialization
                : null;
            RecordingTree pendingTree = PendingTreeSlot.PendingTree;
            Func<Recording, bool> ownedElsewhere = rec =>
                ownedBySession(rec)
                || IsMergePartnerOfLiveTree(rec, activeTree)
                || IsMergePartnerOfLiveTree(rec, pendingTree);
            Func<Recording, bool> removedByPlayer = rec =>
                EffectiveState.IsRecoveredByLedgerRowLive(rec) || EffectiveState.IsTerminatedByLedgerRowLive(rec);

            PredictedTouchdownPassResult pass = PredictedTouchdownStockFate.EvaluatePass(
                EffectiveState.ComputeERS(), ownedElsewhere, removedByPlayer, lookup, ut,
                sceneSettled: true, realtimeNow: now, firstObserved: touchdownFirstObserved,
                skipIds: touchdownFailedIds, gravParameterOfBody: ReadBodyGravParameterCore);

            int stamped = 0;
            for (int i = 0; i < pass.Sighted.Count; i++)
                if (PredictedTouchdownStockFate.NoteStockHeld(pass.Sighted[i], ut))
                    stamped++;

            // Q13 late, as the crash pass does: a recovery before the touchdown that the live
            // handler skipped (a Re-Fly session was running) and the session's Merge recorded as
            // a VesselRecovered row is converted here (todo ABANDONED-STAGE-REFLY-RECOVERY-TOUCHDOWN).
            int recovered = 0;
            if (pass.RemovedByPlayer.Count > 0)
            {
                recovered = ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                    pass.RemovedByPlayer, EffectiveState.EarliestVesselRecoveredRowUTLive, ownedElsewhere,
                    PredictedTouchdownStockFate.LogTag + ":" + SceneName, out List<string> notConverted);
                for (int i = 0; i < notConverted.Count; i++)
                    touchdownFailedIds.Add(notConverted[i]);
            }

            for (int i = 0; i < pass.StockDeleted.Count; i++)
            {
                Recording rec = pass.StockDeleted[i];
                RecordingTree tree = RecordingStore.FindCommittedTreeById(rec.TreeId);
                PredictedCrashContradictionResult result = tree != null
                    ? PredictedCrashReconciler.ApplyStockDeletion(
                        tree, rec.RecordingId, ut, PredictedTouchdownStockFate.LogTag + ":" + SceneName)
                    : default(PredictedCrashContradictionResult);
                if (result.Applied)
                    deleted++;
                else
                {
                    failed++;
                    touchdownFailedIds.Add(rec.RecordingId);
                    if (tree == null)
                        ParsekLog.Warn(PredictedTouchdownStockFate.LogTag,
                            $"Predicted touchdown stock deletion not applied: rec={rec.RecordingId} " +
                            $"tree={rec.TreeId ?? "(null)"} treeFound=false");
                }
                touchdownFirstObserved.Remove(rec.RecordingId + "|gone");
            }

            for (int i = 0; i < pass.Contradicted.Count; i++)
            {
                Recording rec = pass.Contradicted[i];
                if (ApplyOne(rec, liveMap(), ut))
                    contradicted++;
                else
                {
                    failed++;
                    touchdownFailedIds.Add(rec.RecordingId);
                }
                touchdownFirstObserved.Remove(rec.RecordingId + "|contradicted");
            }

            string summary = PredictedTouchdownStockFate.FormatPassSummary(
                pass, SceneName, ut, deleted, contradicted, failed) +
                " stamped=" + stamped.ToString(CultureInfo.InvariantCulture) +
                " recovered=" + recovered.ToString(CultureInfo.InvariantCulture);
            if (deleted > 0 || contradicted > 0 || failed > 0 || recovered > 0)
                ParsekLog.Info(PredictedTouchdownStockFate.LogTag, summary);
            else if (pass.Candidates > 0)
                ParsekLog.VerboseRateLimited(PredictedTouchdownStockFate.LogTag, "pass-" + SceneName, summary);
            return pass;
        }

        /// <summary>
        /// Pure: <paramref name="tree"/> (a live tree) docked with or boarded the vessel of
        /// <paramref name="rec"/> (a Dock / Board branch point whose partner stamp names its
        /// launch or its Parsek spawn): the merge, not stock, took the craft out of the world.
        /// </summary>
        internal static bool IsMergePartnerOfLiveTree(Recording rec, RecordingTree tree)
        {
            if (rec == null || tree?.BranchPoints == null)
                return false;
            if (string.Equals(rec.TreeId, tree.Id, StringComparison.Ordinal))
                return false;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board))
                    continue;
                if (bp.TargetVesselPersistentId == 0u)
                    continue;
                if (VesselLaunchIdentity.CandidateMatchesRecording(
                        rec, bp.TargetVesselPersistentId, bp.TargetVesselGuid, matchSource: true, matchSpawn: true))
                    return true;
            }
            return false;
        }

        private bool ApplyOne(Recording rec, Dictionary<string, Vessel> liveByGuid, double ut)
        {
            RecordingTree tree = RecordingStore.FindCommittedTreeById(rec.TreeId);
            Vessel vessel = null;
            string guid = VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid);
            if (liveByGuid != null && guid != null)
                liveByGuid.TryGetValue(guid, out vessel);
            if (tree == null || ReferenceEquals(vessel, null))
            {
                ParsekLog.Warn(Tag,
                    $"Predicted crash contradiction not applied: rec={rec.RecordingId} tree={rec.TreeId ?? "(null)"} " +
                    $"treeFound={tree != null} vesselFound={!ReferenceEquals(vessel, null)}");
                return false;
            }
            PredictedCrashContradictionResult result = PredictedCrashReconciler.ApplyContradiction(
                tree,
                rec.RecordingId,
                ut,
                ParsekFlight.ReadTakeoverCoastEvidence(vessel, ut),
                clone => ParsekFlight.StampTerminalStateFromLiveVessel(
                    clone, vessel, isSceneExit: false,
                    ParsekFlight.FinalizationLiveVesselAccess.Default, tree),
                "PredictedCrashReconcile:" + SceneName);
            return result.Applied;
        }

        private static Dictionary<string, Vessel> BuildLiveVesselsByGuid()
        {
            var map = new Dictionary<string, Vessel>(StringComparer.OrdinalIgnoreCase);
            List<Vessel> vessels = ReadFlightGlobalsVesselsCore();
            if (vessels == null)
                return map;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (ReferenceEquals(v, null))
                    continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId))
                    continue;
                if (v.id == Guid.Empty)
                    continue;
                string key = v.id.ToString("N", CultureInfo.InvariantCulture);
                if (!map.ContainsKey(key))
                    map[key] = v;
            }
            return map;
        }

        private static PredictedCrashLiveFacts ReadLiveFacts(
            Recording rec, Dictionary<string, Vessel> liveByGuid, double ut)
        {
            var facts = new PredictedCrashLiveFacts
            {
                Eccentricity = double.NaN,
                PeriapsisAltitude = double.NaN,
            };
            string guid = VesselLaunchIdentity.NormalizeGuid(rec?.RecordedVesselGuid);
            if (guid == null || liveByGuid == null || !liveByGuid.TryGetValue(guid, out Vessel v)
                || ReferenceEquals(v, null))
                return facts;
            facts.Found = true;
            facts.IsActiveVessel = ReferenceEquals(ReadActiveVesselCore(), v);
            facts.LandedOrSplashed = v.LandedOrSplashed;
            facts.InPhysics = v.loaded && !v.packed;
            Orbit orbit = v.orbit;
            if (orbit != null && orbit.referenceBody != null)
            {
                facts.Eccentricity = orbit.eccentricity;
                facts.PeriapsisAltitude = orbit.PeA;
                Vector3d pos = orbit.getRelativePositionAtUT(ut);
                Vector3d vel = orbit.getOrbitalVelocityAtUT(ut);
                facts.Descending = Vector3d.Dot(pos, vel) < 0.0;
                facts.StockRemovalAltitude = OrbitClearance.ResolveDeletionAltitude(orbit.referenceBody);
            }
            facts.LiveOrbit = ParsekFlight.ReadTakeoverCoastEvidence(v, ut);
            return facts;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore()
        {
            return Time.realtimeSinceStartup;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadFlightGlobalsReadyCore()
        {
            return FlightGlobals.ready;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUniversalTimeCore()
        {
            return Planetarium.GetUniversalTime();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Vessel> ReadFlightGlobalsVesselsCore()
        {
            return FlightGlobals.Vessels;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadBodyGravParameterCore(string bodyName)
        {
            CelestialBody body = string.IsNullOrEmpty(bodyName) ? null : FlightGlobals.GetBodyByName(bodyName);
            return ReferenceEquals(body, null) ? double.NaN : body.gravParameter;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel ReadActiveVesselCore()
        {
            return HighLogic.LoadedSceneIsFlight ? FarWatchPlayerVessel.Resolve() : null;
        }
    }

    /// <summary>The reconciler in the flight scene.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class PredictedCrashReconcilerFlight : PredictedCrashReconcilerHost
    {
        protected override string SceneName => "FLIGHT";
    }

}
