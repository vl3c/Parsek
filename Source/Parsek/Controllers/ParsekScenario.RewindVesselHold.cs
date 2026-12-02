using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// Installs the vessel holds the loaded node carries when the policy cell says the save
        /// owns them (a cold load), clears them on a plain rewind and a Discard Re-fly (each then
        /// computes its own) and on a Re-Fly start, and keeps memory's on every other in-session load, except
        /// the rescue pickup holds, which follow the loaded node there too
        /// (<see cref="RewindVesselHold.MergeRescueHoldsFromSave"/>). See
        /// <see cref="LoadReconcilePolicy"/>, <see cref="LoadStateCategory.RewindVesselHolds"/>.
        /// </summary>
        private static void LoadRewindVesselHolds(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.RewindVesselHolds);
            switch (decision.Action)
            {
                case LoadReconcileAction.Save:
                    RewindVesselHold.Replace(RewindVesselHold.LoadFrom(node), "load " + earlyLoadKind);
                    return;
                case LoadReconcileAction.Clear:
                {
                    // A rescue pickup hold survives the clear: the landed world may lack the
                    // pod because an earlier rewind held it, so the recompute after this
                    // (plain rewind, Discard Re-fly) or the Re-Fly start (which recomputes
                    // nothing here) would lose it for good. A plain rewind filters by its
                    // rewind UT in ApplyRewindVesselHolds; the other two by the landed clock.
                    double landingUT = ResolveRescueCarryLandingUT(
                        earlyLoadKind, KerbalsModule.ReadLoadedSaveUT());
                    int rescueInMemory = CountRescueHolds(RewindVesselHold.Holds);
                    List<ProtoVessel> landedVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
                    List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(
                        RewindVesselHold.Holds, RewindVesselHold.LoadFrom(node), landingUT,
                        landedVessels != null ? CollectSurvivingVesselIdentities(landedVessels) : null);
                    if (carried.Count > 0)
                        RewindVesselHold.Replace(carried, "load " + earlyLoadKind + " rescue-holds-carried");
                    else
                        RewindVesselHold.Clear("load " + earlyLoadKind);
                    if (rescueInMemory > 0 || carried.Count > 0)
                        ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                            "Load ({0}): rewind vessel holds cleared; rescue pickup holds carried={1} " +
                            "(memory={2}, owed after landingUT={3})",
                            earlyLoadKind, carried.Count, rescueInMemory,
                            double.IsNaN(landingUT) ? "(rewind UT)" : landingUT.ToString("F1", CultureInfo.InvariantCulture)));
                    return;
                }
                default:
                    // A rescue pickup hold follows the loaded save even here (its release is
                    // in place, so only the save knows whether the pod is still owed).
                    List<RewindVesselHold.Hold> kept = RewindVesselHold.MergeRescueHoldsFromSave(
                        RewindVesselHold.Holds, RewindVesselHold.LoadFrom(node));
                    int rescueBefore = CountRescueHolds(RewindVesselHold.Holds);
                    int rescueAfter = CountRescueHolds(kept);
                    if (rescueBefore != 0 || rescueAfter != 0)
                        RewindVesselHold.Replace(kept, "load " + earlyLoadKind + " rescue-holds-from-save");
                    ParsekLog.Verbose(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Load ({0}): rewind vessel holds kept from memory ({1}): holds={2} " +
                        "rescueHoldsFromMemory={3} rescueHoldsFromSave={4}",
                        earlyLoadKind, decision.Action, RewindVesselHold.Holds.Count, rescueBefore, rescueAfter));
                    return;
            }
        }

        /// <summary>
        /// Pure: the clock a carried rescue pickup hold must still be ahead of at a clearing
        /// load: the landed save's for a Re-Fly start and a Discard Re-fly; none (NaN) for a
        /// plain rewind, whose <see cref="ApplyRewindVesselHolds"/> filters by its rewind UT.
        /// </summary>
        internal static double ResolveRescueCarryLandingUT(EarlyLoadKind kind, double loadedSaveUT)
        {
            return kind == EarlyLoadKind.PlainRewind ? double.NaN : loadedSaveUT;
        }

        private static int CountRescueHolds(IReadOnlyList<RewindVesselHold.Hold> holds)
        {
            int n = 0;
            if (holds != null)
                for (int i = 0; i < holds.Count; i++)
                    if (RewindVesselHold.IsRescueHold(holds[i])) n++;
            return n;
        }

        /// <summary>
        /// Rewind design 10.13: the plain rewind holds back every vessel of its world that the
        /// committed future uses after <paramref name="rewindUT"/> (<see cref="RewindVesselHold"/>).
        /// Runs in <c>HandleRewindOnLoad</c> after the future-vessel strips and before the spawn
        /// reconcile and the orphaned-crew rescue, so the held vessels leave flightState before
        /// any scene loads them and their crew go Available with the stripped vessels' crew.
        /// Logs one line per held vessel and one summary. The Discard Re-fly load runs the same
        /// pass over the rewind point's world (<see cref="ApplyDiscardReFlyVesselHolds"/>);
        /// <paramref name="source"/> names the caller in the logs. Returns how many were held.
        /// </summary>
        private int ApplyRewindVesselHolds(double rewindUT, string source = RewindHoldSourcePlainRewind)
        {
            var flightState = HighLogic.CurrentGame?.flightState;
            if (flightState == null || flightState.protoVessels == null)
            {
                RewindVesselHold.Replace(null, source + "-no-flightstate");
                return 0;
            }
            List<ProtoVessel> protoVessels = flightState.protoVessels;
            // The rescue pickup holds the load carried over (LoadRewindVesselHolds): kept
            // beside what this pass finds when the landed world lacks their pod.
            List<RewindVesselHold.Hold> carriedRescueHolds =
                new List<RewindVesselHold.Hold>(RewindVesselHold.Holds);
            var survivors = CollectSurvivingVesselIdentities(protoVessels);
            var guidByPid = new Dictionary<uint, string>();
            for (int i = 0; i < survivors.Count; i++)
            {
                if (survivors[i].pid != 0u && !guidByPid.ContainsKey(survivors[i].pid))
                    guidByPid[survivors[i].pid] = survivors[i].guid;
            }
            Func<uint, string> guidOf = pid =>
            {
                string g;
                return guidByPid.TryGetValue(pid, out g) ? g : null;
            };

            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            Dictionary<uint, GhostChain> chains = trees != null && trees.Count > 0
                ? GhostChainWalker.ComputeAllGhostChains(trees, rewindUT)
                : null;
            // A hold is only as good as the replay that ends it: a recording the rewind will not
            // play (historical, RewindSpawnScope.WillReplayAfterRewind - the strip and spawn gates'
            // own predicate) would neither ghost nor spawn the vessel back, so its use holds
            // nothing and the vessel stays live as before.
            Func<string, bool> recordingReplays = id =>
                RewindSpawnScope.WillReplayAfterRewind(FindEffectiveRecordingById(id), rewindUT);
            int chainsNotReplayed;
            List<ReFlyHoldEntry> chainEntries = RewindVesselHold.CollectChainHolds(
                chains, rewindUT, guidOf, recordingReplays, out chainsNotReplayed);

            var supersededClaimants = GhostChainWalker.BuildSupersededClaimantMap(RecordingSupersedes);
            int claimsSkipped;
            List<ReFlyInvokeHold.ChangeClaim> changeClaims = ReFlyInvokeHold.CollectChangeClaims(
                trees, rewindUT,
                id => supersededClaimants.ContainsKey(id) || !recordingReplays(id),
                out claimsSkipped);
            int spaceObjectClaims = ReFlyInvokeHold.AdoptSpaceObjectClaimLaunches(
                changeClaims, CollectSpaceObjectGuids(protoVessels));
            // A committed rescue takes its kerbal out of the vessel he was stranded in: that
            // vessel is held until the pickup and released empty after it (RewindVesselHold.ReleaseDueRescuePods).
            var els = EffectiveState.ComputeELS();
            int rescueRowsSkipped;
            List<ReFlyInvokeHold.ChangeClaim> rescueClaims = CollectRescueClaimsForWorld(
                ReadVesselCrews(protoVessels), els, rewindUT,
                id => !supersededClaimants.ContainsKey(id) && recordingReplays(id),
                out rescueRowsSkipped);
            changeClaims.AddRange(rescueClaims);
            int matchedWithoutFuture;
            int fliesNotReplayed;
            List<ReFlyHoldEntry> futureEntries = ReFlyInvokeHold.Classify(
                survivors, null, EffectiveState.ComputeERS(), els,
                changeClaims, rewindUT, rec => RewindSpawnScope.WillReplayAfterRewind(rec, rewindUT),
                out matchedWithoutFuture, out fliesNotReplayed);

            List<ReFlyHoldEntry> merged = RewindVesselHold.Merge(chainEntries, futureEntries);
            var held = new List<RewindVesselHold.Hold>();
            int notInWorld = 0, claimsReleased = 0;
            for (int m = 0; m < merged.Count; m++)
            {
                ReFlyHoldEntry entry = merged[m];
                int index = FindHeldProtoVesselIndex(protoVessels, entry.Pid, entry.LaunchGuid);
                if (index < 0)
                {
                    notInWorld++;
                    continue;
                }
                ProtoVessel pv = protoVessels[index];
                ConfigNode snapshot = new ConfigNode(RewindVesselHold.SnapshotNodeName);
                try
                {
                    pv.Save(snapshot);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                        "Rewind hold: snapshot of pid={0} threw {1}: {2}; held without a hold ghost shape",
                        entry.Pid, ex.GetType().Name, ex.Message));
                    snapshot = null;
                }
                if (string.IsNullOrEmpty(entry.LaunchGuid) && pv.vesselID != Guid.Empty)
                    entry.LaunchGuid = pv.vesselID.ToString("N");
                protoVessels.RemoveAt(index);

                for (int r = 0; r < entry.FlyingRecordingIds.Count; r++)
                {
                    if (VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                            FindEffectiveRecordingById(entry.FlyingRecordingIds[r]), entry.Pid, "rewind-hold"))
                        claimsReleased++;
                }

                var hold = new RewindVesselHold.Hold
                {
                    Entry = entry,
                    VesselName = pv.vesselName,
                    Snapshot = snapshot,
                };
                held.Add(hold);
                ParsekLog.Info(RewindVesselHold.Tag, RewindVesselHold.FormatHeldLine(hold));
            }

            // A carried hold may predate the session's use of the released derelict (a launch
            // save's own hold, RewindVesselHold.AddLandedRescueHolds): a pod the committed future
            // itself flies, recovers, docks to or chains is left to that flight.
            int podMatched, podFliesNotReplayed, rescueDropped;
            List<ReFlyHoldEntry> carriedPodUses = ReFlyInvokeHold.Classify(
                RewindVesselHold.CollectRescuePodIdentities(carriedRescueHolds), null,
                EffectiveState.ComputeERS(), els, changeClaims, rewindUT,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, rewindUT),
                out podMatched, out podFliesNotReplayed);
            carriedRescueHolds = RewindVesselHold.DropRescueHoldsTheFutureUses(
                carriedRescueHolds, carriedPodUses, chains != null ? chains.Keys : null, out rescueDropped);

            int rescueCarried;
            List<RewindVesselHold.Hold> withCarried = RewindVesselHold.MergeCarriedRescueHolds(
                held, carriedRescueHolds, rewindUT, CollectSurvivingVesselIdentities(protoVessels),
                out rescueCarried);
            RewindVesselHold.Replace(withCarried, source);
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Rewind vessel hold: survivors={0} held={1} chainHolds={2} futureHolds={3} notInWorld={4} " +
                "matchedWithoutFuture={5} changeClaims={6} claimsSkipped={7} spawnClaimsReleased={8} " +
                "chainsNotReplayed={9} fliesNotReplayed={10} rescueClaims={11} rescueRowsSkipped={12} " +
                "rescueHoldsCarried={13} spaceObjectClaims={14} cutoffUT={15:F1} source={16}",
                survivors.Count, held.Count, chainEntries.Count, futureEntries.Count, notInWorld,
                matchedWithoutFuture, changeClaims.Count, claimsSkipped, claimsReleased,
                chainsNotReplayed, fliesNotReplayed, rescueClaims.Count, rescueRowsSkipped,
                rescueCarried, spaceObjectClaims, rewindUT, source));
            return held.Count;
        }

        /// <summary>
        /// The loaded world's vessels (pid, launch guid, the kerbals aboard), read in the order
        /// <see cref="CollectSurvivingVesselIdentities"/> reads them. A ghost map ProtoVessel
        /// carries no crew, so it never claims a kerbal.
        /// </summary>
        private static List<(uint pid, string guid, IList<string> crew)> ReadVesselCrews(
            List<ProtoVessel> protoVessels)
        {
            var result = new List<(uint pid, string guid, IList<string> crew)>();
            if (protoVessels == null) return result;
            for (int i = 0; i < protoVessels.Count; i++)
            {
                ProtoVessel pv = protoVessels[i];
                if (pv == null) continue;
                var names = new List<string>();
                List<ProtoCrewMember> crew = null;
                try { crew = pv.GetVesselCrew(); }
                catch (Exception) { crew = null; }
                if (crew != null)
                    for (int c = 0; c < crew.Count; c++)
                        if (crew[c] != null && !string.IsNullOrEmpty(crew[c].name))
                            names.Add(crew[c].name);
                string g = pv.vesselID != Guid.Empty ? pv.vesselID.ToString("N") : null;
                result.Add((pv.persistentId, g, names));
            }
            return result;
        }

        /// <summary>
        /// The rescue pickup claims of one rewind world (<paramref name="world"/>: every vessel
        /// with its launch guid and crew), as <see cref="ApplyRewindVesselHolds"/> adds them to
        /// the change claims before <see cref="ReFlyInvokeHold.Classify"/>.
        /// </summary>
        internal static List<ReFlyInvokeHold.ChangeClaim> CollectRescueClaimsForWorld(
            IReadOnlyList<(uint pid, string guid, IList<string> crew)> world,
            IReadOnlyList<GameAction> ledgerActions, double rewindUT,
            Func<string, bool> rowReplays, out int skipped)
        {
            var crewed = new List<ReFlyInvokeHold.CrewedSurvivor>();
            if (world != null)
                for (int i = 0; i < world.Count; i++)
                    if (world[i].pid != 0u && world[i].crew != null && world[i].crew.Count > 0)
                        crewed.Add(new ReFlyInvokeHold.CrewedSurvivor(world[i].pid, world[i].guid, world[i].crew));
            return ReFlyInvokeHold.CollectRescuePickupClaims(crewed, ledgerActions, rewindUT, rowReplays, out skipped);
        }

        /// <summary>
        /// Brings back every rescue pod whose pickup the clock has reached as the empty
        /// derelict the committed timeline left (<see cref="RewindVesselHold.ReleaseDueRescuePods"/>), in every scene
        /// this scenario runs in. Waits while a rewind's UT adjustment is pending (the clock is
        /// not yet the landing world's), before the game's vessel list exists, and in FLIGHT
        /// until the flight globals are ready. Cheap when nothing is due.
        /// </summary>
        private static void ReleaseDueRescuePods(double currentUT)
        {
            if (!RewindVesselHold.HasDueRescuePod(RewindVesselHold.Holds, currentUT)) return;
            List<ProtoVessel> protoVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protoVessels == null) return;
            if (HighLogic.LoadedSceneIsFlight && !ReadFlightGlobalsReadyCore()) return;
            try
            {
                RewindVesselHold.RunRescuePodReleasePass(
                    currentUT,
                    RecordingStore.RewindUTAdjustmentPending,
                    EffectiveState.ComputeELS(),
                    CollectSurvivingVesselIdentities(protoVessels),
                    pid => ParsekFlight.Instance?.ReleaseRescuePodHold(pid, currentUT),
                    (hold, leftOut) => VesselSpawner.RespawnVessel(
                        hold.Snapshot, leftOut, preserveIdentity: true));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewindVesselHold.Tag,
                    $"Rescue pod release threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadFlightGlobalsReadyCore()
        {
            return FlightGlobals.ready;
        }

        internal const string RewindHoldSourcePlainRewind = "plain-rewind";
        internal const string RewindHoldSourceDiscardReFly = "discard-refly";

        /// <summary>
        /// Pure: the cutoff UT of the Discard Re-fly hold, the clock of the save the load read
        /// (the rewind point's world, which the handler wrote to persistent.sfs). NaN when that
        /// clock is unusable: inside a Space Center OnLoad Planetarium still reads the clock from
        /// before the load, so it is never a fallback here.
        /// </summary>
        internal static double ResolveDiscardReFlyHoldCutoffUT(double loadedSaveUT)
        {
            if (double.IsNaN(loadedSaveUT) || double.IsInfinity(loadedSaveUT) || loadedSaveUT <= 0.0)
                return double.NaN;
            return loadedSaveUT;
        }

        /// <summary>
        /// Rewind design 10.13 / 6.14: the Discard Re-fly lands in the rewind point's world, which
        /// brings back every vessel live at the rewind point (the split's own vessels and every
        /// vessel the Re-Fly start held). The prologue cleared the holds
        /// (<see cref="LoadReconcilePolicy"/>, DiscardReFly x RewindVesselHolds); this holds back
        /// what the committed future uses after the loaded save's UT, exactly as a plain rewind
        /// does, then reconciles the spawn state and rescues the held vessels' crew as the plain
        /// rewind does after its hold. Runs in the in-session branch after the tree spawn-state
        /// restore, so the spawn claims the hold releases are not put back by it.
        /// </summary>
        private void ApplyDiscardReFlyVesselHolds(IReadOnlyList<Recording> recordings, double loadedSaveUT)
        {
            double cutoffUT = ResolveDiscardReFlyHoldCutoffUT(loadedSaveUT);
            if (double.IsNaN(cutoffUT))
            {
                ParsekLog.Warn(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Discard Re-fly vessel hold skipped: the loaded save's clock is unusable (loadedSaveUT={0}); " +
                    "no vessel of the landed world is held", loadedSaveUT));
                return;
            }
            int held = ApplyRewindVesselHolds(cutoffUT, RewindHoldSourceDiscardReFly);
            if (held <= 0)
                return;
            var flightState = HighLogic.CurrentGame?.flightState;
            if (flightState == null || flightState.protoVessels == null)
                return;
            ReconcileSpawnStateAfterStrip(CollectSurvivingVesselIdentities(flightState.protoVessels), recordings);
            CrewReservationManager.RescueOrphanedCrew(flightState.protoVessels);
        }

        /// <summary>
        /// The index in <paramref name="protoVessels"/> of the held vessel: persistentId equal and
        /// launch guid not conclusively another launch; -1 when absent. A ghost map ProtoVessel
        /// is never a match.
        /// </summary>
        private static int FindHeldProtoVesselIndex(List<ProtoVessel> protoVessels, uint pid, string launchGuid)
        {
            if (protoVessels == null || pid == 0u)
                return -1;
            for (int i = 0; i < protoVessels.Count; i++)
            {
                ProtoVessel pv = protoVessels[i];
                if (pv == null || pv.persistentId != pid || GhostMapPresence.IsGhostMapVessel(pv.persistentId))
                    continue;
                string guid = pv.vesselID != Guid.Empty ? pv.vesselID.ToString("N") : null;
                if (VesselLaunchIdentity.GuidsConclusivelyDiffer(guid, launchGuid))
                    continue;
                return i;
            }
            return -1;
        }

        private static Recording FindEffectiveRecordingById(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return null;
            IReadOnlyList<Recording> committed = EffectiveState.ComputeERS();
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] != null && committed[i].RecordingId == recordingId)
                    return committed[i];
            }
            return null;
        }
    }
}
