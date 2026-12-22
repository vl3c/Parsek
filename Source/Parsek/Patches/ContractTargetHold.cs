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
    /// A vessel the player really lost is no hold: its recording has spawned, or ended destroyed
    /// or recovered, and no committed flight claims it.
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
            foreach (Recording rec in recordings)
            {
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
                    rec => GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, isActiveChainMember: false).needsSpawn);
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
