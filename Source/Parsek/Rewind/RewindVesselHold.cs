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
    /// and save loads. The Space Center and the Tracking Station show nothing for it until the
    /// committed recording's own ghost appears (owner ruling pending, recommended option).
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
        }

        private static readonly List<Hold> holds = new List<Hold>();

        /// <summary>
        /// The launch vessel of a stock revert (the pad vessel after a Revert to Launch) and the
        /// committed trees whose uses of it that revert skipped (<see cref="TreeIds"/>): the
        /// reverted flight's own recordings fly the same launch later, but the revert handed that
        /// vessel back to the player, so those trees' claims on it hold and grey nothing. A claim
        /// on it by any other tree (a later mission docking to it) still does.
        /// </summary>
        internal sealed class RevertLaunch
        {
            public uint Pid;
            public string Guid;
            public List<string> TreeIds = new List<string>();
        }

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
        /// with the trees whose claims on it the revert handed back, merged into an existing
        /// record of the same vessel. Returns how many tree ids were new.
        /// </summary>
        internal static int AddRevertLaunch(uint pid, string guid, IList<string> treeIds, string reason)
        {
            string g = VesselLaunchIdentity.NormalizeGuid(guid);
            int treeCount = treeIds != null ? treeIds.Count : 0;
            if (pid == 0u || g == null || treeCount == 0)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Revert launch vessel not recorded: pid={0} guid={1} trees={2} (needs all three) reason={3}",
                    pid, guid ?? "(none)", treeCount, reason ?? "unspecified"));
                return 0;
            }
            RevertLaunch r = FindRevertLaunch(pid, g, revertLaunches);
            if (r == null)
            {
                r = new RevertLaunch { Pid = pid, Guid = g };
                revertLaunches.Add(r);
            }
            int added = 0;
            for (int i = 0; i < treeIds.Count; i++)
            {
                if (string.IsNullOrEmpty(treeIds[i]) || r.TreeIds.Contains(treeIds[i])) continue;
                r.TreeIds.Add(treeIds[i]);
                added++;
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "Revert launch vessel recorded: pid={0} guid={1} trees={2} newTrees={3} records={4} reason={5}",
                pid, g, string.Join(",", r.TreeIds.ToArray()), added, revertLaunches.Count,
                reason ?? "unspecified"));
            return added;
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
                    if (r == null || r.Pid == 0u || g == null || r.TreeIds == null || r.TreeIds.Count == 0)
                        continue;
                    RevertLaunch into = FindRevertLaunch(r.Pid, g, revertLaunches);
                    if (into == null)
                    {
                        into = new RevertLaunch { Pid = r.Pid, Guid = g };
                        revertLaunches.Add(into);
                    }
                    for (int t = 0; t < r.TreeIds.Count; t++)
                        if (!string.IsNullOrEmpty(r.TreeIds[t]) && !into.TreeIds.Contains(r.TreeIds[t]))
                            into.TreeIds.Add(r.TreeIds[t]);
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
        /// Pure: is a claim by a recording of tree <paramref name="claimantTreeId"/> on vessel
        /// (<paramref name="pid"/>, <paramref name="guid"/>) one a stock revert handed back?
        /// Only when that vessel is a recorded revert launch AND the tree is one of its own.
        /// </summary>
        internal static bool IsRevertLaunchClaim(
            uint pid, string guid, string claimantTreeId, IReadOnlyList<RevertLaunch> launches)
        {
            if (string.IsNullOrEmpty(claimantTreeId)) return false;
            RevertLaunch r = FindRevertLaunch(pid, guid, launches);
            return r != null && r.TreeIds != null && r.TreeIds.Contains(claimantTreeId);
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
        /// Pure: one entry per pid from <paramref name="chainEntries"/> and
        /// <paramref name="futureEntries"/> (<see cref="ReFlyInvokeHold.Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, IReadOnlyList{ReFlyInvokeHold.ChangeClaim}, double, out int)"/>),
        /// keeping the earliest first claim and every flying recording either side names.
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
                if (e.FirstClaimUT < existing.FirstClaimUT)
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
                if (r == null || r.Pid == 0u || string.IsNullOrEmpty(r.Guid) || r.TreeIds == null || r.TreeIds.Count == 0)
                    continue;
                if (root == null)
                    root = parsekNode.AddNode(NodeName);
                ConfigNode n = root.AddNode(RevertLaunchNodeName);
                n.AddValue("pid", r.Pid.ToString(ic));
                n.AddValue("guid", r.Guid);
                for (int t = 0; t < r.TreeIds.Count; t++)
                    if (!string.IsNullOrEmpty(r.TreeIds[t]))
                        n.AddValue("tree", r.TreeIds[t]);
            }
            return written;
        }

        /// <summary>Writes one <see cref="HoldNodeName"/> child of <paramref name="root"/> (a <see cref="NodeName"/> node).</summary>
        private static void WriteHoldNode(ConfigNode root, Hold h)
        {
            ConfigNode holdNode = root.AddNode(HoldNodeName);
            ReFlyInvokeHold.SaveEntry(holdNode, h.Entry);
            if (!string.IsNullOrEmpty(h.VesselName))
                holdNode.AddValue("vesselName", h.VesselName);
            if (h.Snapshot != null)
            {
                ConfigNode snap = holdNode.AddNode(SnapshotNodeName);
                h.Snapshot.CopyTo(snap);
            }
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
                result.Add(new Hold
                {
                    Entry = entry,
                    VesselName = nodes[i].GetValue("vesselName"),
                    Snapshot = snap != null ? snap.CreateCopy() : null,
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
                string[] trees = nodes[i].GetValues("tree");
                for (int t = 0; t < trees.Length; t++)
                    if (!string.IsNullOrEmpty(trees[t]) && !r.TreeIds.Contains(trees[t]))
                        r.TreeIds.Add(trees[t]);
                if (r.TreeIds.Count == 0)
                    continue;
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
