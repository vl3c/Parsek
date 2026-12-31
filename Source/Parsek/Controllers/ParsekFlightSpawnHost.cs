using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The flight-scene spawn host: real-vessel spawn at a recording's end (leaf and chain-tip spawns,
    // tree leaves, orphan cleanup, recovery of a timeline spawn), ghost-chain evaluation and the
    // chain-tip retire, the nearby-spawn proximity scan, the warp / fast-forward / time-jump entry points
    // and the spawn-warp watch, and the ghost labels. ParsekFlight keeps the chain and proximity state
    // other code reads, the deferred-activation coroutine, the policy callbacks and forwarders for the UI
    // and test-command entry points; it reaches this host through SpawnHost.
    internal sealed class ParsekFlightSpawnHost
    {
        private readonly ParsekFlight host;

        internal ParsekFlightSpawnHost(ParsekFlight host)
        {
            this.host = host;
        }

        private float nextProximityCheckTime;

        // Real Spawn Control: the last Warp-to-spawn whose outcome is still owed a word when
        // the vessel does not appear (SpawnWarpOutcomeWatch). Null id = nothing owed.
        private string spawnWarpWatchRecordingId;

        private string spawnWarpWatchVesselName;

        private double spawnWarpWatchTargetUT;

        private float spawnWarpWatchArmedRealtime;

        private bool spawnWarpWatchWalkbackAtArm;

        private int spawnWarpWatchCollisionCountAtArm;

        private const float ProximityCheckIntervalSec = 1.5f;

        // Sample is trustworthy when 0.5s <= dt <= 5s. Below: jitter dominates.
        // Above: sample is stale (time warp, scene change, paused) — discard.
        private const float ProximityVelocitySampleMinDt = 0.5f;

        private const float ProximityVelocitySampleMaxDt = 5.0f;

        // Tracks the active vessel pid the proximity samples were captured against; on
        // vessel switch the cached activePos belongs to a different craft and must be
        // discarded (otherwise the next scan would see a teleport-sized delta).
        private uint lastProximityActiveVesselPid;
        private bool proximitySkippedForWatch;

        // Chains whose map stand-in waits, with the reason it waits: for the vessel to exist
        // (todo CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN), or while a recording of the vessel shows it
        // (todo CHAIN-STAND-IN-BESIDE-RECORDING-GHOST). Filled by FilterAndGhostChains and by
        // HideChainMapStandInsShownByOwnRecording, emptied by CreateDueChainMapStandIns.
        private readonly Dictionary<uint, string> deferredChainMapStandIns = new Dictionary<uint, string>();
        // Chains whose stand-in this host built: hidden again while a recording of the vessel shows it.
        private readonly HashSet<uint> builtChainMapStandInPids = new HashSet<uint>();
        // A stand-in held by its own recording: the real time since nothing shows the vessel.
        private readonly Dictionary<uint, double> chainMapStandInClearSinceRealTime = new Dictionary<uint, double>();
        private readonly List<uint> chainMapStandInScratch = new List<uint>();
        private readonly HashSet<string> mapVesselRecordingIdsScratch = new HashSet<string>();

        /// <summary>Test seam replacing the live map stand-in build (null = the live build).</summary>
        internal static Action<GhostChain, Recording> CreateChainMapStandInForTesting;

        /// <summary>Test seam replacing the live map stand-in removal (null = the live removal).</summary>
        internal static Action<uint> RemoveChainMapStandInForTesting;

        /// <summary>Test seam replacing the live read of the recordings with a map vessel.</summary>
        internal static Action<HashSet<string>> CollectMapVesselRecordingIdsForTesting;

        internal const string ChainMapStandInBeforeVesselBorn = "before-vessel-born";
        internal const string ChainMapStandInOwnRecordingShown = "own-recording-shown";
        internal const string ChainShipShownByItsHold = "(held-ship)";

        /// <summary>
        /// Real seconds nothing must show the vessel before a held stand-in comes back, so a
        /// recording map vessel replaced across a frame or two (a chain piece boundary, an orbit
        /// source change) does not blink the stand-in in and out.
        /// </summary>
        internal const double ChainMapStandInReshowDelaySeconds = 0.5;

        /// <summary>
        /// Evaluates ghost chains from committed trees and ghosts claimed vessels.
        /// Called during OnFlightReady after initialization/migration but before
        /// pending tree dialog. Ghost chain state is NOT persisted — it is re-derived
        /// from committed recordings on every scene load.
        /// </summary>
        internal void EvaluateAndApplyGhostChains()
        {
            host.ghostChainEvaluationCount++;
            ClearChainMapStandInState();
            var trees = RecordingStore.CommittedTrees;
            if (trees == null || trees.Count == 0)
            {
                host.activeGhostChains = null;
    
                ParsekLog.Verbose("Ghoster", "EvaluateAndApplyGhostChains: no committed trees");
                return;
            }

            double currentUT = Planetarium.GetUniversalTime();
            var chains = GhostChainWalker.ComputeAllGhostChains(trees, currentUT);

            if (chains == null || chains.Count == 0)
            {
                host.activeGhostChains = null;
    
                ParsekLog.Verbose("Ghoster", "EvaluateAndApplyGhostChains: no ghost chains found");
                return;
            }

            if (host.vesselGhoster == null)
                host.vesselGhoster = new VesselGhoster();

            // Only store and ghost chains whose spawn UT is in the future.
            // Past-UT chains are already resolved — storing them would cause
            // spurious spawn suppression and duplicate chain-tip spawn attempts.
            int exemptCount;
            int ghostedCount = FilterAndGhostChains(chains, currentUT, out var activeChains, out exemptCount);

            host.activeGhostChains = activeChains;

            // Wire the ghosted-vessel check for ShouldSkipExternalVesselGhost (Task 6b-3b)
            GhostPlaybackLogic.SetIsGhostedOverride(
                pid => host.vesselGhoster != null && host.vesselGhoster.IsGhosted(pid),
                    pid => host.vesselGhoster != null ? host.vesselGhoster.GhostedLaunchGuidOrNull(pid) : null);

            ParsekLog.Info("Ghoster",
                string.Format(CultureInfo.InvariantCulture,
                    "Ghost chains evaluated: {0} chain(s), {1} vessel(s) ghosted, {2} kept live (Re-Fly vessel or another launch)",
                    chains.Count, ghostedCount, exemptCount));
        }

        private Dictionary<uint, GhostChain> chainsAheadBeforeEvaluation;
        private bool chainsAheadBeforeEvaluationBuilt;
        private int chainsAheadBeforeEvaluationStateVersion;

        /// <summary>
        /// The chains an end-of-recording decision reads. The playback pass runs from the scene's first frame,
        /// OnFlightReady (and with it <see cref="EvaluateAndApplyGhostChains"/>) comes some frames later: until then
        /// the chains are walked here for the decision alone, nothing is ghosted. Without it a save loaded between
        /// the end of a ship's flight and the docking that takes it spawned the real ship for good, beside the ghost
        /// that waits (todo WAITING-SHIP-REAL-AFTER-A-LOAD).
        /// </summary>
        internal Dictionary<uint, GhostChain> ChainsForEndDecisions(double currentUT)
        {
            if (host.activeGhostChains != null || host.ghostChainEvaluationCount > 0)
                return host.activeGhostChains;
            int stateVersion = RecordingStore.StateVersion;
            if (chainsAheadBeforeEvaluationBuilt && chainsAheadBeforeEvaluationStateVersion == stateVersion)
                return chainsAheadBeforeEvaluation;
            chainsAheadBeforeEvaluationBuilt = true;
            chainsAheadBeforeEvaluationStateVersion = stateVersion;
            chainsAheadBeforeEvaluation = WalkChainsAhead(currentUT);
            return chainsAheadBeforeEvaluation;
        }

        // Its own method: the lambda's capture must cost the per-frame read above nothing.
        private static Dictionary<uint, GhostChain> WalkChainsAhead(double currentUT)
        {
            var trees = RecordingStore.CommittedTrees;
            Dictionary<uint, GhostChain> ahead = trees == null || trees.Count == 0
                ? null
                : SelectChainsAhead(GhostChainWalker.ComputeAllGhostChains(trees, currentUT), currentUT, IsResolvedByLiveTipVessel);
            ParsekLog.Verbose("Ghoster", string.Format(CultureInfo.InvariantCulture,
                "Ghost chains read before flight ready: {0} ahead of ut={1:F1} (end decisions only, nothing ghosted)",
                ahead != null ? ahead.Count : 0, currentUT));
            return ahead;

            bool IsResolvedByLiveTipVessel(uint pid, GhostChain chain) => ResolveChainResolvedByLiveTipVessel(
                pid, chain,
                string.IsNullOrEmpty(chain.TipRecordingId) ? null : ParsekFlightPlaybackHost.FindTipRecordingById(chain.TipRecordingId),
                currentUT, VesselGhoster.ClaimedVesselInScene, LiveVesselGuidOrNull,
                SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid) != null;
        }

        /// <summary>Pure: the chains <see cref="FilterAndGhostChains"/> keeps active, null when none is.</summary>
        internal static Dictionary<uint, GhostChain> SelectChainsAhead(
            Dictionary<uint, GhostChain> chains, double currentUT, Func<uint, GhostChain, bool> resolved)
        {
            Dictionary<uint, GhostChain> ahead = null;
            if (chains == null)
                return null;
            foreach (var kvp in chains)
            {
                if (!GhostChainWalker.ShouldGhostChainAtUT(kvp.Value, currentUT) || kvp.Value.IsTerminated
                    || resolved(kvp.Key, kvp.Value))
                    continue;
                if (ahead == null)
                    ahead = new Dictionary<uint, GhostChain>();
                ahead[kvp.Key] = kvp.Value;
            }
            return ahead;
        }

        /// <summary>
        /// The vessel a live Re-Fly session flies: the session recording's pid, read from the
        /// live tree first (the provisional the recorder writes), else the committed list.
        /// Zero when no session is live or the recording is not found.
        /// </summary>
        internal uint ResolveReFlyVesselPid()
        {
            return ReFlyVesselPidFrom(
                SessionSuppressionState.ActiveMarker, host.activeTree, RecordingStore.CommittedRecordings);
        }

        /// <summary>Pure half of <see cref="ResolveReFlyVesselPid"/>.</summary>
        internal static uint ReFlyVesselPidFrom(
            ReFlySessionMarker marker, RecordingTree activeTree, IReadOnlyList<Recording> committed)
        {
            string recId = marker != null ? marker.ActiveReFlyRecordingId : null;
            if (string.IsNullOrEmpty(recId))
                return 0u;
            Recording rec;
            if (activeTree != null && activeTree.Recordings != null
                && activeTree.Recordings.TryGetValue(recId, out rec)
                && rec != null && rec.VesselPersistentId != 0u)
                return rec.VesselPersistentId;
            if (committed == null)
                return 0u;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording c = committed[i];
                if (c != null && string.Equals(c.RecordingId, recId, StringComparison.Ordinal))
                    return c.VesselPersistentId;
            }
            return 0u;
        }

        internal static string LiveVesselGuidOrNull(uint pid)
        {
            if (VesselGhoster.ResolveClaimedVesselForTesting != null)
            {
                VesselGhoster.ClaimedVesselForGhosting seamed = VesselGhoster.ResolveClaimedVesselForTesting(pid);
                return seamed != null ? seamed.LaunchGuid : null;
            }
            Vessel vessel = FlightRecorder.FindVesselByPid(pid);
            return vessel != null && vessel.id != Guid.Empty ? vessel.id.ToString("N") : null;
        }

        /// <summary>
        /// Filters chains to only future-UT non-terminated chains, creates ghost map vessels
        /// for orbital tips, and ghosts real vessels in the scene.
        /// Returns the number of vessels successfully ghosted.
        /// </summary>
        internal int FilterAndGhostChains(Dictionary<uint, GhostChain> chains, double currentUT,
            out Dictionary<uint, GhostChain> activeChains, out int exemptCount)
        {
            activeChains = new Dictionary<uint, GhostChain>();
            int ghostedCount = 0;
            exemptCount = 0;
            ClearChainMapStandInState();
            // A live Re-Fly session's vessel is never despawned, however far ahead a committed
            // claim on it lies (todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER). Its chain stays
            // active; only the despawn is withheld. A live vessel on a claimed pid that is
            // another launch of the craft (its launch guid, or the fresh rollout of this scene)
            // is not the claimed vessel and stays live too; any other claimed vessel, the active
            // one included, is ghosted (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY).
            uint reFlyVesselPid = ResolveReFlyVesselPid();
            uint freshRolloutPid = SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid;
            var notHeld = new List<KeyValuePair<uint, string>>();
            HashSet<uint> heldOutOfScenePids = CollectHeldOutOfScenePids();
            foreach (var kvp in chains)
            {
                uint pid = kvp.Key;
                GhostChain chain = kvp.Value;

                if (!GhostChainWalker.ShouldGhostChainAtUT(chain, currentUT))
                {
                    ParsekLog.Verbose("Ghoster",
                        string.Format(CultureInfo.InvariantCulture,
                            "Skipping chain for pid={0}: currentUT={1:F1} >= spawnUT={2:F1}",
                            pid, currentUT, chain.SpawnUT));
                    continue;
                }

                // #174: Skip terminated chains — vessel destroyed/recovered, can never produce ghost
                if (chain.IsTerminated)
                {
                    ParsekLog.Verbose("Ghoster",
                        string.Format(CultureInfo.InvariantCulture,
                            "Skipping terminated chain for pid={0}", pid));
                    continue;
                }

                Recording tipRecording = string.IsNullOrEmpty(chain.TipRecordingId)
                    ? null
                    : ParsekFlightPlaybackHost.FindTipRecordingById(chain.TipRecordingId);

                // The claimed vessel is the tip's own vessel, live, and the tip's recorded flight
                // is over: only Parsek's prediction of it lies ahead, so the real vessel already
                // exists in its final form and the chain is resolved (todo
                // TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT).
                string liveTipReason = ResolveChainResolvedByLiveTipVessel(
                    pid, chain, tipRecording, currentUT,
                    VesselGhoster.ClaimedVesselInScene, LiveVesselGuidOrNull, freshRolloutPid);
                if (liveTipReason != null)
                {
                    exemptCount++;
                    ParsekLog.Info("Ghoster", string.Format(CultureInfo.InvariantCulture,
                        "Chain vessel pid={0} kept live: {1} (tip={2} recordedEndUT={3:F1} spawnUT={4:F1} " +
                        "currentUT={5:F1}) - the tip's own vessel past its recorded flight; only the " +
                        "predicted tail is ahead, so the chain is resolved",
                        pid, liveTipReason, chain.TipRecordingId ?? "(none)",
                        PredictedEndingTakeover.ResolveRecordedEndUT(tipRecording), chain.SpawnUT, currentUT));
                    continue;
                }

                activeChains[pid] = chain;

                // Create ghost map vessel for chains ending in stable orbit
                // (terminated chains already filtered by the continue above)
                // Every vessel the chain holds back (its key and the claims folded into it),
                // and only those that exist in the scene. Tree recordings may reference vessels
                // that were never spawned (e.g., synthetic test data or vessels in a different
                // SOI/scene).
                notHeld.Clear();
                List<uint> heldPids = ParsekFlight.SelectChainPidsToGhost(
                    pid, chain, LiveVesselGuidOrNull, freshRolloutPid, notHeld);
                if (ShouldCreateGhostMapVesselForChainTip(tipRecording))
                    CreateOrDeferChainMapStandIn(pid, chain, tipRecording, currentUT,
                        ResolveClaimedVesselExistsEvidence(
                            heldPids, VesselGhoster.ClaimedVesselInScene,
                            claimPid => host.vesselGhoster != null && host.vesselGhoster.IsGhosted(claimPid),
                            heldOutOfScenePids)
                        ?? ResolveClaimedVesselRecordedEvidence(
                            chain, heldPids, EffectiveState.ComputeERS(), currentUT));
                List<uint> claimPids = VesselGhoster.RemoveChainGhostExemptions(
                    heldPids, pid, chain, reFlyVesselPid, ref exemptCount);
                for (int n = 0; n < notHeld.Count; n++)
                {
                    uint otherPid = notHeld[n].Key;
                    if (!VesselGhoster.ClaimedVesselInScene(otherPid))
                        continue;
                    exemptCount++;
                    ParsekLog.Info("Ghoster", string.Format(CultureInfo.InvariantCulture,
                        "Chain vessel pid={0} kept live: {1} (chain={2} spawnUT={3:F1} chainLaunch={4} " +
                        "liveLaunch={5}) - another launch of the claimed vessel's craft, not the claimed vessel",
                        otherPid, notHeld[n].Value, pid, chain.SpawnUT, chain.LaunchGuid ?? "(none)",
                        LiveVesselGuidOrNull(otherPid) ?? "(none)"));
                }
                for (int c = 0; c < claimPids.Count; c++)
                {
                    uint claimPid = claimPids[c];
                    if (host.vesselGhoster.IsGhosted(claimPid))
                    {
                        ParsekLog.Verbose("Ghoster", string.Format(CultureInfo.InvariantCulture,
                            "Chain vessel pid={0} already ghosted (chain={1})", claimPid, pid));
                        continue;
                    }
                    if (!VesselGhoster.ClaimedVesselInScene(claimPid))
                    {
                        ParsekLog.Verbose("Ghoster", string.Format(CultureInfo.InvariantCulture,
                            "Chain vessel pid={0} not loaded in scene - nothing to ghost (chain={1})",
                            claimPid, pid));
                    }
                    else if (host.vesselGhoster.GhostVessel(claimPid, reFlyVesselPid))
                    {
                        ghostedCount++;
                        KeepHoldOfChainShip(chain, claimPid, currentUT);
                        // A Re-Fly can keep the tip stamped as this very vessel; it is gone now.
                        string claimContext = "chain=" + pid.ToString(CultureInfo.InvariantCulture);
                        VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                            tipRecording, claimPid, claimContext);
                        VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                            tipRecording?.RecordingId, tipRecording, claimPid, claimContext,
                            PendingTreeSlot.PendingTree, host.activeTree);
                    }
                    else
                    {
                        ParsekLog.Warn("Ghoster", string.Format(CultureInfo.InvariantCulture,
                            "Failed to ghost vessel pid={0} for chain={1} - vessel may remain real",
                            claimPid, pid));
                    }
                }
            }
            return ghostedCount;
        }

        // The chain feed takes a ship out of the world for good, and the chain only draws it in a flight
        // that saw it there: the next scene of the save would have no trace of it (after a stock revert,
        // whose own holds leave the chains' ships to this feed; todo REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT).
        private void KeepHoldOfChainShip(GhostChain chain, uint pid, double currentUT)
        {
            ChainClaimedVessel claim = chain.HeldBackVessels().Find(c => c.Pid == pid);
            VesselGhoster.GhostedVesselInfo info = host.vesselGhoster.GetGhostedInfo(pid);
            if (claim.Pid == 0u || info == null)
                return;
            RewindVesselHold.KeepShipTakenFromTheWorld(
                new ReFlyHoldEntry
                {
                    Pid = pid,
                    LaunchGuid = claim.LaunchGuid ?? VesselLaunchIdentity.TryReadVesselGuid(info.snapshot),
                    RecordingId = chain.TipRecordingId,
                    FirstClaimUT = claim.FirstClaimUT,
                    Evidence = RewindVesselHold.EvidenceChain,
                },
                info.vesselName, info.snapshot, currentUT, "flight-chain-feed", VesselSpawner.SeatWhoFlewInAHold);
        }

        internal const string ChainResolvedLiveTipVessel = "live-tip-vessel-past-recorded-end";

        /// <summary>
        /// Pure: <see cref="ChainResolvedLiveTipVessel"/> when the chain keyed <paramref name="chainPid"/>
        /// is resolved by its own tip's live vessel, null otherwise. That holds when the tip recording
        /// flies the claimed vessel itself, its recorded flight has ended
        /// (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/> at or before
        /// <paramref name="currentUT"/>) and only a predicted tail stretches the chain's spawn UT past
        /// it, and that very vessel is live in the scene (<paramref name="inScene"/>, same launch by
        /// <paramref name="liveGuid"/>). The chain rule holds a vessel back until the tip's final form
        /// spawns; here the final form is the live vessel, so ghosting it would replace a real ship with
        /// a respawn from a prediction. Before the recorded end (an F9 onto a vessel a later flight
        /// claims, CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY) nothing changes.
        /// <para>Releasing the chain is only safe for the very vessel, so the identity must be
        /// positive: both launch guids known and the same identity
        /// (<see cref="VesselLaunchIdentity.GuidsPositivelySameIdentity"/>), and the vessel not the
        /// one that rolled out fresh in this scene (<paramref name="freshRolloutPid"/>, a new launch
        /// of the same craft carrying the baked pid). Any doubt keeps the chain: a dropped chain lets
        /// another launch on the pid stand in for a held vessel that then never returns.</para>
        /// </summary>
        internal static string ResolveChainResolvedByLiveTipVessel(
            uint chainPid, GhostChain chain, Recording tip, double currentUT,
            Func<uint, bool> inScene, Func<uint, string> liveGuid, uint freshRolloutPid)
        {
            if (chain == null || tip == null || chainPid == 0u || tip.VesselPersistentId != chainPid)
                return null;
            double recordedEndUT = PredictedEndingTakeover.ResolveRecordedEndUT(tip);
            if (double.IsNaN(recordedEndUT) || double.IsInfinity(recordedEndUT))
                return null;
            if (!(recordedEndUT < chain.SpawnUT) || currentUT < recordedEndUT
                || !PredictedEndingTakeover.HasPredictedTailPast(tip, recordedEndUT))
                return null;
            if (inScene == null || !inScene(chainPid))
                return null;
            if (freshRolloutPid != 0u && freshRolloutPid == chainPid)
                return null;
            string live = liveGuid != null ? liveGuid(chainPid) : null;
            if (!VesselLaunchIdentity.GuidsPositivelySameIdentity(live, tip.RecordedVesselGuid))
                return null;
            return ChainResolvedLiveTipVessel;
        }

        /// <summary>
        /// Pure: why a chain's map stand-in (the ghost map vessel on the tip's terminal orbit)
        /// must wait, or null when it may be built now. It waits while the clock is before the
        /// chain's <see cref="GhostChain.GhostStartUT"/> (the first claim: for a vessel born
        /// inside a mission, by an undock or a staging, the moment it comes into being) and no
        /// vessel the chain holds back exists: before then the vessel does not exist, so it has
        /// no icon. A claimed vessel that exists (in the scene, ghosted, or held out of the world
        /// by a rewind or Re-Fly hold: a station a later mission docks to) has its stand-in from
        /// the load on (<see cref="ResolveClaimedVesselExistsEvidence"/>).
        /// </summary>
        internal static string ResolveChainMapStandInDeferReason(
            GhostChain chain, double currentUT, bool claimedVesselExists)
        {
            if (chain == null || claimedVesselExists)
                return null;
            return currentUT < chain.GhostStartUT ? ChainMapStandInBeforeVesselBorn : null;
        }

        internal const string ClaimedVesselExistsInScene = "in-scene";
        internal const string ClaimedVesselExistsGhosted = "ghosted";
        internal const string ClaimedVesselExistsHeld = "held";
        internal const string ClaimedVesselExistsRecorded = "recorded";

        /// <summary>
        /// Pure: the evidence that a vessel the chain holds back (<paramref name="claimPids"/>)
        /// exists at this load, or null when none does. A claimed vessel exists when it is in
        /// the scene (<see cref="ClaimedVesselExistsInScene"/>), when the ghoster already holds
        /// it (<see cref="ClaimedVesselExistsGhosted"/>: an earlier feed or a Re-Fly invoke
        /// despawned it), or when a rewind or Re-Fly hold took it out of the world before the
        /// scene loaded (<see cref="ClaimedVesselExistsHeld"/>, <paramref name="heldOutOfScenePids"/>:
        /// a plain rewind and the Discard Re-fly load remove every chain-claimed vessel from
        /// flightState at OnLoad, and the flight load re-registers them with the ghoster only
        /// after the chain feed). Only a pid in none of those is a vessel not born yet.
        /// </summary>
        internal static string ResolveClaimedVesselExistsEvidence(
            IList<uint> claimPids, Func<uint, bool> inScene, Func<uint, bool> ghosted,
            ICollection<uint> heldOutOfScenePids)
        {
            if (claimPids == null)
                return null;
            for (int i = 0; i < claimPids.Count; i++)
            {
                uint pid = claimPids[i];
                if (pid == 0u)
                    continue;
                if (inScene != null && inScene(pid))
                    return ClaimedVesselExistsInScene;
                if (ghosted != null && ghosted(pid))
                    return ClaimedVesselExistsGhosted;
                if (heldOutOfScenePids != null && heldOutOfScenePids.Contains(pid))
                    return ClaimedVesselExistsHeld;
            }
            return null;
        }

        /// <summary>
        /// Pure: <see cref="ClaimedVesselExistsRecorded"/> when a recording of a vessel the chain
        /// holds back (<paramref name="claimPids"/>) started at or before
        /// <paramref name="currentUT"/>, else null. Such a vessel was born before the clock,
        /// wherever it is now: the Re-Fly save scrub removes another slot's vessel from the
        /// save before the scene loads and no hold names it, yet it is in orbit until the
        /// mission that claims it (todo CHAIN-STAND-IN-REFLY-SCRUBBED-VESSEL-UNBORN). A
        /// recording counts as the vessel's when it carries the claimed pid and a launch guid
        /// that does not conclusively differ from the claim's (the chain's
        /// <see cref="GhostChain.LaunchGuid"/> for its own vessel, the claim's own guid for a
        /// folded-in one): the pid alone is craft-baked. No link row is followed: an undock
        /// gives the vessel a fresh guid, and before it the vessel was part of another ship,
        /// whose icon is its own. A vessel born inside a mission (an undock or a staging at
        /// <see cref="GhostChain.GhostStartUT"/>) has no recording that starts before its
        /// birth, so it still waits. A recording with no span (no trajectory, no explicit
        /// bounds: its start reads 0) proves nothing. <paramref name="recordings"/> is the
        /// effective set.
        /// </summary>
        internal static string ResolveClaimedVesselRecordedEvidence(
            GhostChain chain, IList<uint> claimPids, IReadOnlyList<Recording> recordings, double currentUT)
        {
            if (chain == null || claimPids == null || recordings == null)
                return null;
            for (int i = 0; i < claimPids.Count; i++)
            {
                uint pid = claimPids[i];
                if (pid == 0u)
                    continue;
                string claimGuid = ClaimLaunchGuid(chain, pid);
                for (int r = 0; r < recordings.Count; r++)
                {
                    Recording rec = recordings[r];
                    if (rec == null || rec.VesselPersistentId != pid)
                        continue;
                    if (VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, claimGuid))
                        continue;
                    double startUT = rec.StartUT;
                    if (double.IsNaN(startUT) || startUT > currentUT || !(rec.EndUT > startUT))
                        continue;
                    ParsekLog.Verbose("Ghoster", string.Format(CultureInfo.InvariantCulture,
                        "Chain claimed vessel recorded before now: pid={0} rec={1} startUT={2:F1} ut={3:F1} " +
                        "ghostStartUT={4:F1}",
                        pid, rec.RecordingId ?? "(none)", startUT, currentUT, chain.GhostStartUT));
                    return ClaimedVesselExistsRecorded;
                }
            }
            return null;
        }

        private static string ClaimLaunchGuid(GhostChain chain, uint pid)
        {
            if (pid == chain.OriginalVesselPid)
                return chain.LaunchGuid;
            if (chain.ClaimedVessels != null)
                for (int i = 0; i < chain.ClaimedVessels.Count; i++)
                    if (chain.ClaimedVessels[i].Pid == pid)
                        return chain.ClaimedVessels[i].LaunchGuid;
            return null;
        }

        /// <summary>
        /// The pids a hold keeps out of the world: the plain rewind's and the Discard Re-fly
        /// load's (<see cref="RewindVesselHold.Holds"/>, installed at OnLoad), this flight's Re-Fly
        /// invoke holds, and the ones the live Re-Fly session marker saved
        /// (<see cref="ReFlySessionMarker.InvokeHolds"/>, which a reload re-takes only after the
        /// chain feed).
        /// </summary>
        private HashSet<uint> CollectHeldOutOfScenePids()
        {
            var pids = new HashSet<uint>();
            IReadOnlyList<RewindVesselHold.Hold> rewindHolds = RewindVesselHold.Holds;
            if (rewindHolds != null)
                for (int i = 0; i < rewindHolds.Count; i++)
                {
                    ReFlyHoldEntry entry = rewindHolds[i]?.Entry;
                    if (entry != null && entry.Pid != 0u)
                        pids.Add(entry.Pid);
                }
            if (host.reFlyInvokeHolds != null)
                foreach (uint pid in host.reFlyInvokeHolds.Keys)
                    if (pid != 0u)
                        pids.Add(pid);
            ReFlySessionMarker marker = SessionSuppressionState.ActiveMarker;
            if (marker != null && marker.InvokeHolds != null)
                for (int i = 0; i < marker.InvokeHolds.Count; i++)
                {
                    ReFlyHoldEntry entry = marker.InvokeHolds[i];
                    if (entry != null && entry.Pid != 0u)
                        pids.Add(entry.Pid);
                }
            return pids;
        }

        private void CreateOrDeferChainMapStandIn(
            uint chainPid, GhostChain chain, Recording tipRecording, double currentUT, string existsEvidence)
        {
            string reason = ResolveChainMapStandInDeferReason(chain, currentUT, existsEvidence != null);
            if (reason == null && host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, currentUT))
            {
                // The chains were walked again in mid-flight while the hold shows the ship.
                deferredChainMapStandIns[chainPid] = ChainMapStandInOwnRecordingShown;
                LogChainMapStandInHeld(chainPid, chain, tipRecording, ChainShipShownByItsHold, true, currentUT);
                return;
            }
            if (reason == null)
            {
                if (existsEvidence != null && existsEvidence != ClaimedVesselExistsInScene
                    && currentUT < chain.GhostStartUT)
                    ParsekLog.Verbose("Ghoster", string.Format(CultureInfo.InvariantCulture,
                        "Chain map stand-in built before the first claim: chain={0} evidence={1} ut={2:F1} " +
                        "ghostStartUT={3:F1} - the claimed vessel exists, though not in the scene",
                        chainPid, existsEvidence, currentUT, chain.GhostStartUT));
                CreateChainMapStandIn(chain, tipRecording);
                builtChainMapStandInPids.Add(chainPid);
                return;
            }
            deferredChainMapStandIns[chainPid] = reason;
            ParsekLog.Info("Ghoster", string.Format(CultureInfo.InvariantCulture,
                "Chain map stand-in deferred: chain={0} vessel=\"{1}\" tip={2} reason={3} ut={4:F1} " +
                "ghostStartUT={5:F1} spawnUT={6:F1} - the vessel does not exist yet: no claimed vessel " +
                "is in the scene, ghosted, held or recorded before now",
                chainPid, tipRecording != null ? tipRecording.VesselName : "(none)",
                chain.TipRecordingId ?? "(none)", reason, currentUT, chain.GhostStartUT, chain.SpawnUT));
        }

        private static void CreateChainMapStandIn(GhostChain chain, Recording tipRecording)
        {
            if (CreateChainMapStandInForTesting != null)
            {
                CreateChainMapStandInForTesting(chain, tipRecording);
                return;
            }
            GhostMapPresence.CreateGhostVessel(chain, tipRecording);
        }

        /// <summary>Chains whose map stand-in is waiting (for its vessel to exist, or while a
        /// recording of the vessel shows it).</summary>
        internal int DeferredChainMapStandInCount => deferredChainMapStandIns.Count;

        /// <summary>Chains whose map stand-in this host built and has not hidden since.</summary>
        internal int BuiltChainMapStandInCount => builtChainMapStandInPids.Count;

        private void ClearChainMapStandInState()
        {
            deferredChainMapStandIns.Clear();
            builtChainMapStandInPids.Clear();
            chainMapStandInClearSinceRealTime.Clear();
        }

        /// <summary>
        /// Pure: whether <paramref name="rec"/> records the vessel a chain's map stand-in stands
        /// for. The chain's tip and the pieces of the tip's optimizer chain from the first claim
        /// on are (the tip is the vessel's final form, a docked stack included), and so is a
        /// recording of the chain's own vessel: its pid with a launch guid that does not
        /// conclusively differ from the chain's, identity links read (a pid alone is craft-baked,
        /// and a spawned ship that was resumed carries a fresh guid).
        /// </summary>
        internal static bool IsChainOwnRecording(GhostChain chain, Recording tip, Recording rec)
        {
            if (chain == null || rec == null)
                return false;
            if (!string.IsNullOrEmpty(chain.TipRecordingId)
                && string.Equals(rec.RecordingId, chain.TipRecordingId, StringComparison.Ordinal))
                return true;
            if (tip != null && !string.IsNullOrEmpty(tip.ChainId)
                && string.Equals(rec.ChainId, tip.ChainId, StringComparison.Ordinal)
                && string.Equals(rec.TreeId, tip.TreeId, StringComparison.Ordinal)
                && rec.StartUT >= chain.GhostStartUT - 1e-6)
                return true;
            return chain.OriginalVesselPid != 0u
                && rec.VesselPersistentId == chain.OriginalVesselPid
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, chain.LaunchGuid);
        }

        /// <summary>
        /// Pure: the recording that shows the chain's vessel at <paramref name="currentUT"/>, or
        /// null when none does (todo CHAIN-STAND-IN-BESIDE-RECORDING-GHOST). A recording of the
        /// vessel shows it while it has its own ghost map vessel
        /// (<paramref name="mapVesselRecordingIds"/>, <paramref name="byMapVessel"/> true) or
        /// while it plays (its playback on and the clock inside its span): its own icon, a map
        /// vessel or a Parsek marker, is then the vessel, and the stand-in on the tip's final
        /// orbit would draw the same vessel a second time. <paramref name="recordings"/> is the
        /// effective set, so a superseded or Re-Fly suppressed recording shows nothing.
        /// </summary>
        internal static string ResolveChainOwnRecordingShown(
            GhostChain chain, Recording tip, IReadOnlyList<Recording> recordings, double currentUT,
            ICollection<string> mapVesselRecordingIds, out bool byMapVessel)
        {
            byMapVessel = false;
            if (chain == null || recordings == null)
                return null;
            string playing = null;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (!IsChainOwnRecording(chain, tip, rec))
                    continue;
                if (mapVesselRecordingIds != null && !string.IsNullOrEmpty(rec.RecordingId)
                    && mapVesselRecordingIds.Contains(rec.RecordingId))
                {
                    byMapVessel = true;
                    return rec.RecordingId;
                }
                if (playing == null && rec.PlaybackEnabled
                    && rec.StartUT <= currentUT && currentUT < rec.EndUT)
                    playing = rec.RecordingId ?? "(none)";
            }
            return playing;
        }

        /// <summary>
        /// <see cref="ResolveChainOwnRecordingShown"/>, and between two flights the ghost that stands or coasts on
        /// where the first one left the ship: its marker is the ship, and the stand-in on the tip's final orbit
        /// would show it twice. Before its first use a held ship has the map vessel of its hold, which is where
        /// the ship is; the tip's final orbit is not.
        /// </summary>
        internal string ResolveChainShipShown(
            GhostChain chain, Recording tip, IReadOnlyList<Recording> recordings, double currentUT,
            ICollection<string> mapVesselRecordingIds, out bool byMapVessel)
        {
            return ResolveChainOwnRecordingShown(chain, tip, recordings, currentUT, mapVesselRecordingIds, out byMapVessel)
                ?? (chain != null && host.policy != null
                    && host.policy.DrawsShipPastItsEnd(chain.OriginalVesselPid, chain.LaunchGuid, currentUT, onMap: true)
                    ? "(kept-past-its-end)" : null)
                ?? (chain != null && host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, currentUT)
                    ? ChainShipShownByItsHold : null);
        }

        /// <summary>
        /// Per flight frame from the timeline playback, before the engine's spawns; a no-op when
        /// no chain has a stand-in built or waiting. First hides every built stand-in whose
        /// vessel a recording of it now shows, then builds each waiting stand-in that is due: the
        /// clock has reached the chain's <see cref="GhostChain.GhostStartUT"/> and no recording of
        /// the vessel shows it (a stand-in held by its own recording comes back only after
        /// <see cref="ChainMapStandInReshowDelaySeconds"/> real seconds with none). A chain that
        /// left the active set or whose spawn UT passed is dropped (the tip spawn, or its blocked
        /// tip's held ghost, takes over).
        /// </summary>
        internal void CreateDueChainMapStandIns(double currentUT, double realTimeSeconds)
        {
            if (deferredChainMapStandIns.Count == 0 && builtChainMapStandInPids.Count == 0)
                return;
            IReadOnlyList<Recording> recordings = EffectiveState.ComputeERS();
            mapVesselRecordingIdsScratch.Clear();
            if (CollectMapVesselRecordingIdsForTesting != null)
                CollectMapVesselRecordingIdsForTesting(mapVesselRecordingIdsScratch);
            else
                GhostMapPresence.CollectRecordingIdsWithMapVessel(mapVesselRecordingIdsScratch);
            HideChainMapStandInsShownByOwnRecording(currentUT, recordings, mapVesselRecordingIdsScratch);
            BuildDueChainMapStandIns(currentUT, realTimeSeconds, recordings, mapVesselRecordingIdsScratch);
        }

        private void HideChainMapStandInsShownByOwnRecording(
            double currentUT, IReadOnlyList<Recording> recordings, ICollection<string> mapVesselRecordingIds)
        {
            if (builtChainMapStandInPids.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            chainMapStandInScratch.Clear();
            chainMapStandInScratch.AddRange(builtChainMapStandInPids);
            for (int i = 0; i < chainMapStandInScratch.Count; i++)
            {
                uint chainPid = chainMapStandInScratch[i];
                GhostChain chain;
                if (host.activeGhostChains == null
                    || !host.activeGhostChains.TryGetValue(chainPid, out chain)
                    || chain == null || chain.IsTerminated
                    || !GhostChainWalker.ShouldGhostChainAtUT(chain, currentUT))
                {
                    // The chain's own end (tip spawn, resolution) removes its stand-in.
                    builtChainMapStandInPids.Remove(chainPid);
                    continue;
                }
                Recording tipRecording = string.IsNullOrEmpty(chain.TipRecordingId)
                    ? null
                    : ParsekFlightPlaybackHost.FindTipRecordingById(chain.TipRecordingId);
                string shownBy = ResolveChainShipShown(
                    chain, tipRecording, recordings, currentUT, mapVesselRecordingIds, out bool byMapVessel);
                if (shownBy == null)
                    continue;
                builtChainMapStandInPids.Remove(chainPid);
                deferredChainMapStandIns[chainPid] = ChainMapStandInOwnRecordingShown;
                chainMapStandInClearSinceRealTime.Remove(chainPid);
                ParsekLog.Info("Ghoster", string.Format(ic,
                    "Chain map stand-in hidden: chain={0} vessel=\"{1}\" rec={2} by={3} ut={4:F1} " +
                    "spawnUT={5:F1} - a recording of the vessel shows it",
                    chainPid, tipRecording != null ? tipRecording.VesselName : "(none)", shownBy,
                    byMapVessel ? "map-vessel" : "playback", currentUT, chain.SpawnUT));
                RemoveChainMapStandIn(chainPid);
            }
            chainMapStandInScratch.Clear();
        }

        private void BuildDueChainMapStandIns(
            double currentUT, double realTimeSeconds, IReadOnlyList<Recording> recordings,
            ICollection<string> mapVesselRecordingIds)
        {
            if (deferredChainMapStandIns.Count == 0)
                return;
            chainMapStandInScratch.Clear();
            chainMapStandInScratch.AddRange(deferredChainMapStandIns.Keys);
            for (int i = 0; i < chainMapStandInScratch.Count; i++)
            {
                uint chainPid = chainMapStandInScratch[i];
                GhostChain chain;
                Recording tipRecording;
                if (!TryKeepDeferredChainMapStandIn(chainPid, currentUT, out chain, out tipRecording))
                {
                    deferredChainMapStandIns.Remove(chainPid);
                    chainMapStandInClearSinceRealTime.Remove(chainPid);
                    continue;
                }
                string previousReason = deferredChainMapStandIns[chainPid];
                bool heldByOwnRecording = previousReason == ChainMapStandInOwnRecordingShown;
                // The claimed vessel is not looked up here: one not in the scene at the load comes
                // into being only through the recording the chain replays, after GhostStartUT. A
                // stand-in its own recording held existed already.
                if (ResolveChainMapStandInDeferReason(chain, currentUT, heldByOwnRecording) != null)
                    continue;
                string shownBy = ResolveChainShipShown(
                    chain, tipRecording, recordings, currentUT, mapVesselRecordingIds, out bool byMapVessel);
                if (shownBy != null)
                {
                    chainMapStandInClearSinceRealTime.Remove(chainPid);
                    if (!heldByOwnRecording)
                    {
                        deferredChainMapStandIns[chainPid] = ChainMapStandInOwnRecordingShown;
                        LogChainMapStandInHeld(chainPid, chain, tipRecording, shownBy, byMapVessel, currentUT);
                    }
                    continue;
                }
                if (heldByOwnRecording && !ReshowDelayElapsed(chainPid, realTimeSeconds))
                    continue;
                deferredChainMapStandIns.Remove(chainPid);
                chainMapStandInClearSinceRealTime.Remove(chainPid);
                ParsekLog.Info("Ghoster", string.Format(CultureInfo.InvariantCulture,
                    "Chain map stand-in due: chain={0} vessel=\"{1}\" tip={2} ut={3:F1} ghostStartUT={4:F1} " +
                    "spawnUT={5:F1} - {6}",
                    chainPid, tipRecording.VesselName ?? "(none)", chain.TipRecordingId, currentUT,
                    chain.GhostStartUT, chain.SpawnUT,
                    heldByOwnRecording ? "no recording of the vessel shows it now" : "the vessel exists now"));
                CreateChainMapStandIn(chain, tipRecording);
                builtChainMapStandInPids.Add(chainPid);
            }
            chainMapStandInScratch.Clear();
        }

        /// <summary>
        /// Whether a waiting stand-in still waits: its chain is active, its tip spawn is ahead
        /// and its tip still carries a stand-in. Logs the drop otherwise.
        /// </summary>
        private bool TryKeepDeferredChainMapStandIn(
            uint chainPid, double currentUT, out GhostChain chain, out Recording tipRecording)
        {
            var ic = CultureInfo.InvariantCulture;
            tipRecording = null;
            if (host.activeGhostChains == null
                || !host.activeGhostChains.TryGetValue(chainPid, out chain)
                || chain == null || chain.IsTerminated)
            {
                chain = null;
                ParsekLog.Verbose("Ghoster", string.Format(ic,
                    "Chain map stand-in dropped: chain={0} reason=chain-inactive ut={1:F1}", chainPid, currentUT));
                return false;
            }
            if (!GhostChainWalker.ShouldGhostChainAtUT(chain, currentUT))
            {
                ParsekLog.Info("Ghoster", string.Format(ic,
                    "Chain map stand-in dropped: chain={0} reason=past-spawn ut={1:F1} ghostStartUT={2:F1} spawnUT={3:F1}",
                    chainPid, currentUT, chain.GhostStartUT, chain.SpawnUT));
                return false;
            }
            tipRecording = string.IsNullOrEmpty(chain.TipRecordingId)
                ? null
                : ParsekFlightPlaybackHost.FindTipRecordingById(chain.TipRecordingId);
            if (!ShouldCreateGhostMapVesselForChainTip(tipRecording))
            {
                ParsekLog.Verbose("Ghoster", string.Format(ic,
                    "Chain map stand-in dropped: chain={0} reason=tip-ineligible tip={1} ut={2:F1}",
                    chainPid, chain.TipRecordingId ?? "(none)", currentUT));
                return false;
            }
            return true;
        }

        private bool ReshowDelayElapsed(uint chainPid, double realTimeSeconds)
        {
            if (!chainMapStandInClearSinceRealTime.TryGetValue(chainPid, out double since))
            {
                chainMapStandInClearSinceRealTime[chainPid] = realTimeSeconds;
                return false;
            }
            return realTimeSeconds - since >= ChainMapStandInReshowDelaySeconds;
        }

        private static void LogChainMapStandInHeld(
            uint chainPid, GhostChain chain, Recording tipRecording, string shownBy, bool byMapVessel, double currentUT)
        {
            ParsekLog.Info("Ghoster", string.Format(CultureInfo.InvariantCulture,
                "Chain map stand-in held: chain={0} vessel=\"{1}\" tip={2} rec={3} by={4} ut={5:F1} " +
                "ghostStartUT={6:F1} spawnUT={7:F1} - a recording of the vessel shows it",
                chainPid, tipRecording != null ? tipRecording.VesselName ?? "(none)" : "(none)",
                chain.TipRecordingId ?? "(none)", shownBy, byMapVessel ? "map-vessel" : "playback",
                currentUT, chain.GhostStartUT, chain.SpawnUT));
        }

        private static void RemoveChainMapStandIn(uint chainPid)
        {
            if (RemoveChainMapStandInForTesting != null)
            {
                RemoveChainMapStandInForTesting(chainPid);
                return;
            }
            GhostMapPresence.RemoveGhostVessel(chainPid, ChainMapStandInOwnRecordingShown);
        }

        /// <summary>
        /// A chain tip gets a ghost map vessel when its ending passes the presence gate
        /// (<see cref="GhostMapPresence.IsTerminalStateEligibleForGhostProtoPresence"/>, map icons
        /// step 9) and the chain's vessel is carried by the tip's terminal orbit (an open flight,
        /// a stable orbit, docked): the chain vessel is built from that orbit and stands for the
        /// vessel waiting to spawn. A suborbital, landed or splashed tip passes the presence gate
        /// but has no orbit to carry it, so its icon is its own recording's whole-life vessel
        /// (Placed on its recorded pose), never a conic it is not on. Terminated chains (a crash,
        /// a recovery) are filtered before this is asked.
        /// </summary>
        internal static bool ShouldCreateGhostMapVesselForChainTip(Recording tipRecording)
        {
            if (tipRecording == null)
                return false;
            TerminalState? terminal = tipRecording.TerminalStateValue;
            return GhostMapPresence.IsTerminalStateEligibleForGhostProtoPresence(terminal)
                && GhostMapPresence.IsTerminalStateEligibleForTerminalOrbitMapPresence(terminal);
        }

        // Phase F: ComputeTreeDeltaFunds/Science/Reputation removed.
        // Tree-level snapshot reconciliation replaced by per-action ledger walk
        // (see GameActions/RecalculationEngine + LedgerOrchestrator).

        /// <summary>
        /// Spawns all leaf vessels from a committed tree (except the active vessel).
        /// Handles crew reservation (already done by caller), proximity offsets.
        /// </summary>
        internal void SpawnTreeLeaves(RecordingTree tree, string activeRecordingId)
        {
            var spawnableLeaves = tree.GetSpawnableLeaves();
            if (spawnableLeaves.Count == 0)
            {
                ParsekLog.Info("Flight", "SpawnTreeLeaves: no spawnable leaves");
                return;
            }

            ParsekLog.Info("Flight", $"SpawnTreeLeaves: {spawnableLeaves.Count} spawnable leaf/leaves");

            foreach (var leaf in spawnableLeaves)
            {
                // Skip the active vessel — it's already in-game
                if (leaf.RecordingId == activeRecordingId)
                    continue;

                // A chain head the optimizer split off is a tree leaf too, but its vessel goes
                // on in the chain tip (todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9).
                if (!string.IsNullOrEmpty(leaf.ChainId) && RecordingChainQueries.IsChainMidSegment(leaf))
                {
                    ParsekLog.Info("Flight",
                        $"SpawnTreeLeaves: leaf '{leaf.VesselName}' id={leaf.RecordingId} skipped: " +
                        GhostPlaybackLogic.IntermediateChainSegmentSpawnReason);
                    continue;
                }

                if (leaf.VesselSnapshot == null)
                {
                    ParsekLog.Warn("Flight", $"SpawnTreeLeaves: leaf '{leaf.RecordingId}' has null snapshot — skipping");
                    continue;
                }

                if (VesselSpawner.TryAdoptExistingSourceVesselForSpawn(
                    leaf,
                    "Flight",
                    $"SpawnTreeLeaves leaf '{leaf.VesselName ?? leaf.RecordingId}'"))
                {
                    leaf.LastAppliedResourceIndex = leaf.Points.Count - 1;
                    continue;
                }

                // A leaf an earlier commit or scene already adopted or spawned keeps its ship: the
                // recovery below matches the leaf's own stamp, and recovering that ship would
                // destroy it before the spawn re-adopts the dying vessel (todo
                // TREE-LEAF-SPAWN-RECOVERS-OWN-SHIP).
                if (LeafHoldsItsOwnLiveVessel(leaf))
                {
                    ParsekLog.Info("Flight",
                        $"SpawnTreeLeaves: leaf '{leaf.VesselName}' id={leaf.RecordingId} skipped: " +
                        $"already holds its live vessel pid={leaf.SpawnedVesselPersistentId}");
                    continue;
                }

                // Operator ruling 2026-09-23: a leaf whose flight ended parked in the KSC
                // exclusion zone is retired (settled, no vessel). Checked before the
                // same-name recovery below so a retirement never recovers anything.
                if (VesselSpawner.TryRetireEndedFlightAtKsc(leaf, -1))
                {
                    ParsekLog.Info("Flight",
                        $"SpawnTreeLeaves: retired leaf '{leaf.VesselName}' (flight ended in the KSC exclusion zone)");
                    continue;
                }

                // A leaf an active ghost chain holds back is the chain's to spawn at its tip UT;
                // spawning it now as well would put the vessel in the world before its time and
                // twice (todo TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT).
                GhostChain holdingChain = FindActiveChainHoldingLeaf(
                    host.activeGhostChains, leaf, Planetarium.GetUniversalTime());
                if (holdingChain != null)
                {
                    ParsekLog.Info("Flight", string.Format(CultureInfo.InvariantCulture,
                        "SpawnTreeLeaves: leaf '{0}' id={1} skipped: held by ghost chain vessel={2} " +
                        "tip={3} spawnUT={4:F1} - the chain spawns it at its tip",
                        leaf.VesselName, leaf.RecordingId, holdingChain.OriginalVesselPid,
                        holdingChain.TipRecordingId ?? "(none)", holdingChain.SpawnUT));
                    continue;
                }

                if (VesselSpawner.TryHoldEndSpawnForMissingParts(leaf, -1, "FLIGHT tree leaf"))
                    continue;

                // Before spawning, recover any timeline-spawned copy of the SAME vessel
                // (by launch identity, never by name) to prevent overlap collisions (e.g. an
                // older committed recording of this vessel already spawned it on the pad).
                RecoverTimelineSpawnedVessel(leaf);

                try
                {
                    // Route scene-load leaf spawns through the shared end-of-recording helper
                    // so EVA/orbital paths rebuild endpoint-aligned ORBIT data the same way
                    // the in-flight spawn path does.
                    if (leaf.SpawnAttempts > 0)
                    {
                        ParsekLog.Verbose("Flight",
                            $"SpawnTreeLeaves: leaf '{leaf.VesselName}' entering shared spawn path " +
                            $"with prior attempts={leaf.SpawnAttempts} (shared helper caps retries at 3)");
                    }

                    VesselSpawner.SpawnOrRecoverIfTooClose(leaf, -1);
                    if (leaf.SpawnedVesselPersistentId != 0)
                    {
                        leaf.LastAppliedResourceIndex = leaf.Points.Count - 1;
                        ParsekLog.Info("Flight",
                            $"SpawnTreeLeaves: spawned leaf '{leaf.VesselName}' pid={leaf.SpawnedVesselPersistentId}");
                    }
                    else if (leaf.SpawnAbandoned)
                    {
                        ParsekLog.Warn("Flight",
                            $"SpawnTreeLeaves: abandoned leaf '{leaf.VesselName}' without a spawned vessel");
                    }
                    else
                    {
                        ParsekLog.Warn("Flight", $"SpawnTreeLeaves: failed to spawn leaf '{leaf.VesselName}'");
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("Flight", $"SpawnTreeLeaves: exception spawning '{leaf.VesselName}': {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Recovers orphaned spawned vessels after a revert/rewind. Matches by
        /// persistentId (reliable in Flight) and vessel name (fallback).
        /// Skips the active vessel.
        /// </summary>
        // BUG-H: belt-and-suspenders revert cleanup of LOADED vessels that the OnLoad protoVessel
        // strip did not catch (FLIGHT->FLIGHT launch revert recovers loaded vessels). The recover
        // decision routes through the same launch-identity-aware + scoped predicate as the OnLoad
        // strip (ParsekScenario.ShouldStripVesselForRecordings): a vessel is recovered ONLY when it
        // is the same launch as a committed recording's spawn/adoption endpoint (pid + Vessel.id Guid)
        // AND it appeared during the reverted flight (not in the revert-target launch quicksave).
        // Name-only matching previously recovered real, separately-launched craft that merely reuse a
        // recording's craft-baked name/pid.
        internal void CleanupOrphanedSpawnedVessels(
            IReadOnlyList<Recording> recordings, HashSet<uint> preExistingWhitelist)
        {
            ParsekLog.Info("Flight",
                $"CleanupOrphanedSpawnedVessels: starting with " +
                $"{recordings?.Count ?? 0} committed recording(s), " +
                $"preExistingWhitelist={preExistingWhitelist?.Count ?? 0} pid(s), " +
                $"{FlightGlobals.Vessels.Count} loaded vessel(s)");
            var activeVessel = BorrowedFocus.FlownVessel();
            uint activePid = activeVessel != null ? activeVessel.persistentId : 0;
            int recovered = 0;
            int keptPreExisting = 0;
            int keptDifferentLaunch = 0;

            for (int i = FlightGlobals.Vessels.Count - 1; i >= 0; i--)
            {
                var vessel = FlightGlobals.Vessels[i];
                if (vessel.persistentId == activePid)
                {
                    ParsekLog.Verbose("Flight",
                        $"CleanupOrphanedSpawnedVessels: skipping active vessel '{vessel.vesselName}' pid={vessel.persistentId}");
                    continue;
                }
                if (GhostMapPresence.IsGhostMapVessel(vessel.persistentId))
                {
                    ParsekLog.Verbose("Flight",
                        $"CleanupOrphanedSpawnedVessels: skipping ghost map vessel pid={vessel.persistentId}");
                    continue;
                }

                string candidateGuid = vessel.id != Guid.Empty ? vessel.id.ToString("N") : null;
                bool shouldRecover = ParsekScenario.ShouldStripVesselForRecordings(
                    vessel.persistentId, candidateGuid, vessel.situation, recordings,
                    matchSource: false, skipPrelaunch: true,
                    requireWhitelist: true, preExistingWhitelist: preExistingWhitelist,
                    out Recording matched, out string reason);

                if (shouldRecover)
                {
                    ParsekLog.Info("Flight",
                        $"CleanupOrphanedSpawnedVessels: recovering '{vessel.vesselName}' " +
                        $"pid={vessel.persistentId} guid={candidateGuid ?? "(none)"} — matched recording " +
                        $"'{matched?.VesselName ?? "(unknown)"}' (recordedGuid={matched?.RecordedVesselGuid ?? "(none)"}); {reason}");
                    // Parsek's OWN recovery, not the player's. Stock VesselRecovery archives
                    // every crew member's flight log and fires onVesselRecoveryProcessing
                    // unconditionally, so without this guard the P9a experience handler
                    // credits career XP for a recovery the player never performed.
                    using (SuppressionGuard.Crew())
                    {
                        ShipConstruction.RecoverVesselFromFlight(
                            vessel.protoVessel, HighLogic.CurrentGame.flightState, true);
                    }
                    recovered++;
                }
                else
                {
                    TallyKeptVesselReason(reason, ref keptPreExisting, ref keptDifferentLaunch);
                    ParsekLog.Verbose("Flight",
                        $"CleanupOrphanedSpawnedVessels: keeping '{vessel.vesselName}' " +
                        $"pid={vessel.persistentId} guid={candidateGuid ?? "(none)"} — {reason}");
                }
            }

            if (recovered > 0 || keptPreExisting > 0 || keptDifferentLaunch > 0)
                ParsekLog.Info("Flight",
                    $"CleanupOrphanedSpawnedVessels: recovered {recovered} orphaned vessel(s) " +
                    $"(kept {keptPreExisting} pre-existing, {keptDifferentLaunch} different-launch)");
        }

        /// <summary>
        /// Counts a kept vessel under the summary's two named reasons: a vessel that existed
        /// before the reverted flight, or one that is a different launch.
        /// </summary>
        internal static void TallyKeptVesselReason(
            string reason, ref int keptPreExisting, ref int keptDifferentLaunch)
        {
            if (reason != null && reason.StartsWith("pre-existing"))
                keptPreExisting++;
            else if (reason != null && reason.StartsWith("no same-launch"))
                keptDifferentLaunch++;
        }

        /// <summary>
        /// A committed recording whose live spawn carries the leaf's vessel name but is NOT a
        /// timeline spawn of the leaf's vessel: a name is not an identity, so it is left alone
        /// (and counted for the summary line).
        /// </summary>
        internal static bool IsSameNamedSpawnOfOtherVessel(Recording rec, string vesselName)
        {
            return rec != null && rec.VesselSpawned && rec.SpawnedVesselPersistentId != 0
                && !string.IsNullOrEmpty(vesselName)
                && string.Equals(rec.VesselName, vesselName, StringComparison.Ordinal);
        }

        /// <summary>
        /// True when <paramref name="leaf"/>'s own spawn stamp names a vessel that is still in the
        /// game and still holds that stamp (<see cref="VesselLaunchIdentity.SpawnStampHeldBy"/>: the
        /// same launch, or a resumed spawn linked to it).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool LeafHoldsItsOwnLiveVessel(Recording leaf)
        {
            if (leaf == null || !leaf.VesselSpawned || leaf.SpawnedVesselPersistentId == 0)
                return false;
            Vessel vessel = FlightRecorder.FindVesselByPid(leaf.SpawnedVesselPersistentId);
            if (vessel == null)
                return false;
            string guid = vessel.id != System.Guid.Empty ? vessel.id.ToString("N") : null;
            return ShouldKeepLeafsOwnLiveVessel(leaf, vessel.persistentId, guid);
        }

        /// <summary>
        /// Pure core of <see cref="LeafHoldsItsOwnLiveVessel"/>: the leaf is marked spawned and its
        /// stamp names <paramref name="livePid"/>, a live vessel that holds it. Such a
        /// leaf needs no spawn, and the same-vessel recovery before a spawn must not touch it.
        /// </summary>
        internal static bool ShouldKeepLeafsOwnLiveVessel(Recording leaf, uint livePid, string liveGuid)
        {
            if (leaf == null || !leaf.VesselSpawned || leaf.SpawnedVesselPersistentId == 0 || livePid == 0)
                return false;
            return VesselLaunchIdentity.SpawnStampHeldBy(leaf, livePid, liveGuid);
        }

        /// <summary>
        /// Pure: the active ghost chain that holds <paramref name="leaf"/> back at
        /// <paramref name="currentUT"/>, or null. A chain holds a leaf when it is not terminated,
        /// its spawn UT is still ahead (<see cref="GhostChainWalker.ShouldGhostChainAtUT"/>) and
        /// the leaf is its tip or one of its intermediate links
        /// (<see cref="GhostChainWalker.FindIntermediateLinkChain"/>). The chain spawns its tip at
        /// that UT, so a tree-leaf spawn of the same vessel now would double it.
        /// </summary>
        internal static GhostChain FindActiveChainHoldingLeaf(
            Dictionary<uint, GhostChain> chains, Recording leaf, double currentUT)
        {
            if (chains == null || chains.Count == 0 || leaf == null || string.IsNullOrEmpty(leaf.RecordingId))
                return null;
            foreach (var kvp in chains)
            {
                GhostChain chain = kvp.Value;
                if (chain == null || chain.IsTerminated || !GhostChainWalker.ShouldGhostChainAtUT(chain, currentUT))
                    continue;
                if (string.Equals(chain.TipRecordingId, leaf.RecordingId, StringComparison.Ordinal))
                    return chain;
            }
            GhostChain link = GhostChainWalker.FindIntermediateLinkChain(chains, leaf);
            if (link != null && !link.IsTerminated && GhostChainWalker.ShouldGhostChainAtUT(link, currentUT))
                return link;
            return null;
        }

        /// <summary>
        /// Finds and recovers any in-scene vessel that was timeline-spawned from a
        /// committed recording of the same vessel as <paramref name="leaf"/>
        /// (<see cref="IsTimelineSpawnOfLeafVessel"/>). Prevents overlap collisions when
        /// a tree commit spawns a vessel on top of an already-spawned timeline vessel.
        /// </summary>
        void RecoverTimelineSpawnedVessel(Recording leaf)
        {
            string vesselName = leaf?.VesselName;
            var committed = RecordingStore.CommittedRecordings;
            int skippedSameNameOtherVessel = 0;
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                if (!ParsekFlight.IsTimelineSpawnOfLeafVessel(rec, leaf))
                {
                    if (IsSameNamedSpawnOfOtherVessel(rec, vesselName))
                        skippedSameNameOtherVessel++;
                    continue;
                }

                // Find the loaded vessel by persistent ID
                Vessel vessel = null;
                for (int v = 0; v < FlightGlobals.Vessels.Count; v++)
                {
                    if (FlightGlobals.Vessels[v].persistentId == rec.SpawnedVesselPersistentId)
                    {
                        vessel = FlightGlobals.Vessels[v];
                        break;
                    }
                }
                if (vessel != null && vessel.loaded)
                {
                    // BUG-H: the loaded vessel matched by craft-baked pid may be a DIFFERENT real
                    // launch that merely reuses the pid. Only recover it when it is genuinely the
                    // same launch this recording spawned/adopted (Guid gate; falls back to pid-only
                    // when a Guid is unknown). A conclusive Guid mismatch is never recovered — it is
                    // an unrelated real vessel. The recording's stale spawn tracking is still reset
                    // below so it can re-spawn its own vessel cleanly.
                    string vGuid = vessel.id != System.Guid.Empty ? vessel.id.ToString("N") : null;
                    if (VesselLaunchIdentity.LiveVesselIsRecordedSpawn(rec, vessel.persistentId, vGuid))
                    {
                        ParsekLog.Info("Flight",
                            $"RecoverTimelineSpawnedVessel: recovering '{vesselName}' pid={rec.SpawnedVesselPersistentId} " +
                            $"guid={vGuid ?? "(none)"} (from recording #{i}) to make room for tree leaf spawn");
                        // Parsek's OWN recovery — suppress the crew events stock fires from
                        // VesselRecovery so the P9a experience handler does not credit career
                        // XP for a recovery the player never performed.
                        using (SuppressionGuard.Crew())
                        {
                            ShipConstruction.RecoverVesselFromFlight(vessel.protoVessel, HighLogic.CurrentGame.flightState, true);
                        }
                    }
                    else
                    {
                        ParsekLog.Info("Flight",
                            $"RecoverTimelineSpawnedVessel: NOT recovering '{vesselName}' pid={vessel.persistentId} " +
                            $"guid={vGuid ?? "(none)"} — different launch than recording #{i} " +
                            $"(recordedGuid={rec.RecordedVesselGuid ?? "(none)"}); leaving the real vessel intact");
                    }
                }

                // Mark recording as no longer having a live vessel
                rec.VesselSpawned = false;
                rec.SpawnedVesselPersistentId = 0;
                TerminalOrbitSpawnSafety.Clear(rec);
            }

            if (skippedSameNameOtherVessel > 0)
                ParsekLog.Info("Flight",
                    $"RecoverTimelineSpawnedVessel: left {skippedSameNameOtherVessel} same-named timeline " +
                    $"spawn(s) of OTHER vessels alone for leaf '{vesselName ?? "(null)"}' " +
                    $"(launch guid {leaf?.RecordedVesselGuid ?? "(none)"} differs; a name is not an identity)");
        }

        /// <summary>
        /// Remove the ghost map vessel for a chain on spawn and transfer nav target
        /// to the newly spawned real vessel if the ghost was the current target.
        /// </summary>
        private void ResolveChainGhostOnSpawn(GhostChain chain, uint spawnedPid)
        {
            bool wasTarget = GhostMapPresence.RemoveGhostVessel(
                chain.OriginalVesselPid, "chain-tip-spawn");
            if (wasTarget)
            {
                Vessel spawned = FlightRecorder.FindVesselByPid(spawnedPid);
                if (spawned != null)
                {
                    using (ParsekNavTargetScope.Begin())
                        FlightGlobals.fetch?.SetVesselTarget(spawned);
                }
            }
        }

        /// <summary>
        /// The stale vessel a chain-tip replacement removed was the navigation target: the
        /// target moves to the tip that replaced it (same pid, new Vessel object).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void RetargetReplacedChainTip(uint spawnedPid)
        {
            Vessel spawned = FlightRecorder.FindVesselByPid(spawnedPid);
            if (spawned == null || FlightGlobals.fetch == null)
                return;
            using (ParsekNavTargetScope.Begin())
                FlightGlobals.fetch.SetVesselTarget(spawned);
            ParsekLog.Info("Flight",
                $"Navigation target moved to replaced chain tip pid={spawnedPid}");
        }

        /// <summary>
        /// A chain whose tip flight ended parked in the KSC exclusion zone (operator
        /// ruling 2026-09-23): the tip is settled with no vessel, so the chain is done.
        /// Drop it from the active set and remove its ghost map vessel, the same cleanup a
        /// tip spawn does minus the target transfer (there is no vessel to target).
        /// </summary>
        private void RetireChainAtKsc(GhostChain chain, Recording rec, int index)
        {
            host.activeGhostChains.Remove(chain.OriginalVesselPid);
            VesselGhoster.ReleaseChainRetiredAtKsc(
                chain, $"flight #{index} \"{rec.VesselName}\"");
        }

        internal void SpawnVesselOrChainTip(Recording rec, int index)
        {
            // Mission Rewatch (design-mission-rewatch.md 6.1): once the rewatched mission ended
            // (Ending) or a leave is under way, no real vessel (and no vessel-name link) is
            // written into the rewound flight the restore is about to put back.
            if (RewatchHooks.CallBlocksRealSpawns())
            {
                ParsekLog.InfoRateLimited(RewatchDecisions.Tag,
                    "rewatch-spawn-refused|" + (rec?.RecordingId ?? "(none)"),
                    $"Spawn refused for #{index} ({rec?.VesselName ?? "(unknown)"}) " +
                    $"rec={rec?.RecordingId ?? "(none)"}: the rewatch is ending, no real vessel in its flight");
                return;
            }

            // The camera is on its way from this ship to the mission's next one (14.1 rule 3): the
            // policy holds the ghost and retries once the hand-over is done.
            if (RewatchHooks.CallHoldsRealSpawnOf(rec?.RecordingId))
            {
                ParsekLog.InfoRateLimited(RewatchDecisions.Tag, "rewatch-spawn-held|" + rec.RecordingId,
                    $"Spawn held for #{index} ({rec.VesselName ?? "(unknown)"}) " +
                    $"rec={rec.RecordingId}: the rewatch is moving the camera to the next ship");
                return;
            }

            // Spawner-side backstop for the chain-tip rule: every flight end-of-recording spawn
            // (completion, warp-deferred flush, held-ghost retry, chain tip) passes here, and a
            // non-tip chain segment's vessel goes on in the chain tip, so its own end spawn would
            // be a duplicate (todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9).
            if (rec != null && !string.IsNullOrEmpty(rec.ChainId)
                && RecordingChainQueries.IsChainMidSegment(rec))
            {
                ParsekLog.InfoRateLimited("Spawner",
                    "mid-chain-spawn-refused|" + (rec.RecordingId ?? "(none)"),
                    $"Spawn refused for #{index} ({rec.VesselName ?? "(unknown)"}) " +
                    $"rec={rec.RecordingId ?? "(none)"} chain={rec.ChainId} idx={rec.ChainIndex}: " +
                    GhostPlaybackLogic.IntermediateChainSegmentSpawnReason);
                return;
            }

            // Spawner-side backstop for ComputePlaybackFlags' live-flown hold: every flight
            // end-of-recording spawn (completion, warp-deferred flush, held-ghost retry, chain
            // tip) passes here, and the recording being flown is the live vessel, so its
            // terminal spawn would be a duplicate (todo REFLY-FORK-SELF-SPAWN-AFTER-QUICKSAVE).
            // Keyed on recording id, not launch guid: a revert re-flies the same launch guid
            // while a committed recording of that launch legitimately spawns (#226).
            string liveFlownReason;
            if (GhostPlaybackLogic.ShouldRefuseLiveFlownSpawn(
                    rec?.RecordingId,
                    SessionSuppressionState.ActiveMarker?.ActiveReFlyRecordingId,
                    host.PlaybackHost.ResolveLiveRecorderRecordingId(),
                    out liveFlownReason))
            {
                ParsekLog.InfoRateLimited("Spawner",
                    "live-flown-spawn-refused|" + (rec?.RecordingId ?? "(none)"),
                    $"Spawn refused for #{index} ({rec?.VesselName ?? "(unknown)"}) " +
                    $"rec={rec?.RecordingId ?? "(none)"}: {liveFlownReason}");
                return;
            }

            // A Ready placement jump armed for this recording places the player's group next
            // frame; the spawn waits for it so its collision check sees the placed group (the
            // policy holds the ghost and retries).
            if (TimeJumpManager.IsSpawnDeferredForPendingPlacement(rec?.RecordingId))
            {
                ParsekLog.InfoRateLimited("Spawner",
                    "placement-pending-spawn|" + rec.RecordingId,
                    $"Spawn deferred for #{index} ({rec.VesselName}) rec={rec.RecordingId}: " +
                    "Ready placement pending (the group is placed first)");
                return;
            }

            // Defense-in-depth: the spawn gate re-hydrates the vessel snapshot
            // from the sidecar, but a deferred (warp-queued) spawn can execute
            // frames later, after an intervening OnSave nulled the in-memory copy
            // again. Re-hydrate here so the snapshot is present at the moment of
            // spawn. No-op when already loaded.
            RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec);

            // Before the chain tip and the stale-vessel replacement below: neither may touch the
            // live world for a ship this install cannot build.
            if (VesselSpawner.TryHoldEndSpawnForMissingParts(rec, index, "FLIGHT"))
                return;

            // Existing source-vessel adoption is enforced by VesselSpawner. The #226
            // replay/revert path remains an explicit duplicate-spawn exception for the
            // scene-entry/current active vessel only.
            bool allowExistingSourceDuplicate =
                VesselSpawner.ShouldAllowExistingSourceDuplicateForCurrentFlight(rec);

            GhostChain chain = ParsekFlight.FindChainTipForRecording(host.activeGhostChains, rec);
            if (chain != null && host.vesselGhoster != null)
            {
                if (chain.SpawnBlocked)
                {
                    // Chain was previously blocked — retry at propagated position
                    double currentUT = Planetarium.GetUniversalTime();
                    uint spawnedPid = host.vesselGhoster.TrySpawnBlockedChain(
                        chain,
                        currentUT,
                        allowExistingSourceDuplicate);
                    if (spawnedPid != 0)
                    {
                        rec.SpawnedVesselPersistentId = spawnedPid;
                        rec.VesselSpawned = true;
                        host.activeGhostChains.Remove(chain.OriginalVesselPid);
                        ResolveChainGhostOnSpawn(chain, spawnedPid);

                        ParsekLog.Info("Flight",
                            $"Blocked chain tip spawn resolved: #{index} \"{rec.VesselName}\" pid={spawnedPid}");
                    }
                    else if (VesselSpawner.IsSettledAsKscRetirement(rec))
                    {
                        RetireChainAtKsc(chain, rec, index);
                    }
                    // If still blocked: chain stays in activeGhostChains, no spawn
                }
                else
                {
                    uint spawnedPid = host.vesselGhoster.SpawnAtChainTip(
                        chain,
                        allowExistingSourceDuplicate);
                    if (spawnedPid != 0)
                    {
                        rec.SpawnedVesselPersistentId = spawnedPid;
                        rec.VesselSpawned = true;
                        host.activeGhostChains.Remove(chain.OriginalVesselPid);
                        ResolveChainGhostOnSpawn(chain, spawnedPid);

                        ParsekLog.Info("Flight",
                            $"Chain tip spawn complete: #{index} \"{rec.VesselName}\" pid={spawnedPid}");
                    }
                    else if (VesselSpawner.IsSettledAsKscRetirement(rec))
                    {
                        RetireChainAtKsc(chain, rec, index);
                    }
                    else if (VesselGhoster.IsChainTipSettledWithoutVessel(rec))
                    {
                        // A deliberate abandon (dead crew, invalid snapshot), not a failure:
                        // the chain stays ghost-only.
                        ParsekLog.Info("Flight",
                            $"Chain tip spawn abandoned: #{index} \"{rec.VesselName}\" - no vessel created, chain stays ghost-only");
                    }
                    else if (chain.SpawnBlocked)
                    {
                        // SpawnAtChainTip detected overlap — chain stays active, not removed
                        ParsekLog.Info("Flight",
                            $"Chain tip spawn blocked by collision: #{index} \"{rec.VesselName}\" — chain stays active");
                    }
                    else if (TerminalOrbitSpawnSafety.HasActiveHold(rec))
                    {
                        ParsekLog.InfoRateLimited("Flight",
                            "chain-tip-orbit-safety|" + (rec.RecordingId ?? "(none)"),
                            $"Chain tip spawn held by terminal orbit safety: #{index} \"{rec.VesselName}\" " +
                            $"cannotSpawnSafely={rec.TerminalSpawnCannotSpawnSafely} " +
                            $"reason={rec.TerminalSpawnSafetyReasonCode ?? "(none)"}");
                    }
                    else
                    {
                        ParsekLog.Warn("Flight",
                            $"Chain tip spawn failed: #{index} \"{rec.VesselName}\"");
                    }
                }
            }
            else
            {
                // No active chain here (the flight loaded past the tip's spawn UT, so
                // FilterAndGhostChains never ghosted the claimed vessel): a live vessel with the
                // chain's claimed pid after a rewind to before the tip is that vessel in its
                // pre-claim form. It is replaced by the tip with its identity preserved, the
                // same end state the chain path reaches, instead of adopted or left beside it.
                StaleVesselReplacement staleReplacement = ChainTipStaleVessel.TryReplaceStaleSourceBeforeSpawn(
                    rec,
                    "FLIGHT",
                    index,
                    allowExistingSourceDuplicate);
                bool replacedStaleVessel = staleReplacement != null;
                // Map icons step 9: the target and map focus on this ghost's map vessel move to
                // the vessel the spawn creates (the ghost is torn down after the spawn).
                GhostMapPresence.TrackingStationSpawnHandoffState handoff =
                    GhostMapPresence.CaptureFlightSpawnHandoffState(index);
                uint spawnedPidBefore = rec.SpawnedVesselPersistentId;
                try
                {
                    if (ParsekFlight.LeafSpawnOverrideForTesting != null)
                        ParsekFlight.LeafSpawnOverrideForTesting(rec, index, replacedStaleVessel, allowExistingSourceDuplicate);
                    else
                        VesselSpawner.SpawnOrRecoverIfTooClose(
                            rec,
                            index,
                            preserveIdentity: replacedStaleVessel,
                            allowExistingSourceDuplicate: allowExistingSourceDuplicate);
                }
                finally
                {
                    // A replacement whose tip spawned no vessel puts the removed vessel back.
                    ChainTipStaleVessel.CompleteReplacement(rec, staleReplacement);
                }
                if (replacedStaleVessel
                    && staleReplacement.Focus.WasNavigationTarget
                    && rec.SpawnedVesselPersistentId != 0)
                    RetargetReplacedChainTip(rec.SpawnedVesselPersistentId);
                if (GhostMapPresence.ShouldRestoreFlightSpawnHandoff(
                        spawnedPidBefore, rec.SpawnedVesselPersistentId, handoff))
                    GhostMapPresence.RestoreFlightSpawnHandoffState(
                        rec.SpawnedVesselPersistentId, handoff, "end-spawn");
            }
        }

        internal static string DetermineRecordingBlockReason()
        {
            if (Time.timeScale < 0.01f)
                return "game paused";
            if (BorrowedFocus.FlownVessel() == null)
                return "no active vessel";
            return "unknown guard in FlightRecorder.StartRecording";
        }

        // ════════════════════════════════════════════════════════════════
        //  Real Spawn Control: proximity check and warp
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Periodic proximity scan: finds nearby ghost craft whose recording ends
        /// in the future and would spawn a real vessel. Runs every 1.5s from Update().
        /// Fires a one-time screen notification when a new candidate enters range.
        /// </summary>
        /// <summary>
        /// Pure: does the proximity scan stand down? While any watch runs (a near watch, a far
        /// watch with its camera drone, and so a rewatch) the active vessel is the camera's,
        /// not the player's: the drone parks on the watched ghost, so its own end spawn read as
        /// "a vessel is close" (owner request 2026-12-01 20:10Z, todo WATCH-PROXIMITY-TOAST).
        /// </summary>
        internal static bool ShouldSkipProximityForWatch(bool watchingGhost, bool cameraDroneExists)
        {
            return watchingGhost || cameraDroneExists;
        }

        /// <summary>The watch stand-down of <see cref="UpdateProximityCheck"/>, logged once per watch and at its end.</summary>
        private bool SkipProximityForWatch()
        {
            bool watching = host.IsWatchingGhost;
            bool drone = CameraDroneIdentity.Exists;
            bool skip = ShouldSkipProximityForWatch(watching, drone);
            if (skip && !proximitySkippedForWatch)
            {
                proximitySkippedForWatch = true;
                host.proximityVelocitySamples.Clear();
                ParsekLog.Info("Flight", string.Format(CultureInfo.InvariantCulture,
                    "Proximity check skipped while a watch runs (watching={0} drone={1}): no proximity notice and no Real Spawn Control candidates until it ends",
                    watching, drone));
            }
            else if (!skip && proximitySkippedForWatch)
            {
                proximitySkippedForWatch = false;
                ParsekLog.Info("Flight", "Proximity check resumed: the watch ended");
            }
            return skip;
        }

        internal void UpdateProximityCheck()
        {
            if (Time.time < nextProximityCheckTime) return;
            nextProximityCheckTime = Time.time + ProximityCheckIntervalSec;

            host.nearbySpawnCandidates.Clear();

            // No proximity scan, notice or Real Spawn Control candidate while a watch runs.
            if (SkipProximityForWatch()) return;

            if (BorrowedFocus.FlownVessel() == null) return;

            Vector3d activePos = BorrowedFocus.FlownVessel().GetWorldPos3D();
            uint activePid = BorrowedFocus.FlownVessel().persistentId;
            if (activePid != lastProximityActiveVesselPid)
            {
                if (lastProximityActiveVesselPid != 0 && host.proximityVelocitySamples.Count > 0)
                    ParsekLog.Verbose("Flight",
                        string.Format(CultureInfo.InvariantCulture,
                            "Proximity check: active vessel changed pid {0} -> {1}, dropped {2} velocity sample(s)",
                            lastProximityActiveVesselPid, activePid, host.proximityVelocitySamples.Count));
                host.proximityVelocitySamples.Clear();
                lastProximityActiveVesselPid = activePid;
            }
            double currentUT = Planetarium.GetUniversalTime();
            var committed = RecordingStore.CommittedRecordings;

            CollectNearbySpawnCandidates(activePos, currentUT, committed);

            // Sort by distance (closest first)
            host.nearbySpawnCandidates.Sort((a, b) => a.distance.CompareTo(b.distance));
            host.proximityCheckGeneration++;

            NotifyNewProximityCandidates(currentUT);
        }

        /// <summary>
        /// Scans active ghosts for spawn-eligible recordings within proximity range.
        /// Populates nearbySpawnCandidates with qualifying entries.
        /// </summary>
        private void CollectNearbySpawnCandidates(Vector3d activePos, double currentUT, IReadOnlyList<Recording> committed)
        {
            int admittedOverSpeed = 0;
            int skippedSeeding = 0;
            int hiddenBeyondRadius = 0;
            int skippedLoopReplay = 0;
            double loopIntervalSeconds = GhostPlaybackLogic.ResolveGlobalAutoLoopIntervalSeconds();
            float now = Time.time;
            // Track which recordings still have an active ghost so we can prune stale samples.
            var seenRecordingIds = new HashSet<string>();

            foreach (var kvp in host.ghostStates)
            {
                int i = kvp.Key;
                GhostPlaybackState state = ResolveSpawnGhost(i, kvp.Value);
                if (state == null || state.ghost == null || !state.ghost.activeSelf)
                    continue;
                if (i < 0 || i >= committed.Count)
                    continue;

                Recording rec = committed[i];
                if (!GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                        rec, currentUT, host.activeGhostChains))
                    continue;
                // A looped mission's, supply route's or looped recording's replay never becomes
                // real, also while the recording's own end is still ahead (a loop trimmed shorter
                // than its flight).
                if (GhostPlaybackLogic.IsLoopReplay(
                        i, committed, host.Lane.cachedLoopUnits, loopIntervalSeconds, currentUT,
                        state.loopCycleIndex))
                {
                    skippedLoopReplay++;
                    continue;
                }

                Vector3d ghostPos = state.ghost.transform.position;
                double dist = Vector3d.Distance(activePos, ghostPos);
                // Speed tracking radius: ghosts beyond it are neither sampled nor listed.
                if (dist > ParsekFlight.NearbySpawnTrackRadius)
                    continue;

                // Frame-agnostic relative-speed sample. We compute d(active_pos - ghost_pos)/dt
                // across consecutive proximity scans rather than subtracting velocity vectors
                // from KSP and ghost playback (those are not in a guaranteed common frame —
                // TrajectoryPoint.velocity is "not guaranteed surface-relative" and orbit-only
                // ghosts never seed lastInterpolatedVelocity at all). Both samples are read
                // from transform.position in the same Update tick, so floating-origin and
                // krakensbane shifts cancel in the per-sample relative vector.
                //
                // Listing (SelectiveSpawnUI.IsListedCandidate): inside NearbySpawnRadius and
                // under MaxListRelativeSpeed. Warp (SpawnControlPresentation): additionally
                // under MaxRelativeSpeed; a slower-gate miss is a greyed "Too fast" row.
                seenRecordingIds.Add(rec.RecordingId);
                bool hasPrev = host.proximityVelocitySamples.TryGetValue(rec.RecordingId, out var prev);
                // Always overwrite the sample so the next scan can compute against this one.
                host.proximityVelocitySamples[rec.RecordingId] = new ParsekFlight.ProximityVelocitySample
                {
                    activePos = activePos,
                    ghostPos = ghostPos,
                    time = now
                };

                if (!hasPrev)
                {
                    // First sighting in range — seed only, defer admission until we have
                    // a second sample to derive a velocity from.
                    skippedSeeding++;
                    continue;
                }

                float dt = now - prev.time;
                double relSpeed = SelectiveSpawnUI.ComputeRelativeSpeed(
                    activePos, ghostPos, prev.activePos, prev.ghostPos, dt,
                    ProximityVelocitySampleMinDt, ProximityVelocitySampleMaxDt);
                if (!SelectiveSpawnUI.IsListedCandidate(
                        dist, relSpeed, ParsekFlight.NearbySpawnRadius, ParsekFlight.MaxListRelativeSpeed))
                {
                    if (dist > ParsekFlight.NearbySpawnRadius)
                        hiddenBeyondRadius++;
                    continue;
                }
                if (relSpeed > ParsekFlight.MaxRelativeSpeed)
                    admittedOverSpeed++;

                var depInfo = SelectiveSpawnUI.ComputeDepartureInfo(rec, currentUT);
                // A Leaves or Ready row's Warp moves an orbital player's group (design 4.3);
                // its gates are evaluated here so the button greys before the click.
                MoveGateVerdict moveGate;
                if (depInfo.willDepart)
                    moveGate = depInfo.departureUT > currentUT
                        ? EvaluateLeavesMoveGateForScan(rec, currentUT, depInfo.departureUT)
                        : MoveGateVerdict.Pass;
                else
                    moveGate = rec.EndUT > currentUT
                        ? EvaluateReadyMoveGateForScan(rec, currentUT)
                        : MoveGateVerdict.Pass;
                host.nearbySpawnCandidates.Add(new NearbySpawnCandidate
                {
                    moveRefusal = moveGate.Refusal,
                    moveRefusalDetail = moveGate.Detail,
                    recordingIndex = i,
                    vesselName = rec.VesselName,
                    endUT = rec.EndUT,
                    distance = dist,
                    relativeSpeed = relSpeed,
                    recordingId = rec.RecordingId,
                    willDepart = depInfo.willDepart,
                    departureUT = depInfo.departureUT,
                    departureKind = depInfo.kind,
                    destination = depInfo.destination
                });
            }

            // Drop samples for recordings that are no longer in-range / ghosted, so the cache
            // doesn't grow unboundedly across a long session.
            PruneStaleProximitySamples(host.proximityVelocitySamples, seenRecordingIds);

            // Printed when the counts change, not every 1.5 s scan: a ghost parked just
            // outside the spawn radius would otherwise repeat the same line all session.
            if ((admittedOverSpeed > 0 || skippedSeeding > 0 || hiddenBeyondRadius > 0 || skippedLoopReplay > 0)
                && ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseOnChange("Flight",
                    "proximity-scan-summary",
                    string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}",
                        admittedOverSpeed, skippedSeeding, hiddenBeyondRadius, skippedLoopReplay),
                    string.Format(CultureInfo.InvariantCulture,
                        "Proximity check: admitted {0} over rel-speed > {1:F1} m/s (FF gated) + {2} seeding first sample + {3} hidden beyond spawn radius {4:F0}m + {5} looped replays not listed",
                        admittedOverSpeed, ParsekFlight.MaxRelativeSpeed, skippedSeeding,
                        hiddenBeyondRadius, ParsekFlight.NearbySpawnRadius, skippedLoopReplay));
        }

        /// <summary>
        /// Drops the velocity samples of recordings the scan no longer saw. Skipped when the
        /// cache holds no more entries than the scan saw.
        /// </summary>
        internal static void PruneStaleProximitySamples(
            Dictionary<string, ParsekFlight.ProximityVelocitySample> samples,
            HashSet<string> seenRecordingIds)
        {
            if (samples.Count > seenRecordingIds.Count)
            {
                var stale = new List<string>();
                foreach (var key in samples.Keys)
                    if (!seenRecordingIds.Contains(key)) stale.Add(key);
                for (int s = 0; s < stale.Count; s++)
                    samples.Remove(stale[s]);
            }
        }

        /// <summary>
        /// A candidate outside either warp gate (the spawn radius, the warp relative speed).
        /// The list keeps such a row greyed; the screen alert waits for both gates.
        /// </summary>
        internal static bool IsOutsideProximityWarpGates(NearbySpawnCandidate cand)
        {
            return cand.distance > ParsekFlight.NearbySpawnRadius || cand.relativeSpeed > ParsekFlight.MaxRelativeSpeed;
        }

        /// <summary>
        /// Fires one-time screen notifications for newly discovered proximity candidates.
        /// </summary>
        private void NotifyNewProximityCandidates(double currentUT)
        {
            for (int c = 0; c < host.nearbySpawnCandidates.Count; c++)
            {
                var cand = host.nearbySpawnCandidates[c];
                // The list keeps too-fast ghosts (greyed rows), but the screen-message alert
                // promises "fast forward and interact", so it fires only once the ghost is
                // inside both warp gates.
                if (IsOutsideProximityWarpGates(cand))
                    continue;
                if (host.notifiedSpawnRecordingIds.Add(cand.recordingId))
                {
                    // The message names the Real Spawn Control window only when that window is
                    // actually reachable - Basic UI mode hides its launcher, and telling the
                    // player to open a window they have no button for is a dead end. The
                    // reachability question is asked of ParsekUI so this path stays mode-blind:
                    // it changes the WORDING, never whether the candidate was detected or what
                    // spawning does.
                    string notifyMsg = SelectiveSpawnUI.FormatProximityNotification(
                        cand, currentUT, ParsekUI.IsSpawnControlReachable);
                    ParsekLog.ScreenMessage(notifyMsg, 10f);
                    ParsekLog.Info("Flight",
                        string.Format(CultureInfo.InvariantCulture,
                            "Proximity notification: '{0}' recording #{1} distance={2:F0}m endUT={3:F1}",
                            cand.vesselName, cand.recordingIndex, cand.distance, cand.endUT));
                }
            }

            if (ParsekLog.IsVerboseEnabled && host.nearbySpawnCandidates.Count > 0)
                ParsekLog.Verbose("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "Proximity check: {0} candidate(s) within list bounds {1:F0}m / {2:F1} m/s (FF gated by {3:F1} m/s; speed tracked to {4:F0}m)",
                        host.nearbySpawnCandidates.Count,
                        ParsekFlight.NearbySpawnRadius, ParsekFlight.MaxListRelativeSpeed,
                        ParsekFlight.MaxRelativeSpeed, ParsekFlight.NearbySpawnTrackRadius));
        }

        /// <summary>
        /// Executes a time jump to a recording's EndUT so it becomes a real craft.
        /// Called from ParsekUI when the player clicks a "Warp" button. An orbital player
        /// vessel moves with its group beside the ghost's recorded end state (design
        /// docs/dev/design-realspawn-time-jump-move.md 4.1); a landed, splashed or prelaunch
        /// one keeps the epoch-shift jump, which passes null chains to ExecuteJump. Either way
        /// the engine playback loop spawns the vessel on its recorded end.
        /// </summary>
        /// <summary>
        /// The hard refusal behind the greyed Warp to / Fast-forward controls while the camera
        /// drone exists (design-far-watch.md 12.2): the same predicate the controls read.
        /// </summary>
        internal static bool RefuseWhileFarWatch(string entry)
        {
            if (!CameraDroneIdentity.Exists)
                return false;
            ParsekLog.Info("Flight", entry + ": refused while a far watch runs ("
                + CameraDroneIdentity.NotWhileWatchingFarText + ")");
            return true;
        }

        internal void WarpToRecordingEnd(int recordingIndex)
        {
            if (RefuseWhileFarWatch("WarpToRecordingEnd"))
                return;
            var committed = RecordingStore.CommittedRecordings;
            if (recordingIndex < 0 || recordingIndex >= committed.Count)
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "WarpToRecordingEnd: invalid index {0} — aborted", recordingIndex));
                return;
            }

            Recording rec = committed[recordingIndex];
            double targetUT = rec.EndUT;
            double currentUT = Planetarium.GetUniversalTime();

            if (!TimeJumpManager.IsValidJump(currentUT, targetUT))
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "WarpToRecordingEnd: invalid jump current={0:F1} target={1:F1} — aborted",
                        currentUT, targetUT));
                return;
            }

            JumpEnd end = JumpAlarmStop.ForJump("WarpToRecordingEnd", currentUT, targetUT);
            if (end.AlarmDueNow)
                return;
            Vessel active = BorrowedFocus.FlownVessel();
            bool moveGroup = active != null && TimeJumpPlacement.IsOrbitalPlayerVessel(active.situation);
            if (end.StopsAtAlarm)
            {
                WarpToAlarmStop("WarpToRecordingEnd", rec, currentUT, end, active, moveGroup);
                return;
            }
            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "WarpToRecordingEnd: jumping to UT={0:F1} for '{1}' (delta={2:F1}s, mode={3})",
                    targetUT, rec.VesselName, targetUT - currentUT,
                    moveGroup ? "placement" : "epoch-shift"));

            if (moveGroup)
            {
                // Orbital player vessel: the group is placed beside the ghost's recorded end
                // at the new clock, and the ghost spawns on its record (design 4.1, rule 4).
                // A refusal leaves everything as it was.
                if (!TryWarpToRecordingEndWithPlacement(rec, active))
                    return;
                host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();
                ArmSpawnWarpWatch(rec, targetUT);
                return;
            }

            TimeJumpManager.NotifyRecorder(host.recorder, currentUT, targetUT);
            // The engine playback loop handles the end spawn after the jump
            TimeJumpManager.ExecuteJump(targetUT, host.recorder, host.backgroundRecorder);
            host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();
            ArmSpawnWarpWatch(rec, targetUT);
        }

        /// <summary>
        /// A Real Spawn Control Warp that an alarm ends early (flight recorder design 14.6.1).
        /// In orbit the group is placed beside the ghost at that moment, on the ground nothing
        /// moves; the ghost stays a ghost, so no spawn is watched for. The player's next Warp
        /// does the rest.
        /// </summary>
        private void WarpToAlarmStop(
            string entry, Recording rec, double currentUT, JumpEnd end, Vessel active, bool moveGroup)
        {
            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "{0}: jumping to UT={1:F1} for '{2}' (delta={3:F1}s, mode={4}), stopped at an alarm before UT={5:F1}",
                    entry, end.UT, rec.VesselName, end.UT - currentUT,
                    moveGroup ? "placement" : "epoch-shift", end.RequestedUT));
            if (moveGroup)
            {
                string recId = rec.RecordingId;
                if (!TimeJumpManager.TryStartAlarmStopPlacementJump(
                        rec, end.UT, active, host.recorder,
                        () => TryGetDrawnGhostWorldPosition(recId), out _))
                    return;
            }
            else
            {
                TimeJumpManager.NotifyRecorder(host.recorder, currentUT, end.UT);
                TimeJumpManager.ExecuteJump(end.UT, host.recorder, host.backgroundRecorder);
            }
            host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();
            JumpAlarmStop.AnnounceStop(end, currentUT);
        }

        /// <summary>
        /// Starts watching the spawn a Warp just jumped to, so a vessel that does not
        /// appear gets one message naming why (<see cref="SpawnWarpOutcomeWatch"/>). A newer
        /// Warp replaces an unresolved older one.
        /// </summary>
        private void ArmSpawnWarpWatch(Recording rec, double targetUT)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return;
            if (spawnWarpWatchRecordingId != null)
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "Warp spawn watch replaced: rec={0} by rec={1}",
                        spawnWarpWatchRecordingId, rec.RecordingId));
            SpawnWarpOutcomeWatch.ClearAbandonNote(rec.RecordingId);
            spawnWarpWatchRecordingId = rec.RecordingId;
            spawnWarpWatchVesselName = rec.VesselName;
            spawnWarpWatchTargetUT = targetUT;
            spawnWarpWatchArmedRealtime = Time.realtimeSinceStartup;
            spawnWarpWatchWalkbackAtArm = rec.WalkbackExhausted;
            spawnWarpWatchCollisionCountAtArm = rec.CollisionBlockCount;
            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "Warp spawn watch armed: rec={0} vessel=\"{1}\" targetUT={2:F1}",
                    rec.RecordingId, rec.VesselName, targetUT));
        }

        /// <summary>
        /// Reads the watched recording's spawn state once per frame until it resolves, then
        /// logs the outcome and, for a refused or held spawn, posts its one message.
        /// </summary>
        internal void TickSpawnWarpWatch()
        {
            if (spawnWarpWatchRecordingId == null)
                return;

            Recording rec = FindCommittedRecordingById(
                RecordingStore.CommittedRecordings, spawnWarpWatchRecordingId);

            double elapsed = Time.realtimeSinceStartup - spawnWarpWatchArmedRealtime;
            GhostChain chain = rec != null ? ParsekFlight.FindChainTipForRecording(host.activeGhostChains, rec) : null;
            SpawnWarpOutcomeInput input = ParsekFlight.BuildSpawnWarpOutcomeInput(
                rec, spawnWarpWatchTargetUT, elapsed, chain != null && chain.SpawnBlocked,
                spawnWarpWatchWalkbackAtArm, spawnWarpWatchCollisionCountAtArm);
            SpawnWarpOutcome outcome = SpawnWarpOutcomeWatch.Evaluate(
                input, SpawnControlUI.FormatRowDate);
            if (!SpawnWarpOutcomeWatch.IsResolved(outcome.Kind))
                return;

            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "Warp spawn outcome: rec={0} vessel=\"{1}\" outcome={2} cause={3} elapsed={4:F1}s",
                    spawnWarpWatchRecordingId, spawnWarpWatchVesselName, outcome.Kind,
                    outcome.Cause, elapsed));
            string message = SpawnWarpOutcomeWatch.FormatMessage(
                outcome.Kind, spawnWarpWatchVesselName, outcome.Reason);
            if (!string.IsNullOrEmpty(message))
                ParsekLog.ScreenMessage(message, SpawnWarpOutcomeWatch.MessageSeconds);
            SpawnWarpOutcomeWatch.ClearAbandonNote(spawnWarpWatchRecordingId);
            spawnWarpWatchRecordingId = null;
            spawnWarpWatchVesselName = null;
        }

        /// <summary>
        /// The first non-null recording in <paramref name="committed"/> whose id is
        /// <paramref name="recordingId"/> (ordinal), or null.
        /// </summary>
        internal static Recording FindCommittedRecordingById(
            IReadOnlyList<Recording> committed, string recordingId)
        {
            Recording rec = null;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] != null
                    && string.Equals(committed[i].RecordingId, recordingId,
                        StringComparison.Ordinal))
                {
                    rec = committed[i];
                    break;
                }
            }
            return rec;
        }

        /// <summary>
        /// Epoch-shifted warp to a ghost's departure UT (when it leaves its current orbit).
        /// Used by Real Spawn Control when a ghost will depart before its EndUT.
        /// Preserves rendezvous geometry — both player and ghost stay at current positions.
        /// </summary>
        internal void WarpToDeparture(int recordingIndex, double departureUT)
        {
            if (RefuseWhileFarWatch("WarpToDeparture"))
                return;
            var committed = RecordingStore.CommittedRecordings;
            if (recordingIndex < 0 || recordingIndex >= committed.Count)
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "WarpToDeparture: invalid index {0} — aborted", recordingIndex));
                return;
            }

            Recording rec = committed[recordingIndex];
            double currentUT = Planetarium.GetUniversalTime();
            // Land RewindToLaunchLeadTimeSeconds before departure, matching Rewind's pre-launch lead.
            double targetUT = TimeJumpManager.ApplyJumpLead(departureUT, currentUT);

            if (!TimeJumpManager.IsValidJump(currentUT, targetUT))
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "WarpToDeparture: invalid jump current={0:F1} target={1:F1} — aborted",
                        currentUT, targetUT));
                return;
            }

            JumpEnd end = JumpAlarmStop.ForJump("WarpToDeparture", currentUT, targetUT);
            if (end.AlarmDueNow)
                return;
            Vessel active = BorrowedFocus.FlownVessel();
            bool moveGroup = active != null && TimeJumpPlacement.IsOrbitalPlayerVessel(active.situation);
            if (end.StopsAtAlarm)
            {
                WarpToAlarmStop("WarpToDeparture", rec, currentUT, end, active, moveGroup);
                return;
            }
            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "WarpToDeparture: jumping to UT={0:F1} for '{1}' (delta={2:F1}s, departUT={3:F1}, endUT={4:F1}, mode={5})",
                    targetUT, rec.VesselName, targetUT - currentUT, departureUT, rec.EndUT,
                    moveGroup ? "placement" : "epoch-shift"));

            if (moveGroup)
            {
                // Orbital player vessel: the group is placed beside the ghost at the new clock
                // (design 4.1). A refusal leaves everything as it was.
                TryWarpToDepartureWithPlacement(rec, currentUT, targetUT, departureUT, active);
                return;
            }

            TimeJumpManager.NotifyRecorder(host.recorder, currentUT, targetUT);
            // Epoch-shifted jump: preserves rendezvous geometry
            TimeJumpManager.ExecuteJump(targetUT, host.recorder, host.backgroundRecorder);
            host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();

            ParsekLog.ScreenMessage(
                string.Format(CultureInfo.InvariantCulture,
                    "Warped to departure of \"{0}\" ({1})",
                    rec.VesselName, ParsekTimeFormat.FormatSpanShort(targetUT - currentUT)), 5f);
        }

        /// <summary>
        /// Fast-forwards to a recording's StartUT by advancing UT without epoch-shifting.
        /// Unlike WarpToRecordingEnd (which epoch-shifts for Real Spawn Control),
        /// this lets orbits propagate naturally — a regular instant time warp.
        /// Keeps the current view (KSC stays KSC, flight stays on current vessel).
        /// </summary>
        internal void FastForwardToRecording(Recording rec)
        {
            if (RefuseWhileFarWatch("FastForwardToRecording"))
                return;
            if (rec == null)
            {
                ParsekLog.Warn("Flight", "FastForwardToRecording: null recording — aborted");
                return;
            }

            double currentUT = Planetarium.GetUniversalTime();
            // Land RewindToLaunchLeadTimeSeconds before launch, matching Rewind's pre-launch lead.
            double targetUT = TimeJumpManager.ApplyJumpLead(rec.StartUT, currentUT);

            if (!RewindLauncher.CanFastForwardAtUT(rec, currentUT, out string ffReason, host.IsRecording))
            {
                ParsekLog.Warn("Flight",
                    $"FastForwardToRecording: '{rec.VesselName}' id={rec.RecordingId ?? "<none>"} blocked: {ffReason}");
                return;
            }

            if (!TimeJumpManager.IsValidJump(currentUT, targetUT))
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "FastForwardToRecording: invalid jump current={0:F1} target={1:F1} — aborted",
                        currentUT, targetUT));
                return;
            }

            JumpEnd end = JumpAlarmStop.ForJump("FastForwardToRecording", currentUT, targetUT);
            if (end.AlarmDueNow)
                return;

            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "FastForwardToRecording: jumping to UT={0:F1} for '{1}' (delta={2:F1}s)",
                    end.UT, rec.VesselName, end.UT - currentUT));

            // If watching, transfer watch to the FF target recording.
            // The current watched ghost may be far away after the time jump.
            // A jump that stops at an alarm has not reached the target: the watch stays as it is.
            if (end.Arrives && host.watchMode.IsWatchingGhost)
            {
                int ffTargetIdx = IndexOfCommittedRecordingId(
                    RecordingStore.CommittedRecordings, rec.RecordingId);
                if (ffTargetIdx >= 0 && ffTargetIdx != host.watchMode.WatchedRecordingIndex)
                {
                    ParsekLog.Info("CameraFollow",
                        $"FF transfer: watch #{host.watchMode.WatchedRecordingIndex} \u2192 #{ffTargetIdx} \"{rec.VesselName}\"");
                    // Exit current watch, ghost will be positioned by engine after time jump
                    host.ExitWatchMode(endReason: WatchEndWarp.KeepFastForwardTransfer);
                    // Defer entering watch on the target — the ghost needs to be positioned
                    // after the time jump. Store the target for post-jump pickup.
                    host.pendingWatchAfterFFId = rec.RecordingId;
                }
            }

            TimeJumpManager.NotifyRecorder(host.recorder, currentUT, end.UT);
            TimeJumpManager.ExecuteForwardJump(end.UT);

            if (end.StopsAtAlarm)
            {
                JumpAlarmStop.AnnounceStop(end, currentUT);
                return;
            }
            ParsekLog.ScreenMessage(
                string.Format(CultureInfo.InvariantCulture,
                    "Fast-forwarded to \"{0}\" ({1})",
                    rec.VesselName, ParsekTimeFormat.FormatSpanShort(targetUT - currentUT)), 3f);
        }

        /// <summary>
        /// The index of the first recording in <paramref name="committed"/> whose id equals
        /// <paramref name="recordingId"/>, or -1. Every entry is read, so a null entry throws.
        /// </summary>
        internal static int IndexOfCommittedRecordingId(
            IReadOnlyList<Recording> committed, string recordingId)
        {
            int ffTargetIdx = -1;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i].RecordingId == recordingId)
                {
                    ffTargetIdx = i;
                    break;
                }
            }
            return ffTargetIdx;
        }

        /// <summary>
        /// In-place fast-forward (NO scene change) to <see cref="RecordingStore.RewindToLaunchLeadTimeSeconds"/>
        /// before an arbitrary FUTURE event UT - the same mechanism as <see cref="FastForwardToRecording"/>
        /// but for a target that is not a recording (e.g. a looped Mission's next faithful relaunch
        /// window). Applies the launch lead, notifies the recorder of the jump, then advances the clock
        /// via <see cref="TimeJumpManager.ExecuteForwardJump"/>. No-op on an invalid (past / degenerate)
        /// jump. <paramref name="label"/> is used only for the log + screen message.
        /// </summary>
        internal void FastForwardToEventUT(double eventUT, string label)
        {
            if (RefuseWhileFarWatch("FastForwardToEventUT"))
                return;
            // The click-block of the greyed Warp to button (the kerbal can grab the ladder
            // while its confirm dialog stands).
            if (ForwardJumpLadderGate.KerbalOnLadderNow())
            {
                ParsekLog.Info("Flight", "FastForwardToEventUT: refused while a kerbal is on a ladder ("
                    + (label ?? "") + ")");
                return;
            }
            double currentUT = Planetarium.GetUniversalTime();
            // Land RewindToLaunchLeadTimeSeconds before the event, matching the Forward button's lead.
            double targetUT = TimeJumpManager.ApplyJumpLead(eventUT, currentUT);

            if (!TimeJumpManager.IsValidJump(currentUT, targetUT))
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "FastForwardToEventUT: invalid jump current={0:F1} target={1:F1} ({2}) - aborted",
                        currentUT, targetUT, label));
                return;
            }

            JumpEnd end = JumpAlarmStop.ForJump("FastForwardToEventUT", currentUT, targetUT);
            if (end.AlarmDueNow)
                return;

            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "FastForwardToEventUT: jumping to UT={0:F1} for {1} (delta={2:F1}s, eventUT={3:F1})",
                    end.UT, label, end.UT - currentUT, eventUT));

            TimeJumpManager.NotifyRecorder(host.recorder, currentUT, end.UT);
            TimeJumpManager.ExecuteForwardJump(end.UT);

            if (end.StopsAtAlarm)
            {
                JumpAlarmStop.AnnounceStop(end, currentUT);
                return;
            }
            ParsekLog.ScreenMessage(
                string.Format(CultureInfo.InvariantCulture,
                    "Fast-forwarded to {0} ({1})", label,
                    ParsekTimeFormat.FormatSpanShort(targetUT - currentUT)), 3f);
        }

        /// <summary>
        /// Warps to the earliest nearby spawn candidate.
        /// If the candidate will depart, warps to departure UT instead of EndUT.
        /// </summary>
        internal void WarpToNextCraftSpawn()
        {
            if (RefuseWhileFarWatch("WarpToNextCraftSpawn"))
                return;
            double currentUT = Planetarium.GetUniversalTime();
            var next = SelectiveSpawnUI.FindNextSpawnCandidate(host.nearbySpawnCandidates, currentUT, ParsekFlight.NearbySpawnRadius, ParsekFlight.MaxRelativeSpeed);
            if (next == null)
            {
                ParsekLog.Verbose("Flight", "WarpToNextCraftSpawn: no nearby candidates");
                return;
            }
            if (next.Value.willDepart)
                WarpToDeparture(next.Value.recordingIndex, next.Value.departureUT);
            else
                WarpToRecordingEnd(next.Value.recordingIndex);
        }

        /// <summary>
        /// Where the clock really ends when a candidate's Warp is pressed now: its spawn or just
        /// before its departure (<see cref="WarpToRecordingEnd"/>, <see cref="WarpToDeparture"/>),
        /// or the alarm on the way.
        /// </summary>
        internal static double SpawnWarpEndUT(NearbySpawnCandidate cand, double currentUT)
        {
            double targetUT = cand.willDepart
                ? TimeJumpManager.ResolveJumpLeadTarget(cand.departureUT, currentUT)
                : cand.endUT;
            return JumpAlarmStop.Preview(currentUT, targetUT).UT;
        }

        /// <summary>
        /// Called while the pointer is on a live Warp button of Real Spawn Control, which asks no
        /// question: the ships its jump would lose, for the button's hover.
        /// </summary>
        internal static void ReadSpawnWarpLosses(JumpLossHover hover, NearbySpawnCandidate cand, double currentUT)
            => hover.Read(cand.recordingId, SpawnWarpEndUT(cand, currentUT),
                Time.realtimeSinceStartup, TimeJumpManager.LossHoverBeforeJump);

        /// <summary>
        /// The ghost Real Spawn Control reads for a recording: its first run while that is out
        /// (<see cref="GhostPlaybackLogic.ResolveFirstRunGhost"/>), else the drawn one.
        /// </summary>
        private GhostPlaybackState ResolveSpawnGhost(int index, GhostPlaybackState primary)
        {
            List<GhostPlaybackState> copies = null;
            host.engine?.overlapGhosts.TryGetValue(index, out copies);
            return GhostPlaybackLogic.ResolveFirstRunGhost(primary, copies);
        }

        /// <summary>
        /// World position of the drawn ghost of <paramref name="recordingId"/> this frame
        /// (its transform), or null when no active ghost draws it. The same read the
        /// proximity scan measures distance with.
        /// </summary>
        internal Vector3d? TryGetDrawnGhostWorldPosition(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId) || host.engine == null)
                return null;
            var committed = RecordingStore.CommittedRecordings;
            foreach (var kvp in host.ghostStates)
            {
                int i = kvp.Key;
                GhostPlaybackState state = ResolveSpawnGhost(i, kvp.Value);
                if (state == null || state.ghost == null || !state.ghost.activeSelf)
                    continue;
                if (i < 0 || i >= committed.Count || committed[i] == null)
                    continue;
                if (committed[i].RecordingId == recordingId)
                    return state.ghost.transform.position;
            }
            return null;
        }

        /// <summary>
        /// The Leaves Warp for an orbital player vessel (plan 1.3): the group is moved to the
        /// same spot beside the ghost at the new clock. Returns false when the move was
        /// refused (logged; the scan normally greys the button first) - the jump does not
        /// happen. A refusal is the button's race backstop, so no screen message.
        /// </summary>
        private bool TryWarpToDepartureWithPlacement(
            Recording rec, double currentUT, double targetUT, double departureUT, Vessel active)
        {
            string recId = rec.RecordingId;
            bool started = TimeJumpManager.TryStartLeavesPlacementJump(
                rec, targetUT, departureUT, active, host.recorder,
                () => TryGetDrawnGhostWorldPosition(recId), out _);
            if (!started)
                return false;
            host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();
            ParsekLog.ScreenMessage(
                string.Format(CultureInfo.InvariantCulture,
                    "Warped to departure of \"{0}\" ({1})",
                    rec.VesselName, ParsekTimeFormat.FormatSpanShort(targetUT - currentUT)), 5f);
            return true;
        }

        /// <summary>
        /// The Ready Warp for an orbital player vessel (plan Step 2 item 3): the clock jumps to
        /// the recording's end and the group is placed beside the ghost's recorded end state,
        /// where the ghost then spawns. Returns false when the move was refused (logged; the
        /// scan normally greys the button first) - the jump does not happen.
        /// </summary>
        private bool TryWarpToRecordingEndWithPlacement(Recording rec, Vessel active)
        {
            string recId = rec.RecordingId;
            return TimeJumpManager.TryStartReadyPlacementJump(
                rec, active, host.recorder, () => TryGetDrawnGhostWorldPosition(recId), out _);
        }

        /// <summary>
        /// Scan side of the move gates (plan 1.4): the refusal for a Leaves row, logged only
        /// when it changes for that recording.
        /// </summary>
        private MoveGateVerdict EvaluateLeavesMoveGateForScan(
            Recording rec, double currentUT, double departureUT)
        {
            return LogMoveGateOnChange(rec, TimeJumpManager.EvaluateLeavesMoveGate(
                rec, currentUT, departureUT, BorrowedFocus.FlownVessel()));
        }

        /// <summary>
        /// Scan side of the Ready move gates (plan Step 2 item 3), logged only when the
        /// refusal changes for that recording.
        /// </summary>
        private MoveGateVerdict EvaluateReadyMoveGateForScan(Recording rec, double currentUT)
        {
            return LogMoveGateOnChange(rec, TimeJumpManager.EvaluateReadyMoveGate(
                rec, currentUT, BorrowedFocus.FlownVessel()));
        }

        internal static MoveGateVerdict LogMoveGateOnChange(Recording rec, MoveGateVerdict verdict)
        {
            if (ParsekLog.IsVerboseEnabled)
            {
                string recId = rec.RecordingId ?? "(null)";
                ParsekLog.VerboseOnChange("Flight",
                    "move-gate|" + recId,
                    verdict.Refusal.ToString(),
                    () => "Move gate: ref=" + recId
                        + " refusal=" + verdict.Refusal
                        + (string.IsNullOrEmpty(verdict.Detail) ? string.Empty : " detail=" + verdict.Detail));
            }
            return verdict;
        }

        /// <summary>
        /// Thin flight-scene wrapper for the M-C1 <c>TimeJump</c> seam verb: an
        /// epoch-shift jump to an ARBITRARY forward target UT. Mirrors
        /// <see cref="WarpToRecordingEnd"/> (validate <see cref="TimeJumpManager.IsValidJump"/>,
        /// notify the recorder, then <see cref="TimeJumpManager.ExecuteJump"/> with null
        /// chains so the engine playback loop drains the spawn queue), but takes the target
        /// directly instead of a recording's EndUT. ExecuteJump stops warp and epoch-shifts
        /// instantly (frozen relative positions, SMA/ecc/inc unchanged, MNA-at-epoch shifted
        /// by the delta, earlier chain tips auto-spawned) and recalcs the ledger at the
        /// post-jump UT. Returns true when the jump was initiated (a valid forward jump),
        /// false on a rejected non-forward jump (the seam maps that to a REJECTED refusal).
        /// </summary>
        internal bool TimeJumpTo(double targetUT)
        {
            double currentUT = Planetarium.GetUniversalTime();

            if (!TimeJumpManager.IsValidJump(currentUT, targetUT))
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "TimeJumpTo: invalid (non-forward) jump current={0:F1} target={1:F1} - aborted",
                        currentUT, targetUT));
                return false;
            }

            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "TimeJumpTo: epoch-shift jump to UT={0:F1} (delta={1:F1}s)",
                    targetUT, targetUT - currentUT));

            TimeJumpManager.NotifyRecorder(host.recorder, currentUT, targetUT);
            // The engine playback loop handles the end spawns, as WarpToRecordingEnd does.
            TimeJumpManager.ExecuteJump(targetUT, host.recorder, host.backgroundRecorder);
            host.PlaybackHost.RefreshBlockedChainTipGhostOrbitsAfterJump();
            return true;
        }
    }
}
