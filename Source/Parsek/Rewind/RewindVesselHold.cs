using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The plain rewind's vessel hold (todos REWIND-LEAVES-VESSELS-WITH-A-COMMITTED-FUTURE-LIVE and
    /// CLAIMED-VESSEL-DESPAWN-AT-REWIND-OUTSIDE-FLIGHT; rewind design 10.13, flight recorder
    /// design 12.5 / 20.3). A Rewind-to-Launch lands in the rewind save's world, which holds
    /// every vessel that was live at the rewind UT. A vessel the committed future uses after
    /// that UT (a ghost chain claims it, a committed recording of its launch flies or recovers
    /// it, a committed dock or board changes it) is held back at the rewind in every scene, as
    /// a Re-Fly invoke holds it (<see cref="ReFlyInvokeHold"/>): its ProtoVessel leaves the
    /// rewind's flightState before any scene sees it (its crew go Available through the
    /// rewind's orphaned-crew rescue), the committed recording plays it as a ghost from its
    /// first claim, and its end spawn (or the chain tip) brings it back. A vessel the committed
    /// future recovers or destroys does not come back.
    ///
    /// <para>
    /// The holds are kept here, with the rewind save's copy of each vessel, and saved in the
    /// Parsek scenario node (<see cref="NodeName"/>), so the flight scene draws each held
    /// vessel's hold ghost in its rewind-time shape until its first claim, across scene changes
    /// and save loads. The Tracking Station and the flight map show it from the same copy (owner
    /// 2026-12-29 and 2026-12-30, GhostMapPresence.HeldShips.cs); the Space Center shows nothing for it until
    /// the committed recording's own ghost appears.
    /// </para>
    ///
    /// <para>
    /// Identity follows the Re-Fly hold: a chain claim matches the chain's pid (a folded claim
    /// also its launch guid, <c>ParsekFlight.SelectChainPidsToGhost</c>); a flies / recovers /
    /// changes claim needs POSITIVE launch identity (pid equal, both launch guids known and
    /// equal), so a relaunch of the same craft is never held.
    /// </para>
    /// </summary>
    internal static partial class RewindVesselHold
    {
        internal const string Tag = "RewindHold";
        internal const string EvidenceChain = "chain";
        internal const string NodeName = "REWIND_VESSEL_HOLDS";
        internal const string HoldNodeName = "HOLD";
        internal const string SnapshotNodeName = "VESSEL";
        internal const string RevertLaunchNodeName = "REVERT_LAUNCH";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>One held vessel: the hold decision plus the rewind save's copy of it.</summary>
        internal sealed class Hold
        {
            public ReFlyHoldEntry Entry;
            public string VesselName;
            public ConfigNode Snapshot;
            /// <summary>Due, but its ship has parts this install lacks. Not saved: a game start
            /// is what can bring parts, and it asks again.</summary>
            public bool WaitsForParts;
            /// <summary>Due, but something stands in its place. Saved: a landed save written in the meantime
            /// lacks the ship although its date has passed (<see cref="IsCarriedRescueHold"/>).</summary>
            public bool WaitsForPlace;
            /// <summary>The clock when the ship was taken out of the world (NaN in a hold of an
            /// older build): it existed then.</summary>
            public double HeldAtUT = double.NaN;
            /// <summary>Read from a node only: the landed save's own hold (<see cref="LandedSaveHoldKey"/>).</summary>
            public bool InLandedSave;
            /// <summary>Not saved: brought over a load (<see cref="CarryHolds"/>) and not yet checked
            /// against the saved flights.</summary>
            public bool Carried;
            /// <summary>The ships that stood or flew near it in the world it was taken out of (<see cref="NoteBeside"/>):
            /// no obstacle for it while they have not moved. Empty in a hold of an older build.</summary>
            public List<CapturedWorldVessel> Beside = new List<CapturedWorldVessel>();
        }

        private static readonly List<Hold> holds = new List<Hold>();

        /// <summary>
        /// The launch vessel of a stock revert (the pad vessel after a Revert to Launch) and the
        /// committed recordings whose uses of it that revert skipped: the reverted flight's own
        /// recordings fly the same launch later, but the revert handed that vessel back to the
        /// player, so those claims hold and grey nothing. The scope is the recordings themselves
        /// (<see cref="RecordingIds"/>) and their optimizer pieces (<see cref="Chains"/>: an
        /// optimizer split keeps the head's id and puts both halves on one chain, a merge keeps
        /// the earlier piece of a chain). Any other claim on the vessel, a later flight of it in
        /// the same tree (a switch continuation is a new recording on no chain) included, still
        /// holds it.
        /// </summary>
        internal sealed class RevertLaunch
        {
            public uint Pid;
            public string Guid;
            public List<string> RecordingIds = new List<string>();
            public List<RevertLaunchChain> Chains = new List<RevertLaunchChain>();
        }

        /// <summary>One optimizer chain of a revert launch's own recordings (tree id + chain id).</summary>
        internal sealed class RevertLaunchChain
        {
            public string TreeId;
            public string ChainId;
        }

        internal const string RevertLaunchChainNodeName = "CHAIN";

        private static readonly List<RevertLaunch> revertLaunches = new List<RevertLaunch>();

        /// <summary>The stock revert launch vessels the hold and GC-2 leave alone (saved with the holds).</summary>
        internal static IReadOnlyList<RevertLaunch> RevertLaunches => revertLaunches;

        /// <summary>The live holds of the last plain rewind (empty when none).</summary>
        internal static IReadOnlyList<Hold> Holds => holds;

        /// <summary>Replaces the held set with <paramref name="next"/> (a rewind's own holds, or a save's).</summary>
        internal static void Replace(IList<Hold> next, string reason)
        {
            int before = holds.Count;
            holds.Clear();
            if (next != null)
            {
                for (int i = 0; i < next.Count; i++)
                {
                    if (next[i]?.Entry != null && next[i].Entry.Pid != 0u)
                        holds.Add(next[i]);
                }
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Rewind vessel holds replaced: before={0} after={1} reason={2}",
                before, holds.Count, reason ?? "unspecified"));
        }

        /// <summary>Drops every hold (a Re-Fly start, whose own invoke holds take over).</summary>
        internal static void Clear(string reason)
        {
            if (holds.Count == 0)
                return;
            int before = holds.Count;
            holds.Clear();
            ParsekLog.Info(Tag, string.Format(ic,
                "Rewind vessel holds cleared: dropped={0} reason={1}", before, reason ?? "unspecified"));
        }

        /// <summary>
        /// Drops the hold of <paramref name="pid"/> (a rescue pod released as its derelict,
        /// <see cref="ReleaseDueRescuePods"/>). Returns whether one was dropped.
        /// </summary>
        internal static bool Remove(uint pid, string reason)
        {
            for (int i = 0; i < holds.Count; i++)
            {
                if (holds[i]?.Entry == null || holds[i].Entry.Pid != pid) continue;
                holds.RemoveAt(i);
                ParsekLog.Info(Tag, string.Format(ic,
                    "Rewind vessel hold dropped: pid={0} remaining={1} reason={2}",
                    pid, holds.Count, reason ?? "unspecified"));
                return true;
            }
            return false;
        }

        internal static void ResetForTesting()
        {
            holds.Clear();
            revertLaunches.Clear();
            BodyRadiusForTesting = null;
            WorldNowForTesting = null;
        }

        /// <summary>
        /// Pure: the same held vessel. Pid equal, and the launch guids do not conclusively differ
        /// (a known guid on both sides must match; an unknown one falls back to the pid).
        /// </summary>
        internal static bool IsSameHeldVessel(uint pidA, string guidA, uint pidB, string guidB)
        {
            return pidA != 0u && pidA == pidB
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(guidA, guidB);
        }

        /// <summary>
        /// Records the launch vessel of a stock revert (pid AND a known launch guid; a vessel
        /// with no guid cannot be told from a relaunch of the same craft, so it is not recorded)
        /// with the claiming recordings the revert handed back (<paramref name="claimants"/>:
        /// each one's id, and its tree + chain when it is on a chain), merged into an existing
        /// record of the same vessel. Returns how many recording ids were new.
        /// </summary>
        internal static int AddRevertLaunch(uint pid, string guid, IList<Recording> claimants, string reason)
        {
            string g = VesselLaunchIdentity.NormalizeGuid(guid);
            int count = 0;
            if (claimants != null)
                for (int i = 0; i < claimants.Count; i++)
                    if (claimants[i] != null && !string.IsNullOrEmpty(claimants[i].RecordingId)) count++;
            if (pid == 0u || g == null || count == 0)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Revert launch vessel not recorded: pid={0} guid={1} claimants={2} (needs all three) reason={3}",
                    pid, guid ?? "(none)", count, reason ?? "unspecified"));
                return 0;
            }
            RevertLaunch r = FindRevertLaunch(pid, g, revertLaunches);
            if (r == null)
            {
                r = new RevertLaunch { Pid = pid, Guid = g };
                revertLaunches.Add(r);
            }
            int added = 0;
            for (int i = 0; i < claimants.Count; i++)
            {
                Recording rec = claimants[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (!r.RecordingIds.Contains(rec.RecordingId))
                {
                    r.RecordingIds.Add(rec.RecordingId);
                    added++;
                }
                AddChain(r, rec.TreeId, rec.ChainId);
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Revert launch vessel recorded: pid={0} guid={1} recordings={2} chains={3} newRecordings={4} records={5} reason={6}",
                pid, g, string.Join(",", r.RecordingIds.ToArray()), r.Chains.Count, added, revertLaunches.Count,
                reason ?? "unspecified"));
            return added;
        }

        private static void AddChain(RevertLaunch r, string treeId, string chainId)
        {
            if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(chainId)) return;
            for (int c = 0; c < r.Chains.Count; c++)
                if (r.Chains[c] != null
                    && string.Equals(r.Chains[c].TreeId, treeId, StringComparison.Ordinal)
                    && string.Equals(r.Chains[c].ChainId, chainId, StringComparison.Ordinal))
                    return;
            r.Chains.Add(new RevertLaunchChain { TreeId = treeId, ChainId = chainId });
        }

        /// <summary>Replaces the recorded revert launch vessels (a load's own, or none).</summary>
        internal static void ReplaceRevertLaunches(IList<RevertLaunch> next, string reason)
        {
            int before = revertLaunches.Count;
            revertLaunches.Clear();
            if (next != null)
            {
                for (int i = 0; i < next.Count; i++)
                {
                    RevertLaunch r = next[i];
                    string g = VesselLaunchIdentity.NormalizeGuid(r?.Guid);
                    if (r == null || r.Pid == 0u || g == null || r.RecordingIds == null || r.RecordingIds.Count == 0)
                        continue;
                    RevertLaunch into = FindRevertLaunch(r.Pid, g, revertLaunches);
                    if (into == null)
                    {
                        into = new RevertLaunch { Pid = r.Pid, Guid = g };
                        revertLaunches.Add(into);
                    }
                    for (int t = 0; t < r.RecordingIds.Count; t++)
                        if (!string.IsNullOrEmpty(r.RecordingIds[t]) && !into.RecordingIds.Contains(r.RecordingIds[t]))
                            into.RecordingIds.Add(r.RecordingIds[t]);
                    if (r.Chains != null)
                        for (int c = 0; c < r.Chains.Count; c++)
                            if (r.Chains[c] != null)
                                AddChain(into, r.Chains[c].TreeId, r.Chains[c].ChainId);
                }
            }
            if (before != 0 || revertLaunches.Count != 0)
                ParsekLog.Info(Tag, string.Format(ic,
                    "Revert launch vessels replaced: before={0} after={1} reason={2}",
                    before, revertLaunches.Count, reason ?? "unspecified"));
        }

        /// <summary>
        /// Pure: the record of (<paramref name="pid"/>, <paramref name="guid"/>) in
        /// <paramref name="launches"/>, or null. Positive identity only: pid equal and both
        /// launch guids known and equal, so a relaunch of the same craft (craft-baked pid, fresh
        /// guid) is not it.
        /// </summary>
        internal static RevertLaunch FindRevertLaunch(uint pid, string guid, IReadOnlyList<RevertLaunch> launches)
        {
            if (launches == null) return null;
            for (int i = 0; i < launches.Count; i++)
            {
                if (launches[i] != null && IsRevertLaunchVessel(pid, guid, launches[i].Pid, launches[i].Guid))
                    return launches[i];
            }
            return null;
        }

        /// <summary>
        /// Pure: is the claim of recording <paramref name="claimant"/> on vessel
        /// (<paramref name="pid"/>, <paramref name="guid"/>) one a stock revert handed back? Only
        /// when that vessel is a recorded revert launch and the claimant is one of the record's
        /// recordings or an optimizer piece of one: its tree + chain is a recorded chain, or the
        /// chain a recorded recording is on now (<paramref name="recordingById"/>; a split after
        /// the revert gives a chainless head its first chain). A recording on no chain matches by
        /// id only.
        /// </summary>
        internal static bool IsRevertLaunchClaim(
            uint pid, string guid, Recording claimant, IReadOnlyList<RevertLaunch> launches,
            Func<string, Recording> recordingById)
        {
            if (claimant == null || string.IsNullOrEmpty(claimant.RecordingId)) return false;
            RevertLaunch r = FindRevertLaunch(pid, guid, launches);
            if (r == null) return false;
            if (r.RecordingIds != null && r.RecordingIds.Contains(claimant.RecordingId)) return true;
            if (string.IsNullOrEmpty(claimant.ChainId) || string.IsNullOrEmpty(claimant.TreeId)) return false;
            if (r.Chains != null)
                for (int c = 0; c < r.Chains.Count; c++)
                    if (r.Chains[c] != null
                        && string.Equals(r.Chains[c].TreeId, claimant.TreeId, StringComparison.Ordinal)
                        && string.Equals(r.Chains[c].ChainId, claimant.ChainId, StringComparison.Ordinal))
                        return true;
            if (recordingById != null && r.RecordingIds != null)
            {
                for (int i = 0; i < r.RecordingIds.Count; i++)
                {
                    Recording own = recordingById(r.RecordingIds[i]);
                    if (own != null && !string.IsNullOrEmpty(own.ChainId)
                        && string.Equals(own.TreeId, claimant.TreeId, StringComparison.Ordinal)
                        && string.Equals(own.ChainId, claimant.ChainId, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Adds every hold of <paramref name="more"/> no hold carries yet (the same pid, with the
        /// launch guids not conclusively different, <see cref="IsSameHeldVessel"/>), keeping the
        /// held set (a stock revert's holds join those of the last rewind, whose vessels the
        /// reverted world no longer has). Returns how many were added.
        /// </summary>
        internal static int AddHolds(IList<Hold> more, string reason)
        {
            if (more == null || more.Count == 0)
                return 0;
            int before = holds.Count;
            int added = 0;
            for (int i = 0; i < more.Count; i++)
            {
                Hold h = more[i];
                if (h?.Entry == null || h.Entry.Pid == 0u) continue;
                bool present = false;
                for (int j = 0; j < holds.Count; j++)
                {
                    if (holds[j]?.Entry != null
                        && IsSameHeldVessel(holds[j].Entry.Pid, holds[j].Entry.LaunchGuid,
                            h.Entry.Pid, h.Entry.LaunchGuid))
                    {
                        present = true;
                        break;
                    }
                }
                if (present) continue;
                holds.Add(h);
                added++;
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Rewind vessel holds added: before={0} added={1} after={2} reason={3}",
                before, added, holds.Count, reason ?? "unspecified"));
            return added;
        }

        /// <summary>
        /// Pure: the future uses a stock revert holds (rewind design 1.8 rule 5). Left out: the
        /// reverted flight's own launch vessel (<paramref name="launchVesselPid"/> with a launch
        /// guid known and equal to <paramref name="launchVesselGuid"/>, the scene-entry vessel;
        /// after a Revert to Launch it is the pad vessel, which intentionally shares pid and guid
        /// with that flight's committed launch, and a Revert to the editor has no such vessel; an
        /// earlier revert's own claims were already dropped by the scan), a vessel a chain claims
        /// (<paramref name="chainEntries"/>: the flight load's chain feed holds it, as it did
        /// before), and a vessel already held (<paramref name="existing"/>, the same pid with the
        /// launch guids not conclusively different). <paramref name="worldGuidOf"/> answers a
        /// pid's launch guid in the reverted world.
        /// </summary>
        internal static List<ReFlyHoldEntry> SelectStockRevertHoldEntries(
            IList<ReFlyHoldEntry> futureEntries,
            IList<ReFlyHoldEntry> chainEntries,
            IReadOnlyList<Hold> existing,
            uint launchVesselPid,
            string launchVesselGuid,
            Func<uint, string> worldGuidOf,
            out int launchVesselSkipped,
            out int chainSkipped,
            out int alreadyHeld)
        {
            launchVesselSkipped = 0;
            chainSkipped = 0;
            alreadyHeld = 0;
            var result = new List<ReFlyHoldEntry>();
            if (futureEntries == null)
                return result;
            var chainPids = new HashSet<uint>();
            if (chainEntries != null)
                for (int i = 0; i < chainEntries.Count; i++)
                    if (chainEntries[i] != null) chainPids.Add(chainEntries[i].Pid);
            for (int i = 0; i < futureEntries.Count; i++)
            {
                ReFlyHoldEntry e = futureEntries[i];
                if (e == null || e.Pid == 0u) continue;
                string guid = worldGuidOf != null ? worldGuidOf(e.Pid) : null;
                if (guid == null) guid = e.LaunchGuid;
                if (IsRevertLaunchVessel(e.Pid, guid, launchVesselPid, launchVesselGuid))
                {
                    launchVesselSkipped++;
                    continue;
                }
                if (chainPids.Contains(e.Pid))
                {
                    chainSkipped++;
                    continue;
                }
                bool held = false;
                if (existing != null)
                {
                    for (int h = 0; h < existing.Count; h++)
                    {
                        ReFlyHoldEntry x = existing[h]?.Entry;
                        if (x != null && IsSameHeldVessel(x.Pid, x.LaunchGuid, e.Pid, guid))
                        {
                            held = true;
                            break;
                        }
                    }
                }
                if (held)
                {
                    alreadyHeld++;
                    continue;
                }
                result.Add(e);
            }
            return result;
        }

        /// <summary>
        /// Pure: is the vessel (<paramref name="pid"/>, <paramref name="guid"/>) the scene-entry
        /// vessel (<paramref name="launchVesselPid"/>, <paramref name="launchVesselGuid"/>)? Pid
        /// equal and both launch guids known and equal: a relaunch of the same craft (a
        /// craft-baked pid, a fresh guid) is not it.
        /// </summary>
        internal static bool IsRevertLaunchVessel(
            uint pid, string guid, uint launchVesselPid, string launchVesselGuid)
        {
            if (pid == 0u || pid != launchVesselPid) return false;
            string a = VesselLaunchIdentity.NormalizeGuid(guid);
            string b = VesselLaunchIdentity.NormalizeGuid(launchVesselGuid);
            return a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }


        /// <summary>
        /// Pure: every vessel an active ghost chain holds back at <paramref name="rewindUT"/>
        /// (spawn UT ahead, not terminated), the chain key and each folded claim, as hold entries
        /// with evidence <see cref="EvidenceChain"/> and the claim's first UT. A folded claim
        /// whose live vessel is conclusively another launch is left out
        /// (<c>ParsekFlight.SelectChainPidsToGhost</c>). <paramref name="liveGuidOf"/> answers a
        /// pid's launch guid in the rewind's world (null when unknown or absent).
        /// </summary>
        internal static List<ReFlyHoldEntry> CollectChainHolds(
            Dictionary<uint, GhostChain> chains, double rewindUT, Func<uint, string> liveGuidOf)
        {
            int tipNotReplayed;
            return CollectChainHolds(chains, rewindUT, liveGuidOf, null, out tipNotReplayed);
        }

        /// <summary>
        /// <see cref="CollectChainHolds(Dictionary{uint, GhostChain}, double, Func{uint, string})"/>
        /// with a replay filter: a chain whose tip recording <paramref name="tipReplays"/> rejects
        /// holds nothing (it will not play after the rewind, so no tip spawn would bring the
        /// vessel back) and is counted in <paramref name="tipNotReplayed"/>.
        /// </summary>
        internal static List<ReFlyHoldEntry> CollectChainHolds(
            Dictionary<uint, GhostChain> chains, double rewindUT, Func<uint, string> liveGuidOf,
            Func<string, bool> tipReplays, out int tipNotReplayed)
        {
            tipNotReplayed = 0;
            var result = new List<ReFlyHoldEntry>();
            if (chains == null || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
                return result;
            var seen = new HashSet<uint>();
            foreach (var kv in chains)
            {
                GhostChain chain = kv.Value;
                if (chain == null || chain.IsTerminated || !GhostChainWalker.ShouldGhostChainAtUT(chain, rewindUT))
                    continue;
                if (tipReplays != null && !tipReplays(chain.TipRecordingId))
                {
                    tipNotReplayed++;
                    continue;
                }
                List<uint> pids = ParsekFlight.SelectChainPidsToGhost(kv.Key, chain, liveGuidOf);
                List<ChainClaimedVessel> held = chain.HeldBackVessels();
                for (int p = 0; p < pids.Count; p++)
                {
                    uint pid = pids[p];
                    if (pid == 0u || !seen.Add(pid))
                        continue;
                    bool found = false;
                    ChainClaimedVessel claim = default(ChainClaimedVessel);
                    for (int h = 0; h < held.Count; h++)
                    {
                        if (held[h].Pid == pid)
                        {
                            claim = held[h];
                            found = true;
                            break;
                        }
                    }
                    string claimGuid = found ? claim.LaunchGuid : null;
                    result.Add(new ReFlyHoldEntry
                    {
                        Pid = pid,
                        LaunchGuid = !string.IsNullOrEmpty(claimGuid)
                            ? claimGuid
                            : (liveGuidOf != null ? liveGuidOf(pid) : null),
                        RecordingId = chain.TipRecordingId,
                        FirstClaimUT = found ? claim.FirstClaimUT : chain.GhostStartUT,
                        Evidence = EvidenceChain,
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// A chain dates its hold by its FIRST claim, and a rewind can land after it: a station docked to,
        /// left again, and used once more later. The ship then stands in the landed world until that next
        /// use, which the scan of the later uses knows (<paramref name="futureEntries"/>), so the chain's
        /// entry takes its date. With the passed date the hold reads as over and nothing draws the ship. Not
        /// while a recording of the ship, or of one it is docked into, plays at <paramref name="cutoffUT"/>: that
        /// one shows it, and the copy held then is out of date once it ends. Nor for a later hit, which the chain's own flight outlives
        /// (<see cref="Merge"/>). Returns how many moved.
        /// </summary>
        internal static int MovePassedChainClaims(
            IList<ReFlyHoldEntry> chainEntries, IList<ReFlyHoldEntry> futureEntries,
            IReadOnlyList<Recording> ers, double cutoffUT, IReadOnlyList<RecordingTree> trees = null,
            IReadOnlyDictionary<uint, ReFlyInvokeHold.RootPartWitness> rootPartByPid = null,
            Func<Recording, bool> replays = null)
        {
            int moved = 0;
            for (int i = 0; chainEntries != null && futureEntries != null && i < chainEntries.Count; i++)
            {
                ReFlyHoldEntry chain = chainEntries[i];
                if (chain == null || !(chain.FirstClaimUT <= cutoffUT))
                    continue;
                ReFlyInvokeHold.RootPartWitness root = default(ReFlyInvokeHold.RootPartWitness);
                rootPartByPid?.TryGetValue(chain.Pid, out root);
                for (int f = 0; f < futureEntries.Count; f++)
                {
                    ReFlyHoldEntry next = futureEntries[f];
                    if (next == null || next.LaterDamage || !(next.FirstClaimUT > cutoffUT)
                        || !IsSameHeldVessel(next.Pid, next.LaunchGuid, chain.Pid, chain.LaunchGuid)
                        || FliesAt(ers, trees, chain.Pid, chain.LaunchGuid, root.RootPartUid, cutoffUT, replays))
                        continue;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Held ship waits for its next use, the chain's first is over: pid={0} guid={1} " +
                        "firstClaimUT={2:F1} was={3:F1} evidence={4} next={5} cutoffUT={6:F1}",
                        chain.Pid, chain.LaunchGuid ?? "(none)", next.FirstClaimUT, chain.FirstClaimUT,
                        next.Evidence ?? "(none)", next.RecordingId ?? "(none)", cutoffUT));
                    chain.FirstClaimUT = next.FirstClaimUT;
                    moved++;
                    break;
                }
            }
            return moved;
        }

        /// <summary>
        /// Does a recording that plays at <paramref name="ut"/> carry the ship, as itself or as a part of another? A
        /// joined flight can go by the other ship's number, so the ship's root part tells whether it is aboard; with no
        /// part or snapshot to ask, it counts as aboard every flight that goes on from a docking with it.
        /// </summary>
        private static bool FliesAt(IReadOnlyList<Recording> ers, IReadOnlyList<RecordingTree> trees,
            uint pid, string launchGuid, uint rootPartUid, double ut, Func<Recording, bool> replays)
        {
            for (int i = 0; ers != null && i < ers.Count; i++)
            {
                Recording rec = ers[i];
                if (rec == null || rec.IsDebris || !(rec.StartUT <= ut) || !(ut < rec.EndUT)
                    || (replays != null && !replays(rec)))
                    continue;
                if (VesselLaunchIdentity.HeldShipIsRecordedShip(rec.VesselPersistentId, rec.RecordedVesselGuid, pid, launchGuid)
                    || (rootPartUid != 0u && rec.GhostVisualSnapshot != null
                        ? VesselSnapshotOps.ContainsPartFlightId(rec.GhostVisualSnapshot, rootPartUid)
                        : JoinedBefore(trees, rec, pid, launchGuid)))
                    return true;
            }
            return false;
        }

        /// <summary>Is a part with one of these flightIDs aboard a ship held out of the world whose first use is still ahead?</summary>
        internal static bool AnyPartWaits(ICollection<uint> flightIds, double ut)
        {
            for (int i = 0; i < holds.Count; i++)
                if (holds[i]?.Entry != null && holds[i].Entry.FirstClaimUT > ut && holds[i].Snapshot != null)
                    foreach (uint id in flightIds)
                        if (VesselSnapshotOps.ContainsPartFlightId(holds[i].Snapshot, id))
                            return true;
            return false;
        }

        private static bool JoinedBefore(IReadOnlyList<RecordingTree> trees, Recording rec, uint pid, string launchGuid)
        {
            for (int t = 0; trees != null && t < trees.Count; t++)
            {
                RecordingTree tree = trees[t];
                if (tree == null || tree.Id != rec.TreeId)
                    continue;
                foreach (BranchPoint bp in tree.BranchPoints)
                    if ((bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board) && bp.UT <= rec.StartUT
                        && IsSameHeldVessel(bp.TargetVesselPersistentId,
                            MissionCrossTreeDock.ResolveClaimLaunchGuid(tree, bp.TargetVesselPersistentId, bp.TargetVesselGuid),
                            pid, launchGuid))
                        return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: one entry per pid from <paramref name="chainEntries"/> and
        /// <paramref name="futureEntries"/> (<see cref="ReFlyInvokeHold.Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, IReadOnlyList{ReFlyInvokeHold.ChangeClaim}, double, out int)"/>),
        /// keeping the earliest first claim and every flying recording either side names. A chain keeps
        /// its hold against an earlier hit: its flight brings the ship back, and a release before that
        /// would be a second one.
        /// </summary>
        internal static List<ReFlyHoldEntry> Merge(
            IList<ReFlyHoldEntry> chainEntries, IList<ReFlyHoldEntry> futureEntries)
        {
            var byPid = new Dictionary<uint, ReFlyHoldEntry>();
            var order = new List<uint>();
            AddAll(chainEntries, byPid, order);
            AddAll(futureEntries, byPid, order);
            var result = new List<ReFlyHoldEntry>(order.Count);
            for (int i = 0; i < order.Count; i++)
                result.Add(byPid[order[i]]);
            return result;
        }

        private static void AddAll(
            IList<ReFlyHoldEntry> entries, Dictionary<uint, ReFlyHoldEntry> byPid, List<uint> order)
        {
            if (entries == null)
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                ReFlyHoldEntry e = entries[i];
                if (e == null || e.Pid == 0u)
                    continue;
                ReFlyHoldEntry existing;
                if (!byPid.TryGetValue(e.Pid, out existing))
                {
                    var copy = new ReFlyHoldEntry
                    {
                        Pid = e.Pid,
                        LaunchGuid = e.LaunchGuid,
                        RecordingId = e.RecordingId,
                        FirstClaimUT = e.FirstClaimUT,
                        Evidence = e.Evidence,
                    };
                    if (e.FlyingRecordingIds != null)
                        copy.FlyingRecordingIds.AddRange(e.FlyingRecordingIds);
                    byPid[e.Pid] = copy;
                    order.Add(e.Pid);
                    continue;
                }
                if (string.IsNullOrEmpty(existing.LaunchGuid))
                    existing.LaunchGuid = e.LaunchGuid;
                if (e.FirstClaimUT < existing.FirstClaimUT
                    && !(e.LaterDamage && existing.Evidence == EvidenceChain))
                {
                    existing.FirstClaimUT = e.FirstClaimUT;
                    existing.RecordingId = e.RecordingId;
                    existing.Evidence = e.Evidence;
                }
                if (e.FlyingRecordingIds != null)
                {
                    for (int r = 0; r < e.FlyingRecordingIds.Count; r++)
                    {
                        if (!existing.FlyingRecordingIds.Contains(e.FlyingRecordingIds[r]))
                            existing.FlyingRecordingIds.Add(e.FlyingRecordingIds[r]);
                    }
                }
            }
        }

        /// <summary>
        /// Writes every hold as a <see cref="NodeName"/> child of <paramref name="parsekNode"/>
        /// (nothing when none). A hold whose claim has passed is kept too: the flight scene skips
        /// it by the clock (a save can run before the rewind's clock adjustment lands), and the
        /// next plain rewind replaces the set.
        /// </summary>
        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            int written = 0;
            ConfigNode root = null;
            for (int i = 0; i < holds.Count; i++)
            {
                Hold h = holds[i];
                if (h?.Entry == null || h.Entry.Pid == 0u)
                    continue;
                if (root == null)
                    root = parsekNode.AddNode(NodeName);
                WriteHoldNode(root, h);
                written++;
            }
            for (int i = 0; i < revertLaunches.Count; i++)
            {
                RevertLaunch r = revertLaunches[i];
                if (r == null || r.Pid == 0u || string.IsNullOrEmpty(r.Guid)
                    || r.RecordingIds == null || r.RecordingIds.Count == 0)
                    continue;
                if (root == null)
                    root = parsekNode.AddNode(NodeName);
                ConfigNode n = root.AddNode(RevertLaunchNodeName);
                n.AddValue("pid", r.Pid.ToString(ic));
                n.AddValue("guid", r.Guid);
                for (int t = 0; t < r.RecordingIds.Count; t++)
                    if (!string.IsNullOrEmpty(r.RecordingIds[t]))
                        n.AddValue("rec", r.RecordingIds[t]);
                if (r.Chains != null)
                {
                    for (int c = 0; c < r.Chains.Count; c++)
                    {
                        RevertLaunchChain ch = r.Chains[c];
                        if (ch == null || string.IsNullOrEmpty(ch.TreeId) || string.IsNullOrEmpty(ch.ChainId))
                            continue;
                        ConfigNode cn = n.AddNode(RevertLaunchChainNodeName);
                        cn.AddValue("tree", ch.TreeId);
                        cn.AddValue("chain", ch.ChainId);
                    }
                }
            }
            return written;
        }

        /// <summary>Writes one <see cref="HoldNodeName"/> child of <paramref name="root"/> (a <see cref="NodeName"/> node).</summary>
        private static ConfigNode WriteHoldNode(ConfigNode root, Hold h)
        {
            ConfigNode holdNode = root.AddNode(HoldNodeName);
            ReFlyInvokeHold.SaveEntry(holdNode, h.Entry);
            if (!string.IsNullOrEmpty(h.VesselName))
                holdNode.AddValue("vesselName", h.VesselName);
            if (!double.IsNaN(h.HeldAtUT))
                holdNode.AddValue(HeldAtUTKey, h.HeldAtUT.ToString("R", ic));
            if (h.WaitsForPlace)
                holdNode.AddValue(WaitsForPlaceKey, "True");
            if (h.Snapshot != null)
            {
                ConfigNode snap = holdNode.AddNode(SnapshotNodeName);
                h.Snapshot.CopyTo(snap);
            }
            SaveBeside(holdNode, h);
            return holdNode;
        }

        /// <summary>Reads the holds a <see cref="SaveInto"/> wrote; empty when the node has none.</summary>
        internal static List<Hold> LoadFrom(ConfigNode parsekNode)
        {
            var result = new List<Hold>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return result;
            ConfigNode[] nodes = root.GetNodes(HoldNodeName);
            for (int i = 0; i < nodes.Length; i++)
            {
                ConfigNode entryNode = nodes[i].GetNode(ReFlyInvokeHold.EntryNodeName);
                ReFlyHoldEntry entry = ReFlyInvokeHold.LoadEntry(entryNode);
                if (entry == null)
                    continue;
                ConfigNode snap = nodes[i].GetNode(SnapshotNodeName);
                double heldAtUT;
                if (!double.TryParse(nodes[i].GetValue(HeldAtUTKey), NumberStyles.Float, ic, out heldAtUT))
                    heldAtUT = double.NaN;
                result.Add(new Hold
                {
                    Entry = entry,
                    VesselName = nodes[i].GetValue("vesselName"),
                    Snapshot = snap != null ? snap.CreateCopy() : null,
                    HeldAtUT = heldAtUT,
                    InLandedSave = nodes[i].GetValue(LandedSaveHoldKey) == "True",
                    WaitsForPlace = nodes[i].GetValue(WaitsForPlaceKey) == "True",
                    Beside = LoadBeside(nodes[i]),
                });
            }
            return result;
        }

        /// <summary>Reads the revert launch vessels a <see cref="SaveInto"/> wrote; empty when none.</summary>
        internal static List<RevertLaunch> LoadRevertLaunchesFrom(ConfigNode parsekNode)
        {
            var result = new List<RevertLaunch>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return result;
            ConfigNode[] nodes = root.GetNodes(RevertLaunchNodeName);
            for (int i = 0; i < nodes.Length; i++)
            {
                uint pid;
                if (!uint.TryParse(nodes[i].GetValue("pid"), NumberStyles.Integer, ic, out pid) || pid == 0u)
                    continue;
                string g = VesselLaunchIdentity.NormalizeGuid(nodes[i].GetValue("guid"));
                if (g == null)
                    continue;
                var r = new RevertLaunch { Pid = pid, Guid = g };
                string[] recs = nodes[i].GetValues("rec");
                for (int t = 0; t < recs.Length; t++)
                    if (!string.IsNullOrEmpty(recs[t]) && !r.RecordingIds.Contains(recs[t]))
                        r.RecordingIds.Add(recs[t]);
                if (r.RecordingIds.Count == 0)
                    continue;
                ConfigNode[] chains = nodes[i].GetNodes(RevertLaunchChainNodeName);
                for (int c = 0; c < chains.Length; c++)
                    AddChain(r, chains[c].GetValue("tree"), chains[c].GetValue("chain"));
                result.Add(r);
            }
            return result;
        }

        /// <summary>Pure: the one-line description of a held vessel the rewind logs.</summary>
        internal static string FormatHeldLine(Hold hold)
        {
            ReFlyHoldEntry e = hold?.Entry;
            if (e == null)
                return "Rewind held vessel: <none>";
            return string.Format(ic,
                "Rewind held vessel for its committed future: pid={0} name='{1}' guid={2} rec={3} " +
                "firstClaimUT={4:F1} evidence={5} flying={6} snapshot={7}",
                e.Pid, hold.VesselName ?? "(unnamed)", e.LaunchGuid ?? "(none)", e.RecordingId ?? "(none)",
                e.FirstClaimUT, e.Evidence ?? "(none)", e.FlyingRecordingIds.Count,
                hold.Snapshot != null ? "yes" : "no");
        }
    }
}
