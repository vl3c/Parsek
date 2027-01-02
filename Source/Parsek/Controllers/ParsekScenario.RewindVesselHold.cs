using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// The kerbals aboard every real ship that is held back at <paramref name="nowUT"/> because a
        /// saved flight uses it later: the last rewind's holds and this flight's Re-Fly holds. Their
        /// ships are out of the world, so no list of vessels names them, and they are not at home.
        /// </summary>
        internal static HashSet<string> ReadCrewOfHeldShips(double nowUT)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (RewindVesselHold.Hold hold in RewindVesselHold.Holds)
                if (hold?.Entry != null)
                    KerbalsModule.AddCrewOfHeldShip(names, hold.Snapshot, hold.Entry.FirstClaimUT, nowUT);
            ParsekFlight flight = ParsekFlight.Instance;
            if (ReferenceEquals(flight, null) || flight.vesselGhoster == null) return names;
            foreach (KeyValuePair<uint, ChainClaimedVessel> held in flight.reFlyInvokeHolds)
                KerbalsModule.AddCrewOfHeldShip(names, flight.vesselGhoster.GetGhostedInfo(held.Key)?.snapshot,
                    held.Value.FirstClaimUT, nowUT);
            return names;
        }

        /// <summary>
        /// Installs the vessel holds the loaded node carries when the policy cell says the save
        /// owns them (a cold load), clears them on a plain rewind and a Discard Re-fly (each then
        /// computes its own) and on a Re-Fly start, bringing over the ships the landed world lacks
        /// because they were held when it was written (<see cref="RewindVesselHold.CarryHolds"/>), and
        /// keeps memory's on every other in-session load, except the rescue pickup holds, which follow
        /// the loaded node there too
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
                    // The stock revert launch vessels travel with the holds: the save's own.
                    RewindVesselHold.ReplaceRevertLaunches(
                        RewindVesselHold.LoadRevertLaunchesFrom(node), "load " + earlyLoadKind);
                    return;
                case LoadReconcileAction.Clear:
                {
                    // Every hold of a ship the landed world lacks survives the clear, a rescue pickup
                    // hold by its own rules: the landed world may lack the
                    // pod because an earlier rewind held it, so the recompute after this
                    // (plain rewind, Discard Re-fly) or the Re-Fly start (which recomputes
                    // nothing here) would lose it for good. A plain rewind filters by its
                    // rewind UT in ApplyRewindVesselHolds; the other two by the landed clock.
                    double landingUT = ResolveRescueCarryLandingUT(
                        earlyLoadKind, KerbalsModule.ReadLoadedSaveUT());
                    int rescueInMemory = CountRescueHolds(RewindVesselHold.Holds);
                    List<ProtoVessel> landedVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
                    List<(uint pid, string guid)> landedWorld =
                        landedVessels != null ? CollectSurvivingVesselIdentities(landedVessels) : null;
                    List<RewindVesselHold.Hold> savedHolds = RewindVesselHold.LoadFrom(node);
                    List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(
                        RewindVesselHold.Holds, savedHolds, landingUT, landedWorld);
                    int rescueCarried = carried.Count;
                    double shipLandingUT = earlyLoadKind == EarlyLoadKind.PlainRewind
                        ? RewindContext.RewindAdjustedUT : landingUT;
                    foreach (RewindVesselHold.Hold ship in RewindVesselHold.CarryHolds(
                                 RewindVesselHold.Holds, savedHolds,
                                 savedIsLandedFile: earlyLoadKind == EarlyLoadKind.ReFlyStart,
                                 // The plain rewind's strip has not run yet: its pass reads the world.
                                 shipLandingUT, earlyLoadKind == EarlyLoadKind.PlainRewind ? null : landedWorld))
                        if (!RewindVesselHold.ContainsShip(carried, ship))
                            carried.Add(ship);
                    if (carried.Count > 0)
                        RewindVesselHold.Replace(carried, "load " + earlyLoadKind + " holds-carried");
                    else
                        RewindVesselHold.Clear("load " + earlyLoadKind);
                    // A rewind's world is rebuilt from its own save: no revert launch carries over.
                    RewindVesselHold.ReplaceRevertLaunches(null, "load " + earlyLoadKind);
                    if (carried.Count > rescueCarried)
                        ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                            "Load ({0}): holds of ships the landed world lacks carried={1} landingUT={2:F1}",
                            earlyLoadKind, carried.Count - rescueCarried, shipLandingUT));
                    if (rescueInMemory > 0 || rescueCarried > 0)
                        ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                            "Load ({0}): rewind vessel holds cleared; rescue pickup holds carried={1} " +
                            "(memory={2}, owed after landingUT={3})",
                            earlyLoadKind, rescueCarried, rescueInMemory,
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
            // The other holds the load carried over (RewindVesselHold.CarryHolds): ships this world
            // lacks, so the scan below cannot see them.
            List<RewindVesselHold.Hold> carriedShips = carriedRescueHolds.FindAll(
                h => h.Carried && !RewindVesselHold.IsHeldVesselInWorld(h.Entry, survivors));
            List<ReFlyInvokeHold.ChangeClaim> changeClaims;
            CommittedFutureUseScan scan = ScanLiveCommittedFutureUses(
                ReadVesselCrews(protoVessels), CollectSpaceObjectGuids(protoVessels),
                CollectRootPartWitnesses(protoVessels), rewindUT,
                includeChains: true, changeClaims: out changeClaims);
            Dictionary<uint, GhostChain> chains = scan.Chains;
            var els = scan.Els;

            List<ReFlyHoldEntry> merged = RewindVesselHold.Merge(scan.ChainEntries, scan.FutureEntries);
            int notInWorld, claimsReleased;
            List<RewindVesselHold.Hold> held = HoldWorldVessels(
                protoVessels, merged, "rewind-hold", out notInWorld, out claimsReleased, heldAtUT: rewindUT);

            // A carried hold may predate the session's use of the released derelict (a launch
            // save's own hold, RewindVesselHold.AddLandedRescueHolds): a pod the committed future
            // itself flies, recovers, docks to or chains is left to that flight.
            int podMatched, podFliesNotReplayed, rescueDropped;
            List<ReFlyHoldEntry> carriedPodUses = ReFlyInvokeHold.Classify(
                RewindVesselHold.CollectRescuePodIdentities(carriedRescueHolds), null,
                scan.Ers, els, changeClaims, rewindUT,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, rewindUT),
                out podMatched, out podFliesNotReplayed);
            // Dropped as a pod to release, it is still a ship a saved flight uses: held until then.
            carriedShips.AddRange(RewindVesselHold.SelectPodsHeldForTheirOwnUse(
                carriedRescueHolds, carriedPodUses, rewindUT, survivors));
            carriedRescueHolds = RewindVesselHold.DropRescueHoldsTheFutureUses(
                carriedRescueHolds, carriedPodUses, chains != null ? chains.Keys : null, out rescueDropped);
            RewindVesselHold.RefreshCarriedDates(carriedRescueHolds, carriedPodUses);
            carriedRescueHolds = RewindVesselHold.DropDamageHoldsTheirFlightBringsBack(
                carriedRescueHolds, rewindUT, DamagedShipOf,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, rewindUT));

            int rescueCarried;
            List<RewindVesselHold.Hold> withCarried = RewindVesselHold.MergeCarriedRescueHolds(
                held, carriedRescueHolds, rewindUT, CollectSurvivingVesselIdentities(protoVessels),
                out rescueCarried);
            // After the holds of the landed world: a ship put back here is no ship of that scan.
            withCarried.AddRange(RescanCarriedHolds(
                carriedShips, protoVessels, rewindUT, liveWorld: false, source: source));
            RewindVesselHold.Replace(withCarried, source);
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Rewind vessel hold: survivors={0} held={1} chainHolds={2} futureHolds={3} notInWorld={4} " +
                "matchedWithoutFuture={5} changeClaims={6} claimsSkipped={7} spawnClaimsReleased={8} " +
                "chainsNotReplayed={9} fliesNotReplayed={10} rescueClaims={11} rescueRowsSkipped={12} " +
                "rescueHoldsCarried={13} spaceObjectClaims={14} partWitnessClaims={15} " +
                "partWitnessRefused={16} cutoffUT={17:F1} source={18}",
                survivors.Count, held.Count, scan.ChainEntries.Count, scan.FutureEntries.Count, notInWorld,
                scan.MatchedWithoutFuture, changeClaims.Count, scan.ClaimsSkipped, claimsReleased,
                scan.ChainsNotReplayed, scan.FliesNotReplayed, scan.RescueClaims, scan.RescueRowsSkipped,
                rescueCarried, scan.SpaceObjectClaims, scan.PartWitnessClaims, scan.PartWitnessRefused,
                rewindUT, source));
            return held.Count;
        }

        /// <summary>
        /// The other half of the strip's hand-over of a ship that waits between two flights
        /// (<see cref="RewindSpawnScope.TryFindShipWaitingForLaterFlight"/>): the hold must have taken
        /// every ship the strip left in the save. One still in the world would stand live while its
        /// later flight plays and spawns it a second time, so it is removed here as the strip would
        /// have removed it. Not expected to find any (both halves read the same recordings); a Warn
        /// names one. Returns how many were removed.
        /// </summary>
        internal static int RemoveWaitingShipsTheHoldMissed(
            List<ProtoVessel> protoVessels, RewindSpawnScope.RewindSaveInventory inventory)
        {
            if (inventory == null || inventory.LeftForHold.Count == 0)
                return 0;
            int removed = 0;
            foreach (var left in inventory.LeftForHold)
            {
                int index = FindHeldProtoVesselIndex(protoVessels, left.Key, left.Value);
                if (index < 0)
                    continue;
                string name = protoVessels[index].vesselName;
                FrozenCrewKeeper.Release(protoVessels[index], "ship the hold missed");
                protoVessels.RemoveAt(index);
                removed++;
                ParsekLog.Warn(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Ship left in the rewind save for the hold was not held, removed: pid={0} name='{1}' guid={2}",
                    left.Key, name ?? "(unnamed)", left.Value ?? "(none)"));
            }
            ParsekLog.Verbose(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Ships the strip left for the hold: left={0} removedUnheld={1}",
                inventory.LeftForHold.Count, removed));
            return removed;
        }

        /// <summary>
        /// What <see cref="ScanCommittedFutureUses"/> found: the chain holds (empty when the
        /// chain arm was not asked for), the flies / recovery / changes / rescue uses, and the
        /// inputs and counts the callers log or reuse. The change claims themselves go out
        /// through the scan's own out parameter, so this record names no Re-Fly hold type.
        /// </summary>
        internal sealed class CommittedFutureUseScan
        {
            public List<ReFlyHoldEntry> ChainEntries = new List<ReFlyHoldEntry>();
            public List<ReFlyHoldEntry> FutureEntries = new List<ReFlyHoldEntry>();
            public int ChangeClaimCount;
            public Dictionary<uint, GhostChain> Chains;
            public IReadOnlyList<Recording> Ers;
            public IReadOnlyList<GameAction> Els;
            public int ChainsNotReplayed;
            public int ClaimsSkipped;
            public int SpaceObjectClaims;
            public int PartWitnessClaims;
            public int PartWitnessRefused;
            public int RescueClaims;
            public int RescueRowsSkipped;
            public int MatchedWithoutFuture;
            public int FliesNotReplayed;
            public int RevertLaunchClaimsSkipped;
        }

        /// <summary>
        /// Pure: the one predicate for "the committed future uses this vessel after
        /// <paramref name="cutoffUT"/>" (rewind design 10.13 and 1.8 rule 5), over the vessels of
        /// <paramref name="world"/> (pid, launch guid, the kerbals aboard). The chain arm
        /// (<see cref="RewindVesselHold.CollectChainHolds(Dictionary{uint, GhostChain}, double, Func{uint, string}, Func{string, bool}, out int)"/>)
        /// runs only when <paramref name="chains"/> is not null. The other arm is
        /// <see cref="ReFlyInvokeHold.Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, IReadOnlyList{ReFlyInvokeHold.ChangeClaim}, double, Func{Recording, bool}, out int, out int)"/>
        /// over the committed recordings of each vessel's launch (flies, recovery), the docks and
        /// boards of <paramref name="trees"/> onto it (a claim by a superseded or non-replaying
        /// recording skipped; a space object's claim with no launch guid takes the object's, and
        /// any other such claim takes the guid of the vessel of <paramref name="rootPartByPid"/>
        /// with its pid whose root part the claiming tree recorded inside the merged vessel), and
        /// the committed rescues out of it. A use counts only by POSITIVE launch identity, and a
        /// flying recording only when it will replay (<paramref name="replays"/>, null = every
        /// recording replays). A use of a recorded stock revert launch vessel by one of the
        /// recordings that revert handed it back from, or an optimizer piece of one
        /// (<paramref name="revertLaunches"/>, <see cref="RewindVesselHold.IsRevertLaunchClaim"/>),
        /// is dropped per claim, before the uses merge, so any later claim still holds it. The plain rewind, the
        /// Discard Re-fly, the stock revert hold and the GC-2 / Fly gate
        /// (<c>ClaimedVesselDisposalGate.IsHeldLive</c>) all read this.
        /// </summary>
        internal static CommittedFutureUseScan ScanCommittedFutureUses(
            IReadOnlyList<(uint pid, string guid, IList<string> crew)> world,
            IReadOnlyDictionary<uint, string> spaceObjectGuidByPid,
            IReadOnlyDictionary<uint, ReFlyInvokeHold.RootPartWitness> rootPartByPid,
            IReadOnlyList<RecordingTree> trees,
            Dictionary<uint, GhostChain> chains,
            IReadOnlyList<Recording> ers,
            IReadOnlyList<GameAction> els,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            double cutoffUT,
            Func<Recording, bool> replays,
            IReadOnlyList<RewindVesselHold.RevertLaunch> revertLaunches,
            out List<ReFlyInvokeHold.ChangeClaim> changeClaims)
        {
            var scan = new CommittedFutureUseScan { Chains = chains, Ers = ers, Els = els };
            var survivors = new List<(uint pid, string guid)>();
            var guidByPid = new Dictionary<uint, string>();
            if (world != null)
            {
                for (int i = 0; i < world.Count; i++)
                {
                    survivors.Add((world[i].pid, world[i].guid));
                    if (world[i].pid != 0u && !guidByPid.ContainsKey(world[i].pid))
                        guidByPid[world[i].pid] = world[i].guid;
                }
            }
            Func<uint, string> guidOf = pid =>
            {
                string g;
                return guidByPid.TryGetValue(pid, out g) ? g : null;
            };
            var byId = new Dictionary<string, Recording>(StringComparer.Ordinal);
            if (ers != null)
                for (int i = 0; i < ers.Count; i++)
                    if (ers[i] != null && !string.IsNullOrEmpty(ers[i].RecordingId) && !byId.ContainsKey(ers[i].RecordingId))
                        byId[ers[i].RecordingId] = ers[i];
            // A hold is only as good as the replay that ends it: a recording the load will not
            // play (historical, RewindSpawnScope.WillReplayAfterRewind - the strip and spawn gates'
            // own predicate) would neither ghost nor spawn the vessel back, so its use holds
            // nothing and the vessel stays live as before.
            Func<string, bool> recordingReplays = id =>
            {
                Recording rec;
                if (string.IsNullOrEmpty(id) || !byId.TryGetValue(id, out rec)) return false;
                return replays == null || replays(rec);
            };

            if (chains != null)
            {
                int chainsNotReplayed;
                scan.ChainEntries = RewindVesselHold.CollectChainHolds(
                    chains, cutoffUT, guidOf, recordingReplays, out chainsNotReplayed);
                scan.ChainsNotReplayed = chainsNotReplayed;
            }

            var supersededClaimants = GhostChainWalker.BuildSupersededClaimantMap(supersedes);
            int claimsSkipped;
            changeClaims = ReFlyInvokeHold.CollectChangeClaims(
                trees, cutoffUT,
                id => supersededClaimants.ContainsKey(id) || !recordingReplays(id),
                out claimsSkipped,
                (claimant, joined) => byId.ContainsKey(claimant) && !supersededClaimants.ContainsKey(claimant)
                    && !supersededClaimants.ContainsKey(joined) && recordingReplays(joined));
            scan.ClaimsSkipped = claimsSkipped;
            scan.SpaceObjectClaims = ReFlyInvokeHold.AdoptSpaceObjectClaimLaunches(
                changeClaims, spaceObjectGuidByPid);
            int partWitnessRefused;
            scan.PartWitnessClaims = ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                changeClaims, rootPartByPid, out partWitnessRefused);
            scan.PartWitnessRefused = partWitnessRefused;
            // A committed rescue takes its kerbal out of the vessel he was stranded in: that
            // vessel is held until the pickup and released empty after it (RewindVesselHold.ReleaseDueRescuePods).
            int rescueRowsSkipped;
            List<ReFlyInvokeHold.ChangeClaim> rescueClaims = CollectRescueClaimsForWorld(
                world, els, cutoffUT,
                id => !supersededClaimants.ContainsKey(id) && recordingReplays(id),
                out rescueRowsSkipped);
            scan.RescueRowsSkipped = rescueRowsSkipped;
            scan.RescueClaims = rescueClaims.Count;
            changeClaims.AddRange(rescueClaims);
            // A ship a committed flight destroys after the cutoff is there until then.
            int lossesSkipped;
            List<ReFlyInvokeHold.ChangeClaim> lossClaims = ReFlyInvokeHold.CollectLossClaims(
                els, cutoffUT, id => !byId.ContainsKey(id), out lossesSkipped,
                id => byId.TryGetValue(id, out Recording lost) ? lost : null);
            changeClaims.AddRange(lossClaims);
            changeClaims.AddRange(ReFlyInvokeHold.CollectPieceLossClaims(lossClaims, rootPartByPid));
            if (lossClaims.Count + lossesSkipped > 0)
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag, "loss-claims", string.Format(
                    CultureInfo.InvariantCulture,
                    "Destroyed ships ahead of the cutoff: claims={0} skipped={1} (superseded) cutoffUT={2:F1}",
                    lossClaims.Count, lossesSkipped, cutoffUT));
            // A ship a committed flight damages after the cutoff is there, whole, until its last hit.
            List<ReFlyInvokeHold.ChangeClaim> damageClaims = ReFlyInvokeHold.CollectDamageClaims(
                els, cutoffUT, id => !byId.ContainsKey(id), out int damagesSkipped,
                id => byId.TryGetValue(id, out Recording hit) ? hit : null);
            changeClaims.AddRange(damageClaims);
            if (damageClaims.Count + damagesSkipped > 0)
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag, "damage-claims", string.Format(
                    CultureInfo.InvariantCulture,
                    "Damaged ships ahead of the cutoff: claims={0} skipped={1} (superseded) cutoffUT={2:F1}",
                    damageClaims.Count, damagesSkipped, cutoffUT));
            scan.ChangeClaimCount = changeClaims.Count;

            Func<uint, string, string, bool> claimExempt = null;
            if (revertLaunches != null && revertLaunches.Count > 0)
            {
                Dictionary<string, Recording> recordingById = BuildRecordingById(trees, ers);
                Func<string, Recording> lookup = id =>
                {
                    Recording rec;
                    return !string.IsNullOrEmpty(id) && recordingById.TryGetValue(id, out rec) ? rec : null;
                };
                claimExempt = (pid, guid, recId) => RewindVesselHold.IsRevertLaunchClaim(
                    pid, guid, lookup(recId), revertLaunches, lookup);
            }
            int matchedWithoutFuture;
            int fliesNotReplayed;
            int revertLaunchClaimsSkipped;
            scan.FutureEntries = ReFlyInvokeHold.Classify(
                survivors, null, ers, els,
                changeClaims, cutoffUT, rec => replays == null || replays(rec), claimExempt,
                out matchedWithoutFuture, out fliesNotReplayed, out revertLaunchClaimsSkipped);
            scan.MatchedWithoutFuture = matchedWithoutFuture;
            scan.FliesNotReplayed = fliesNotReplayed;
            scan.RevertLaunchClaimsSkipped = revertLaunchClaimsSkipped;
            RewindVesselHold.MovePassedChainClaims(scan.ChainEntries, scan.FutureEntries, ers, cutoffUT, trees, rootPartByPid, replays);
            return scan;
        }

        /// <summary>
        /// Pure: recording id -> recording over <paramref name="ers"/> first, then every
        /// recording of <paramref name="trees"/> the ERS does not list.
        /// </summary>
        internal static Dictionary<string, Recording> BuildRecordingById(
            IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> ers)
        {
            var map = new Dictionary<string, Recording>(StringComparer.Ordinal);
            if (ers != null)
                for (int i = 0; i < ers.Count; i++)
                    if (ers[i] != null && !string.IsNullOrEmpty(ers[i].RecordingId)
                        && !map.ContainsKey(ers[i].RecordingId))
                        map[ers[i].RecordingId] = ers[i];
            if (trees != null)
                for (int t = 0; t < trees.Count; t++)
                    if (trees[t]?.Recordings != null)
                        foreach (var kv in trees[t].Recordings)
                            if (kv.Value != null && !string.IsNullOrEmpty(kv.Key) && !map.ContainsKey(kv.Key))
                                map[kv.Key] = kv.Value;
            return map;
        }

        /// <summary>
        /// Pure: the recordings a stock revert hands its launch vessel back from: every
        /// recording whose use of (<paramref name="pid"/>, <paramref name="guid"/>) the scan
        /// counted at the revert (<see cref="ReFlyInvokeHold.CollectFutureClaimantRecordingIds"/>).
        /// The vessel was launched at the reverted-to clock, so every committed claim on it then
        /// is the reverted session's own; a recording committed later is not in the list, a
        /// later flight of the vessel in the same tree (a switch continuation) included.
        /// </summary>
        internal static List<Recording> CollectRevertLaunchClaimants(
            uint pid, string guid,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> ers,
            IReadOnlyList<GameAction> els,
            IReadOnlyList<ReFlyInvokeHold.ChangeClaim> changeClaims,
            double cutoffUT,
            Func<Recording, bool> replays)
        {
            var result = new List<Recording>();
            List<string> recIds = ReFlyInvokeHold.CollectFutureClaimantRecordingIds(
                pid, guid, ers, els, changeClaims, cutoffUT, replays);
            if (recIds.Count == 0) return result;
            Dictionary<string, Recording> byId = BuildRecordingById(trees, ers);
            for (int i = 0; i < recIds.Count; i++)
            {
                Recording rec;
                if (byId.TryGetValue(recIds[i], out rec) && rec != null && !result.Contains(rec))
                    result.Add(rec);
            }
            return result;
        }

        /// <summary>
        /// <see cref="ScanCommittedFutureUses"/> over the live committed state: the committed
        /// trees, ERS, ELS and the scenario's supersede rows, a recording replaying when
        /// <see cref="RewindSpawnScope.WillReplayAfterRewind"/> says so at
        /// <paramref name="cutoffUT"/>. <paramref name="includeChains"/> walks the ghost chains
        /// for the chain arm (the GC-2 gate reads its chains itself).
        /// </summary>
        internal static CommittedFutureUseScan ScanLiveCommittedFutureUses(
            IReadOnlyList<(uint pid, string guid, IList<string> crew)> world,
            IReadOnlyDictionary<uint, string> spaceObjectGuidByPid,
            IReadOnlyDictionary<uint, ReFlyInvokeHold.RootPartWitness> rootPartByPid,
            double cutoffUT,
            bool includeChains,
            out List<ReFlyInvokeHold.ChangeClaim> changeClaims)
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            Dictionary<uint, GhostChain> chains = includeChains && trees != null && trees.Count > 0
                ? GhostChainWalker.ComputeAllGhostChains(trees, cutoffUT)
                : null;
            var scenario = Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            return ScanCommittedFutureUses(
                world, spaceObjectGuidByPid, rootPartByPid, trees, chains,
                EffectiveState.ComputeERS(), EffectiveState.ComputeELS(), supersedes, cutoffUT,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, cutoffUT),
                RewindVesselHold.RevertLaunches, out changeClaims);
        }

        /// <summary>
        /// Takes every vessel of <paramref name="entries"/> out of <paramref name="protoVessels"/>
        /// with a copy of it as its hold ghost's shape, releases the end spawn claim of every
        /// recording that flies it (so it comes back at their end) and logs one line per held
        /// vessel. <paramref name="notInWorld"/> counts entries with no vessel in the list.
        /// <paramref name="removeFromWorld"/> false leaves the list alone: the vessel stays in the
        /// world for the flight load's hold restore to despawn (<c>RestoreRewindVesselHolds</c>,
        /// hold-live), because a load that lands in FLIGHT picks its focus vessel by its index in
        /// that list (<see cref="StockRevertStripsWorld"/>).
        /// </summary>
        internal static List<RewindVesselHold.Hold> HoldWorldVessels(
            List<ProtoVessel> protoVessels, IList<ReFlyHoldEntry> entries, string logContext,
            out int notInWorld, out int claimsReleased, bool removeFromWorld = true,
            double heldAtUT = double.NaN)
        {
            notInWorld = 0;
            claimsReleased = 0;
            var held = new List<RewindVesselHold.Hold>();
            if (entries == null) return held;
            // Read before the first one is taken out: two held ships that stood side by side note each other.
            List<CapturedWorldVessel> world = entries.Count == 0 ? null
                : RewindVesselHold.WorldOrNull(() => RewindVesselHold.ReadSavedWorld(protoVessels));
            for (int m = 0; m < entries.Count; m++)
            {
                ReFlyHoldEntry entry = entries[m];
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
                    FrozenCrewReader.Capture(snapshot, logContext);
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
                if (removeFromWorld)
                    FrozenCrewKeeper.Release(pv, logContext);
                if (removeFromWorld)
                    protoVessels.RemoveAt(index);

                for (int r = 0; r < entry.FlyingRecordingIds.Count; r++)
                {
                    if (VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                            FindEffectiveRecordingById(entry.FlyingRecordingIds[r]), entry.Pid, logContext))
                        claimsReleased++;
                }

                var hold = new RewindVesselHold.Hold
                {
                    Entry = entry,
                    VesselName = pv.vesselName,
                    Snapshot = snapshot,
                    HeldAtUT = heldAtUT,
                };
                RewindVesselHold.NoteBesideLive(hold, world, heldAtUT);
                // A damaged ship is put back by the hold, which then stamps this claim again: one left
                // on the vessel taken out here would read as that vessel's death.
                Recording damagedShip = DamagedShipOf(hold);
                if (damagedShip != null
                    && VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(damagedShip, entry.Pid, logContext))
                    claimsReleased++;
                held.Add(hold);
                ParsekLog.Info(RewindVesselHold.Tag, RewindVesselHold.FormatHeldLine(hold));
            }
            return held;
        }

        /// <summary>
        /// Pure: does a stock revert's hold pass take its held vessels out of the loaded
        /// world's vessel list? Not when the revert lands in FLIGHT (Revert to Launch): stock
        /// runs the scenario OnLoad inside <c>Game.Load</c> before <c>FlightState.Load</c>
        /// builds the vessels, then focuses <c>FlightGlobals.Vessels[FocusVesselAfterLoad]</c>
        /// (the post-init active vessel's INDEX) and keeps Revert available only when
        /// <c>protoVessels[FocusVesselAfterLoad].vesselID</c> is the post-init active vessel's
        /// (decompiled <c>FlightDriver.RevertToLaunch</c> / <c>Start</c>, KSP 1.12.5). Removing
        /// a vessel listed before the pad vessel shifts that index: the player would land
        /// focused on another vessel and lose Revert. There the held vessel stays in the list and
        /// the flight load's hold restore despawns it once the focus is settled
        /// (<c>RestoreRewindVesselHolds</c>, hold-live). A Revert to the editor has no focus
        /// index and takes the vessel out, as a plain rewind does.
        /// </summary>
        internal static bool StockRevertStripsWorld(GameScenes landingScene)
        {
            return landingScene != GameScenes.FLIGHT;
        }

        internal const string RewindHoldSourceStockRevert = "stock-revert";

        /// <summary>
        /// Rewind design 1.8 rule 5 on a stock revert (todo SEALED-FATE-RULINGS-2026-11-30): a
        /// revert keeps the committed trees in memory and lands in the launch (or pre-launch)
        /// world, so a tree committed during the reverted flight (a pre-switch Merge) can fly,
        /// recover, destroy or dock to a vessel of that world after the reverted clock. The
        /// ghost-chain feed holds the chain claims in flight; this pass holds the rest, as a plain
        /// rewind does: every vessel <see cref="ScanCommittedFutureUses"/> finds a future use of
        /// at the loaded save's clock gets a hold that is ADDED to memory's
        /// (<see cref="RewindVesselHold.AddHolds"/>; memory's holds stay, their vessels are not
        /// in this world). Into FLIGHT the vessel stays in the world and the flight load's hold
        /// restore despawns it; into the editor it leaves the world here
        /// (<see cref="StockRevertStripsWorld"/>). Never held
        /// (<see cref="RewindVesselHold.SelectStockRevertHoldEntries"/>): the reverted flight's
        /// own launch vessel (the scene-entry vessel, which intentionally shares pid and guid
        /// with that flight's committed launch; recorded with the holds so GC-2 leaves it alone
        /// after a scene change or a cold load, <see cref="RewindVesselHold.AddRevertLaunch"/>),
        /// a vessel a chain claims (the chain feed's), and one already held.
        /// </summary>
        private void ApplyStockRevertVesselHolds(
            IReadOnlyList<Recording> recordings, double loadedSaveUT, GameScenes landingScene)
        {
            double cutoffUT = ResolveDiscardReFlyHoldCutoffUT(loadedSaveUT);
            if (double.IsNaN(cutoffUT))
            {
                ParsekLog.Warn(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Stock revert vessel hold skipped: the loaded save's clock is unusable (loadedSaveUT={0}); " +
                    "no vessel of the reverted world is held", loadedSaveUT));
                return;
            }
            var flightState = HighLogic.CurrentGame?.flightState;
            if (flightState == null || flightState.protoVessels == null)
            {
                ParsekLog.Verbose(RewindVesselHold.Tag, "Stock revert vessel hold skipped: no flightState");
                return;
            }
            List<ProtoVessel> protoVessels = flightState.protoVessels;
            List<(uint pid, string guid, IList<string> crew)> world = ReadVesselCrews(protoVessels);
            List<ReFlyInvokeHold.ChangeClaim> changeClaims;
            CommittedFutureUseScan scan = ScanLiveCommittedFutureUses(
                world, CollectSpaceObjectGuids(protoVessels), CollectRootPartWitnesses(protoVessels),
                cutoffUT, includeChains: true,
                changeClaims: out changeClaims);

            var worldGuid = new Dictionary<uint, string>();
            for (int i = 0; i < world.Count; i++)
                if (world[i].pid != 0u && !worldGuid.ContainsKey(world[i].pid))
                    worldGuid[world[i].pid] = world[i].guid;
            uint launchPid = SceneEntryVesselScope.SceneEntryActiveVesselPid;
            string launchGuid = SceneEntryVesselScope.SceneEntryActiveVesselGuid;
            int launchVesselSkipped, chainSkipped, alreadyHeld;
            List<ReFlyHoldEntry> selected = RewindVesselHold.SelectStockRevertHoldEntries(
                scan.FutureEntries, scan.ChainEntries, RewindVesselHold.Holds,
                launchPid, launchGuid,
                pid => { string g; return worldGuid.TryGetValue(pid, out g) ? g : null; },
                out launchVesselSkipped, out chainSkipped, out alreadyHeld);
            // The revert handed the launch vessel back to the player: record it with the
            // recordings whose uses of it this revert skipped (and their optimizer chains), so
            // GC-2 and a later revert keep leaving it to the player after the scene-entry value
            // moves on (another flight, a cold load), while any later claim on it, a later
            // flight of it in the same tree included, still holds it. Only on a real scene-entry
            // match in this world (a Revert to the editor has no launch vessel in it).
            int revertRecordingsRecorded = 0;
            if (launchVesselSkipped > 0)
            {
                List<Recording> revertClaimants = CollectRevertLaunchClaimants(
                    launchPid, launchGuid, RecordingStore.CommittedTrees, scan.Ers, scan.Els,
                    changeClaims, cutoffUT, rec => RewindSpawnScope.WillReplayAfterRewind(rec, cutoffUT));
                revertRecordingsRecorded = RewindVesselHold.AddRevertLaunch(
                    launchPid, launchGuid, revertClaimants, RewindHoldSourceStockRevert);
            }

            bool strip = StockRevertStripsWorld(landingScene);
            int notInWorld, claimsReleased;
            List<RewindVesselHold.Hold> held = HoldWorldVessels(
                protoVessels, selected, "stock-revert-hold", out notInWorld, out claimsReleased,
                heldAtUT: cutoffUT, removeFromWorld: strip);
            int added = RewindVesselHold.AddHolds(held, RewindHoldSourceStockRevert);
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Stock revert vessel hold: world={0} futureUses={1} held={2} added={3} " +
                "launchVesselSkipped={4} chainHeldSkipped={5} alreadyHeld={6} notInWorld={7} " +
                "changeClaims={8} claimsSkipped={9} spawnClaimsReleased={10} fliesNotReplayed={11} " +
                "spaceObjectClaims={12} holdsNow={13} cutoffUT={14:F1} scene={15} worldEdit={16} " +
                "earlierRevertClaimsSkipped={17} revertRecordingsRecorded={18} " +
                "partWitnessClaims={19} partWitnessRefused={20}",
                world.Count, scan.FutureEntries.Count, held.Count, added,
                launchVesselSkipped, chainSkipped, alreadyHeld, notInWorld,
                scan.ChangeClaimCount, scan.ClaimsSkipped, claimsReleased, scan.FliesNotReplayed,
                scan.SpaceObjectClaims, RewindVesselHold.Holds.Count, cutoffUT, landingScene,
                strip ? "stripped" : "kept-for-flight-hold-restore",
                scan.RevertLaunchClaimsSkipped, revertRecordingsRecorded,
                scan.PartWitnessClaims, scan.PartWitnessRefused));
            if (held.Count <= 0 || !strip)
                return;
            ReconcileSpawnStateAfterStrip(CollectSurvivingVesselIdentities(protoVessels), recordings);
            CrewReservationManager.RescueOrphanedCrew(protoVessels);
        }

        /// <summary>
        /// The loaded world's vessels (pid, launch guid, the kerbals aboard), read in the order
        /// <see cref="CollectSurvivingVesselIdentities"/> reads them. A ghost map ProtoVessel
        /// carries no crew, so it never claims a kerbal.
        /// </summary>
        internal static List<(uint pid, string guid, IList<string> crew)> ReadVesselCrews(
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

        /// <summary>A held ship is due, and it has not been asked about yet or the time to ask again has
        /// come.</summary>
        internal static bool ShouldAskDueHolds(double currentUT)
            => RewindVesselHold.HasDueRescuePod(RewindVesselHold.Holds, currentUT)
                && (RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, currentUT)
                    || SpawnPlaceWait.IsDue(HeldShipsAskKey));

        /// <summary>
        /// Brings back every rescue pod whose pickup the clock has reached as the empty
        /// derelict the committed timeline left (<see cref="RewindVesselHold.ReleaseDueRescuePods"/>), in every scene
        /// this scenario runs in. Waits while a rewind's UT adjustment is pending (the clock is
        /// not yet the landing world's), before the game's vessel list exists, and in FLIGHT
        /// until the flight globals are ready. Cheap when nothing is due. A ship held for later damage
        /// comes back the same way, without the parts it lost up to now, and its recording then knows
        /// its ship stands (<see cref="NoteHeldShipStands"/>). A ship whose place is taken is put beside it
        /// or waits (<see cref="VesselSpawner.AskHeldShipPlace"/>); while every due one waits, they are asked
        /// again every few seconds (<see cref="SpawnPlaceWait"/>).
        /// </summary>
        private static void ReleaseDueRescuePods(double currentUT)
        {
            if (!ShouldAskDueHolds(currentUT)) return;
            // A Warp to Real has moved the clock here and puts the player beside the ship in the next frame.
            if (TimeJumpManager.HasPendingPlacement) return;
            List<ProtoVessel> protoVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protoVessels == null) return;
            if (HighLogic.LoadedSceneIsFlight && !ReadFlightGlobalsReadyCore()) return;
            // Where the ship asked about last goes; the pass asks and then puts it back, one at a time.
            HeldShipPlace place = default;
            SpawnPlaceWait.NoteAsked(HeldShipsAskKey);
            try
            {
                ExtendDamageHoldsToTheLastHit();
                RewindVesselHold.RunRescuePodReleasePass(
                    currentUT,
                    RecordingStore.RewindUTAdjustmentPending,
                    EffectiveState.ComputeELS(),
                    CollectSurvivingVesselIdentities(protoVessels),
                    pid => ParsekFlight.Instance?.ReleaseRescuePodHold(pid, currentUT),
                    (hold, leftOut) => NoteHeldShipReturned(hold, RewindVesselHold.IsUnusedShip(hold)
                        ? ReturnHeldShipToTheWorld(hold, place, protoVessels, currentUT, liveWorld: true, "place-free")
                            ? hold.Entry.Pid : 0u
                        : VesselSpawner.RespawnVessel(
                            place.PutInto(BuildReleasedCopy(hold, currentUT)), leftOut, preserveIdentity: true)),
                    VesselSpawner.HoldsRescuePodForMissingParts,
                    hold => DamagedShipOf(hold) != null,
                    (hold, pid) => NoteHeldShipStands(hold, pid, currentUT),
                    (hold, takenOut) => ParsekFlight.Instance?.KeepRescuePodHold(hold.Entry.ToClaim(), takenOut),
                    hold => NextUseOfHeldShip(hold, hold.Entry.FirstClaimUT),
                    hold => (place = AskPlaceOfHeldShip(hold, "held-ship-release", lookBeside: true)).Waits);
            }
            catch (Exception ex)
            {
                // Every due ship stays held and is asked again like one whose place is taken, not every frame.
                int kept = RewindVesselHold.KeepDueHoldsWaiting(currentUT);
                ParsekLog.WarnRateLimited(RewindVesselHold.Tag, "release-pass-threw|" + ex.GetType().Name,
                    $"Rescue pod release threw {ex.GetType().Name}: {ex.Message}; {kept} held ship(s) wait for the next try", 60.0);
            }
        }

        internal const string HeldShipsAskKey = "held-ships";

        /// <summary>Where the ship of <paramref name="hold"/> can stand now (<see cref="VesselSpawner.AskHeldShipPlace"/>).
        /// A question that fails is no "free": the ship waits and is asked about again.</summary>
        private static HeldShipPlace AskPlaceOfHeldShip(RewindVesselHold.Hold hold, string site, bool lookBeside)
        {
            try
            {
                return VesselSpawner.AskHeldShipPlace(hold, DamagedShipOf(hold), site, lookBeside);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(RewindVesselHold.Tag,
                    "held-place-threw|" + hold.Entry.Pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Place of held ship '{0}' pid={1} could not be asked for, it waits: {2}: {3}",
                        hold.VesselName ?? "(unnamed)", hold.Entry.Pid, ex.GetType().Name, ex.Message), 60.0);
                return new HeldShipPlace { Taken = true, Waits = true, Blocker = "(asking threw)" };
            }
        }

        // The ship was away up to the pickup or the last hit: a supply run due before that and flown
        // after the release (a jump passes both in one step) is held for it.
        internal static uint NoteHeldShipReturned(RewindVesselHold.Hold hold, uint spawnedPid)
        {
            if (spawnedPid != 0u)
                Parsek.Logistics.RouteEndpointChainHold.NoteReturnedAt(spawnedPid, hold.Entry.FirstClaimUT);
            return spawnedPid;
        }

        /// <summary>
        /// The next committed use after <paramref name="afterUT"/> of the ship <paramref name="hold"/> keeps out
        /// of the world, as a rewind to there would find it (<see cref="ScanLiveCommittedFutureUses"/>, chains first):
        /// its launch identity and root part are read from the hold's copy. Named with no crew, so the
        /// pickups out of it do not count here. Null when nothing uses it. Asked from the pickup the hold
        /// waited for, not from the clock: a time jump can pass that pickup and the next use in one step.
        /// </summary>
        internal static ReFlyHoldEntry NextUseOfHeldShip(RewindVesselHold.Hold hold, double afterUT)
        {
            uint pid = hold.Entry.Pid;
            string guid = hold.Entry.LaunchGuid;
            VesselSnapshotOps.TryReadRootPartFlightId(hold.Snapshot, out uint rootUid);
            CommittedFutureUseScan scan = ScanLiveCommittedFutureUses(
                new List<(uint pid, string guid, IList<string> crew)> { (pid, guid, null) }, null,
                new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>
                {
                    [pid] = new ReFlyInvokeHold.RootPartWitness(guid, rootUid)
                        { PieceOf = DamagedShips.ShipOfPiece(hold.Snapshot) },
                },
                afterUT, includeChains: true, changeClaims: out _);
            // A chain is keyed on the pid, which every launch of one craft shares.
            scan.ChainEntries.RemoveAll(e => VesselLaunchIdentity.GuidsConclusivelyDiffer(e.LaunchGuid, guid));
            return RewindVesselHold.Merge(scan.ChainEntries, scan.FutureEntries).Find(e => e.Pid == pid);
        }

        /// <summary>Does a flight use the ship of <paramref name="hold"/> itself after the date it waits for? It is
        /// then held on for that flight (<see cref="RewindVesselHold.HoldForLaterUses"/>).</summary>
        internal static bool IsHeldShipUsedItselfNext(RewindVesselHold.Hold hold)
        {
            ReFlyHoldEntry use = NextUseOfHeldShip(hold, hold.Entry.FirstClaimUT);
            return use != null && !string.Equals(use.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal);
        }

        /// <summary>The recording whose damaged ship <paramref name="hold"/> puts back; null for any other hold.</summary>
        internal static Recording DamagedShipOf(RewindVesselHold.Hold hold)
        {
            if (!RewindVesselHold.IsRescueHold(hold)) return null;
            Recording ship = FindEffectiveRecordingById(hold.Entry.RecordingId);
            return RewindVesselHold.IsDamageHoldOf(hold, ship) ? ship : null;
        }

        /// <summary>
        /// <see cref="RewindVesselHold.ExtendDamageHolds"/> over the live ledger. Run before a hold is read
        /// as due and before the flight scene builds the stand-in ghosts, which end at that date.
        /// </summary>
        internal static void ExtendDamageHoldsToTheLastHit()
        {
            RewindVesselHold.ExtendDamageHolds(FindEffectiveRecordingById, GhostPlaybackLogic.DamagedLaterAtUT);
        }

        // The rows name parts by the ids of the copy that was hit and by their first ones, and the held
        // copy can be from before any hit, so every hit up to now counts, not only those after its end.
        internal static ConfigNode BuildReleasedCopy(RewindVesselHold.Hold hold, double currentUT)
        {
            Recording ship = DamagedShipOf(hold);
            if (ship == null) return hold.Snapshot;
            return RewindVesselHold.BuildDamagedCopy(hold,
                EffectiveState.LostPartUidsLive(ship, double.NegativeInfinity, currentUT),
                SpawnIdentityMap.OriginalPartUid, out _);
        }

        /// <summary>
        /// The damaged ship of <paramref name="hold"/> stands in the world as <paramref name="pid"/>: its
        /// recording takes that as its spawn. The end spawn of the same recording comes due at the same
        /// moment, and its search for the ship by pid misses one that carries another pid than the
        /// recorded (a ship Parsek had put back before).
        /// </summary>
        internal static void NoteHeldShipStands(RewindVesselHold.Hold hold, uint pid, double nowUT)
        {
            if (RewindVesselHold.IsUnusedShip(hold))
            {
                NoteUnusedShipStands(hold, pid, nowUT);
                return;
            }
            Recording ship = DamagedShipOf(hold);
            bool stamped = VesselGhoster.MarkChainTipRecordingSpawned(ship, pid, "damaged ship release");
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Damaged ship stands, its recording's end spawn is settled: rec={0} pid={1} stamped={2}",
                ship?.RecordingId ?? "(none)", pid, stamped));
        }

        /// <summary>
        /// The same for a ship no flight uses, which names no recording: every saved flight of it that is over
        /// by <paramref name="nowUT"/> and would still put its ship back takes this one as its spawn. Left out,
        /// the end of that flight would put a second one into the world (the search for the ship there misses
        /// one under another pid). Returns how many took it.
        /// </summary>
        internal static int NoteUnusedShipStands(RewindVesselHold.Hold hold, uint pid, double nowUT)
        {
            int stamped = 0;
            IReadOnlyList<Recording> flights = EffectiveState.ComputeERS();
            for (int i = 0; flights != null && i < flights.Count; i++)
            {
                Recording rec = flights[i];
                if (rec == null || rec.EndUT > nowUT || !RewindVesselHold.IsHoldOfTheShipOf(hold, rec)
                    || !GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, isActiveChainMember: false,
                        treeContext: null, liveSameLaunchVesselPresent: false).needsSpawn
                    || !VesselGhoster.MarkChainTipRecordingSpawned(rec, pid, "held ship returned"))
                    continue;
                stamped++;
                ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Held ship stands again, its recording's end spawn is settled: rec={0} pid={1}", rec.RecordingId, pid));
            }
            return stamped;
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
                ReconcileRestoredWorldAfterDiscardReFly(null, cutoffUT);
                return;
            }
            // The landed world's vessels before the hold despawns any: what the rewind point held.
            var flightState = HighLogic.CurrentGame?.flightState;
            List<(uint pid, string guid)> landedVessels = flightState?.protoVessels != null
                ? CollectSurvivingVesselIdentities(flightState.protoVessels)
                : null;
            // Committed history the rewind point's quicksave does not hold (flown after it was
            // written, at an earlier game time) comes back, as after a plain rewind
            // (todo REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE). Before the hold: a recording still
            // under way at the landing is latched here, and the hold only takes a vessel whose
            // use replays.
            RewindSpawnScope.RewindMaterializePlan plan =
                ReconcileRestoredWorldAfterDiscardReFly(landedVessels, cutoffUT);
            int held = ApplyRewindVesselHolds(cutoffUT, RewindHoldSourceDiscardReFly);
            // A vessel committed history says left at or before the landing, or flew on to another
            // place, leaves the world (todo REWIND-MIRROR-VESSELS-NOT-REMOVED).
            int removed = ApplyRestoredWorldStaleVessels(
                plan?.Inventory, cutoffUT, plan?.ExemptTreeId, null,
                liveWorld: false, context: RewindSpawnScope.RestoredWorldContextDiscardReFly);
            // The vessels no recording covers: the session world's ones the rewind point lacks
            // come back, the ones that left the world leave it again (todo
            // REWIND-RESTORED-WORLD-PHASE-3 part B).
            int unrecorded = ApplyUnrecordedWorldVessels(
                cutoffUT, null, liveWorld: false, context: RewindSpawnScope.RestoredWorldContextDiscardReFly);
            ApplyRestoredWorldCarry(RewindSpawnScope.RestoredWorldContextDiscardReFly);
            if ((held > 0 || removed > 0 || unrecorded > 0) && flightState != null && flightState.protoVessels != null)
            {
                ReconcileSpawnStateAfterStrip(CollectSurvivingVesselIdentities(flightState.protoVessels), recordings);
                CrewReservationManager.RescueOrphanedCrew(flightState.protoVessels);
            }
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

        /// <summary>
        /// The restored-world stale-vessel pass (todo REWIND-MIRROR-VESSELS-NOT-REMOVED), run
        /// after the vessel holds of a plain rewind, a Discard Re-fly load and a Re-Fly start:
        /// every vessel of the loaded world that committed history the restored save does not
        /// hold says left at or before <paramref name="landingUT"/> (recovered, terminated,
        /// destroyed, docked away or docked into) is removed with no ledger row and no payout,
        /// and one a later flight the save does not hold left elsewhere (or still flies at the
        /// landing) is removed and that flight latched, so the vessel comes back through its
        /// own replay and end spawn: never two copies of one ship
        /// (<see cref="RewindSpawnScope.ResolveStaleWorldPlan"/>). <paramref name="inventory"/>
        /// is what the restored save knew; <paramref name="excludedPids"/> are never touched (a
        /// Re-Fly's re-flown and stripped vessels). <paramref name="liveWorld"/> removes a loaded
        /// vessel too (the Re-Fly start runs in a loaded flight); otherwise only the flight
        /// state entry, which is what a Space Center or editor landing reads. The kerbals of a
        /// removed vessel go back to the roster as Available (<see cref="ClaimedVesselRemoval"/>);
        /// callers run the orphaned-crew rescue and the ledger recalc after this. Returns the
        /// number of vessels removed, emptied of a rescued kerbal or stripped of lost parts. Never throws.
        /// </summary>
        internal static int ApplyRestoredWorldStaleVessels(
            RewindSpawnScope.RewindSaveInventory inventory,
            double landingUT,
            string exemptTreeId,
            ICollection<uint> excludedPids,
            bool liveWorld,
            string context)
        {
            try
            {
                var flightState = HighLogic.CurrentGame?.flightState;
                if (flightState == null || flightState.protoVessels == null)
                {
                    ParsekLog.Verbose("Rewind",
                        "Restored-world stale vessels (" + context + "): skipped (no flight state)");
                    return 0;
                }
                List<ProtoVessel> protoVessels = flightState.protoVessels;
                List<Recording> recordings = RecordingStore.CollectAllCommittedRecordings();
                List<RecordingTree> trees = VesselNameStore.GatherTrees();
                Func<uint, string, List<Recording>> legsOf = RewindSpawnScope.BuildIdentityLegLookup(
                    VesselNameStore.ResolveUniverse(trees, VesselNameStore.GatherLoose(trees)), recordings);
                var scenario = Instance;
                List<ReFlyInvokeHold.ChangeClaim> dockClaims = RewindSpawnScope.CollectStaleWorldDockClaims(
                    RecordingStore.CommittedTrees, landingUT,
                    BuildStaleWorldDockClaimantFilter(
                        object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes),
                    CollectSpaceObjectGuids(protoVessels), CollectRootPartWitnesses(protoVessels),
                    out int claimsSkipped, out int spaceObjectClaims, out int partWitnessClaims);
                ParsekLog.Verbose("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Restored-world stale vessels ({0}): dockClaims={1} claimsSkipped={2} " +
                    "spaceObjectClaims={3} partWitnessClaims={4}",
                    context, dockClaims.Count, claimsSkipped, spaceObjectClaims, partWitnessClaims));

                RewindSpawnScope.StaleWorldPlan plan = RewindSpawnScope.ResolveStaleWorldPlan(
                    CollectSurvivingVesselIdentities(protoVessels), excludedPids, legsOf, recordings,
                    landingUT, inventory,
                    EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys,
                    exemptTreeId, EffectiveState.ComputeELS(), dockClaims, context,
                    StaleWorldReplaceEndSpawnRefusal);
                int removed = ApplyStaleWorldPlan(plan, protoVessels, recordings, landingUT, liveWorld, context);
                return removed + ApplyStaleRescues(
                    protoVessels, recordings, inventory, landingUT, exemptTreeId, excludedPids, liveWorld, context)
                    + ApplyStaleDamage(
                    protoVessels, recordings, inventory, landingUT, exemptTreeId, excludedPids, liveWorld, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Rewind", "Restored-world stale vessels (" + context + ") threw (non-fatal): " +
                    ex.GetType().Name + ": " + ex.Message);
                return 0;
            }
        }

        /// <summary>
        /// The other half of the stale-vessel pass (todo REWIND-STALE-WORLD-RESCUE-BEFORE-LANDING):
        /// a stranded pod the restored save holds whose kerbal a flight the save does not know
        /// picked up at or before the landing. No recording says the pod left (it did not), so
        /// the pass above keeps it as saved, with the kerbal aboard, while the rescuer's own end
        /// spawn has to leave him out. He is taken out of it here, as the rescue pickup hold's
        /// release does for a pickup after the landing. A kerbal stranded on EVA IS his vessel,
        /// so that one is removed. Runs after the plan's removals. Returns the vessels changed.
        /// </summary>
        private static int ApplyStaleRescues(
            List<ProtoVessel> protoVessels, IReadOnlyList<Recording> recordings,
            RewindSpawnScope.RewindSaveInventory inventory, double landingUT, string exemptTreeId,
            ICollection<uint> excludedPids, bool liveWorld, string context)
        {
            var scenario = Instance;
            Func<string, bool> skip = BuildStaleWorldDockClaimantFilter(
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes);
            List<RewindSpawnScope.StaleRescue> rescues = RewindSpawnScope.ResolveStaleRescues(
                ReadVesselCrews(protoVessels), EffectiveState.ComputeELS(), recordings, landingUT, inventory,
                EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys, skip,
                exemptTreeId, excludedPids, context);
            int changed = 0;
            for (int i = 0; i < rescues.Count; i++)
            {
                RewindSpawnScope.StaleRescue r = rescues[i];
                int index = FindHeldProtoVesselIndex(protoVessels, r.Pid, r.Guid);
                if (index < 0)
                    continue;
                ProtoVessel proto = protoVessels[index];
                Vessel live = liveWorld ? FindLiveStaleWorldVessel(r.Pid, r.Guid) : null;
                if (proto.vesselType == VesselType.EVA)
                {
                    ClaimedVesselRemoval.Remove(
                        new LiveClaimedVesselRemovalTarget(live, proto, protoVessels),
                        "restored-world-rescued-eva " + context);
                    changed++;
                }
                else if (ClaimedVesselRemoval.ReleaseRescuedCrew(
                             live, proto, r.Kerbals, "restored-world-rescued " + context) > 0)
                {
                    changed++;
                }
            }
            return changed;
        }

        /// <summary>
        /// The damage half of the stale-vessel pass (flight recorder design 12.9.6): a ship the restored
        /// save still holds whole although a flight that save does not know took parts off it at or before
        /// the landing (<see cref="RewindSpawnScope.ResolveStaleDamage"/>). The saved ship is rebuilt
        /// without them at the same place in the vessel list, which stock indexes for the focus. In a live
        /// world (a Re-Fly start) the vessel is taken out and put back with its own identity instead. A
        /// ship that lacks the parts already is left alone, so a second pass changes nothing. Returns the
        /// vessels changed.
        /// </summary>
        private static int ApplyStaleDamage(
            List<ProtoVessel> protoVessels, IReadOnlyList<Recording> recordings,
            RewindSpawnScope.RewindSaveInventory inventory, double landingUT, string exemptTreeId,
            ICollection<uint> excludedPids, bool liveWorld, string context)
        {
            var scenario = Instance;
            Func<string, bool> skip = BuildStaleWorldDockClaimantFilter(
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes);
            List<RewindSpawnScope.StaleDamage> hits = RewindSpawnScope.ResolveStaleDamage(
                CollectSurvivingVesselIdentities(protoVessels), EffectiveState.ComputeELS(), recordings,
                landingUT, inventory, EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys,
                skip, exemptTreeId, excludedPids, context);
            int changed = 0;
            for (int i = 0; i < hits.Count; i++)
            {
                // One ship that cannot be rebuilt must not cost the caller the count of the others.
                try
                {
                    if (StripStaleDamagedShip(protoVessels, hits[i], liveWorld, context))
                        changed++;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("Rewind", string.Format(CultureInfo.InvariantCulture,
                        "Restored-world damaged ship ({0}) stays as saved: pid={1} rec={2} {3}: {4}",
                        context, hits[i].Pid, hits[i].RecordingId, ex.GetType().Name, ex.Message));
                }
            }
            return changed;
        }

        private static bool StripStaleDamagedShip(
            List<ProtoVessel> protoVessels, RewindSpawnScope.StaleDamage damage, bool liveWorld, string context)
        {
            int index = FindHeldProtoVesselIndex(protoVessels, damage.Pid, damage.Guid);
            if (index < 0)
                return false;
            ProtoVessel proto = protoVessels[index];
            var whole = new ConfigNode("VESSEL");
            proto.Save(whole);
            ConfigNode stripped = RewindSpawnScope.StripStaleDamage(
                whole, damage, SpawnIdentityMap.OriginalPartUid, context, out int removed);
            if (removed == 0)
                return false;
            Vessel live = liveWorld ? FindLiveStaleWorldVessel(damage.Pid, damage.Guid) : null;
            if (live == null)
            {
                protoVessels[index] = new ProtoVessel(stripped, HighLogic.CurrentGame);
                return true;
            }
            // Frozen kerbals of an unloaded copy are kept outside its seats.
            FrozenCrewReader.Capture(whole, context);
            FrozenCrewReader.Capture(stripped, context);
            ClaimedVesselRemoval.Remove(
                new LiveClaimedVesselRemovalTarget(live, proto, protoVessels), "restored-world-damaged " + context);
            uint pid = VesselSpawner.RespawnVessel(stripped, null, preserveIdentity: true, stayedInWorld: true);
            bool backWhole = pid == 0u;
            if (backWhole)
                pid = VesselSpawner.RespawnVessel(whole, null, preserveIdentity: true, stayedInWorld: true);
            string line = string.Format(CultureInfo.InvariantCulture,
                "Restored-world damaged ship ({0}) put back in the live world: pid={1} spawnedPid={2} whole={3}",
                context, damage.Pid, pid, backWhole);
            if (backWhole)
                ParsekLog.Warn("Rewind", line);
            else
                ParsekLog.Info("Rewind", line);
            return true;
        }

        /// <summary>
        /// Applies <paramref name="plan"/> to the loaded world: removes each Left / Replace
        /// vessel (<see cref="ClaimedVesselRemoval"/>, crew back to the roster, no ledger row),
        /// and, only after its vessel is gone, latches each Replace decision's recordings into
        /// replay scope with their spawn state cleared, so the end spawn runs at its end. A
        /// vessel not found or not removed keeps its recording unlatched (never two copies).
        /// Logs one summary line. Returns the number removed.
        /// </summary>
        private static int ApplyStaleWorldPlan(
            RewindSpawnScope.StaleWorldPlan plan,
            List<ProtoVessel> protoVessels,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            bool liveWorld,
            string context)
        {
            HashSet<string> latch = ApplyStaleWorldDecisions(
                plan.Decisions,
                d => FindHeldProtoVesselIndex(protoVessels, d.Pid, d.Guid),
                (d, index) =>
                {
                    ProtoVessel proto = protoVessels[index];
                    Vessel live = liveWorld ? FindLiveStaleWorldVessel(d.Pid, d.Guid) : null;
                    return ClaimedVesselRemoval.Remove(
                        new LiveClaimedVesselRemovalTarget(live, proto, protoVessels),
                        "restored-world-stale " + context).ReleasedCrew;
                },
                context,
                out StaleWorldApplyCounts counts);
            int removed = counts.Removed, notInWorld = counts.NotInWorld;
            int removeFailed = counts.RemoveFailed, crewReleased = counts.CrewReleased;

            int reset = 0;
            if (latch.Count > 0 && recordings != null)
            {
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || !latch.Contains(rec.RecordingId)
                        || !HasTransientSpawnState(rec))
                        continue;
                    rec.ClearTransientSpawnState();
                    TerminalOrbitSpawnSafety.Clear(rec);
                    reset++;
                }
                LatchRewindMaterializedHistory(latch, context);
            }

            ParsekLog.Info("Rewind", string.Format(CultureInfo.InvariantCulture,
                "Restored-world stale vessels ({0}): landingUT={1} examined={2} unmatched={3} leftToHolds={4} " +
                "left={5} replaced={6} leftPredicted={7} keptRefused={8} removed={9} notInWorld={10} " +
                "removeFailed={11} crewReleased={12} latched={13} spawnStateReset={14}",
                context, landingUT.ToString("F1", CultureInfo.InvariantCulture), plan.Examined, plan.Unmatched,
                plan.LeftToHolds, plan.Left, plan.Replaced, plan.LeftPredicted, plan.KeptRefused,
                removed, notInWorld, removeFailed, crewReleased, latch.Count, reset));
            return removed;
        }

        /// <summary>What <see cref="ApplyStaleWorldDecisions"/> did.</summary>
        internal struct StaleWorldApplyCounts
        {
            public int Removed;
            public int NotInWorld;
            public int RemoveFailed;
            public int CrewReleased;
        }

        /// <summary>
        /// Pure over its delegates: removes each Left / Replace vessel (<paramref name="findIndex"/>
        /// answers its flight-state index, -1 when absent; <paramref name="remove"/> removes it and
        /// answers the crew released, throwing on a failure) and returns the recording ids to latch:
        /// a Replace decision's <c>LatchIds</c>, only once its vessel is gone. A vessel not in the
        /// world, or whose removal threw, latches nothing (never two copies).
        /// </summary>
        internal static HashSet<string> ApplyStaleWorldDecisions(
            IList<RewindSpawnScope.StaleWorldDecision> decisions,
            Func<RewindSpawnScope.StaleWorldDecision, int> findIndex,
            Func<RewindSpawnScope.StaleWorldDecision, int, int> remove,
            string context,
            out StaleWorldApplyCounts counts)
        {
            counts = default(StaleWorldApplyCounts);
            var latch = new HashSet<string>(StringComparer.Ordinal);
            if (decisions == null)
                return latch;
            for (int i = 0; i < decisions.Count; i++)
            {
                RewindSpawnScope.StaleWorldDecision d = decisions[i];
                if (d == null)
                    continue;
                if (d.Verdict != RewindSpawnScope.StaleWorldVerdict.Left
                    && d.Verdict != RewindSpawnScope.StaleWorldVerdict.Replace)
                    continue;
                int index = findIndex(d);
                if (index < 0)
                {
                    counts.NotInWorld++;
                    ParsekLog.Info("Rewind", string.Format(CultureInfo.InvariantCulture,
                        "Restored-world stale vessel ({0}): pid={1} guid={2} not in the flight state; nothing removed",
                        context, d.Pid, d.Guid ?? "<none>"));
                    continue;
                }
                try
                {
                    counts.CrewReleased += remove(d, index);
                    counts.Removed++;
                }
                catch (Exception ex)
                {
                    counts.RemoveFailed++;
                    ParsekLog.Warn("Rewind", string.Format(CultureInfo.InvariantCulture,
                        "Restored-world stale vessel ({0}): removing pid={1} threw {2}: {3}; kept, " +
                        "its later recording is not latched", context, d.Pid, ex.GetType().Name, ex.Message));
                    continue;
                }
                if (d.Verdict != RewindSpawnScope.StaleWorldVerdict.Replace)
                    continue;
                foreach (string id in d.LatchIds)
                    latch.Add(id);
            }
            return latch;
        }

        /// <summary>
        /// The claimants whose docks the stale-world pass does not read, the same set the
        /// Re-Fly start hold skips: a claimant a supersede row replaced, and one inside the
        /// active Re-Fly session's suppressed subtree (<see cref="SessionSuppressionState.IsSuppressed"/>),
        /// whose flight the attempt may re-fly.
        /// </summary>
        internal static Func<string, bool> BuildStaleWorldDockClaimantFilter(
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            Dictionary<string, string> superseded = GhostChainWalker.BuildSupersededClaimantMap(supersedes);
            return id => superseded.ContainsKey(id) || SessionSuppressionState.IsSuppressed(id);
        }

        /// <summary>
        /// The end-spawn gates of <see cref="GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/>
        /// and the end-of-flight launch-site retirement that the stale-world classifier's pure
        /// checks do not read (<see cref="RewindSpawnScope.ClassifyStaleWorldVessel"/>): a
        /// destroyed spawn, the #573 rewind-target block (read with the old copy still present,
        /// so it blocks wherever it can), no vessel snapshot (re-hydrated from the sidecar as the
        /// spawn does), the chain and tree shape and the stock debris setting, the ending and the
        /// snapshot situation, and a flight that ended parked on a launch site. The transient
        /// spawn state (already spawned, abandoned, debris gone) is not read: the Replace clears
        /// it when it latches the recording. Returns the refusal reason, or null when the end
        /// spawn would run; then, and only then, the old copy is replaced.
        /// </summary>
        internal static string StaleWorldReplaceEndSpawnRefusal(Recording rec)
        {
            if (rec == null)
                return "no recording";
            if (rec.VesselDestroyed)
                return "vessel destroyed";
            string reason;
            if (GhostPlaybackLogic.ShouldBlockSpawnForRewindSuppression(
                    rec, liveSameLaunchVesselPresent: true, out reason))
                return reason;
            if (rec.VesselSnapshot == null && !RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec))
                return "no vessel snapshot";
            if (GhostPlaybackLogic.TryRejectSpawnForTreeShape(
                    rec, isActiveChainMember: false, FindCommittedTreeById(rec.TreeId), out reason))
                return reason;
            if (GhostPlaybackLogic.TryRejectSpawnForTerminalAndSituation(rec, out reason))
                return reason;
            if (VesselSpawner.EvaluateKscEndOfFlightRetirement(rec).Zone != KscExclusionZone.None)
                return "ended parked on a launch site (end-of-flight retirement)";
            return null;
        }

        private static RecordingTree FindCommittedTreeById(string treeId)
        {
            if (string.IsNullOrEmpty(treeId))
                return null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    return trees[i];
            return null;
        }

        /// <summary>The loaded vessel of a stale-world decision, only when its launch guid does not conclusively differ.</summary>
        private static Vessel FindLiveStaleWorldVessel(uint pid, string guid)
        {
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            if (v == null)
                return null;
            string normalized = VesselLaunchIdentity.NormalizeGuid(guid);
            if (normalized != null && v.id != Guid.Empty
                && !string.Equals(v.id.ToString("N"), normalized, StringComparison.OrdinalIgnoreCase))
                return null;
            return v;
        }
    }
}
