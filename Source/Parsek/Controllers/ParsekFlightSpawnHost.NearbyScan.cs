using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// [ERS-exempt] A drawn ghost is found by its index in the raw committed list, the space of the
// engine's index-keyed ghost slots, and the ship it shows is followed through committed recordings by
// id; no visibility is decided here (as in ParsekFlightSpawnHost.cs).
namespace Parsek
{
    // Real Spawn Control's proximity scan (flight recorder design 14.6): every ghost drawn beside the
    // player, what each turns into, and the measured start of the jump to it.
    internal sealed partial class ParsekFlightSpawnHost
    {
        private const string HoldKeyPrefix = "hold:";

        /// <summary>One ghost drawn in the flight scene, as the scan reads it.</summary>
        private struct DrawnShipGhost
        {
            /// <summary>The recording's id; the id with the loop cycle for a further copy; or
            /// <c>hold:&lt;pid&gt;</c> for the stand-in of a ship held back for a later flight, with its launch
            /// added when it waits beside another launch of the same craft.</summary>
            public string Key;
            public Vector3d Position;
            public string VesselName;
            /// <summary>The recording the ghost plays; for a stand-in the first flight that uses the ship.</summary>
            public Recording Recording;
            public int RecordingIndex;
            /// <summary>A loop's replay: never real.</summary>
            public bool Replay;
            /// <summary>The orbit of a ghost that only waits (past its recording's end, or a stand-in).</summary>
            public OrbitSegment? WaitsOn;
            public double WaitsUntilUT;
            /// <summary>A stand-in's chain and pid; null and 0 for a recording's ghost.</summary>
            public GhostChain HoldChain;
            public uint HoldPid;
            /// <summary>The launch of a stand-in's ship: two launches of one craft share the pid.</summary>
            public string HoldLaunchGuid;
        }

        private readonly List<DrawnShipGhost> drawnShipGhostScratch = new List<DrawnShipGhost>();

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

        private static bool IsDrawn(GhostPlaybackState state)
            => state != null && state.ghost != null && state.ghost.activeSelf;

        /// <summary>Where the target marker sits too, so the window's distance is the one the marker shows.</summary>
        private static Vector3 HullCentreOf(GhostPlaybackState state)
            => GhostHullCentre.TryRead(state, out Vector3 centre) ? centre : state.ghost.transform.position;

        /// <summary>
        /// Every ship ghost drawn now: each recording's ghost with its further loop copies, and the
        /// stand-ins of ships held back for a later flight. Debris is left out (owner, 2026-12-05,
        /// DEBRIS-APPEAR-NO-TOAST: the window is for ships the player can control).
        /// </summary>
        private void CollectDrawnShipGhosts(double currentUT, List<DrawnShipGhost> into)
        {
            into.Clear();
            var committed = RecordingStore.CommittedRecordings;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            double loopIntervalSeconds = GhostPlaybackLogic.ResolveGlobalAutoLoopIntervalSeconds();
            foreach (var kvp in host.ghostStates)
            {
                int i = kvp.Key;
                if (i < 0 || i >= rows.Count || rows[i] == null || rows[i].IsDebris)
                    continue;
                bool shipRow = i >= committed.Count;
                Recording rec = shipRow ? rows[i] : committed[i];
                GhostPlaybackState chosen = ResolveSpawnGhost(i, kvp.Value);
                if (IsDrawn(chosen))
                {
                    var ghost = new DrawnShipGhost
                    {
                        Key = rec.RecordingId,
                        Position = HullCentreOf(chosen),
                        VesselName = rec.VesselName,
                        Recording = rec,
                        RecordingIndex = i,
                        Replay = shipRow || GhostPlaybackLogic.IsLoopReplay(
                            i, committed, host.Lane.cachedLoopUnits, loopIntervalSeconds, currentUT,
                            chosen.loopCycleIndex),
                        WaitsUntilUT = double.NaN,
                    };
                    if (host.policy != null && !string.IsNullOrEmpty(rec.RecordingId)
                        && host.policy.continuationCoasts.TryGetValue(rec.RecordingId, out ContinuationCoast coast)
                        && !coast.Stands)
                    {
                        ghost.WaitsOn = coast.Segment;
                        ghost.WaitsUntilUT = coast.TakeoverUT;
                    }
                    into.Add(ghost);
                }
                AddFurtherCopy(i, rec, kvp.Value, chosen, into);
                if (host.engine != null
                    && host.engine.overlapGhosts.TryGetValue(i, out List<GhostPlaybackState> copies))
                    for (int c = 0; c < copies.Count; c++)
                        AddFurtherCopy(i, rec, copies[c], chosen, into);
            }

            foreach (var kvp in host.PlaybackHost.claimedVesselHoldGhosts)
                AddStandIn(HoldKey(kvp.Value), kvp.Value, currentUT, into);
            // The ships that wait beside another launch of the same craft, whose number they share.
            foreach (var kvp in host.PlaybackHost.siblingHoldGhosts)
                AddStandIn(HoldKeyPrefix + kvp.Key, kvp.Value, currentUT, into);
        }

        private static string HoldKey(ParsekFlight.ClaimedVesselHoldGhostState s)
            => HoldKeyPrefix + (s != null ? s.pid : 0u).ToString(CultureInfo.InvariantCulture);

        private static bool IsDrawn(ParsekFlight.ClaimedVesselHoldGhostState s)
            => s != null && s.ghost != null && s.ghost.activeSelf;

        private void AddStandIn(
            string key, ParsekFlight.ClaimedVesselHoldGhostState s, double currentUT, List<DrawnShipGhost> into)
        {
            if (!IsDrawn(s) || s.body == null)
                return;
            ConfigNode[] parts = s.visual?.GetNodes("PART");
            if (parts == null || parts.Length == 0)
                return;
            string launchGuid = s.mapHold?.Entry?.LaunchGuid;
            GhostChain chain = GhostChainWalker.FindChainForVessel(host.activeGhostChains, s.chainPid);
            Recording firstUse = NearbySpawnTargetResolver.FindFirstFlightOf(
                RecordingStore.CommittedRecordings, s.pid, launchGuid, currentUT, out int firstUseIndex);
            into.Add(new DrawnShipGhost
            {
                Key = key,
                Position = GhostHullCentre.TryRead(s.ghost, out Vector3 hull) ? hull : s.ghost.transform.position,
                VesselName = s.vesselName,
                Recording = firstUse,
                RecordingIndex = firstUseIndex,
                WaitsOn = s.orbit != null
                    ? (OrbitSegment?)TimeJumpReference.SegmentFromOrbit(
                        s.orbit, s.body.bodyName, 0.0, currentUT, double.PositiveInfinity)
                    : null,
                // The hold's own first use: also a docking or a pickup by another ship's flight.
                WaitsUntilUT = Math.Min(
                    firstUse != null ? firstUse.StartUT : double.PositiveInfinity,
                    s.mapHold?.Entry != null ? s.mapHold.Entry.FirstClaimUT : double.PositiveInfinity),
                HoldChain = chain,
                HoldPid = s.pid,
                HoldLaunchGuid = launchGuid,
            });
        }

        private static void AddFurtherCopy(
            int index, Recording rec, GhostPlaybackState copy, GhostPlaybackState chosen, List<DrawnShipGhost> into)
        {
            if (ReferenceEquals(copy, chosen) || !IsDrawn(copy))
                return;
            into.Add(new DrawnShipGhost
            {
                Key = rec.RecordingId + "#" + copy.loopCycleIndex.ToString(CultureInfo.InvariantCulture),
                Position = HullCentreOf(copy),
                VesselName = rec.VesselName,
                Recording = rec,
                RecordingIndex = index,
                Replay = true,
                WaitsUntilUT = double.NaN,
            });
        }

        /// <summary>
        /// World position of the ghost named by <paramref name="key"/> this frame (its transform, not
        /// the middle of its hull: a placement compares it with the recorded path), or null when it is
        /// not drawn. The key is a recording id, or a stand-in's (<see cref="NearbySpawnCandidate.drawnKey"/>).
        /// </summary>
        internal Vector3d? TryGetDrawnGhostWorldPosition(string key)
        {
            if (string.IsNullOrEmpty(key) || host.engine == null)
                return null;
            if (key.StartsWith(HoldKeyPrefix, StringComparison.Ordinal))
            {
                foreach (var kvp in host.PlaybackHost.claimedVesselHoldGhosts)
                    if (IsDrawn(kvp.Value) && key == HoldKey(kvp.Value))
                        return kvp.Value.ghost.transform.position;
                foreach (var kvp in host.PlaybackHost.siblingHoldGhosts)
                    if (IsDrawn(kvp.Value) && key == HoldKeyPrefix + kvp.Key)
                        return kvp.Value.ghost.transform.position;
                return null;
            }
            var committed = RecordingStore.CommittedRecordings;
            foreach (var kvp in host.ghostStates)
            {
                int i = kvp.Key;
                GhostPlaybackState state = ResolveSpawnGhost(i, kvp.Value);
                if (!IsDrawn(state) || i < 0 || i >= committed.Count || committed[i] == null)
                    continue;
                if (committed[i].RecordingId == key)
                    return state.ghost.transform.position;
            }
            return null;
        }

        /// <summary>The drawn ghost the placement measures against: the ship's own when it is drawn (after the
        /// jump), else the earlier flight's or stand-in the Warp was pressed for.</summary>
        private Func<Vector3d?> DrawnReferenceOf(Recording target, PlacementReferencePath path)
        {
            string targetId = target.RecordingId;
            string drawnKey = path?.DrawnKey;
            return () => TryGetDrawnGhostWorldPosition(targetId) ?? TryGetDrawnGhostWorldPosition(drawnKey);
        }

        /// <summary>The ship's drawn ghost of the moment it is asked for: a departure may belong to a later
        /// flight than the one drawn at the click, and that flight is not the one that spawns either.</summary>
        private Func<Vector3d?> DrawnReferenceNow(Recording rec, PlacementReferencePath path)
        {
            if (path == null)
                return () => TryGetDrawnGhostWorldPosition(rec.RecordingId);
            return () => TryGetDrawnGhostWorldPosition(
                    path.RecordingAt(Planetarium.GetUniversalTime()).Recording?.RecordingId)
                ?? TryGetDrawnGhostWorldPosition(path.DrawnKey);
        }

        /// <summary>
        /// Lists every ghost drawn within the list bounds, each with the moment it becomes real or the
        /// reason it never does (flight recorder design 14.6). Populates nearbySpawnCandidates.
        /// </summary>
        private void CollectNearbySpawnCandidates(Vector3d activePos, bool onRails, double currentUT)
        {
            int seeding = 0, beyondRadius = 0, tooFastToList = 0, alreadyReal = 0, neverReal = 0;
            float now = Time.time;
            var seenKeys = new HashSet<string>();
            CollectDrawnShipGhosts(currentUT, drawnShipGhostScratch);
            var drawnKeys = new HashSet<string>();
            for (int g = 0; g < drawnShipGhostScratch.Count; g++)
                if (!string.IsNullOrEmpty(drawnShipGhostScratch[g].Key))
                    drawnKeys.Add(drawnShipGhostScratch[g].Key);

            for (int g = 0; g < drawnShipGhostScratch.Count; g++)
            {
                DrawnShipGhost ghost = drawnShipGhostScratch[g];
                if (string.IsNullOrEmpty(ghost.Key))
                    continue;
                double dist = Vector3d.Distance(activePos, ghost.Position);
                // Speed tracking radius: ghosts beyond it are neither sampled nor listed.
                if (dist > ParsekFlight.NearbySpawnTrackRadius)
                    continue;

                // Frame-agnostic relative speed: d(active_pos - ghost_pos)/dt across consecutive
                // scans, not a difference of KSP's and playback's velocity vectors, which are in no
                // guaranteed common frame. Both positions are read in the same Update tick, so
                // floating-origin and krakensbane shifts cancel in the per-sample relative vector.
                seenKeys.Add(ghost.Key);
                uint shipPid = ghost.HoldPid != 0 ? ghost.HoldPid : ghost.Recording?.VesselPersistentId ?? 0;
                bool hasPrev = host.proximityVelocitySamples.TryGetValue(ghost.Key, out var prev)
                    || TryTakeOverSample(host.proximityVelocitySamples, shipPid, drawnKeys, out prev);
                host.proximityVelocitySamples[ghost.Key] = new ParsekFlight.ProximityVelocitySample
                {
                    activePos = activePos,
                    ghostPos = ghost.Position,
                    time = now,
                    shipPid = shipPid,
                    onRails = onRails,
                };
                float dt = hasPrev ? now - prev.time : 0f;
                double relSpeed = hasPrev && jumpedRows.CanCompare(prev.onRails, onRails)
                    ? SelectiveSpawnUI.ComputeRelativeSpeed(
                        activePos, ghost.Position, prev.activePos, prev.ghostPos, dt,
                        ProximityVelocitySampleMinDt, ProximityVelocitySampleMaxDt)
                    : double.PositiveInfinity;
                bool carried = double.IsInfinity(relSpeed) && jumpedRows.Waiting
                    && dist <= ParsekFlight.NearbySpawnRadius
                    && jumpedRows.Keeps(ResolveSpawnTarget(ghost, currentUT).Recording?.RecordingId ?? ghost.Key);
                if (!carried && !hasPrev)
                {
                    // First sighting in range: no speed until the next scan.
                    seeding++;
                    continue;
                }
                if (!carried && !SelectiveSpawnUI.IsListedCandidate(
                        dist, relSpeed, ParsekFlight.NearbySpawnRadius, ParsekFlight.MaxListRelativeSpeed))
                {
                    if (dist > ParsekFlight.NearbySpawnRadius) beyondRadius++;
                    else tooFastToList++;
                    continue;
                }

                NearbySpawnTarget target = ResolveSpawnTarget(ghost, currentUT);
                if (target.NeverReal != NeverRealReason.Replay && IsAlreadyReal(target.Recording))
                {
                    alreadyReal++;
                    jumpedRows.Measured(target.Recording.RecordingId);
                    LogSpawnTargetOnChange(ghost, target, "already-real");
                    continue;
                }
                LogSpawnTargetOnChange(ghost, target, null);
                if (target.NeverReal != NeverRealReason.None)
                    neverReal++;
                Vector3d relativeVelocity = double.IsInfinity(relSpeed)
                    ? Vector3d.zero
                    : ((ghost.Position - activePos) - (prev.ghostPos - prev.activePos)) / dt;
                NearbySpawnCandidate row = BuildCandidate(ghost, target, dist, relSpeed, relativeVelocity, currentUT);
                if (!carried)
                    jumpedRows.Measured(row.recordingId);
                host.nearbySpawnCandidates.Add(row);
            }
            jumpedRows.KeepOnly(host.nearbySpawnCandidates, now);
            drawnShipGhostScratch.Clear();

            // Drop samples of ghosts that are no longer in range, so the cache doesn't grow
            // unboundedly across a long session.
            PruneStaleProximitySamples(host.proximityVelocitySamples, seenKeys);

            // Printed when the counts change, not every 1.5 s scan.
            if (ParsekLog.IsVerboseEnabled && seenKeys.Count > 0)
                ParsekLog.VerboseOnChange("Flight",
                    "proximity-scan-summary",
                    string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}",
                        host.nearbySpawnCandidates.Count, seeding, beyondRadius, tooFastToList, alreadyReal, neverReal),
                    string.Format(CultureInfo.InvariantCulture,
                        "Proximity check: listed {0} ({1} never real) + {2} seeding first sample + {3} beyond list radius {4:F0}m + {5} faster than {6:F0} m/s + {7} already real",
                        host.nearbySpawnCandidates.Count, neverReal, seeding, beyondRadius,
                        ParsekFlight.NearbySpawnRadius, tooFastToList, ParsekFlight.MaxListRelativeSpeed, alreadyReal));
        }

        private NearbySpawnCandidate BuildCandidate(
            DrawnShipGhost ghost, NearbySpawnTarget target, double dist, double relSpeed,
            Vector3d relativeVelocity, double currentUT)
        {
            Recording rec = target.Recording;
            var cand = new NearbySpawnCandidate
            {
                vesselName = ghost.VesselName,
                distance = dist,
                relativeSpeed = relSpeed,
                relativeVelocity = relativeVelocity,
                drawnKey = ghost.Key,
                recordingId = rec != null ? rec.RecordingId : ghost.Key,
                recordingIndex = rec != null
                    ? IndexOfCommittedRecordingId(RecordingStore.CommittedRecordings, rec.RecordingId)
                    : -1,
                endUT = rec != null ? GhostPlaybackLogic.BecomesRealAtUT(rec) : double.NaN,
                neverReal = target.NeverReal,
            };
            if (target.NeverReal != NeverRealReason.None || rec == null)
                return cand;

            // A ship that leaves its orbit before it becomes real takes the player to just before that
            // (owner, 2026-12-31): the player sees it go and has to follow it.
            PlacementReferencePath path = BuildReferencePath(ghost, target, relSpeed, relativeVelocity);
            MoveGateVerdict gate = MoveGateVerdict.Pass;
            if (cand.endUT > currentUT && TimeJumpManager.TryFindDeparture(
                    rec, path, currentUT, BorrowedFocus.FlownVessel(), out ShipDeparture departure))
            {
                cand.willDepart = true;
                cand.departureUT = departure.DepartureUT;
                cand.departureCoastStartUT = departure.CoastStartUT;
                cand.departureKind = departure.Kind;
                cand.destination = departure.Destination;
                if (!JumpLead.IsWithin(departure.DepartureUT, currentUT))
                    gate = EvaluateLeavesMoveGateForScan(rec, path, currentUT, departure);
            }
            else if (cand.endUT > currentUT)
            {
                gate = EvaluateReadyMoveGateForScan(rec, path, currentUT);
            }
            cand.moveRefusal = gate.Refusal;
            cand.moveRefusalDetail = gate.Detail;
            return cand;
        }

        // ---------- what a ghost turns into ----------

        private NearbySpawnTarget ResolveSpawnTarget(DrawnShipGhost ghost, double currentUT)
        {
            if (ghost.Replay)
                return new NearbySpawnTarget { Recording = ghost.Recording, NeverReal = NeverRealReason.Replay };
            Recording start = ghost.Recording;
            // A stand-in's chain names the ship's last flight; without one the search starts at the
            // first flight that uses the ship.
            if (ghost.HoldChain != null)
                start = RecordingStore.TryFindCommittedRecordingById(ghost.HoldChain.TipRecordingId) ?? start;
            NearbySpawnTarget target = NearbySpawnTargetResolver.Resolve(
                start, ChainHoldingTheEnd, RecordingStore.TryFindCommittedRecordingById,
                r => GhostPlaybackLogic.IsNearbySpawnCandidateEligible(r, currentUT, host.activeGhostChains),
                FindSuccessor, r => ClassifyEndLive(r, currentUT));
            if (ghost.HoldPid == 0 || ghost.HoldChain != null)
                return target;
            target.NeverReal = WithHoldEvidence(
                target.NeverReal, FindHoldEvidence(ghost.HoldPid, ghost.HoldLaunchGuid));
            if (target.NeverReal == NeverRealReason.AfterAnotherFlight && ghost.Recording == null)
                ResolveHeldShipRelease(ghost, ref target);
            return target;
        }

        /// <summary>A ship with no flight of its own ahead, which its hold puts back after another flight has hit it or
        /// taken a kerbal out of it: real at that date. Left as it is when the hold puts none back then.</summary>
        private void ResolveHeldShipRelease(DrawnShipGhost ghost, ref NearbySpawnTarget target)
        {
            RewindVesselHold.Hold hold = FindRewindHold(ghost.HoldPid, ghost.HoldLaunchGuid);
            double releaseUT = RewindVesselHold.ReleaseUT(
                hold, EffectiveState.ComputeELS(), IsUsedItselfNextCached);
            if (double.IsNaN(releaseUT))
                return;
            OrbitSegment? orbit = null;
            if (ghost.WaitsOn.HasValue && !TryReadHoldOrbit(hold, ghost.WaitsOn.Value.bodyName, out orbit))
                return;
            target.Recording = RewindVesselHold.BuildReleaseStandIn(ghost.Key, ghost.VesselName, hold, releaseUT);
            target.Release = new HeldShipRelease { Pid = ghost.HoldPid, UT = releaseUT, Orbit = orbit };
            target.NeverReal = RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(hold.Snapshot, out _)
                ? NeverRealReason.MissingParts
                : NeverRealReason.None;
        }

        private RewindVesselHold.Hold usedNextHold;
        private double usedNextFromUT;
        private int usedNextVersion;
        private bool usedNext;

        // The question walks every chain, and the scan asks it each 1.5 s beside such a ship.
        private bool IsUsedItselfNextCached(RewindVesselHold.Hold hold)
        {
            int version = RecordingStore.StateVersion;
            if (!ReferenceEquals(hold, usedNextHold) || version != usedNextVersion
                || hold.Entry.FirstClaimUT != usedNextFromUT)
            {
                usedNext = ParsekScenario.IsHeldShipUsedItselfNext(hold);
                usedNextHold = hold;
                usedNextFromUT = hold.Entry.FirstClaimUT;
                usedNextVersion = version;
            }
            return usedNext;
        }

        private static bool TryReadHoldOrbit(RewindVesselHold.Hold hold, string bodyName, out OrbitSegment? orbit)
        {
            orbit = null;
            ConfigNode node = hold.Snapshot.GetNode("ORBIT");
            if (node == null)
                return false;
            Orbit own = new OrbitSnapshot(node).Load();
            if (OrbitReseed.HasNonFiniteOrbitElement(own, out _) || own.referenceBody == null
                || own.referenceBody.bodyName != bodyName)
                return false;
            orbit = TimeJumpReference.SegmentFromOrbit(own, bodyName, 0.0, own.epoch, double.PositiveInfinity);
            return true;
        }

        private static RewindVesselHold.Hold FindRewindHold(uint pid, string launchGuid)
        {
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; i < holds.Count; i++)
                if (IsHoldOf(holds[i]?.Entry, pid, launchGuid))
                    return holds[i];
            return null;
        }

        /// <summary>
        /// What the hold that keeps a waiting ship out of the world says about it
        /// (<see cref="ReFlyHoldEntry.Evidence"/>), over <paramref name="found"/>, what its flights say. A
        /// recovery or a loss is the ship's end whatever flights it had. A rescue pickup or a hit puts the
        /// ship back at that date, which only matters when no flight of its own does.
        /// </summary>
        internal static NeverRealReason WithHoldEvidence(NeverRealReason found, string evidence)
        {
            switch (evidence)
            {
                case ReFlyInvokeHold.EvidenceRecovery: return NeverRealReason.Recovered;
                case ReFlyInvokeHold.EvidenceTerminated: return NeverRealReason.Lost;
                case ReFlyInvokeHold.EvidenceRescue:
                    return found == NeverRealReason.None ? found : NeverRealReason.AfterAnotherFlight;
                default: return found;
            }
        }

        /// <summary>Why the ship of <paramref name="pid"/> and this launch is held back, from the rewind's holds or the
        /// Re-Fly session's; null for neither.</summary>
        private static string FindHoldEvidence(uint pid, string launchGuid)
        {
            RewindVesselHold.Hold hold = FindRewindHold(pid, launchGuid);
            if (hold != null)
                return hold.Entry.Evidence;
            ParsekScenario scenario = ParsekScenario.Instance;
            List<ReFlyHoldEntry> invoke = object.ReferenceEquals(null, scenario)
                ? null : scenario.ActiveReFlySessionMarker?.InvokeHolds;
            for (int i = 0; invoke != null && i < invoke.Count; i++)
                if (IsHoldOf(invoke[i], pid, launchGuid))
                    return invoke[i].Evidence;
            return null;
        }

        /// <summary>Pure: the hold is for this ship; an unknown launch falls back to the pid alone.</summary>
        internal static bool IsHoldOf(ReFlyHoldEntry entry, uint pid, string launchGuid)
            => entry != null && entry.Pid == pid
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(launchGuid, entry.LaunchGuid);

        private GhostChain ChainHoldingTheEnd(Recording rec)
            => GhostChainWalker.FindIntermediateLinkChain(host.activeGhostChains, rec);

        /// <summary>The recording that flies the ship of <paramref name="rec"/> on: the next piece of the same
        /// flight or branch, else the later flight that takes the ship over.</summary>
        internal static Recording FindSuccessor(Recording rec, GhostChain chain)
        {
            var committed = RecordingStore.CommittedRecordings;
            ParsekScenario scenario = ParsekScenario.Instance;
            int next = GhostPlaybackLogic.FindNextWatchTarget(rec, committed, RecordingStore.CommittedTrees, _ => true,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes);
            if (next >= 0 && next < committed.Count)
                return committed[next];
            GhostCommNetMath.ResolveContinuationTakeover(rec, committed, chain, out Recording carrier);
            return carrier;
        }

        private static NeverRealReason ClassifyEndLive(Recording rec, double currentUT)
        {
            return NearbySpawnTargetResolver.ClassifyEnd(rec, currentUT,
                EffectiveState.IsRecoveredByLedgerRowLive(rec),
                EffectiveState.IsTerminatedByLedgerRowLive(rec),
                GhostPlaybackLogic.TryRejectSpawnBeforeDamage(rec, currentUT, out _),
                RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(rec.VesselSnapshot, out _),
                GhostPlaybackLogic.HasSpawnableTerminal(rec));
        }

        /// <summary>The ship is already in the world, so its ghost offers nothing: it spawned, or it is the
        /// ship the player rewound to and flies.</summary>
        private static bool IsAlreadyReal(Recording rec)
        {
            return rec != null
                && (rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0
                    || (rec.SpawnSuppressedByRewind && GhostPlaybackLogic.AnyLiveRealVesselIsRecordedShip(rec, out _)));
        }

        private static void LogSpawnTargetOnChange(DrawnShipGhost ghost, NearbySpawnTarget target, string note)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            string targetId = target.Recording != null ? target.Recording.RecordingId : "(none)";
            string outcome = note ?? (target.NeverReal == NeverRealReason.None ? "becomes-real" : "never-real:" + target.NeverReal);
            ParsekLog.VerboseOnChange("Flight",
                "spawn-target|" + ghost.Key,
                targetId + "|" + outcome + (ghost.WaitsOn.HasValue ? "|waits" : string.Empty),
                string.Format(CultureInfo.InvariantCulture,
                    "Nearby ghost: '{0}' drawn={1} waits={2} -> {3} rec={4} endUT={5:F1} hops={6}",
                    ghost.VesselName, ghost.Key, ghost.WaitsOn.HasValue, outcome, targetId,
                    target.Recording != null ? GhostPlaybackLogic.BecomesRealAtUT(target.Recording) : double.NaN, target.Hops));
        }

        // ---------- where the jump starts from ----------

        private PlacementReferencePath BuildReferencePath(
            DrawnShipGhost ghost, NearbySpawnTarget target, double relSpeed, Vector3d relativeVelocity)
        {
            Recording drawn = ghost.Recording;
            return new PlacementReferencePath
            {
                DrawnKey = ghost.Key,
                WaitsOn = ghost.WaitsOn,
                WaitsUntilUT = target.Release?.UT ?? ghost.WaitsUntilUT,
                Release = target.Release,
                HasMeasuredState = !double.IsInfinity(relSpeed),
                MeasuredPosition = ghost.Position,
                MeasuredRelativeVelocity = relativeVelocity,
                RecordingAt = ut => new PathRecording
                {
                    Recording = NearbySpawnTargetResolver.FindRecordingAt(
                        drawn, ut, ChainHoldingTheEnd, FindSuccessor, out bool past),
                    PastItsEnd = past,
                },
                Flights = () => NearbySpawnTargetResolver.ListFlights(
                    drawn, target.Recording, ChainHoldingTheEnd, FindSuccessor),
            };
        }

        /// <summary>The path of the ghost a pressed row stands for, or null when the recording's own ghost is
        /// all there is (a caller with no row).</summary>
        private PlacementReferencePath BuildReferencePathFor(int recordingIndex, string drawnKey)
            => BuildReferencePathFor(recordingIndex, drawnKey, out _);

        /// <param name="heldShip">The stand-in recording of a ship its hold puts back, when the row is one's
        /// (<see cref="HeldShipRelease"/>: its row names no recording); else null.</param>
        private PlacementReferencePath BuildReferencePathFor(
            int recordingIndex, string drawnKey, out Recording heldShip)
        {
            heldShip = null;
            NearbySpawnCandidate? row = FindRow(recordingIndex, drawnKey);
            if (!row.HasValue)
                return null;
            double currentUT = Planetarium.GetUniversalTime();
            CollectDrawnShipGhosts(currentUT, drawnShipGhostScratch);
            PlacementReferencePath path = null;
            for (int g = 0; g < drawnShipGhostScratch.Count && path == null; g++)
            {
                DrawnShipGhost ghost = drawnShipGhostScratch[g];
                if (ghost.Key != row.Value.drawnKey)
                    continue;
                NearbySpawnTarget target = recordingIndex < 0
                    ? ResolveSpawnTarget(ghost, currentUT)
                    : new NearbySpawnTarget { Recording = RecordingStore.TryFindCommittedRecordingById(row.Value.recordingId) };
                if (target.Release != null && target.NeverReal == NeverRealReason.None)
                    heldShip = target.Recording;
                path = BuildReferencePath(ghost, target, row.Value.relativeSpeed, row.Value.relativeVelocity);
            }
            drawnShipGhostScratch.Clear();
            return path;
        }

        private NearbySpawnCandidate? FindRow(int recordingIndex, string drawnKey)
        {
            for (int c = 0; c < host.nearbySpawnCandidates.Count; c++)
            {
                NearbySpawnCandidate cand = host.nearbySpawnCandidates[c];
                if (cand.recordingIndex == recordingIndex && (drawnKey == null || cand.drawnKey == drawnKey))
                    return cand;
            }
            return null;
        }

        // ---------- the move gates ----------

        /// <summary>
        /// Scan side of the move gates (plan 1.4): the refusal for a Leaves row, logged only
        /// when it changes for that recording.
        /// </summary>
        private MoveGateVerdict EvaluateLeavesMoveGateForScan(
            Recording rec, PlacementReferencePath path, double currentUT, ShipDeparture departure)
        {
            return LogMoveGateOnChange(rec, TimeJumpManager.EvaluateLeavesMoveGate(
                rec, path, currentUT,
                TimeJumpManager.ResolveDepartureTarget(departure.DepartureUT, departure.CoastStartUT, currentUT),
                departure.DepartureUT, BorrowedFocus.FlownVessel()));
        }

        /// <summary>
        /// Scan side of the Ready move gates (plan Step 2 item 3), logged only when the
        /// refusal changes for that recording.
        /// </summary>
        private MoveGateVerdict EvaluateReadyMoveGateForScan(
            Recording rec, PlacementReferencePath path, double currentUT)
        {
            return LogMoveGateOnChange(rec, TimeJumpManager.EvaluateReadyMoveGate(
                rec, path, currentUT, BorrowedFocus.FlownVessel()));
        }

        /// <summary>
        /// Pure: the last sample of the same ship under a key that is no longer drawn. The ghost beside the
        /// player goes from one flight of a ship to the next, and its row must not go for a scan with it.
        /// </summary>
        internal static bool TryTakeOverSample(
            Dictionary<string, ParsekFlight.ProximityVelocitySample> samples, uint shipPid,
            HashSet<string> drawnKeys, out ParsekFlight.ProximityVelocitySample sample)
        {
            sample = default(ParsekFlight.ProximityVelocitySample);
            if (shipPid == 0)
                return false;
            foreach (var kvp in samples)
            {
                if (kvp.Value.shipPid != shipPid || drawnKeys.Contains(kvp.Key))
                    continue;
                sample = kvp.Value;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Drops the velocity samples of ghosts the scan no longer saw. Skipped when the
        /// cache holds no more entries than the scan saw.
        /// </summary>
        internal static void PruneStaleProximitySamples(
            Dictionary<string, ParsekFlight.ProximityVelocitySample> samples,
            HashSet<string> seenKeys)
        {
            if (samples.Count > seenKeys.Count)
            {
                var stale = new List<string>();
                foreach (var key in samples.Keys)
                    if (!seenKeys.Contains(key)) stale.Add(key);
                for (int s = 0; s < stale.Count; s++)
                    samples.Remove(stale[s]);
            }
        }

        /// <summary>
        /// A candidate outside either warp gate (the Warp distance, the Warp relative speed).
        /// The list keeps such a row greyed; the screen alert waits for both gates.
        /// </summary>
        internal static bool IsOutsideProximityWarpGates(NearbySpawnCandidate cand)
        {
            return cand.distance > ParsekFlight.SpawnWarpRadius || cand.relativeSpeed > ParsekFlight.MaxRelativeSpeed;
        }
    }
}
