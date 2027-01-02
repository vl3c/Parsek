using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// GC-2: blocks the stock Recover / Delete of a real vessel that a committed future flight
    /// still holds back (the Ghost Chain Rule), outside flight.
    ///
    /// <para>A flight load despawns such a vessel (<c>ParsekFlight.FilterAndGhostChains</c>),
    /// but the Space Center and the Tracking Station keep it live in its pre-claim form until
    /// the chain tip spawns (CLAIMED-VESSEL-DESPAWN-AT-REWIND-OUTSIDE-FLIGHT). Recovering or
    /// deleting it there leaves the tip to spawn its recorded merged form anyway, so its parts
    /// exist twice and a recovery pays for them twice. The block reads exactly the flight
    /// predicate: the chain's tip spawn is still ahead, the chain is not terminated, and the
    /// pid is one the flight load would ghost (<c>ParsekFlight.SelectChainPidsToGhost</c>).</para>
    ///
    /// <para>The mark is stock's own: the Recover / Delete buttons greyed with the reason on
    /// their stock tooltip (<see cref="StockUiReasonTooltip"/>). Every greyed control ships
    /// with a click-block reading the same predicate (the stock-control annotation rule);
    /// the hooks are <c>Patches/ClaimedVesselDisposalPatches.cs</c> and the two Tracking
    /// Station confirm prefixes in <c>Patches/GhostTrackingStationPatch.cs</c>. Stock's
    /// launch-site clear (the editor's and the Space Center's "Recover and launch") is held
    /// the same way by <c>Patches/ClaimedVesselLaunchSitePatches.cs</c> (GC-9), and every
    /// stock Fly of such a vessel outside flight reads this predicate too
    /// (<c>ClaimedVesselDisposalPatches.RefuseFly</c>, todo FLY-GATE-CLAIMED-VESSEL).</para>
    /// </summary>
    internal static class ClaimedVesselDisposalGate
    {
        internal const string Tag = "ClaimedVessel";

        /// <summary>Test seam: replaces the committed-tree chain walk.</summary>
        internal static Func<Dictionary<uint, GhostChain>> ChainsOverrideForTesting;

        /// <summary>Test seam: replaces the live UT read.</summary>
        internal static Func<double> UtOverrideForTesting;

        /// <summary>
        /// Test seam: replaces the live future-use scan of one vessel (pid, launch guid, crew,
        /// space-object flag, UT) with a canned answer (null = no use).
        /// </summary>
        internal static Func<uint, string, IList<string>, bool, double, ReFlyHoldEntry> FutureUseOverrideForTesting;

        internal static void ResetForTesting()
        {
            ChainsOverrideForTesting = null;
            UtOverrideForTesting = null;
            FutureUseOverrideForTesting = null;
        }

        /// <summary>
        /// Pure: true when a chain in <paramref name="chains"/> holds back the vessel
        /// <paramref name="pid"/> at <paramref name="currentUT"/>, the same answer a flight load
        /// gives when it decides to ghost it. <paramref name="liveGuidOf"/> answers the live
        /// launch guid for a pid (null when unknown).
        /// </summary>
        internal static bool IsHeldByCommittedFuture(
            IReadOnlyDictionary<uint, GhostChain> chains, uint pid, double currentUT,
            Func<uint, string> liveGuidOf, out GhostChain claiming)
        {
            claiming = null;
            if (pid == 0u || chains == null) return false;
            foreach (KeyValuePair<uint, GhostChain> kvp in chains)
            {
                GhostChain chain = kvp.Value;
                if (chain == null || chain.IsTerminated) continue;
                if (!GhostChainWalker.ShouldGhostChainAtUT(chain, currentUT)) continue;
                List<uint> held = ParsekFlight.SelectChainPidsToGhost(kvp.Key, chain, liveGuidOf);
                if (!held.Contains(pid)) continue;
                claiming = chain;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Live: is the real vessel held back by a committed future flight right now? Never
        /// throws; a failure reads as "not held", the pre-existing behaviour, unless the caller
        /// destroys on that answer and passes <paramref name="failureMeansHeld"/>.
        /// </summary>
        internal static bool IsHeldLive(
            Vessel v, string site, out GhostChain claiming, bool failureMeansHeld = false)
        {
            claiming = null;
            if (v == null) return false;
            return IsHeldLive(v.persistentId, LiveGuidOf(v), site, out claiming, failureMeansHeld);
        }

        /// <summary>
        /// Pure: the second arm of the hold, the rewind hold classifier's own future-use arm
        /// (<c>ParsekScenario.ScanCommittedFutureUses</c>: a committed recording of this launch
        /// flies or recovers it, a committed dock or board changes it, a committed rescue takes a
        /// kerbal out of it, after the current UT; positive launch identity only). A stock
        /// revert's launch vessel is handed back to the player only for the reverted flight's
        /// own claims: the scan drops those per claim (<c>RewindVesselHold.IsRevertLaunchClaim</c>,
        /// saved with the holds, so it outlives a scene change and a cold load), and any other
        /// claim, a later flight of it in the same tree included, still holds the vessel. Returns the use of <paramref name="pid"/> or null.
        /// </summary>
        internal static ReFlyHoldEntry SelectFutureUse(IList<ReFlyHoldEntry> futureEntries, uint pid)
        {
            if (futureEntries == null || pid == 0u) return null;
            for (int i = 0; i < futureEntries.Count; i++)
            {
                if (futureEntries[i] != null && futureEntries[i].Pid == pid)
                    return futureEntries[i];
            }
            return null;
        }

        /// <summary>The launch guid of a live vessel, or null when it has none.</summary>
        internal static string LiveGuidOf(Vessel v)
        {
            return v != null && v.id != Guid.Empty ? v.id.ToString("N") : null;
        }

        /// <summary>
        /// <see cref="IsHeldLive(Vessel, string, out GhostChain)"/> for the vessel's pid and
        /// launch guid (null when unknown). Never throws.
        /// </summary>
        internal static bool IsHeldLive(
            uint pid, string liveGuid, string site, out GhostChain claiming, bool failureMeansHeld = false)
        {
            claiming = null;
            try
            {
                if (GhostMapPresence.IsGhostMapVessel(pid)) return false;
                Dictionary<uint, GhostChain> chains = ReadChains();
                bool hasChains = chains != null && chains.Count > 0;
                bool futureArm = HasFutureUseInputs();
                if (!hasChains && !futureArm) return false;
                double now = ReadUT();
                if (hasChains
                    && IsHeldByCommittedFuture(chains, pid, now,
                        p => p == pid ? liveGuid : LiveGuidOf(p), out claiming))
                    return true;
                claiming = null;
                if (!futureArm) return false;
                Vessel live = FutureUseOverrideForTesting == null ? FlightRecorder.FindVesselByPid(pid) : null;
                ReFlyHoldEntry use = ReadFutureUse(
                    pid, liveGuid, ReadCrew(live), IsSpaceObject(live), ReadRootPartUid(live), now,
                    DamagedShips.ShipOfPiece(live?.protoVessel));
                if (use == null) return false;
                LogFutureUseHold(site, pid, use);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "held-check-threw-" + pid.ToString(CultureInfo.InvariantCulture),
                    "Claimed-vessel check threw " + ex.GetType().Name + ": " + ex.Message
                    + " site=" + (site ?? "?") + " pid=" + pid.ToString(CultureInfo.InvariantCulture)
                    + " - treating the vessel as " + (failureMeansHeld ? "held" : "not held"));
                claiming = null;
                return failureMeansHeld;
            }
        }

        /// <summary>One vessel a committed future flight holds, as a launch-site clear found it.</summary>
        internal struct HeldVessel
        {
            internal uint Pid;
            internal string Name;
            internal GhostChain Claiming;
        }

        /// <summary>One vessel standing at a launch site (a stock <c>ProtoVessel</c>'s identity).</summary>
        internal struct SiteVessel
        {
            internal uint Pid;
            internal string Guid;
            internal string Name;
        }

        /// <summary>
        /// Pure: the vessels in <paramref name="candidates"/> a chain holds back at
        /// <paramref name="currentUT"/>, each by <see cref="IsHeldByCommittedFuture"/> with its
        /// own launch guid (<paramref name="otherGuidOf"/> answers any other pid; may be null).
        /// </summary>
        internal static List<HeldVessel> SelectHeld(
            IReadOnlyDictionary<uint, GhostChain> chains, double currentUT,
            IList<SiteVessel> candidates, Func<uint, string> otherGuidOf)
        {
            var held = new List<HeldVessel>();
            if (chains == null || candidates == null) return held;
            for (int i = 0; i < candidates.Count; i++)
            {
                SiteVessel c = candidates[i];
                bool isHeld = IsHeldByCommittedFuture(chains, c.Pid, currentUT,
                    p => p == c.Pid ? c.Guid : (otherGuidOf != null ? otherGuidOf(p) : null),
                    out GhostChain claiming);
                if (isHeld)
                    held.Add(new HeldVessel { Pid = c.Pid, Name = c.Name, Claiming = claiming });
            }
            return held;
        }

        /// <summary>
        /// Live: the stock <c>ProtoVessel</c>s (a launch-site clear's obstructions) a committed
        /// future flight holds right now; one chain walk for the whole list. Never throws; a
        /// failure reads as "none held", the pre-existing behaviour.
        /// </summary>
        internal static List<HeldVessel> FindHeldLive(IList<ProtoVessel> vessels, string site)
        {
            var none = new List<HeldVessel>();
            if (vessels == null || vessels.Count == 0) return none;
            try
            {
                var candidates = new List<SiteVessel>(vessels.Count);
                for (int i = 0; i < vessels.Count; i++)
                {
                    ProtoVessel pv = vessels[i];
                    if (pv == null || pv.persistentId == 0u) continue;
                    if (GhostMapPresence.IsGhostMapVessel(pv.persistentId)) continue;
                    candidates.Add(new SiteVessel
                    {
                        Pid = pv.persistentId,
                        Guid = pv.vesselID != Guid.Empty ? pv.vesselID.ToString("N") : null,
                        Name = pv.vesselName
                    });
                }
                if (candidates.Count == 0) return none;
                Dictionary<uint, GhostChain> chains = ReadChains();
                bool hasChains = chains != null && chains.Count > 0;
                bool futureArm = HasFutureUseInputs();
                if (!hasChains && !futureArm) return none;
                double now = ReadUT();
                List<HeldVessel> held = hasChains
                    ? SelectHeld(chains, now, candidates, LiveGuidOf)
                    : new List<HeldVessel>();
                if (!futureArm) return held;
                var rest = new List<ProtoVessel>();
                for (int i = 0; i < vessels.Count; i++)
                {
                    ProtoVessel pv = vessels[i];
                    if (pv == null || pv.persistentId == 0u) continue;
                    if (GhostMapPresence.IsGhostMapVessel(pv.persistentId)) continue;
                    bool already = false;
                    for (int h = 0; h < held.Count; h++)
                        if (held[h].Pid == pv.persistentId) { already = true; break; }
                    if (!already) rest.Add(pv);
                }
                List<ReFlyHoldEntry> uses = ReadFutureUses(rest, now);
                for (int i = 0; i < rest.Count; i++)
                {
                    if (uses[i] == null) continue;
                    LogFutureUseHold(site, rest[i].persistentId, uses[i]);
                    held.Add(new HeldVessel { Pid = rest[i].persistentId, Name = rest[i].vesselName, Claiming = null });
                }
                return held;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "held-site-check-threw-" + (site ?? "?"),
                    "Claimed-vessel launch-site check threw " + ex.GetType().Name + ": " + ex.Message
                    + " site=" + (site ?? "?") + " - treating the site's vessels as not held");
                return none;
            }
        }

        /// <summary>The hover sentence for a held vessel, in the reservation wording.</summary>
        internal static string HoldSentence(GhostChain claiming)
        {
            return ReservationExplanation.ClaimedVesselHold(
                claiming != null ? claiming.SpawnUT : double.NaN,
                ReservationExplanation.DefaultDateFormatter);
        }

        /// <summary>One Info line for a refused or greyed action.</summary>
        internal static void LogBlocked(string action, uint pid, string vesselName, GhostChain claiming)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag,
                "Blocked " + (action ?? "?") + " of claimed vessel '" + (vesselName ?? "?")
                + "' pid=" + pid.ToString(ic)
                + " chainTip=" + (claiming?.TipRecordingId ?? "<none>")
                + " spawnUT=" + (claiming != null ? claiming.SpawnUT.ToString("R", ic) : "NaN")
                + (claiming != null
                    ? " - a committed future flight holds this vessel until its chain tip spawns"
                    : " - a committed future flight flies, recovers or changes this vessel later"));
        }

        /// <summary>
        /// The future-use arm for one live vessel at <paramref name="now"/>: the rewind hold
        /// classifier's scan over that vessel alone (no chain walk: the chain arm ran first),
        /// then <see cref="SelectFutureUse"/>.
        /// </summary>
        private static ReFlyHoldEntry ReadFutureUse(
            uint pid, string liveGuid, IList<string> crew, bool spaceObject, uint rootPartUid, double now,
            DamagedShip pieceOf)
        {
            if (FutureUseOverrideForTesting != null)
                return FutureUseOverrideForTesting(pid, liveGuid, crew, spaceObject, now);
            if (ChainsOverrideForTesting != null) return null;
            if (pid == 0u || double.IsNaN(now) || double.IsInfinity(now)) return null;
            var world = new List<(uint pid, string guid, IList<string> crew)>
            {
                (pid, liveGuid, crew ?? new List<string>())
            };
            Dictionary<uint, string> spaceObjects = null;
            if (spaceObject && VesselLaunchIdentity.NormalizeGuid(liveGuid) != null)
                spaceObjects = new Dictionary<uint, string> { { pid, liveGuid } };
            var rootParts = new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>
            {
                { pid, new ReFlyInvokeHold.RootPartWitness(liveGuid, rootPartUid) { PieceOf = pieceOf } }
            };
            ParsekScenario.CommittedFutureUseScan scan = ParsekScenario.ScanLiveCommittedFutureUses(
                world, spaceObjects, rootParts, now, includeChains: false, changeClaims: out _);
            return SelectFutureUse(scan.FutureEntries, pid);
        }

        /// <summary>
        /// The future-use arm for several vessels at once (one scan over all of them), in the
        /// order of <paramref name="vessels"/>: each slot holds that vessel's use or null.
        /// </summary>
        private static List<ReFlyHoldEntry> ReadFutureUses(List<ProtoVessel> vessels, double now)
        {
            var result = new List<ReFlyHoldEntry>();
            if (vessels == null) return result;
            var world = new List<(uint pid, string guid, IList<string> crew)>();
            var spaceObjects = new Dictionary<uint, string>();
            for (int i = 0; i < vessels.Count; i++)
            {
                ProtoVessel pv = vessels[i];
                string guid = pv.vesselID != Guid.Empty ? pv.vesselID.ToString("N") : null;
                IList<string> crew = ReadCrew(pv);
                bool spaceObject = pv.vesselType == VesselType.SpaceObject;
                world.Add((pv.persistentId, guid, crew ?? new List<string>()));
                if (spaceObject && guid != null && !spaceObjects.ContainsKey(pv.persistentId))
                    spaceObjects[pv.persistentId] = guid;
                if (FutureUseOverrideForTesting != null)
                    result.Add(FutureUseOverrideForTesting(pv.persistentId, guid, crew, spaceObject, now));
            }
            if (FutureUseOverrideForTesting != null) return result;
            List<ReFlyHoldEntry> entries = null;
            if (ChainsOverrideForTesting == null && world.Count > 0
                && !double.IsNaN(now) && !double.IsInfinity(now))
            {
                ParsekScenario.CommittedFutureUseScan scan = ParsekScenario.ScanLiveCommittedFutureUses(
                    world, spaceObjects.Count > 0 ? spaceObjects : null,
                    ParsekScenario.CollectRootPartWitnesses(vessels), now, includeChains: false,
                    changeClaims: out _);
                entries = scan.FutureEntries;
            }
            for (int i = 0; i < world.Count; i++)
                result.Add(SelectFutureUse(entries, world[i].pid));
            return result;
        }

        /// <summary>
        /// Whether the future-use arm can find anything: a test answer is installed, or (with no
        /// chain test seam) the effective recording set is not empty. Keeps a game with no
        /// committed recording off the clock and vessel reads, as before.
        /// </summary>
        private static bool HasFutureUseInputs()
        {
            if (FutureUseOverrideForTesting != null) return true;
            if (ChainsOverrideForTesting != null) return false;
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            return ers != null && ers.Count > 0;
        }

        private static void LogFutureUseHold(string site, uint pid, ReFlyHoldEntry use)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited(Tag,
                "future-use-hold-" + pid.ToString(ic) + "-" + (use.Evidence ?? "?") + "-" + (use.RecordingId ?? "?"),
                "Claimed vessel held by a committed future use: pid=" + pid.ToString(ic)
                + " evidence=" + (use.Evidence ?? "?") + " rec=" + (use.RecordingId ?? "<none>")
                + " firstClaimUT=" + use.FirstClaimUT.ToString("R", ic)
                + " site=" + (site ?? "?") + " - the rewind hold classifier's own arm");
        }

        private static IList<string> ReadCrew(Vessel v)
        {
            if (v == null) return null;
            List<ProtoCrewMember> crew = null;
            try { crew = v.protoVessel != null ? v.protoVessel.GetVesselCrew() : v.GetVesselCrew(); }
            catch (Exception) { crew = null; }
            return CrewNames(crew);
        }

        private static IList<string> ReadCrew(ProtoVessel pv)
        {
            if (pv == null) return null;
            List<ProtoCrewMember> crew = null;
            try { crew = pv.GetVesselCrew(); }
            catch (Exception) { crew = null; }
            return CrewNames(crew);
        }

        private static IList<string> CrewNames(List<ProtoCrewMember> crew)
        {
            var names = new List<string>();
            if (crew != null)
                for (int c = 0; c < crew.Count; c++)
                    if (crew[c] != null && !string.IsNullOrEmpty(crew[c].name))
                        names.Add(crew[c].name);
            return names;
        }

        private static bool IsSpaceObject(Vessel v)
        {
            try { return v != null && v.vesselType == VesselType.SpaceObject; }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The flightID of a live vessel's root part (the loaded root part, else its proto
        /// vessel's root), or 0 when it has none. Never throws.
        /// </summary>
        private static uint ReadRootPartUid(Vessel v)
        {
            if (v == null) return 0u;
            try
            {
                if (v.rootPart != null) return v.rootPart.flightID;
                ProtoVessel pv = v.protoVessel;
                if (pv?.protoPartSnapshots != null && pv.rootIndex >= 0
                    && pv.rootIndex < pv.protoPartSnapshots.Count
                    && pv.protoPartSnapshots[pv.rootIndex] != null)
                    return pv.protoPartSnapshots[pv.rootIndex].flightID;
            }
            catch (Exception) { }
            return 0u;
        }

        private static Dictionary<uint, GhostChain> ReadChains()
        {
            if (ChainsOverrideForTesting != null) return ChainsOverrideForTesting();
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            if (trees == null || trees.Count == 0) return null;
            // The walker ignores its UT argument; the spawn-UT test is applied per call.
            return GhostChainWalker.ComputeAllGhostChains(trees, 0.0);
        }

        private static double ReadUT()
        {
            if (UtOverrideForTesting != null) return UtOverrideForTesting();
            return Planetarium.GetUniversalTime();
        }

        private static string LiveGuidOf(uint pid)
        {
            if (ChainsOverrideForTesting != null) return null;
            Vessel vessel = FlightRecorder.FindVesselByPid(pid);
            return vessel != null && vessel.id != Guid.Empty ? vessel.id.ToString("N") : null;
        }
    }
}
