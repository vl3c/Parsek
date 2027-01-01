using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The one question "is this ship held back for a saved flight, and until when?" (todo
    /// DESIGN-REVIEW-2026-12-23 X1-G1), for a reader that did not find a ship and must not call it
    /// lost while a saved flight brings it back: the supply route endpoint resolver
    /// (<c>Logistics.RouteEndpointChainHold</c>).
    ///
    /// <para>A plain rewind, a Discard Re-fly, a stock revert and a Re-Fly start take a ship with a
    /// committed future out of the world in every scene (<see cref="RewindVesselHold"/>,
    /// <see cref="ReFlyInvokeHold"/>, the flight's ghost chains) and bring it back when the saved
    /// flight that uses it ends. In between no live vessel is the ship, and it is not lost.</para>
    ///
    /// <para>The answer is read from the committed timeline, not from the hold lists, because the
    /// lists only say that a ship was taken out, not whether or when it comes back, and a Re-Fly's
    /// own list is gone after its merge. Three sources, in this order:
    /// <list type="number">
    /// <item>a ghost chain that holds the ship back (<see cref="GhostChain.HeldBackVessels"/>): back
    /// at the chain's spawn UT;</item>
    /// <item>a rescue hold (<see cref="ReFlyInvokeHold.EvidenceRescue"/>): back at the pickup;</item>
    /// <item>a committed recording of the same launch (<see cref="EffectiveState.ComputeERS"/>),
    /// followed to where its ship ends: back at that end when the end spawns the ship.</item>
    /// </list></para>
    ///
    /// <para>A ship the saved timeline does not bring back is lost, not held: a chain that ends
    /// destroyed or recovered, or an end whose ship the player recovered, terminated or lost
    /// afterwards. <see cref="ComesBack"/> is the one place that answer is read
    /// (<see cref="GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/>
    /// and <see cref="EffectiveState.EarliestVesselRemovalRowUTLive"/>, which also read the row of a
    /// ship another flight destroyed), and an end whose spawn was given up counts as lost.</para>
    ///
    /// <para>It does not look for the ship: the caller asks only after its own search found none.</para>
    /// </summary>
    internal static class SavedFlightHold
    {
        internal const string Tag = "SavedFlightHold";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>What says the ship comes back.</summary>
        internal enum Source
        {
            None = 0,
            /// <summary>A ghost chain claims the ship; its tip spawns it.</summary>
            Chain = 1,
            /// <summary>A saved flight picks a kerbal up from it; it is released after the pickup.</summary>
            Rescue = 2,
            /// <summary>A committed recording flies it; its end spawns it.</summary>
            Recording = 3,
        }

        /// <summary>One thing the committed timeline says about one ship.</summary>
        internal struct Claim
        {
            public Source Source;
            public uint VesselPid;
            public string LaunchGuid;
            /// <summary>When the saved flight that holds the ship ends.</summary>
            public double ReturnUT;
            /// <summary>False when the ship does not come back at <see cref="ReturnUT"/>.</summary>
            public bool ComesBack;
            /// <summary>The return is due but has not happened yet (a spawn a collision blocks or
            /// a time warp defers).</summary>
            public bool Pending;
            /// <summary>The recording whose end brings the ship back.</summary>
            public string RecordingId;
        }

        /// <summary>The answer for one ship.</summary>
        internal struct Answer
        {
            public bool Held;
            /// <summary>When the ship is back; NaN when the return is already due.</summary>
            public double UntilUT;
            /// <summary>When the ship is back, also when that is already due.</summary>
            public double ReturnUT;
            public Source Source;
            public string RecordingId;
        }

        /// <summary>
        /// The decision, pure. <paramref name="claims"/> are the claims on the asked ship. A chain
        /// that ends without bringing the ship back and is still ahead answers "lost" whatever
        /// else is claimed. Otherwise the ship is held while a claim that brings it back is still
        /// ahead (a chain before a rescue before a recording; among recordings the earliest end),
        /// or while a return that is due has not happened yet.
        /// </summary>
        internal static bool Decide(IReadOnlyList<Claim> claims, double nowUT, out Answer answer)
        {
            answer = new Answer { UntilUT = double.NaN };
            if (claims == null || claims.Count == 0) return false;

            int ahead = -1;
            int pending = -1;
            for (int i = 0; i < claims.Count; i++)
            {
                Claim claim = claims[i];
                bool stillAhead = nowUT < claim.ReturnUT;
                if (!claim.ComesBack)
                {
                    if (claim.Source == Source.Chain && stillAhead) return false;
                    continue;
                }
                if (stillAhead)
                {
                    if (ahead < 0 || ComesFirst(claim, claims[ahead])) ahead = i;
                }
                else if (claim.Pending && pending < 0)
                {
                    pending = i;
                }
            }

            int chosen = ahead >= 0 ? ahead : pending;
            if (chosen < 0) return false;
            answer.Held = true;
            answer.UntilUT = ahead >= 0 ? claims[chosen].ReturnUT : double.NaN;
            answer.ReturnUT = claims[chosen].ReturnUT;
            answer.Source = claims[chosen].Source;
            answer.RecordingId = claims[chosen].RecordingId;
            return true;
        }

        private static bool ComesFirst(in Claim a, in Claim b)
        {
            if (a.Source != b.Source) return a.Source < b.Source;
            return a.ReturnUT < b.ReturnUT;
        }

        /// <summary>
        /// Whether two identities name the same ship: the launch guids are equal or joined by a
        /// link row (a Parsek spawn or an undock re-keys a ship), any pid; else the same pid with
        /// a launch guid unknown on one side (a persistentId is craft-baked, so two known guids
        /// that are not joined are two launches).
        /// </summary>
        internal static bool IsSameShip(uint pidA, string guidA, uint pidB, string guidB)
        {
            if (VesselLaunchIdentity.GuidsPositivelySameIdentity(guidA, guidB)) return true;
            if (pidA == 0u || pidA != pidB) return false;
            return !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                VesselLaunchIdentity.KnownGuidOrNull(guidA), VesselLaunchIdentity.KnownGuidOrNull(guidB));
        }

        /// <summary>
        /// Whether the end of a saved flight leaves its ship in the world. THE one place the
        /// "destroyed, recovered or terminated for good" answer is read. For the recording source
        /// it is the end-spawn decision itself; for a chain, whose tip the flight's ghoster spawns
        /// on its own path, the tip's removal rows (a chain that ends destroyed or recovered is
        /// <see cref="GhostChain.IsTerminated"/>). The mark a Rewind to Launch puts on the rewound
        /// recording blocks its end spawn only while the ship itself is in the world, so that half
        /// is asked on every call (<see cref="InReplayScope"/>), not kept in the memo.
        /// </summary>
        private static bool ComesBack(Recording end, RecordingTree tree, bool byChain)
        {
            // An end the spawner gave up on is tried again only after a load, so no wait ends.
            if (GhostPlaybackLogic.IsSpawnSettledUnspawnable(end)) return false;
            if (byChain)
                return end == null || double.IsNaN(EffectiveState.EarliestVesselRemovalRowUTLive(end));
            return end != null && GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                end, false, tree, liveSameLaunchVesselPresent: false).needsSpawn;
        }

        // ------------------------------------------------------------------
        // Live
        // ------------------------------------------------------------------

        /// <summary>One ship as a reader asks for it.</summary>
        private struct ShipKey : IEquatable<ShipKey>
        {
            public uint Pid;
            public string LaunchGuid;
            public uint RootPartUid;

            public bool Equals(ShipKey other)
                => Pid == other.Pid && RootPartUid == other.RootPartUid
                    && string.Equals(LaunchGuid, other.LaunchGuid, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is ShipKey other && Equals(other);

            public override int GetHashCode()
                => unchecked(((int)Pid * 397 ^ (int)RootPartUid) * 397)
                    ^ (LaunchGuid == null ? 0 : StringComparer.Ordinal.GetHashCode(LaunchGuid));
        }

        /// <summary>The timeline's claims on one ship, and every identity the ship is known by.</summary>
        private sealed class ShipClaims
        {
            public readonly List<KeyValuePair<uint, string>> Identities = new List<KeyValuePair<uint, string>>();
            public readonly List<Claim> Claims = new List<Claim>();
            /// <summary>The end recording of each <see cref="Source.Recording"/> claim, by claim index.</summary>
            public readonly Dictionary<int, Recording> Ends = new Dictionary<int, Recording>();
        }

        /// <summary>The claims read for one state of the committed timeline. A route end is asked
        /// for on every window refresh and route tick, so the tree walks run once per state; the UT
        /// is applied on every call.</summary>
        private struct Memo
        {
            public Dictionary<ShipKey, ShipClaims> ByShip;
            public List<Claim> ChainClaims;
            public object Ers;
            public int StateVersion;
            public int TreeCount;
            public int HoldCount;
            public int LinkRowsVersion;
            public int AtFrame;
        }

        /// <summary>How long memoized claims are trusted, in frames, while nothing they are keyed
        /// on moved (a state no version witnesses still self-heals within about two seconds).</summary>
        internal const int MemoFrames = 120;

        private static Memo memo;

        /// <summary>Test seam: drops the memoized claims.</summary>
        internal static void ResetForTesting()
        {
            memo = default(Memo);
        }

        /// <summary>
        /// Is the ship (<paramref name="pid"/>, <paramref name="launchGuid"/>) held back for a saved
        /// flight at <paramref name="nowUT"/>? <paramref name="rootPartUid"/> (0 = unknown) finds a
        /// ship that was docked inside a held stack, or one whose pid was never known, by its root
        /// part's flightID in the held stack's saved copy. <paramref name="flightChains"/> are the
        /// chains the flight scene still lists, null outside it: one past its spawn UT waits for a
        /// tip spawn a collision blocks (possibly by the very neighbour a caller would pick next).
        /// Never throws: a failure is logged and reads as "not held".
        /// </summary>
        internal static bool IsHeld(
            uint pid, string launchGuid, uint rootPartUid, double nowUT,
            IEnumerable<GhostChain> flightChains, out Answer answer)
        {
            answer = new Answer { UntilUT = double.NaN };
            if (pid == 0u && rootPartUid == 0u && VesselLaunchIdentity.KnownGuidOrNull(launchGuid) == null)
                return false;
            try
            {
                ShipClaims ship = ReadShip(new ShipKey
                {
                    Pid = pid, LaunchGuid = launchGuid, RootPartUid = rootPartUid,
                });
                bool held = ship.Claims.Count > 0
                    && Decide(InReplayScope(ship, nowUT), nowUT, out answer);
                if (!held && flightChains != null)
                {
                    var pending = new List<Claim>();
                    foreach (GhostChain chain in flightChains)
                        AddChainClaims(pending, chain, pending: true, ship: ship);
                    held = Decide(pending, nowUT, out answer);
                }
                return held;
            }
            catch (Exception ex)
            {
                answer = new Answer { UntilUT = double.NaN };
                ParsekLog.WarnRateLimited(Tag, "saved-flight-hold-threw-" + pid.ToString(ic),
                    "Saved flight hold check threw " + ex.GetType().Name + ": " + ex.Message
                    + " pid=" + pid.ToString(ic) + " - treating the ship as not held");
                return false;
            }
        }

        // A recording brings its ship back only when it replays: plain forward play past its start
        // spawns nothing (the end spawn's own gate, PlaybackScopeTracker). Past the end that same
        // gate says the spawn is still due. The recording the player rewound to spawns nothing
        // while its ship is in the world (the player flies it again).
        private static List<Claim> InReplayScope(ShipClaims ship, double nowUT)
        {
            if (ship.Ends.Count == 0) return ship.Claims;
            var claims = new List<Claim>(ship.Claims.Count);
            for (int i = 0; i < ship.Claims.Count; i++)
            {
                Claim claim = ship.Claims[i];
                if (ship.Ends.TryGetValue(i, out Recording end) && claim.ComesBack)
                {
                    bool replays = !PlaybackScopeTracker.IsHistoricalNeverReplayed(
                            end.RecordingId, nowUT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(end))
                        && !GhostPlaybackLogic.ShouldBlockSpawnForRewindSuppression(
                            end, GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence(end), out _);
                    claim.ComesBack = replays;
                    claim.Pending = replays;
                }
                claims.Add(claim);
            }
            return claims;
        }

        private static ShipClaims ReadShip(ShipKey key)
        {
            RefreshMemo();
            if (memo.ByShip.TryGetValue(key, out ShipClaims known)) return known;

            var ship = new ShipClaims();
            if (key.Pid != 0u || VesselLaunchIdentity.KnownGuidOrNull(key.LaunchGuid) != null)
                ship.Identities.Add(new KeyValuePair<uint, string>(key.Pid, key.LaunchGuid));
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; key.RootPartUid != 0u && i < holds.Count; i++)
            {
                RewindVesselHold.Hold hold = holds[i];
                if (hold?.Entry == null || IsShip(ship, hold.Entry.Pid, hold.Entry.LaunchGuid)) continue;
                if (VesselSnapshotOps.ContainsPartFlightId(hold.Snapshot, key.RootPartUid))
                    ship.Identities.Add(new KeyValuePair<uint, string>(hold.Entry.Pid, hold.Entry.LaunchGuid));
            }

            for (int i = 0; i < memo.ChainClaims.Count; i++)
                if (IsShip(ship, memo.ChainClaims[i].VesselPid, memo.ChainClaims[i].LaunchGuid))
                    ship.Claims.Add(memo.ChainClaims[i]);
            for (int i = 0; i < holds.Count; i++)
            {
                ReFlyHoldEntry entry = holds[i]?.Entry;
                if (entry == null || !string.Equals(entry.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal)
                    || !IsShip(ship, entry.Pid, entry.LaunchGuid)) continue;
                // The hold is in the list until the derelict is released, so past its UT it is due.
                ship.Claims.Add(new Claim
                {
                    Source = Source.Rescue, VesselPid = entry.Pid, LaunchGuid = entry.LaunchGuid,
                    ReturnUT = entry.FirstClaimUT, ComesBack = true, Pending = true, RecordingId = entry.RecordingId,
                });
            }
            AddRecordingClaims(ship);

            memo.ByShip[key] = ship;
            ParsekLog.VerboseOnChange(Tag,
                identity: "ship|" + key.Pid.ToString(ic) + "|" + (key.LaunchGuid ?? "-") + "|" + key.RootPartUid.ToString(ic),
                stateKey: DescribeClaims(ship.Claims),
                message: "Saved flights that use the ship: pid=" + key.Pid.ToString(ic)
                    + " guid=" + (key.LaunchGuid ?? "<unknown>") + " rootPartUid=" + key.RootPartUid.ToString(ic)
                    + " identities=" + ship.Identities.Count.ToString(ic) + " claims=" + DescribeClaims(ship.Claims));
            return ship;
        }

        private static void AddRecordingClaims(ShipClaims ship)
        {
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            if (ers == null) return;
            var seenEnds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ers.Count; i++)
            {
                Recording rec = ers[i];
                if (rec == null || !IsShip(ship, rec.VesselPersistentId, rec.RecordedVesselGuid)) continue;
                RecordingTree tree = FindTree(rec.TreeId);
                Recording end = GhostChainWalker.ResolveVesselEnd(rec, tree);
                if (end == null || !seenEnds.Add(end.RecordingId ?? string.Empty)) continue;
                ship.Ends[ship.Claims.Count] = end;
                ship.Claims.Add(new Claim
                {
                    Source = Source.Recording, VesselPid = rec.VesselPersistentId, LaunchGuid = rec.RecordedVesselGuid,
                    ReturnUT = ReturnUTOf(end), ComesBack = ComesBack(end, tree, byChain: false), RecordingId = end.RecordingId,
                });
            }
        }

        // A ship another flight damages after its end is a ghost until the last hit, then put back.
        internal static double ReturnUTOf(Recording end)
        {
            double hitUT = GhostPlaybackLogic.DamagedLaterAtUT(end);
            return double.IsNaN(hitUT) ? end.EndUT : hitUT;
        }

        /// <summary>
        /// The claims of <paramref name="chain"/>, one per ship it holds back (its key and every
        /// ship folded into it), or only those on <paramref name="ship"/> when it is given.
        /// </summary>
        private static void AddChainClaims(List<Claim> claims, GhostChain chain, bool pending, ShipClaims ship)
        {
            if (chain == null) return;
            RecordingTree tree = null;
            Recording tip = null;
            bool tipRead = false;
            foreach (ChainClaimedVessel held in chain.HeldBackVessels())
            {
                if (ship != null && !IsShip(ship, held.Pid, held.LaunchGuid)) continue;
                if (!tipRead)
                {
                    tipRead = true;
                    tree = FindTree(chain.TipTreeId);
                    if (tree != null && chain.TipRecordingId != null)
                        tree.Recordings.TryGetValue(chain.TipRecordingId, out tip);
                }
                claims.Add(new Claim
                {
                    Source = Source.Chain, VesselPid = held.Pid, LaunchGuid = held.LaunchGuid,
                    ReturnUT = chain.SpawnUT, ComesBack = !chain.IsTerminated && ComesBack(tip, tree, byChain: true),
                    Pending = pending, RecordingId = chain.TipRecordingId,
                });
            }
        }

        /// <summary>Every claim of <paramref name="chains"/>, for the walker's chains and the tests.</summary>
        internal static List<Claim> BuildChainClaims(IEnumerable<GhostChain> chains, bool pending)
        {
            var claims = new List<Claim>();
            if (chains == null) return claims;
            foreach (GhostChain chain in chains)
                AddChainClaims(claims, chain, pending, ship: null);
            return claims;
        }

        private static void RefreshMemo()
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            int treeCount = trees != null ? trees.Count : 0;
            int version = RecordingStore.StateVersion;
            object ers = EffectiveState.ComputeERS();
            int holdCount = RewindVesselHold.Holds.Count;
            int links = VesselLaunchIdentity.LinkRowsVersion;
            int frame = ReadFrameCount();
            if (memo.ByShip != null
                && memo.StateVersion == version && memo.TreeCount == treeCount
                && object.ReferenceEquals(memo.Ers, ers)
                && memo.HoldCount == holdCount && memo.LinkRowsVersion == links
                && frame > 0 && memo.AtFrame > 0 && frame >= memo.AtFrame
                && frame - memo.AtFrame < MemoFrames)
                return;

            memo = new Memo
            {
                ByShip = new Dictionary<ShipKey, ShipClaims>(),
                // The walker ignores its UT argument; the time test is applied per call.
                ChainClaims = treeCount == 0
                    ? new List<Claim>()
                    : BuildChainClaims(GhostChainWalker.ComputeAllGhostChains(trees, 0.0)?.Values, pending: false),
                Ers = ers,
                StateVersion = version,
                TreeCount = treeCount,
                HoldCount = holdCount,
                LinkRowsVersion = links,
                AtFrame = frame,
            };
        }

        private static bool IsShip(ShipClaims ship, uint pid, string launchGuid)
        {
            for (int i = 0; i < ship.Identities.Count; i++)
                if (IsSameShip(ship.Identities[i].Key, ship.Identities[i].Value, pid, launchGuid))
                    return true;
            return false;
        }

        private static RecordingTree FindTree(string treeId)
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && treeId != null && i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    return trees[i];
            return null;
        }

        private static string DescribeClaims(List<Claim> claims)
        {
            if (claims.Count == 0) return "none";
            var parts = new List<string>(claims.Count);
            for (int i = 0; i < claims.Count && i < 8; i++)
                parts.Add(claims[i].Source + "@" + claims[i].ReturnUT.ToString("F1", ic)
                    + (claims[i].ComesBack ? "" : ":not-back") + "/" + (claims[i].RecordingId ?? "-"));
            return claims.Count.ToString(ic) + "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => UnityEngine.Time.frameCount;

        private static int ReadFrameCount()
        {
            try { return ReadFrameCountCore(); }
            catch { return 0; }
        }
    }
}
