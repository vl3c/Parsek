using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Patches
{
    /// <summary>
    /// Whether a station / base / satellite contract's missing target is only away from the world
    /// because the timeline has not brought it back yet (todo
    /// CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND). After a rewind the ledger restores the contract
    /// at its accept time, while its vessel may still be a ghost: its recorded flight has not
    /// ended, its end is reached but no scene that spawns it has been loaded (an orbiting vessel
    /// is not spawned at the Space Center), or a later committed flight claims it and only that
    /// flight's tip brings it back. Stock would fail the contract in each case.
    /// A vessel the player really lost is no hold: its recording (or the tip that claims it) has
    /// spawned, ended destroyed or recovered, or will never be spawned again.
    /// </summary>
    internal static class ContractTargetHold
    {
        /// <summary>
        /// Null when nothing brings the vessel back, else why it is held (a log token). Pure.
        /// <paramref name="identity"/> is every guid that names the target;
        /// <paramref name="stillSpawns"/> answers for a recording whose end is past.
        /// </summary>
        internal static string Decide(ICollection<string> identity, IEnumerable<GhostChain> chains,
            IEnumerable<GhostChain> pendingChains, IEnumerable<Recording> recordings, double nowUT,
            Func<Recording, bool> stillSpawns)
        {
            if (identity == null || identity.Count == 0)
                return null;
            if (Claims(chains, identity, c => nowUT < c.SpawnUT, out string tip)
                || Claims(pendingChains, identity, c => true, out tip))
                return "claimed-by-tip:" + tip;
            if (recordings == null)
                return null;
            // A claim whose spawn time is past still holds until its tip has spawned: a tip in
            // orbit waits for a scene that can spawn it.
            var dueTips = new HashSet<string>(StringComparer.Ordinal);
            CollectDueTips(chains, identity, nowUT, dueTips);
            foreach (Recording rec in recordings)
            {
                if (rec != null && rec.RecordingId != null && dueTips.Contains(rec.RecordingId)
                    && stillSpawns != null && stillSpawns(rec))
                    return "claimed-by-tip:" + rec.RecordingId;
                string guid = rec == null ? null : VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid);
                if (guid == null || !identity.Contains(guid))
                    continue;
                if (nowUT < rec.EndUT)
                    return "still-replaying:" + rec.RecordingId;
                if (stillSpawns != null && stillSpawns(rec))
                    return "not-spawned-yet:" + rec.RecordingId;
            }
            return null;
        }

        private static void CollectDueTips(IEnumerable<GhostChain> chains, ICollection<string> identity,
            double nowUT, HashSet<string> tips)
        {
            if (chains == null)
                return;
            foreach (GhostChain chain in chains)
            {
                if (chain != null && chain.TipRecordingId != null
                    && Claims(new[] { chain }, identity, c => nowUT >= c.SpawnUT, out _))
                    tips.Add(chain.TipRecordingId);
            }
        }

        /// <summary>
        /// Whether a recording whose end is past still owes its vessel to the world: the spawn
        /// decision of the spawning scenes (the rewind lift and the chain hold-back included),
        /// without their "not in this scene" deferrals. A spawn given up for good
        /// (<see cref="GhostPlaybackLogic.IsSpawnSettledUnspawnable"/>: latched as unsafe, which the
        /// death of a spawned vessel also sets, or out of attempts) owes nothing.
        /// </summary>
        internal static bool StillOwesItsVessel(Recording rec, Dictionary<uint, GhostChain> chains,
            Func<Recording, bool> liveLaunchPresent)
        {
            if (rec == null || GhostPlaybackLogic.IsSpawnSettledUnspawnable(rec)
                || RecordingChainQueries.IsChainMidSegment(rec))
                return false;
            return GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, isActiveChainMember: false,
                    treeContext: null, liveLaunchPresent(rec)).needsSpawn
                && !GhostPlaybackLogic.ShouldSuppressSpawnForChain(chains, rec).suppressed;
        }

        private static bool Claims(IEnumerable<GhostChain> chains, ICollection<string> identity,
            Func<GhostChain, bool> stillAhead, out string tip)
        {
            tip = null;
            if (chains == null)
                return false;
            foreach (GhostChain chain in chains)
            {
                if (chain == null || chain.IsTerminated || !stillAhead(chain))
                    continue;
                foreach (ChainClaimedVessel held in chain.HeldBackVessels())
                {
                    string guid = VesselLaunchIdentity.KnownGuidOrNull(held.LaunchGuid);
                    if (guid == null || !identity.Contains(guid))
                        continue;
                    tip = chain.TipRecordingId ?? "(none)";
                    return true;
                }
            }
            return false;
        }

        /// <summary>The live answer. A failure to read the timeline is logged and holds nothing.</summary>
        internal static string DecideLive(string targetGuid)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(targetGuid);
            if (known == null)
                return null;
            try
            {
                var identity = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { known };
                foreach (string g in SpawnIdentityMap.SameVesselGuids(known)) identity.Add(g);
                List<RecordingTree> trees = RecordingStore.CommittedTrees;
                // The walker ignores its UT argument; the spawn-UT test is applied per chain.
                Dictionary<uint, GhostChain> chains = trees == null || trees.Count == 0
                    ? null : GhostChainWalker.ComputeAllGhostChains(trees, 0.0);
                return Decide(identity, chains?.Values, ParsekFlight.Instance?.ActiveGhostChains?.Values,
                    EffectiveState.ComputeERS(), Planetarium.GetUniversalTime(),
                    rec => StillOwesItsVessel(rec, chains,
                        GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ContractVesselIdentity.Tag, "Contract target hold not decided for "
                    + known + ": " + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }
    }
}
