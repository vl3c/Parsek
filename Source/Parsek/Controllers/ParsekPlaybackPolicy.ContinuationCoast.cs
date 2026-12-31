using System;
using System.Collections.Generic;
using System.Globalization;

// [ERS-exempt] The coasting slot and the later recording are resolved by INDEX in the raw
// committed list, the space of the engine's index-keyed ghost slots (as in ParsekPlaybackPolicy.cs).
// Whether a later recording may take the vessel over is decided over EffectiveState.ComputeERS().
namespace Parsek
{
    /// <summary>
    /// One recording's ghost kept past its end, coasting on the orbit it ended on or standing
    /// where it landed (<see cref="Stands"/>), because a
    /// later recording of the same vessel owns the continuation (the whole mission is one
    /// continuous ghost playback, owner ruling 2026-11-29). Keyed by recording id, so a
    /// committed-list shift needs no reindex; the slot index is resolved each frame.
    /// </summary>
    internal sealed class ContinuationCoast
    {
        public string RecordingId;
        public string VesselName;
        public string TakeoverRecordingId;
        // The recording that id names when the coast began.
        public Recording Takeover;
        public double EndUT;
        public double TakeoverUT;
        /// <summary>No recording takes the ship over: it leaves the world at <see cref="TakeoverUT"/>
        /// (<see cref="GhostPlaybackLogic.RemovedLaterAtUT"/>), and the ghost goes with it.</summary>
        public bool ShipRemoved;
        public double TakeoverEndUT;
        /// <summary>Hidden flights of the ship before <see cref="Takeover"/> that the wait looks past; null for none.</summary>
        public List<Recording> LooksPast;
        public bool TakeoverWasHidden;
        public bool EndSpawnLeftToGhostChain;
        public OrbitSegment Segment;
        public string SegmentSource;
        public bool EncodeEndAttitude;
        /// <summary>The ship ended on the ground or the water: no orbit, the ghost stands there.</summary>
        public bool Stands;
        public long OrbitCacheKey;
        public GhostPlaybackState State;
        public float ReachedTakeoverRealTime = float.NaN;
        public float TakeoverBuildRealTime = float.NaN;
        public bool PositionFailureLogged;
        public bool UnloadedVisualsLogged;
        public bool PastTakeoverEndLogged;
    }

    /// <summary>The moment a kept ghost's end pose belongs to (<see cref="ParsekPlaybackPolicy.EndPoseOf"/>).</summary>
    internal struct CoastEndPose
    {
        public bool Known;
        public double UT;
        /// <summary>The pose is fixed to the body's ground, so it turns with the body.</summary>
        public bool TurnsWithBody;
    }

    /// <summary>One frame's decision for a coasting ghost.</summary>
    /// <summary>Which orbit a recording's vessel is on past its orbiting end.</summary>
    internal enum ContinuationEndOrbitSource
    {
        None,
        SpawnSeed,
        CoastChoice,
    }

    /// <summary>How a watched ghost held past its end is placed this frame.</summary>
    internal enum WatchedHoldPlacement
    {
        None,
        EndOrbit,
        BodyFixed,
    }

    internal enum ContinuationCoastStep
    {
        Hold,
        HandOver,
        ReleaseInsideRecording,
        ReleaseGhostLost,
        ReleaseTakeoverMissed,
        ReleaseTakeoverLost,
        ReleaseTakeoverHidden,
        ReleaseShipRemoved,
    }

    internal partial class ParsekPlaybackPolicy
    {
        /// <summary>
        /// Real seconds a coast waits at the takeover UT for the later recording's ghost to be
        /// built before it gives up (the deferred watch transfer's window).
        /// </summary>
        internal const float ContinuationCoastTakeoverWaitSeconds = DeferredWatchTransferHoldSeconds;

        /// <summary>Real seconds of the plain end hold a watched coast falls back to.</summary>
        internal const float ContinuationCoastFallbackHoldSeconds = 3f;

        /// <summary>Real seconds a watched coast leaves the engine to draw the later recording's ghost
        /// before it asks for the visuals itself, and between two such asks.</summary>
        internal const float ContinuationCoastTakeoverBuildSeconds = 1f;

        // Below every int-derived orbit cache key (the ~base keys stop at -2^31) and far above
        // the checkpoint key space (long.MinValue plus recording-index strides of 1e12).
        private const long ContinuationCoastOrbitCacheKeyBase = -(1L << 32);

        internal readonly Dictionary<string, ContinuationCoast> continuationCoasts =
            new Dictionary<string, ContinuationCoast>(StringComparer.Ordinal);

        // Recordings whose completion came while their ship still waited for a later hit: the slot's
        // completion fires once, so the end spawn needs it taken back when the wait is over.
        private readonly HashSet<string> completedBeforeDamage = new HashSet<string>(StringComparer.Ordinal);

        private long continuationCoastSerial;

        internal Func<ContinuationCoast, double, bool> PositionContinuationCoastOverrideForTesting;
        internal Func<int, bool> TransferWatchOverrideForTesting;
        internal Action<float> StartWatchHoldOverrideForTesting;
        internal Func<int, bool> IsGhostDrawnOverrideForTesting;
        internal Func<int, Recording, int> FindNextWatchTargetOverrideForTesting;
        internal Action<ContinuationCoast, bool> ApplyContinuationCoastVisibilityOverrideForTesting;
        internal Func<float> WarpRateOverrideForTesting;
        internal Func<int, bool> TakeoverCompletionFiredOverrideForTesting;
        internal Func<int, bool> BuildWatchedTakeoverOverrideForTesting;
        internal Action<int, double> PlaceTakeoverPastItsEndOverrideForTesting;
        internal Action<float, double, float> StartEndWatchHoldOverrideForTesting;

        // The watched recording's successor for the warp hide, cached per watched index, store
        // version and watched identity (the engine asks once per ghost per frame at high warp).
        private int watchSuccessorCacheWatched = -1;
        private int watchSuccessorCacheVersion = int.MinValue;
        private object watchSuccessorCacheShips;
        private string watchSuccessorCacheGuid;
        private int watchSuccessorCacheIndex = -1;
        // The walk past successors the clock has already passed (ResolveWatchSuccessorIndexAt):
        // its answer holds for currentUT in (walkFromUT, walkToUT].
        private int watchSuccessorWalkWatched = -1;
        private int watchSuccessorWalkVersion = int.MinValue;
        private object watchSuccessorWalkShips;
        private string watchSuccessorWalkGuid;
        private double watchSuccessorWalkFromUT = double.NaN;
        private double watchSuccessorWalkToUT = double.NaN;
        private int watchSuccessorWalkIndex = -1;
        // The control-split carrier for the warp hide, asked once per frame (every slot asks).
        private int controlSplitCarrierWatched = -1;
        private int controlSplitCarrierVersion = int.MinValue;
        private object controlSplitCarrierShips;
        private double controlSplitCarrierUT = double.NaN;
        private int controlSplitCarrierIndex = -1;

        /// <summary>Most recordings the successor walk steps over in one answer.</summary>
        internal const int WatchSuccessorWalkMaxHops = 10;

        /// <summary>
        /// The slot the watch on <paramref name="watchedIndex"/> moves to at its end: the
        /// auto-follow's own pick (<see cref="GhostPlaybackLogic.FindNextWatchTarget"/>, the chain
        /// continuation or the same-vessel branch child) with every ghost counted as live, since
        /// the point is to build it (todo WATCH-CHAIN-SEAM-WARP-HIDDEN). -1 when none.
        /// </summary>
        internal int ResolveWatchSuccessorIndex(int watchedIndex)
        {
            var committed = PlaybackRows.All;
            if (watchedIndex < 0 || watchedIndex >= committed.Count || committed[watchedIndex] == null)
                return -1;
            int version = RecordingStore.StateVersion;
            string guid = CurrentWatchedIdentityGuid();
            if (watchedIndex == watchSuccessorCacheWatched && version == watchSuccessorCacheVersion
                && ReferenceEquals(watchSuccessorCacheShips, PlaybackRows.ShipRowsKey)
                && string.Equals(guid, watchSuccessorCacheGuid, StringComparison.Ordinal))
                return watchSuccessorCacheIndex;
            var scenario = ParsekScenario.Instance;
            int successor = GhostPlaybackLogic.FindNextWatchTarget(committed[watchedIndex], committed,
                RecordingStore.CommittedTrees, _ => true,
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes, guid);
            watchSuccessorCacheWatched = watchedIndex;
            watchSuccessorCacheVersion = version;
            watchSuccessorCacheShips = PlaybackRows.ShipRowsKey;
            watchSuccessorCacheGuid = guid;
            watchSuccessorCacheIndex = successor;
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "Watch successor resolved for the warp hide: watched=#{0} id={1} successor=#{2}",
                watchedIndex, committed[watchedIndex].RecordingId, successor));
            return successor;
        }

        /// <summary>
        /// The successor of <see cref="ResolveWatchSuccessorIndex"/>, walked on past every
        /// successor whose recording the clock has already passed (V's Steam rewatch 2026-12-13:
        /// at 100x a 16 s piece after an undock ended before its ghost was built, the warp hide
        /// kept only that ended piece built, the watch's end hold found no live continuation and
        /// the rewatch ended). The walk follows the auto-follow's own pick from each piece, so the
        /// slot kept built is the one the hold's per-frame search reaches through the ghost-less
        /// pieces. -1 when none.
        /// </summary>
        internal int ResolveWatchSuccessorIndexAt(int watchedIndex, double currentUT)
        {
            int first = ResolveWatchSuccessorIndex(watchedIndex);
            var committed = PlaybackRows.All;
            if (first < 0 || first >= committed.Count || committed[first] == null || double.IsNaN(currentUT))
                return first;
            if (!(committed[first].EndUT < currentUT))
                return first;
            int version = RecordingStore.StateVersion;
            string guid = CurrentWatchedIdentityGuid();
            if (watchedIndex == watchSuccessorWalkWatched && version == watchSuccessorWalkVersion
                && ReferenceEquals(watchSuccessorWalkShips, PlaybackRows.ShipRowsKey)
                && string.Equals(guid, watchSuccessorWalkGuid, StringComparison.Ordinal)
                && currentUT > watchSuccessorWalkFromUT && !(currentUT > watchSuccessorWalkToUT))
                return watchSuccessorWalkIndex;
            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            int at = first;
            double fromUT = double.NegativeInfinity;
            int hops = 0;
            while (hops < WatchSuccessorWalkMaxHops && committed[at].EndUT < currentUT)
            {
                int next = GhostPlaybackLogic.FindNextWatchTarget(committed[at], committed,
                    RecordingStore.CommittedTrees, _ => true, supersedes, guid);
                if (next < 0 || next >= committed.Count || next == at || committed[next] == null)
                    break;
                fromUT = committed[at].EndUT;
                at = next;
                hops++;
            }
            watchSuccessorWalkWatched = watchedIndex;
            watchSuccessorWalkVersion = version;
            watchSuccessorWalkShips = PlaybackRows.ShipRowsKey;
            watchSuccessorWalkGuid = guid;
            watchSuccessorWalkFromUT = fromUT;
            watchSuccessorWalkToUT = committed[at].EndUT < currentUT ? double.PositiveInfinity : committed[at].EndUT;
            watchSuccessorWalkIndex = at;
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "Watch successor walked past ended recordings for the warp hide: watched=#{0} first=#{1} successor=#{2} id={3} hops={4} ut={5:F1} endUT={6:F1}",
                watchedIndex, first, at, committed[at].RecordingId, hops, currentUT, committed[at].EndUT));
            return at;
        }

        /// <summary>
        /// The engine's question for the warp hide: is <paramref name="index"/> the watched
        /// slot's successor with the clock near or past the watched recording's end?
        /// </summary>
        internal bool IsWatchSuccessorWarpExemptSlot(int index, int watchedIndex, double currentUT)
        {
            var committed = PlaybackRows.All;
            if (watchedIndex < 0 || watchedIndex >= committed.Count || committed[watchedIndex] == null)
                return false;
            // A Profile jump's follow hands the watch to the row's side at each separation
            // (design-mission-rewatch.md 13.9): that ghost is built at any warp too.
            if (index >= 0 && index < committed.Count && committed[index] != null
                && RewatchHooks.CallIsJumpFollowWarpExempt(committed[index].RecordingId))
                return true;
            // The ship control leaves the watched vessel for at a split the watched recording
            // flies on past (owner 2026-12-19): the watch moves to it at the split.
            if (index >= 0 && index != watchedIndex
                && index == ResolveControlSplitCarrierForWarp(watchedIndex, currentUT))
                return true;
            // The row the kerbal whose eyes are the view goes to (owner 2026-12-28).
            if (index >= 0 && index != watchedIndex && WatchedRecordingIndexOverrideForTesting == null
                && !object.ReferenceEquals(host, null) && index == host.KerbalRowForWarpForPolicy(watchedIndex, currentUT))
                return true;
            return GhostPlaybackLogic.IsWatchSuccessorWarpExempt(index, watchedIndex,
                ResolveWatchSuccessorIndexAt(watchedIndex, currentUT), currentUT, committed[watchedIndex].EndUT);
        }

        /// <summary>
        /// The carrier of a split of the watched recording where control leaves it, due within
        /// <see cref="GhostPlaybackLogic.WatchSuccessorWarpLeadSeconds"/> or crossed while the
        /// carrier still flies (<see cref="GhostPlaybackLogic.FindControlSplitCarrierForWarp"/>),
        /// or -1. Cached per watched index, store version and UT, so a frame asks once.
        /// </summary>
        internal int ResolveControlSplitCarrierForWarp(int watchedIndex, double currentUT)
        {
            var committed = PlaybackRows.All;
            if (watchedIndex < 0 || watchedIndex >= committed.Count || committed[watchedIndex] == null
                || double.IsNaN(currentUT))
                return -1;
            int version = RecordingStore.StateVersion;
            if (watchedIndex == controlSplitCarrierWatched && version == controlSplitCarrierVersion
                && ReferenceEquals(controlSplitCarrierShips, PlaybackRows.ShipRowsKey)
                && currentUT == controlSplitCarrierUT)
                return controlSplitCarrierIndex;
            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            int carrier = GhostPlaybackLogic.FindControlSplitCarrierForWarp(committed[watchedIndex], currentUT,
                GhostPlaybackLogic.WatchSuccessorWarpLeadSeconds, committed, RecordingStore.CommittedTrees, supersedes);
            // The watch's follow stands down for these (WatchModeController.ControlSplitStandDownReason),
            // so the carrier is not the watch's next ship and keeps the ordinary warp hide.
            Recording watchedRec = committed[watchedIndex];
            if (carrier >= 0 && (watchedRec.ShipRowOf != null
                    || GhostPlaybackEngine.ShouldLoopPlayback(watchedRec) || RewatchHooks.CallIsJumpFollowActive()
                    || (engine != null && engine.TryResolveUnitMemberPlaybackUT(
                        watchedIndex, currentUT, watchedRec.StartUT, watchedRec.EndUT, out _))))
                carrier = -1;
            if (carrier != controlSplitCarrierIndex || watchedIndex != controlSplitCarrierWatched)
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Control split carrier for the warp hide: watched=#{0} id={1} carrier=#{2} ut={3:F1}",
                    watchedIndex, committed[watchedIndex].RecordingId, carrier, currentUT));
            controlSplitCarrierWatched = watchedIndex;
            controlSplitCarrierVersion = version;
            controlSplitCarrierShips = PlaybackRows.ShipRowsKey;
            controlSplitCarrierUT = currentUT;
            controlSplitCarrierIndex = carrier;
            return carrier;
        }

        /// <summary>The chain / tree auto-follow target of a watched completion (-1 when none).</summary>
        private int FindNextWatchTargetOnCompletion(int index, Recording rec)
        {
            return FindNextWatchTargetOverrideForTesting != null
                ? FindNextWatchTargetOverrideForTesting(index, rec)
                : host.FindNextWatchTargetFromPolicy(index, rec);
        }

        /// <summary>
        /// Pure: the orbit a coasting ghost is drawn on. A recording whose endpoint is its last
        /// orbit segment keeps that segment (the endpoint was drawn from it, so the coast starts
        /// where the ghost ended, with the segment's own attitude); otherwise the terminal orbit
        /// the end spawn would use, whose attitude is encoded from the ghost's end pose. Only an
        /// orbiting end coasts: any other end keeps today's end behaviour. With
        /// <paramref name="allowUnfinished"/> (the watch holds only) an end whose vessel flies on
        /// (<see cref="FarWatchGapDecisions.EndsWithVesselFlyingOn"/>) coasts too, and one that stores no orbit,
        /// or stores one older than its last burn (<see cref="IsStoredOrbitOlderThanItsEnd"/>), takes
        /// the conic of its last recorded frames
        /// (<see cref="CoastBridgePlayback.TryBuildEndConic"/>). An end whose stored orbit is dated after
        /// it (a dropped prediction's) takes the orbit it was flown on (<see cref="RecordedEndOrbit"/>).
        /// </summary>
        internal static bool TryChooseContinuationCoastSegment(
            Recording rec, bool endsOnOrbitSegment,
            out OrbitSegment segment, out bool encodeEndAttitude, out string source,
            bool allowUnfinished = false,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodiesForEndConic = null)
        {
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = null;
            bool unfinished = allowUnfinished && rec != null && FarWatchGapDecisions.EndsWithVesselFlyingOn(rec.TerminalStateValue);
            if (rec == null || (rec.TerminalStateValue != TerminalState.Orbiting && !unfinished))
            {
                source = "terminal-not-orbiting";
                return false;
            }
            if (RecordedEndOrbit.StoredOrbitIsPastEnd(rec))
                return RecordedEndOrbit.TryBuild(rec, out segment, out encodeEndAttitude, out source, bodiesForEndConic);
            if (endsOnOrbitSegment && rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
            {
                OrbitSegment last = rec.OrbitSegments[
                    RecordingEndpointResolver.LastEndingOrbitSegmentIndex(rec.OrbitSegments)];
                if (TrajectoryMath.HasUsableOrbitSegmentElements(last))
                {
                    segment = last;
                    source = "last-orbit-segment";
                    return true;
                }
            }
            bool stale = unfinished && IsStoredOrbitOlderThanItsEnd(rec);
            if (stale || string.IsNullOrEmpty(rec.TerminalOrbitBody))
            {
                source = stale ? "terminal-orbit-before-burn" : "no-terminal-orbit";
                if (!unfinished)
                    return false;
                string conicReason;
                if (!CoastBridgePlayback.TryBuildEndConic(rec, out segment, out conicReason, bodiesForEndConic))
                {
                    source += " end-frames=" + conicReason;
                    return false;
                }
                encodeEndAttitude = true;
                source = "end-frames";
                return true;
            }
            var terminal = new OrbitSegment
            {
                startUT = rec.EndUT,
                endUT = rec.EndUT,
                inclination = rec.TerminalOrbitInclination,
                eccentricity = rec.TerminalOrbitEccentricity,
                semiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                longitudeOfAscendingNode = rec.TerminalOrbitLAN,
                argumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = rec.TerminalOrbitEpoch,
                bodyName = rec.TerminalOrbitBody,
            };
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(terminal))
            {
                source = "terminal-orbit-unusable";
                return false;
            }
            segment = terminal;
            encodeEndAttitude = true;
            source = "terminal-orbit";
            return true;
        }

        /// <summary>
        /// Pure: the stored terminal orbit is not the one the recording ends on: a burn, air or
        /// ground comes after it. An ending that is not Orbiting takes its last orbit segment as
        /// the terminal orbit whatever was flown since (a rendezvous before a dock), so a hold on
        /// it would move the ghost kilometres off its end. An orbit captured at the end carries
        /// its own later epoch; one copied from the last segment holds to that segment's end.
        /// </summary>
        internal static bool IsStoredOrbitOlderThanItsEnd(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;
            double validUT = rec.TerminalOrbitEpoch;
            if (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
            {
                OrbitSegment last = rec.OrbitSegments[
                    RecordingEndpointResolver.LastEndingOrbitSegmentIndex(rec.OrbitSegments)];
                if (last.epoch == rec.TerminalOrbitEpoch
                    && last.semiMajorAxis == rec.TerminalOrbitSemiMajorAxis
                    && last.endUT > validUT)
                    validUT = last.endUT;
            }
            return ParsekFlight.TryGetOrbitChangeAfterSegment(rec, validUT, out _);
        }

        /// <summary>
        /// The orbit a recording's vessel is on past its orbiting end, the one its end spawn
        /// would use: the spawn seed (<see cref="VesselSpawner.TryBuildRecordedTerminalOrbitForSpawn(Recording, CelestialBody, double, out Orbit, out string)"/>
        /// at the spawn body, <see cref="VesselSpawner.ResolveSpawnBody"/>), else the coast's own
        /// choice (<see cref="TryChooseContinuationCoastSegment"/>). The continuation coast, the
        /// held ghost, the far-watch drone and the map vessel through a continuation gap all read
        /// it, so none of them follows the last orbit segment while CommNet and the spawn use a
        /// later orbit (a recording whose last segment precedes a burn flown in points). An
        /// escape end keeps the coast's choice (todo FAR-WATCH-ESCAPE-END-COAST), and so does an end
        /// whose stored orbit is dated after it (<see cref="RecordedEndOrbit"/>). The seed's
        /// attitude is encoded from the ghost at its first placement, as for the terminal orbit.
        /// </summary>
        internal static bool TryResolveContinuationEndOrbit(Recording rec, double ut,
            out OrbitSegment segment, out bool encodeEndAttitude, out string source,
            bool allowUnfinishedClearOrbit = false)
        {
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = null;
            if (allowUnfinishedClearOrbit && rec != null && FarWatchGapDecisions.EndsWithVesselFlyingOn(rec.TerminalStateValue))
            {
                string evidence;
                if (!EndsUnfinishedOnClearOrbit(rec, out evidence))
                {
                    source = "unfinished-not-clear-orbit:" + evidence;
                    return false;
                }
                bool onSegment = RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _);
                if (!TryChooseContinuationCoastSegment(rec, onSegment, out segment, out encodeEndAttitude,
                        out source, allowUnfinished: true))
                    return false;
                source = "unfinished:" + source;
                return true;
            }
            if (rec == null || rec.TerminalStateValue != TerminalState.Orbiting)
            {
                source = "terminal-not-orbiting";
                return false;
            }
            OrbitSegment seed;
            string seedSource;
            bool seeded = false;
            if (RecordedEndOrbit.StoredOrbitIsPastEnd(rec))
            {
                seed = default(OrbitSegment);
                seedSource = "stored-orbit-after-end";
            }
            else if (VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec)
                && !Recording.IsEscapeTrajectoryTerminal(rec))
            {
                try
                {
                    seeded = TryBuildSpawnSeedSegmentCore(rec, ut, out seed, out seedSource);
                }
                catch (Exception ex)
                {
                    seeded = false;
                    seed = default(OrbitSegment);
                    seedSource = "seed-threw:" + ex.GetType().Name;
                }
            }
            else
            {
                seed = default(OrbitSegment);
                seedSource = "no-spawn-seed";
            }
            bool endsOnSegment = RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _);
            bool chosen = !seeded && TryChooseContinuationCoastSegment(rec, endsOnSegment,
                out segment, out encodeEndAttitude, out source);
            switch (ChooseContinuationEndOrbitSource(seeded, chosen))
            {
                case ContinuationEndOrbitSource.SpawnSeed:
                    if (TryReplaceTailSeed(rec, seedSource, out segment, out encodeEndAttitude, out source))
                        return true;
                    segment = seed;
                    encodeEndAttitude = true;
                    source = "spawn-seed:" + (seedSource ?? "(none)");
                    return true;
                case ContinuationEndOrbitSource.CoastChoice:
                    return true;
                default:
                    if (string.IsNullOrEmpty(source))
                        source = seedSource ?? "none";
                    return false;
            }
        }

        /// <summary>
        /// Pure: a coast whose spawn seed was built from the last frames reads the recorded end orbit
        /// instead when there is one, so it takes the same conic as the map icon and the camera. Both are
        /// built with the body's rotation at the last frame.
        /// </summary>
        internal static bool TryReplaceTailSeed(Recording rec, string seedSource, out OrbitSegment segment,
            out bool encodeEndAttitude, out string source, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = null)
        {
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = null;
            return seedSource == VesselSpawner.TerminalOrbitSeedTrajectoryTail
                && RecordedEndOrbit.TryBuild(rec, out segment, out encodeEndAttitude, out source, bodies);
        }

        /// <summary>Periapsis clearance above the atmosphere top (or the surface) an unfinished end's orbit needs.</summary>
        internal const double UnfinishedEndOrbitMinClearanceM = 1000.0;

        /// <summary>
        /// Pure: a recording whose vessel flies on (<see cref="FarWatchGapDecisions.EndsWithVesselFlyingOn"/>; above
        /// all an unfinished piece whose vessel goes on in a later
        /// recording, the gap between them flown on rails) that ends on an orbit or a flyby arc whose
        /// periapsis clears the atmosphere (or the surface) by
        /// <see cref="UnfinishedEndOrbitMinClearanceM"/>. A watch held past such an end coasts on
        /// that orbit, as for an orbiting end, instead of standing still over the ground
        /// (todo FAR-WATCH-UNFINISHED-END-HOLD-FREEZES).
        /// </summary>
        internal static bool IsUnfinishedEndOnClearOrbit(TerminalState? terminal, bool hasOrbit,
            double semiMajorAxis, double eccentricity, double bodyRadius, double atmosphereTopM)
        {
            if (!FarWatchGapDecisions.EndsWithVesselFlyingOn(terminal) || !hasOrbit)
                return false;
            // A flyby arc (eccentricity above 1, negative semi-major axis) has a low point too.
            bool closed = semiMajorAxis > 0 && eccentricity >= 0 && eccentricity < 1;
            bool flyby = semiMajorAxis < 0 && eccentricity > 1;
            if (!(closed || flyby) || double.IsInfinity(semiMajorAxis) || double.IsInfinity(eccentricity)
                || !(bodyRadius > 0))
                return false;
            double top = atmosphereTopM > 0 && !double.IsInfinity(atmosphereTopM) ? atmosphereTopM : 0;
            double periapsisAlt = semiMajorAxis * (1.0 - eccentricity) - bodyRadius;
            return periapsisAlt > top + UnfinishedEndOrbitMinClearanceM;
        }

        /// <summary>
        /// <see cref="IsUnfinishedEndOnClearOrbit"/> over a recording: the orbit is the one the
        /// coast would draw (<see cref="TryChooseContinuationCoastSegment"/>), its body's radius and
        /// atmosphere read live.
        /// </summary>
        internal static bool EndsUnfinishedOnClearOrbit(Recording rec, out string evidence)
        {
            evidence = null;
            if (rec == null)
            {
                evidence = "no-recording";
                return false;
            }
            if (!FarWatchGapDecisions.EndsWithVesselFlyingOn(rec.TerminalStateValue))
            {
                evidence = "terminal-set";
                return false;
            }
            OrbitSegment segment;
            bool encode;
            string source;
            bool onSegment = RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _);
            if (!TryChooseContinuationCoastSegment(rec, onSegment, out segment, out encode, out source,
                    allowUnfinished: true))
            {
                evidence = source ?? "no-orbit";
                return false;
            }
            double radius, atmosphereTop;
            if (!TryReadBodyShapeCore(segment.bodyName, out radius, out atmosphereTop))
            {
                evidence = "no-body:" + (segment.bodyName ?? "(none)");
                return false;
            }
            bool clear = IsUnfinishedEndOnClearOrbit(null, true, segment.semiMajorAxis, segment.eccentricity,
                radius, atmosphereTop);
            evidence = string.Format(CultureInfo.InvariantCulture, "{0} body={1} peAlt={2:F0}m atmoTop={3:F0}m clear={4}",
                source, segment.bodyName, segment.semiMajorAxis * (1.0 - segment.eccentricity) - radius,
                atmosphereTop, clear);
            return clear;
        }

        /// <summary>
        /// The orbit a watched mission line's ended ghost coasts on while the watch holds there
        /// (todo WATCH-HOLD-FAMILY-LEFTOVERS): the played trajectory's own orbit segment at the line's end
        /// (a re-aimed or trimmed member included), else, at the recording's own end, the orbit a watch
        /// hold past that end takes (<see cref="TryChooseContinuationCoastSegment"/>, never the spawn seed,
        /// which is built for the body's rotation now). Only an orbit that clears the body
        /// (<see cref="IsUnfinishedEndOnClearOrbit"/>), and at the recording's end only an ending that
        /// coasts (<see cref="FarWatchGapDecisions.ChoosePastEndHold"/>).
        /// </summary>
        internal static bool TryChooseLineEndCoast(IPlaybackTrajectory traj, Recording rec, double endUT,
            BodyShapeReader readBodyShape, out OrbitSegment segment, out string source)
        {
            segment = default(OrbitSegment);
            source = "no-recording";
            if (traj == null || rec == null)
                return false;
            bool atRecordingEnd = endUT >= rec.EndUT - LineEndToleranceSeconds;
            if (atRecordingEnd && FarWatchGapDecisions.ChoosePastEndHold(rec.TerminalStateValue, true)
                != FarWatchEndSpawnHold.Inertial)
            {
                source = "ending-does-not-coast";
                return false;
            }
            bool found = false;
            var segments = traj.OrbitSegments;
            for (int i = segments != null ? segments.Count - 1 : -1; i >= 0 && !found; i--)
            {
                OrbitSegment s = segments[i];
                if (endUT < s.startUT || endUT > s.endUT + LineEndToleranceSeconds
                    || !TrajectoryMath.HasUsableOrbitSegmentElements(s))
                    continue;
                segment = s;
                source = "orbit-segment";
                found = true;
            }
            if (!found)
            {
                if (!atRecordingEnd)
                {
                    source = "trimmed-off-orbit";
                    return false;
                }
                bool onSegment = RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _);
                if (!TryChooseContinuationCoastSegment(rec, onSegment, out segment, out _, out source,
                        allowUnfinished: true))
                    return false;
            }
            double radius, atmosphereTop;
            if (!readBodyShape(segment.bodyName, out radius, out atmosphereTop))
            {
                source += " no-body";
                return false;
            }
            if (IsUnfinishedEndOnClearOrbit(null, true, segment.semiMajorAxis, segment.eccentricity, radius, atmosphereTop))
                return true;
            source += " orbit-not-clear";
            return false;
        }

        internal delegate bool BodyShapeReader(string bodyName, out double radius, out double atmosphereTop);

        /// <summary>How far a line's end may lie from the recording's end, or past its last segment.</summary>
        internal const double LineEndToleranceSeconds = 0.5;

        internal static bool ReadBodyShape(string bodyName, out double radius, out double atmosphereTop) =>
            TryReadBodyShapeCore(bodyName, out radius, out atmosphereTop);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool TryReadBodyShapeCore(string bodyName, out double radius, out double atmosphereTop)
        {
            radius = 0;
            atmosphereTop = 0;
            if (string.IsNullOrEmpty(bodyName))
                return false;
            try
            {
                CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
                if (body == null)
                    return false;
                radius = body.Radius;
                atmosphereTop = body.atmosphere ? body.atmosphereDepth : 0;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Pure: the UT the coast's end orbit is built at: the completion's own UT, which can be
        /// well past the end at high warp (a closed orbit is carried through a moon's sphere up to
        /// it); the end itself when the completion's UT is unknown or before it.
        /// </summary>
        internal static double ChooseCoastSeedUT(double completionUT, double endUT)
        {
            if (double.IsNaN(completionUT) || double.IsInfinity(completionUT) || completionUT < endUT)
                return endUT;
            return completionUT;
        }

        /// <summary>Pure: the spawn seed wins; the coast's own choice only when there is none.</summary>
        internal static ContinuationEndOrbitSource ChooseContinuationEndOrbitSource(bool spawnSeedBuilt,
            bool coastChoiceMade)
        {
            if (spawnSeedBuilt)
                return ContinuationEndOrbitSource.SpawnSeed;
            return coastChoiceMade ? ContinuationEndOrbitSource.CoastChoice : ContinuationEndOrbitSource.None;
        }

        /// <summary>The spawn seed as an orbit segment (live: the spawn body and the seed build).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool TryBuildSpawnSeedSegmentCore(Recording rec, double ut, out OrbitSegment segment,
            out string seedSource)
        {
            segment = default(OrbitSegment);
            seedSource = null;
            TrajectoryPoint? lastPoint = rec.Points != null && rec.Points.Count > 0
                ? (TrajectoryPoint?)rec.Points[rec.Points.Count - 1]
                : null;
            CelestialBody body = VesselSpawner.ResolveSpawnBody(rec, lastPoint, ut);
            if (body == null)
            {
                seedSource = "no-spawn-body";
                return false;
            }
            if (!VesselSpawner.TryBuildRecordedTerminalOrbitForSpawn(rec, body, ut, out Orbit orbit, out seedSource)
                || orbit == null)
                return false;
            segment = new OrbitSegment
            {
                startUT = rec.EndUT,
                endUT = rec.EndUT,
                inclination = orbit.inclination,
                eccentricity = orbit.eccentricity,
                semiMajorAxis = orbit.semiMajorAxis,
                longitudeOfAscendingNode = orbit.LAN,
                argumentOfPeriapsis = orbit.argumentOfPeriapsis,
                meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch,
                epoch = orbit.epoch,
                bodyName = body.name,
            };
            return TrajectoryMath.HasUsableOrbitSegmentElements(segment);
        }

        /// <summary>
        /// Pure: does a ghost the policy holds past its end (a warp-deferred or blocked end spawn,
        /// #96) ride its end orbit? Only an orbiting end, and not a chain tip the blocked-tip hold
        /// already places. A held ghost left at its last pose rides the floating origin with an
        /// orbiting camera vessel (the far watch's drone), away from where the vessel really
        /// coasts (todo FAR-WATCH-PAST-END-DRONE-FALLS: the Mun watch's held ghost and its map
        /// marker fell with the drone). Null when it rides it, else the reason it does not.
        /// </summary>
        internal static string DecideHeldGhostEndOrbit(TerminalState? terminal, bool chainTipHeld,
            bool hasLoadedVisuals)
        {
            if (!terminal.HasValue || terminal.Value != TerminalState.Orbiting)
                return "terminal-not-orbiting";
            if (chainTipHeld)
                return "chain-tip-hold";
            if (!hasLoadedVisuals)
                return "no-loaded-visuals";
            return null;
        }

        /// <summary>
        /// Pure: how the watched ghost kept past its end by a hold (the watch's end hold, or a
        /// policy hold of the watched slot) is placed this frame. Nothing re-placed such a
        /// ghost, so it stayed at its last Unity world position and drifted with every
        /// floating-origin shift while the camera vessel (the far watch's drone) moved on: the
        /// Mun watch's frozen ghost sank below the surface (todo FAR-WATCH-HOLD-GHOST-DRIFT).
        /// None when no hold keeps it, the clock is inside the recording, a coast draws it,
        /// its visuals are unloaded, or something else already placed it this frame (playback,
        /// the held end orbit, the blocked chain tip); then an orbiting end rides its end orbit
        /// and any other end keeps its end pose fixed to its body. <paramref name="reason"/>
        /// names the outcome.
        /// </summary>
        internal static WatchedHoldPlacement DecideWatchedHoldPlacement(bool held, bool pastEnd,
            bool coasting, bool hasLoadedVisuals, bool placedThisFrame, TerminalState? terminal,
            out string reason, bool unfinishedOnClearOrbit = false)
        {
            if (!held) { reason = "not-held"; return WatchedHoldPlacement.None; }
            if (!pastEnd) { reason = "inside-recording"; return WatchedHoldPlacement.None; }
            if (coasting) { reason = "coasting"; return WatchedHoldPlacement.None; }
            if (!hasLoadedVisuals) { reason = "no-loaded-visuals"; return WatchedHoldPlacement.None; }
            if (placedThisFrame) { reason = "placed-this-frame"; return WatchedHoldPlacement.None; }
            if (terminal.HasValue && terminal.Value == TerminalState.Orbiting)
            {
                reason = "end-orbit";
                return WatchedHoldPlacement.EndOrbit;
            }
            if (FarWatchGapDecisions.EndsWithVesselFlyingOn(terminal) && unfinishedOnClearOrbit)
            {
                reason = "end-orbit-unfinished";
                return WatchedHoldPlacement.EndOrbit;
            }
            reason = "body-fixed";
            return WatchedHoldPlacement.BodyFixed;
        }

        /// <summary>
        /// Pure: one frame of a coast. The ghost or its slot is gone: release. The clock is back
        /// inside the recording (a jump back): release and let playback draw it. The later
        /// recording's ghost is drawn: hand over. Before the takeover UT: hold. Past the later
        /// recording's own end with its completion already fired (its end played out without the
        /// coast), or after the build wait at the takeover UT: the takeover was missed, release
        /// to today's end behaviour. Past its end with no completion yet (warp or a time jump
        /// skipped its whole window), the engine builds its ghost at its end and holds its
        /// completion, so the coast keeps holding through the build wait and hands over there
        /// (todo FAR-WATCH-COAST-TAKEOVER-SKIPPED-BY-WARP). The later recording is no longer a
        /// takeover candidate (superseded, retired, suppressed by a Re-Fly session,
        /// or gone from the committed list): the takeover is lost, release to today's end
        /// behaviour. With <paramref name="shipRemoved"/> nothing takes the ship over: it is held until
        /// <paramref name="takeoverUT"/>, when it leaves the world. With <paramref name="takeoverHidden"/> the
        /// later recording is not drawn (the player's playback tick box, or the ghost-hide rule): the ship is
        /// held until that recording takes it, and from then on nothing of it is shown.
        /// </summary>
        internal static ContinuationCoastStep DecideContinuationCoastStep(
            double currentUT, double endUT, double takeoverUT, double takeoverEndUT,
            bool ghostIntact, bool takeoverStillCandidate, bool takeoverGhostDrawn,
            float waitedAtTakeoverRealSeconds, float maxWaitRealSeconds, bool takeoverCompletionFired,
            bool shipRemoved = false, bool takeoverHidden = false)
        {
            if (!ghostIntact)
                return ContinuationCoastStep.ReleaseGhostLost;
            if (double.IsNaN(currentUT))
                return ContinuationCoastStep.Hold;
            if (currentUT <= endUT)
                return ContinuationCoastStep.ReleaseInsideRecording;
            if (!takeoverStillCandidate)
                return ContinuationCoastStep.ReleaseTakeoverLost;
            if (shipRemoved)
                return currentUT < takeoverUT ? ContinuationCoastStep.Hold : ContinuationCoastStep.ReleaseShipRemoved;
            if (takeoverHidden)
                return currentUT < takeoverUT ? ContinuationCoastStep.Hold : ContinuationCoastStep.ReleaseTakeoverHidden;
            if (takeoverGhostDrawn)
                return ContinuationCoastStep.HandOver;
            if (currentUT < takeoverUT)
                return ContinuationCoastStep.Hold;
            if (!double.IsNaN(takeoverEndUT) && currentUT > takeoverEndUT && takeoverCompletionFired)
                return ContinuationCoastStep.ReleaseTakeoverMissed;
            if (!float.IsNaN(waitedAtTakeoverRealSeconds) && waitedAtTakeoverRealSeconds >= maxWaitRealSeconds)
                return ContinuationCoastStep.ReleaseTakeoverMissed;
            return ContinuationCoastStep.Hold;
        }

        /// <summary>
        /// Pure: does a coast's takeover slot need the engine's help this frame (exempt from the
        /// warp mesh hide, and past its end built at its end with its completion held)? Only
        /// once the clock has reached the takeover UT; before it the slot has nothing to draw.
        /// </summary>
        internal static bool IsCoastTakeoverDue(double currentUT, double takeoverUT)
        {
            return !double.IsNaN(currentUT) && !double.IsNaN(takeoverUT) && currentUT >= takeoverUT;
        }

        /// <summary>
        /// Pure: a completion of the recording a waiting coast hands its vessel to, delivered
        /// before the hand-over (the frame the coast began, when one jump passed both ends), is
        /// taken back so the engine builds that recording's ghost at its end first. A completion
        /// with a ghost (built by the engine for the hand-over, or played in range) and a loop's
        /// first-run spawn are never held.
        /// </summary>
        internal static bool ShouldHoldCompletionForCoast(bool coastWaitsOnIt, bool takeoverDue,
            bool ghostWasActive, bool loopFirstRun)
        {
            return coastWaitsOnIt && takeoverDue && !ghostWasActive && !loopFirstRun;
        }

        /// <summary>
        /// The engine's question: is this slot the takeover a coast waits on, with its start reached? Never a
        /// hidden recording: no ghost of it is built for a hand-over.
        /// </summary>
        private bool IsContinuationCoastTakeoverSlot(int index, double currentUT)
        {
            if (continuationCoasts.Count == 0)
                return false;
            var committed = RecordingStore.CommittedRecordings;
            if (index < 0 || index >= committed.Count || committed[index] == null || !committed[index].GhostVisible)
                return false;
            ContinuationCoast coast = FindCoastWaitingOn(committed[index].RecordingId);
            return coast != null && IsCoastTakeoverDue(currentUT, coast.TakeoverUT);
        }

        private ContinuationCoast FindCoastWaitingOn(string takeoverRecordingId)
        {
            if (string.IsNullOrEmpty(takeoverRecordingId))
                return null;
            foreach (var kvp in continuationCoasts)
                if (string.Equals(kvp.Value.TakeoverRecordingId, takeoverRecordingId, StringComparison.Ordinal))
                    return kvp.Value;
            return null;
        }

        /// <summary>
        /// A completion of a waiting coast's takeover that the policy must not act on yet: the
        /// engine takes it back and, next frame, builds that recording's ghost at its end so the
        /// coast hands the vessel (and the watch) to it first. A hidden recording has no ghost to
        /// build, so its completion is acted on at once.
        /// </summary>
        private bool TryHoldCompletionForContinuationCoast(PlaybackCompletedEvent evt)
        {
            if (evt == null || continuationCoasts.Count == 0)
                return false;
            var committed = RecordingStore.CommittedRecordings;
            if (evt.Index < 0 || evt.Index >= committed.Count || committed[evt.Index] == null
                || !committed[evt.Index].GhostVisible)
                return false;
            ContinuationCoast coast = FindCoastWaitingOn(committed[evt.Index].RecordingId);
            if (!ShouldHoldCompletionForCoast(coast != null,
                    coast != null && IsCoastTakeoverDue(evt.CurrentUT, coast.TakeoverUT),
                    evt.GhostWasActive, evt.LoopFirstRun))
                return false;
            bool reopened = engine.ReopenPastEndCompletion(evt.Index);
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Continuation coast takeover completion held: #{0} \"{1}\" id={2} ut={3:F1} endUT={4:F1} " +
                "coast=#{5} id={6} reopened={7} - its ghost is built at its end for the hand-over first",
                evt.Index, committed[evt.Index].VesselName, committed[evt.Index].RecordingId, evt.CurrentUT,
                committed[evt.Index].EndUT, FindCommittedIndexById(committed, coast.RecordingId), coast.RecordingId,
                reopened));
            return true;
        }

        /// <summary>The engine's held test for a coasting slot.</summary>
        private bool IsContinuationCoastIndex(int index) => ContinuationCoastAt(index) != null;

        /// <summary>
        /// Is the ghost of this slot kept until its ship is recovered, terminated or destroyed? A watch that ends
        /// on it leaves the ghost standing.
        /// </summary>
        internal bool WaitsForItsRemoval(int index)
        {
            ContinuationCoast coast = ContinuationCoastAt(index);
            return coast != null && coast.ShipRemoved;
        }

        private bool IsStandingCoastIndex(int index)
        {
            ContinuationCoast coast = ContinuationCoastAt(index);
            return coast != null && coast.Stands;
        }

        private ContinuationCoast ContinuationCoastAt(int index)
        {
            if (continuationCoasts.Count == 0)
                return null;
            var committed = RecordingStore.CommittedRecordings;
            if (index < 0 || index >= committed.Count || committed[index] == null
                || string.IsNullOrEmpty(committed[index].RecordingId))
                return null;
            continuationCoasts.TryGetValue(committed[index].RecordingId, out ContinuationCoast coast);
            return coast;
        }

        /// <summary>
        /// The watch's call into the shared continuation core
        /// (<see cref="GhostCommNetMath.ResolveContinuationTakeover(Recording, IReadOnlyList{Recording}, GhostChain, IReadOnlyDictionary{string, TimelineInactiveReason}, out Recording)"/>,
        /// with a ghost chain's claims only when that chain refused the end spawn): does a later
        /// recording of the same vessel own this recording's continuation, and when and with which recording does it take over? Scoped as map
        /// presence and CommNet scope it: only a tip whose end a later recording owns
        /// (<see cref="GhostPlaybackLogic.LaterFlightOwnsTheEnd"/>) or whose end spawn a ghost chain refused
        /// (<see cref="GhostCommNetMath.ContinuationOwnsTerminalSpawn"/>). The core
        /// skips timeline-inactive carriers (<see cref="GhostCommNetMath.IsContinuationCarrierCandidate"/>);
        /// the watch also hands it only recordings in the Effective Recording Set
        /// (<see cref="IsCoastTakeoverCandidate"/>), so a watch never waits on a superseded,
        /// rewind-retired, uncommitted or Re-Fly-suppressed recording. It does wait for a hidden one:
        /// hiding a flight hides that flight's ghost, not the ship that waits for it. When a drawn flight of the
        /// ship follows the hidden one, the ship waits for that (<see cref="TryLookPastHiddenFlight"/>).
        /// A ship that leaves the world before any such recording waits until that day:
        /// <paramref name="takeoverIndex"/> is then -1.
        /// </summary>
        private bool TryResolveCoastTakeover(Recording rec, double currentUT, bool endSpawnLeftToGhostChain,
            IReadOnlyList<Recording> committed, out double takeoverUT, out int takeoverIndex, out string reason,
            out List<Recording> looksPast)
        {
            looksPast = null;
            takeoverUT = double.NaN;
            takeoverIndex = -1;
            if (rec.IsDebris && RidesALoop(rec, committed))
            {
                reason = "debris of a looped flight";
                return false;
            }
            // Debris waits like any ship: its end spawn is withheld for the later flight all the same, and it
            // is gone until then otherwise. The debris refusal of the rule is for CommNet, which debris never joins.
            bool owns = GhostCommNetMath.ContinuationOwnsTerminalSpawn(
                endSpawnLeftToGhostChain,
                GhostPlaybackLogic.WaitsPastItsEnd(rec),
                GhostPlaybackLogic.HasSpawnableTerminal(rec),
                GhostPlaybackLogic.IsContinuationOwnershipLeaf(rec),
                isDebris: false,
                rec.ChainBranch > 0,
                rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0 || rec.VesselDestroyed);
            if (!owns)
            {
                reason = "terminal spawn not owned by a later recording";
                return false;
            }
            // Without the mark a real vessel of the ship may stand there (one Parsek did not put back): it is the
            // ship until the later flight.
            if (string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId)
                && GhostPlaybackLogic.RealVesselExistsForRecording(rec))
            {
                reason = "a real vessel of it is already there";
                return false;
            }
            HashSet<string> effectiveIds = CurrentCoastEffectiveIds();
            var inactive = CurrentTimelineInactiveRecordingReasons(committed);
            GhostChain chain = endSpawnLeftToGhostChain
                ? GhostChainWalker.FindIntermediateLinkChain(host.SpawnHost.ChainsForEndDecisions(currentUT), rec) : null;
            coastCandidateScratch.Clear();
            int excluded = 0;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording other = committed[i];
                if (other == null)
                    continue;
                if (ReferenceEquals(other, rec) || IsCoastTakeoverCandidate(other, effectiveIds, inactive))
                    coastCandidateScratch.Add(other);
                if (!ReferenceEquals(other, rec) && IsPotentialCoastCarrier(rec, other, chain)
                    && !IsCoastTakeoverCandidate(other, effectiveIds, inactive))
                    excluded++;
            }
            ContinuationTakeover takeover = GhostCommNetMath.EndedByRemoval(
                GhostCommNetMath.ResolveContinuationTakeover(
                    rec, coastCandidateScratch, chain, inactive, out Recording carrier),
                GhostPlaybackLogic.RemovedLaterAtUT(rec));
            if (takeover.ShipRemoved)
            {
                takeoverUT = takeover.TakeoverUT;
                reason = null;
                return true;
            }
            if (carrier != null && !carrier.GhostVisible
                && TryLookPastHiddenFlight(rec, chain, inactive, out ContinuationTakeover drawn, out Recording next,
                    out List<Recording> skipped))
            {
                looksPast = skipped;
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Waiting ship looks past a hidden flight: \"{0}\" id={1} endUT={2:F1} hidden id={3} startUT={4:F1} " +
                    "next drawn id={5} startUT={6:F1}",
                    rec.VesselName, rec.RecordingId, rec.EndUT, carrier.RecordingId, takeover.TakeoverUT,
                    next.RecordingId, drawn.TakeoverUT));
                takeover = drawn;
                carrier = next;
            }
            if (takeover.Kind != ContinuationTakeoverKind.HoldUntil || carrier == null)
            {
                reason = excluded > 0
                    ? string.Format(CultureInfo.InvariantCulture,
                        "no later recording in effect takes the vessel over after its end ({0} inactive left out)",
                        excluded)
                    : takeover.Kind == ContinuationTakeoverKind.CarriedAtEnd
                        ? "a later recording already carries the vessel at its end"
                        : "no later recording takes the vessel over after its end";
                return false;
            }
            takeoverIndex = FindCommittedIndexById(committed, carrier.RecordingId);
            if (takeoverIndex < 0)
            {
                reason = "the takeover recording was not found";
                return false;
            }
            takeoverUT = takeover.TakeoverUT;
            reason = null;
            return true;
        }

        /// <summary>
        /// The hidden flight that takes <paramref name="rec"/>'s ship is not drawn, and neither is a wait after it
        /// (a hidden slot draws nothing), so the ship would be gone from that flight's start until its next drawn
        /// one. The ghost of the last drawn flight waits for that one instead. False, and the wait ends where the
        /// hidden flight takes the ship, when no drawn flight follows, or when a hidden one ends inside another
        /// ship or is itself the flight of another ship that took this one in: that ship may be drawn with this one
        /// in it. <paramref name="skipped"/>: the hidden flights looked past. Reads the candidates in
        /// <see cref="coastCandidateScratch"/> and takes the hidden ones out.
        /// </summary>
        private bool TryLookPastHiddenFlight(Recording rec, GhostChain chain,
            IReadOnlyDictionary<string, TimelineInactiveReason> inactive,
            out ContinuationTakeover drawn, out Recording next, out List<Recording> skipped)
        {
            skipped = new List<Recording>();
            var hidden = new List<Recording>();
            for (int i = 0; i < coastCandidateScratch.Count; i++)
            {
                Recording other = coastCandidateScratch[i];
                if (!ReferenceEquals(other, rec) && !other.GhostVisible)
                    hidden.Add(other);
            }
            coastCandidateScratch.RemoveAll(r => !ReferenceEquals(r, rec) && !r.GhostVisible);
            drawn = GhostCommNetMath.ResolveContinuationTakeover(rec, coastCandidateScratch, chain, inactive, out next);
            if (drawn.Kind != ContinuationTakeoverKind.HoldUntil || next == null)
                return false;
            for (int i = 0; i < hidden.Count; i++)
            {
                Recording h = hidden[i];
                if (!(h.EndUT > rec.EndUT && h.StartUT < drawn.TakeoverUT) || !IsPotentialCoastCarrier(rec, h, chain))
                    continue;
                bool sameShip = VesselLaunchIdentity.RecordingsShareLaunch(rec, h) || RecordingTree.ChildFliesVesselOn(rec, h);
                if (!sameShip || h.TerminalStateValue == TerminalState.Docked || h.TerminalStateValue == TerminalState.Boarded)
                    return false;
                skipped.Add(h);
            }
            return true;
        }

        /// <summary>
        /// Is <paramref name="rec"/> drawn on the clock of a looped flight it came off? Debris is no loop-unit
        /// member itself (<see cref="Recording.LoopSyncParentIdx"/> names what it follows).
        /// </summary>
        private bool RidesALoop(Recording rec, IReadOnlyList<Recording> committed)
        {
            int parent = rec.LoopSyncParentIdx;
            return parent >= 0 && parent < committed.Count
                && (engine.IsLoopUnitMember(parent) || (committed[parent] != null && committed[parent].LoopPlayback));
        }

        /// <summary>
        /// A recording the core would consider as a carrier of <paramref name="rec"/>'s vessel
        /// before its candidacy filter: the recording its terminal spawn is superseded by, or
        /// another recording of the same launch, or the joined ship of a docking the ghost chain claims.
        /// Used only to count what the filters left out.
        /// </summary>
        private static bool IsPotentialCoastCarrier(Recording rec, Recording other, GhostChain chain)
        {
            if (other == null || string.Equals(other.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                return false;
            return GhostCommNetMath.CarriesTheVesselOn(rec, other) || GhostCommNetMath.IsJoinedShipOfAClaim(chain, rec, other);
        }

        /// <summary>
        /// A recording the watch may wait for: the core's carrier candidacy
        /// (<see cref="GhostCommNetMath.IsContinuationCarrierCandidate"/>: not superseded or
        /// rewind-retired, absent from <paramref name="timelineInactiveIds"/>) and the watch's own
        /// rule: in the Effective Recording Set (<see cref="EffectiveState.ComputeERS"/>: also committed and
        /// not suppressed by an active Re-Fly session; <paramref name="effectiveIds"/> holds its ids).
        /// <see cref="Recording.GhostVisible"/> is not read, as map presence and CommNet do not read it.
        /// </summary>
        internal static bool IsCoastTakeoverCandidate(Recording rec, ICollection<string> effectiveIds,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds)
        {
            return rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && effectiveIds != null && effectiveIds.Contains(rec.RecordingId)
                && GhostCommNetMath.IsContinuationCarrierCandidate(rec, timelineInactiveIds);
        }

        private IReadOnlyList<Recording> coastEffectiveSource;
        private readonly HashSet<string> coastEffectiveIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// The ids of <see cref="EffectiveState.ComputeERS"/>'s cached set. The ERS returns the
        /// same list until the store, supersede or Re-Fly marker state changes, so the id set is
        /// rebuilt only then.
        /// </summary>
        private HashSet<string> CurrentCoastEffectiveIds()
        {
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            if (!ReferenceEquals(ers, coastEffectiveSource))
            {
                coastEffectiveIds.Clear();
                if (ers != null)
                {
                    for (int i = 0; i < ers.Count; i++)
                    {
                        string id = ers[i]?.RecordingId;
                        if (!string.IsNullOrEmpty(id))
                            coastEffectiveIds.Add(id);
                    }
                }
                coastEffectiveSource = ers;
            }
            return coastEffectiveIds;
        }

        private readonly List<Recording> coastCandidateScratch = new List<Recording>();

        /// <summary>
        /// At a recording's completion: keep its ghost coasting on its end orbit, or standing where it landed
        /// (todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT), when a later
        /// recording of the same vessel owns the continuation, or until the ship is recovered, terminated or
        /// destroyed. False (and the caller keeps
        /// today's end behaviour) for a loop, a ghost already gone, or no owning later recording.
        /// </summary>
        internal bool TryStartContinuationCoast(PlaybackCompletedEvent evt, bool watched)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (evt == null || evt.LoopFirstRun || evt.Index < 0 || evt.Index >= committed.Count
                || engine.IsLoopUnitMember(evt.Index))
                return false;
            Recording rec = committed[evt.Index];
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                || (evt.GhostWasActive && !engine.HasGhost(evt.Index)))
                return false;

            string why;
            if (!TryResolveCoastTakeover(rec, evt.CurrentUT, evt.Flags.endSpawnLeftToGhostChain, committed,
                    out double takeoverUT, out int takeoverIndex, out why, out List<Recording> looksPast))
            {
                if (evt.GhostWasActive)
                    LogNoContinuationCoast(evt.Index, rec, watched, why);
                return false;
            }
            // A clock already past the day the ship left the world keeps nothing.
            if ((takeoverIndex < 0 && !(evt.CurrentUT < takeoverUT)) || !MayWaitFrom(evt, rec, takeoverUT))
                return false;
            GhostPlaybackState state;
            if (rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed)
            {
                if (!TryGetGhostForCoast(evt, rec, stands: true, out state))
                    return false;
                NoteWhatTheWaitDependsOn(BeginContinuationCoast(evt.Index, rec, state, watched, takeoverIndex, takeoverUT,
                    default(OrbitSegment), false, "none:" + rec.TerminalStateValue, stands: true), looksPast, evt);
                return true;
            }
            if (!TryResolveContinuationEndOrbit(rec, ChooseCoastSeedUT(evt.CurrentUT, rec.EndUT),
                    out OrbitSegment segment, out bool encode, out string segmentSource))
            {
                if (evt.GhostWasActive)
                    LogNoContinuationCoast(evt.Index, rec, watched, "no orbit to coast on (" + segmentSource + ")");
                return false;
            }

            if (!TryGetGhostForCoast(evt, rec, stands: false, out state))
                return false;
            NoteWhatTheWaitDependsOn(BeginContinuationCoast(evt.Index, rec, state, watched, takeoverIndex, takeoverUT,
                segment, encode, segmentSource), looksPast, evt);
            return true;
        }

        private static void NoteWhatTheWaitDependsOn(
            ContinuationCoast coast, List<Recording> looksPast, PlaybackCompletedEvent evt)
        {
            coast.LooksPast = looksPast;
            coast.EndSpawnLeftToGhostChain = evt.Flags.endSpawnLeftToGhostChain;
        }

        /// <summary>
        /// The player hid or showed a flight of a ship that waits: ask again which flight it waits for. A flight that
        /// is shown again draws the ship itself, so a wait that still looked past it would draw a second one; one that
        /// is hidden now may have a drawn flight after it. A flight whose time is over changes nothing.
        /// </summary>
        private void FollowVisibilityOfLaterFlights(ContinuationCoast coast, Recording rec,
            IReadOnlyList<Recording> committed, double currentUT)
        {
            bool shownAgain = false;
            for (int i = 0; coast.LooksPast != null && !shownAgain && i < coast.LooksPast.Count; i++)
                shownAgain = coast.LooksPast[i].GhostVisible && currentUT < coast.LooksPast[i].EndUT;
            bool takeoverHidden = coast.Takeover != null && !coast.Takeover.GhostVisible;
            bool hiddenNow = takeoverHidden && !coast.TakeoverWasHidden;
            coast.TakeoverWasHidden = takeoverHidden;
            if (!shownAgain && !hiddenNow)
                return;
            if (!TryResolveCoastTakeover(rec, currentUT, coast.EndSpawnLeftToGhostChain, committed,
                    out double takeoverUT, out int takeoverIndex, out _, out List<Recording> looksPast)
                || takeoverIndex < 0 || ReferenceEquals(committed[takeoverIndex], coast.Takeover)
                || !(currentUT < committed[takeoverIndex].EndUT))
                return;
            Recording takeover = committed[takeoverIndex];
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Waiting ship waits for another flight: id={0} \"{1}\" was={2} now={3} until={4:F1} ut={5:F1} " +
                "reason={6}", rec.RecordingId, rec.VesselName, coast.TakeoverRecordingId, takeover.RecordingId,
                takeoverUT, currentUT, shownAgain ? "flight-shown-again" : "flight-hidden"));
            coast.Takeover = takeover;
            coast.TakeoverRecordingId = takeover.RecordingId;
            coast.TakeoverUT = takeoverUT;
            coast.TakeoverEndUT = takeover.EndUT;
            coast.LooksPast = looksPast;
            coast.TakeoverWasHidden = !takeover.GhostVisible;
            coast.ReachedTakeoverRealTime = float.NaN;
            coast.TakeoverBuildRealTime = float.NaN;
            coast.PastTakeoverEndLogged = false;
        }

        /// <summary>
        /// At the end of a chain piece whose next piece starts after a stretch nobody recorded (longer than a split,
        /// <see cref="SeamCarry.MaxGapSeconds"/>): keep the ghost coasting on its end orbit until that piece starts
        /// (todo SHIP-GONE-IN-A-CHAIN-PAUSE). <paramref name="nextPieceUT"/> is that start, NaN when there is no such pause.
        /// False, and the caller holds the ghost where it ended, when it has no orbit that clears its body.
        /// </summary>
        internal bool TryStartChainPauseCoast(PlaybackCompletedEvent evt, bool watched, out double nextPieceUT)
        {
            nextPieceUT = double.NaN;
            var committed = RecordingStore.CommittedRecordings;
            if (evt == null || evt.LoopFirstRun || evt.Index < 0 || evt.Index >= committed.Count
                || engine.IsLoopUnitMember(evt.Index))
                return false;
            Recording rec = committed[evt.Index];
            int next = ResolveChainNextSlotIndex(evt.Index);
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || next < 0 || next >= committed.Count)
                return false;
            next = ResolvePieceThatFlies(next, committed, CurrentTimelineInactiveRecordingReasons(committed));
            Recording piece = committed[next];
            double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(piece);
            if (!(startUT - rec.EndUT > SeamCarry.MaxGapSeconds) || !(evt.CurrentUT < startUT)
                || !IsCoastTakeoverCandidate(piece, CurrentCoastEffectiveIds(), CurrentTimelineInactiveRecordingReasons(committed)))
                return false;
            nextPieceUT = startUT;
            if ((evt.GhostWasActive && !engine.HasGhost(evt.Index)) || !MayWaitFrom(evt, rec, startUT))
                return false;
            if (!TryResolveContinuationEndOrbit(rec, ChooseCoastSeedUT(evt.CurrentUT, rec.EndUT),
                    out OrbitSegment segment, out bool encode, out string source, allowUnfinishedClearOrbit: true))
            {
                if (evt.GhostWasActive)
                    LogNoContinuationCoast(evt.Index, rec, watched, "chain pause without an orbit to coast on (" + source + ")");
                return false;
            }
            if (!TryGetGhostForCoast(evt, rec, stands: false, out GhostPlaybackState state))
                return false;
            BeginContinuationCoast(evt.Index, rec, state, watched, next, startUT, segment, encode, source);
            return true;
        }

        /// <summary>
        /// May the ship of a completion that came without a ghost (the scene began past the end, or the model was
        /// unloaded by distance there) wait for the recording that takes it over at <paramref name="takeoverUT"/>?
        /// Only while that is still to come, for a replay that is shown, and when nothing else is the ship: no real
        /// vessel of it, and no stand-in ghost of a held one, which draws it already. True for a completion with a ghost.
        /// </summary>
        private bool MayWaitFrom(PlaybackCompletedEvent evt, Recording rec, double takeoverUT)
        {
            if (evt.GhostWasActive)
                return true;
            if (!(evt.CurrentUT < takeoverUT))
                return false;
            string why = evt.Flags.skipGhost || !rec.GhostVisible ? "its replay is not shown"
                : GhostPlaybackLogic.RealVesselExistsForRecording(rec) ? "a real vessel of it is already there"
                : host.PlaybackHost.HoldGhostDraws(rec.VesselPersistentId, rec.RecordedVesselGuid) ? "the stand-in ghost of the held ship draws it"
                : null;
            if (why == null)
                return true;
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "Ship not kept waiting where no ghost ended: #{0} \"{1}\" id={2} until={3:F1}: {4}",
                evt.Index, rec.VesselName, rec.RecordingId, takeoverUT, why));
            return false;
        }

        /// <summary>
        /// The ghost state a coast keeps: the slot's own, or, for a completion without a ghost, a new one with no
        /// model, which is built when the player comes near (<see cref="GhostPlaybackEngine.TryLoadGhostKeptPastEnd"/>).
        /// A waiting ship in orbit also gets its map vessel then, which a ghost gets when it is created; debris has none.
        /// </summary>
        private bool TryGetGhostForCoast(PlaybackCompletedEvent evt, Recording rec, bool stands, out GhostPlaybackState state)
        {
            if (engine.TryGetGhostState(evt.Index, out state) && state != null)
                return true;
            if (evt.GhostWasActive)
                return false;
            state = engine.KeepGhostWithoutModel(evt.Index, rec, evt.Flags);
            if (!stands && !rec.IsDebris)
                GhostMapPresence.QueueFlightMapVessel(evt.Index, rec);
            return true;
        }

        /// <summary>
        /// Pure: <paramref name="next"/>, or, when that chain piece holds a single moment (a flight taken over by
        /// another recording in the instant it was picked up), the recording of the same ship that goes on from it.
        /// Nothing is drawn for a single moment, so a coast that waited for it would miss its hand-over and end a
        /// watch. <paramref name="next"/> stays when nothing goes on from it.
        /// </summary>
        internal static int ResolvePieceThatFlies(int next, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds)
        {
            const double tol = GhostCommNetMath.ContinuationTakeoverToleranceSeconds;
            Recording piece = committed[next];
            // Every step ends later than the one before it, so this ends.
            while (piece != null)
            {
                double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(piece);
                if (piece.EndUT - startUT > tol)
                    break;
                GhostCommNetMath.ResolveContinuationTakeover(piece, committed, null, timelineInactiveIds, out Recording carrier);
                if (carrier == null
                    || !(PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(carrier) >= startUT - tol))
                    return next;
                piece = carrier;
            }
            for (int i = 0; i < committed.Count; i++)
                if (ReferenceEquals(committed[i], piece))
                    return i;
            return next;
        }

        /// <summary>
        /// Is a ghost of this ship still drawn although its recording is over: coasting or standing until the
        /// ship's next recording, kept for a watch, or ended in this very frame? The stand-in ghost of a ship held
        /// for a later flight yields to it, or the ship is seen twice. A loop's ghost shows an old flight, not the ship.
        /// With <paramref name="onMap"/> a kept ghost counts without its model too: its map marker is the ship.
        /// </summary>
        internal bool DrawsShipPastItsEnd(uint pid, string launchGuid, double currentUT, bool onMap = false)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int i = 0; pid != 0 && i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec != null && rec.VesselPersistentId == pid && currentUT > rec.EndUT
                    && !rec.LoopPlayback && !engine.IsLoopUnitMember(i)
                    && (onMap ? engine.HasGhost(i) : engine.HasActiveGhost(i))
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, launchGuid))
                    return true;
            }
            return false;
        }

        private ContinuationCoast BeginContinuationCoast(int index, Recording rec, GhostPlaybackState state, bool watched,
            int takeoverIndex, double takeoverUT, OrbitSegment segment, bool encode, string segmentSource,
            bool stands = false)
        {
            // -1: nothing takes the ship over, it leaves the world at takeoverUT or is put back damaged then.
            Recording takeover = takeoverIndex >= 0 ? RecordingStore.CommittedRecordings[takeoverIndex] : null;
            continuationCoastSerial++;
            var coast = new ContinuationCoast
            {
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName,
                TakeoverRecordingId = takeover?.RecordingId,
                Takeover = takeover,
                EndUT = rec.EndUT,
                TakeoverUT = takeoverUT,
                ShipRemoved = takeover == null,
                TakeoverEndUT = takeover != null ? takeover.EndUT : double.NaN,
                Segment = segment,
                SegmentSource = segmentSource,
                EncodeEndAttitude = encode,
                Stands = stands,
                OrbitCacheKey = ContinuationCoastOrbitCacheKeyBase - continuationCoastSerial,
                State = state,
                TakeoverWasHidden = takeover != null && !takeover.GhostVisible,
            };
            continuationCoasts[rec.RecordingId] = coast;
            if (takeover == null)
            {
                ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Ghost {0} until the ship is recovered or gone{9}: #{1} \"{2}\" id={3} endUT={4:F1} until={5:F1} " +
                    "orbit={6} body={7} watched={8}",
                    stands ? "stands where it ended" : "coasts past its end",
                    index, rec.VesselName, rec.RecordingId, rec.EndUT, takeoverUT, segmentSource,
                    segment.bodyName ?? "(none)", watched,
                    takeoverUT == GhostPlaybackLogic.DamagedLaterAtUT(rec) ? " (put back damaged then)" : ""));
                return coast;
            }
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "{0} for the later recording: #{1} \"{2}\" id={3} endUT={4:F1} until={5:F1} " +
                "takeover=#{6} id={7} orbit={8} body={9}",
                (watched ? "Watch hold extended: the watched ghost " : "Ghost ")
                    + (stands ? "stands where it ended" : "coasts past its end"),
                index, rec.VesselName, rec.RecordingId, rec.EndUT, takeoverUT,
                takeoverIndex, takeover.RecordingId, segmentSource, segment.bodyName ?? "(none)"));
            return coast;
        }

        private static void LogNoContinuationCoast(int index, Recording rec, bool watched, string why)
        {
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "No continuation coast for #{0} \"{1}\" id={2} watched={3}: {4}; end behaviour unchanged",
                index, rec?.VesselName, rec?.RecordingId, watched, why));
        }

        /// <summary>
        /// Remembers a completion that could not spawn because the ship waits for a later hit
        /// (<see cref="GhostPlaybackLogic.TryRejectSpawnBeforeDamage"/>). A ghost that coasts or stands until then
        /// re-fires its completion when it ends; one that never started (no ghost, no orbit, playback off) does not.
        /// </summary>
        private void NoteCompletionBeforeDamage(PlaybackCompletedEvent evt)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (evt == null || evt.LoopFirstRun || evt.Index < 0 || evt.Index >= committed.Count)
                return;
            Recording rec = committed[evt.Index];
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return;
            if (!GhostPlaybackLogic.TryRejectSpawnBeforeDamage(rec, evt.CurrentUT, out string why))
            {
                // The completion after the wait: taken back again it would ask for a second spawn.
                completedBeforeDamage.Remove(rec.RecordingId);
                return;
            }
            if (evt.Flags.needsSpawn || !completedBeforeDamage.Add(rec.RecordingId))
                return;
            ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                "End spawn waits for the hit: #{0} \"{1}\" id={2} ut={3:F1} hitUT={4:F1}: {5}",
                evt.Index, rec.VesselName, rec.RecordingId, evt.CurrentUT, GhostPlaybackLogic.DamagedLaterAtUT(rec), why));
        }

        /// <summary>
        /// Takes back the completion of every recording whose wait for a hit is over, so the next frame's
        /// past-end step asks for the end spawn again. One whose ghost still coasts is left to the coast.
        /// </summary>
        private void ReopenCompletionsAfterDamage(IReadOnlyList<Recording> committed, double currentUT)
        {
            if (completedBeforeDamage.Count == 0 || double.IsNaN(currentUT))
                return;
            List<string> over = null;
            foreach (string id in completedBeforeDamage)
            {
                int index = FindCommittedIndexById(committed, id);
                if (index >= 0 && (continuationCoasts.ContainsKey(id)
                        || GhostPlaybackLogic.TryRejectSpawnBeforeDamage(committed[index], currentUT, out _)))
                    continue;
                if (over == null) over = new List<string>();
                over.Add(id);
                bool reopened = index >= 0 && engine.ReopenPastEndCompletion(index);
                ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                    "The wait for the hit is over, the end spawn is asked for again: #{0} id={1} ut={2:F1} reopened={3}",
                    index, id, currentUT, reopened));
            }
            for (int i = 0; over != null && i < over.Count; i++)
                completedBeforeDamage.Remove(over[i]);
        }

        /// <summary>
        /// Per frame, after the engine: draw each coasting ghost on its orbit or where it stands, hand the watch to
        /// the later recording once its ghost is drawn, or release the coast.
        /// </summary>
        internal void UpdateContinuationCoasts()
        {
            if (continuationCoasts.Count == 0 && completedBeforeDamage.Count == 0)
                return;
            var committed = RecordingStore.CommittedRecordings;
            double currentUT = CurrentUTOverrideForTesting != null
                ? CurrentUTOverrideForTesting()
                : CurrentUniversalTimeSafe();
            ReopenCompletionsAfterDamage(committed, currentUT);
            if (continuationCoasts.Count == 0)
                return;
            float now = CurrentHoldRealTime();
            int watchedIndex = CurrentWatchedRecordingIndex();
            HashSet<string> effectiveIds = CurrentCoastEffectiveIds();
            var timelineInactiveIds = CurrentTimelineInactiveRecordingReasons(committed);

            // Finishing a coast destroys ghosts, whose destroy handler edits this dictionary:
            // collect the finished ones first, remove them, then finish them.
            List<KeyValuePair<ContinuationCoast, ContinuationCoastStep>> done = null;
            foreach (var kvp in continuationCoasts)
            {
                ContinuationCoast coast = kvp.Value;
                int index = FindCommittedIndexById(committed, coast.RecordingId);
                if (index >= 0)
                    FollowVisibilityOfLaterFlights(coast, committed[index], committed, currentUT);
                int takeoverIndex = FindCommittedIndexById(committed, coast.TakeoverRecordingId);
                bool intact = index >= 0 && engine.TryGetGhostState(index, out GhostPlaybackState s)
                    && ReferenceEquals(s, coast.State);
                bool takeoverCandidate;
                if (coast.ShipRemoved)
                {
                    // Read each frame: a merge can take the removal back, or bring a later flight before it.
                    double removalUT = index >= 0 ? GhostPlaybackLogic.RemovedLaterAtUT(committed[index]) : double.NaN;
                    takeoverCandidate = !double.IsNaN(removalUT);
                    if (takeoverCandidate)
                        coast.TakeoverUT = removalUT;
                }
                else
                {
                    takeoverCandidate = takeoverIndex >= 0
                        && IsCoastTakeoverCandidate(committed[takeoverIndex], effectiveIds, timelineInactiveIds);
                }
                bool takeoverDrawn = takeoverIndex >= 0 && (IsGhostDrawnOverrideForTesting != null
                    ? IsGhostDrawnOverrideForTesting(takeoverIndex)
                    : IsTakeoverGhostReady(takeoverIndex, index >= 0 && index == watchedIndex));
                if (!double.IsNaN(currentUT) && currentUT >= coast.TakeoverUT && float.IsNaN(coast.ReachedTakeoverRealTime))
                    coast.ReachedTakeoverRealTime = now;
                float waited = float.IsNaN(coast.ReachedTakeoverRealTime) ? float.NaN : now - coast.ReachedTakeoverRealTime;
                if (!takeoverDrawn && intact && takeoverCandidate && index == watchedIndex
                    && IsTakeoverBuildDue(waited, coast.TakeoverBuildRealTime, now))
                {
                    coast.TakeoverBuildRealTime = now;
                    takeoverDrawn = TryBuildWatchedTakeover(coast, index, takeoverIndex, currentUT);
                }
                bool takeoverCompleted = takeoverIndex >= 0 && (TakeoverCompletionFiredOverrideForTesting != null
                    ? TakeoverCompletionFiredOverrideForTesting(takeoverIndex)
                    : engine.HasPastEndCompletionFired(takeoverIndex));
                ContinuationCoastStep step = DecideContinuationCoastStep(currentUT, coast.EndUT, coast.TakeoverUT,
                    coast.TakeoverEndUT, intact, takeoverCandidate, takeoverDrawn, waited,
                    ContinuationCoastTakeoverWaitSeconds, takeoverCompleted, coast.ShipRemoved,
                    takeoverHidden: takeoverIndex >= 0 && !committed[takeoverIndex].GhostVisible);
                LogCoastPastTakeoverEnd(coast, index, takeoverIndex, currentUT, takeoverCompleted, takeoverDrawn);
                if (step == ContinuationCoastStep.Hold)
                {
                    if (coast.Stands)
                    {
                        if (IsLeftToAHoldGhost(coast, committed[index]))
                        {
                            engine.ReadStandingGhostDistances(index, committed[index], coast.State);
                            continue;
                        }
                        engine.DrawStandingGhost(index, committed[index], coast.State, currentUT);
                        continue;
                    }
                    PositionContinuationCoast(coast, index, currentUT);
                    ApplyContinuationCoastMeshVisibility(coast, index, currentUT);
                    continue;
                }
                if (done == null) done = new List<KeyValuePair<ContinuationCoast, ContinuationCoastStep>>();
                done.Add(new KeyValuePair<ContinuationCoast, ContinuationCoastStep>(coast, step));
            }
            if (done == null)
                return;
            for (int i = 0; i < done.Count; i++)
                continuationCoasts.Remove(done[i].Key.RecordingId);
            for (int i = 0; i < done.Count; i++)
            {
                ContinuationCoast coast = done[i].Key;
                int index = FindCommittedIndexById(committed, coast.RecordingId);
                FinishContinuationCoast(coast, done[i].Value, index,
                    FindCommittedIndexById(committed, coast.TakeoverRecordingId),
                    index >= 0 && index == watchedIndex, currentUT, now);
            }
        }

        /// <summary>
        /// Once per coast: the clock passed the later recording's own end before its ghost was
        /// drawn (high warp or a time jump skipped its window). Names what happens next: its
        /// ghost is built at its end for the hand-over, or (its end already played out) the
        /// takeover is missed.
        /// </summary>
        private static void LogCoastPastTakeoverEnd(ContinuationCoast coast, int index, int takeoverIndex,
            double currentUT, bool takeoverCompleted, bool takeoverDrawn)
        {
            if (coast.PastTakeoverEndLogged || takeoverDrawn || double.IsNaN(currentUT)
                || double.IsNaN(coast.TakeoverEndUT) || currentUT <= coast.TakeoverEndUT)
                return;
            coast.PastTakeoverEndLogged = true;
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Continuation coast passed the later recording's end: #{0} id={1} takeover=#{2} id={3} ut={4:F1} " +
                "takeoverStart={5:F1} takeoverEnd={6:F1} completed={7} - {8}",
                index, coast.RecordingId, takeoverIndex, coast.TakeoverRecordingId, currentUT, coast.TakeoverUT,
                coast.TakeoverEndUT, takeoverCompleted,
                takeoverCompleted
                    ? "its end already played out, the takeover is missed"
                    : "its ghost is built at its end and takes the vessel over there"));
        }

        /// <summary>
        /// Is the later recording's ghost there to take over? A watched coast hands the camera
        /// over, so it needs the takeover's loaded visuals (<see cref="GhostPlaybackEngine.HasActiveGhost"/>).
        /// An unwatched coast only has to stop drawing the earlier ghost once the engine plays
        /// the later recording, so its ghost state is enough: the distance tier unloads the
        /// visuals of a ghost beyond the render range, and the takeover must not be missed for that.
        /// </summary>
        private bool IsTakeoverGhostReady(int takeoverIndex, bool watched)
        {
            return watched ? engine.HasActiveGhost(takeoverIndex) : engine.HasGhost(takeoverIndex);
        }

        /// <summary>Pure: has a watched coast waited long enough at the takeover, and since its last ask, to build the ghost itself?</summary>
        internal static bool IsTakeoverBuildDue(float waitedRealSeconds, float lastBuildRealTime, float now)
        {
            return waitedRealSeconds >= ContinuationCoastTakeoverBuildSeconds
                && !(now - lastBuildRealTime < ContinuationCoastTakeoverBuildSeconds);
        }

        /// <summary>
        /// The later recording's ghost exists but its visuals are unloaded: the distance tier drops
        /// those of a ghost beyond the render range of the camera, and the camera is at the ghost that
        /// coasts. When the two are apart (the pause crossed into another sphere of influence, a burn
        /// nobody recorded) the hand-over would never come, so the visuals are loaded for the watch, as
        /// when a watch is entered on a far ghost.
        /// </summary>
        private bool TryBuildWatchedTakeover(ContinuationCoast coast, int index, int takeoverIndex, double currentUT)
        {
            bool built;
            if (BuildWatchedTakeoverOverrideForTesting != null)
            {
                built = BuildWatchedTakeoverOverrideForTesting(takeoverIndex);
            }
            else
            {
                IPlaybackTrajectory traj = RecordingAt(takeoverIndex);
                if (traj == null || !engine.HasGhost(takeoverIndex))
                    return false;
                built = engine.EnsureGhostVisualsLoadedForWatch(
                    takeoverIndex, traj, Math.Min(currentUT, traj.EndUT), currentUT);
            }
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Watched coast loads the later recording's ghost for the hand-over: #{0} id={1} takeover=#{2} id={3} ut={4:F1} until={5:F1} built={6}",
                index, coast.RecordingId, takeoverIndex, coast.TakeoverRecordingId, currentUT, coast.TakeoverUT, built));
            return built;
        }

        private void PositionContinuationCoast(ContinuationCoast coast, int index, double currentUT)
        {
            bool placed;
            if (PositionContinuationCoastOverrideForTesting != null)
            {
                placed = PositionContinuationCoastOverrideForTesting(coast, currentUT);
            }
            else if (coast.State == null || !TryLoadCoastingGhost(coast, index, currentUT))
            {
                // No model yet: the ghost is beyond the render range, or hidden by the warp.
                if (!coast.UnloadedVisualsLogged)
                {
                    coast.UnloadedVisualsLogged = true;
                    ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                        "Coasting ghost has no loaded visuals (distance tier): #{0} id={1} ut={2:F1}; " +
                        "the coast keeps its takeover and draws nothing until it is near",
                        index, coast.RecordingId, currentUT));
                }
                return;
            }
            else
            {
                placed = host.Positioner.TryPositionContinuationCoast(coast.State.ghost, ref coast.Segment,
                    coast.EncodeEndAttitude, currentUT, coast.OrbitCacheKey, coast.RecordingId,
                    attitudeTraj: CoastTrajectoryAt(index, coast.RecordingId), next: coast.Takeover, state: coast.State,
                    endPose: EndPoseOf(CoastTrajectoryAt(index, coast.RecordingId)));
            }
            coast.EncodeEndAttitude = false;
            if (placed && coast.State != null)
                ParsekLog.VerboseRateLimited("Policy", "continuation-coast-alt-" + coast.RecordingId,
                    string.Format(CultureInfo.InvariantCulture,
                        "Coasting ghost on its end orbit: #{0} id={1} ut={2:F1} body={3} alt={4:F0}m until={5:F1}",
                        index, coast.RecordingId, currentUT, coast.State.lastInterpolatedBodyName ?? "(none)",
                        coast.State.lastInterpolatedAltitude, coast.TakeoverUT), 5.0);
            if (!placed && !coast.PositionFailureLogged)
            {
                coast.PositionFailureLogged = true;
                ParsekLog.Warn("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Coasting ghost could not be placed on its orbit: #{0} id={1} orbit={2} ut={3:F1}; it stays where it is",
                    index, coast.RecordingId, coast.SegmentSource, currentUT));
            }
        }

        /// <summary>
        /// Does the stand-in ghost of a held ship draw the ship of a kept ghost that has no model? The model then
        /// stays unbuilt, or the ship would be there twice.
        /// </summary>
        private bool IsLeftToAHoldGhost(ContinuationCoast coast, Recording rec)
            => !GhostPlaybackEngine.HasLoadedGhostVisuals(coast.State) && rec != null
                && host.PlaybackHost.HoldGhostDraws(rec.VesselPersistentId, rec.RecordedVesselGuid);

        /// <summary>
        /// Is the coasting ghost's model there, built now when the ship has come within render range on its orbit?
        /// Not during a warp that hides moving ghosts, where a ship races through the range of the player's.
        /// </summary>
        private bool TryLoadCoastingGhost(ContinuationCoast coast, int index, double currentUT)
        {
            var rec = RecordingAt(index) as Recording;
            double distance = ReadCoastDistances(coast, rec, currentUT);
            if (GhostPlaybackEngine.HasLoadedGhostVisuals(coast.State))
                return true;
            if (rec == null || engine.IsWarpHidingGhostMesh(index, rec, currentUT) || IsLeftToAHoldGhost(coast, rec))
                return false;
            return engine.TryLoadGhostKeptPastEnd(index, rec, coast.State, distance);
        }

        /// <summary>
        /// Reads how far the coasting ship is now, with a model or without: no draw path runs for it past its end, and
        /// the Watch controls judge its range by the reading. Returns the distance to the camera's anchor, NaN when it
        /// is not known (the last reading then stays).
        /// </summary>
        private double ReadCoastDistances(ContinuationCoast coast, Recording rec, double currentUT)
        {
            double toShip, toCamera;
            if (CoastDistanceOverrideForTesting != null)
                toShip = toCamera = CoastDistanceOverrideForTesting(coast, currentUT);
            else if (!host.Positioner.TryResolveCoastDistances(coast.Segment, coast.OrbitCacheKey, currentUT, rec,
                coast.Takeover, out toShip, out toCamera))
                return double.NaN;
            if (!double.IsNaN(toShip))
                GhostPlaybackEngine.CachePlaybackDistances(coast.State, toShip, toCamera);
            return toCamera;
        }

        internal Func<ContinuationCoast, double, double> CoastDistanceOverrideForTesting;

        /// <summary>
        /// When and against what the pose a ghost ended in holds: its end, and whether that pose was drawn on an
        /// orbit or fixed to the ground of its body, which has turned on since. A model built late is posed there.
        /// </summary>
        internal static CoastEndPose EndPoseOf(IPlaybackTrajectory traj)
        {
            if (traj == null)
                return default(CoastEndPose);
            bool onOrbit = RecordingEndpointResolver.TryGetOrbitEndpointUT(traj, out _)
                || GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(traj,
                    GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj), out _, out _);
            return new CoastEndPose { Known = true, UT = traj.EndUT, TurnsWithBody = !onOrbit };
        }

        /// <summary>
        /// The engine's warp mesh hide, applied to a coasting ghost: the engine hides a moving
        /// ghost above the ghost-hide rate (unless a watch is on it) and shows it again only on a
        /// ghost it draws inside its recording, so a coasting ghost past its end would otherwise
        /// stay hidden after the warp drops. Same rule, read from the engine for this frame.
        /// </summary>
        private void ApplyContinuationCoastMeshVisibility(ContinuationCoast coast, int index, double currentUT)
        {
            bool hide = engine.IsWarpHidingGhostMesh(index, RecordingAt(index), currentUT);
            if (ApplyContinuationCoastVisibilityOverrideForTesting != null)
            {
                ApplyContinuationCoastVisibilityOverrideForTesting(coast, !hide);
                return;
            }
            if (GhostPlaybackEngine.SetCoastGhostMeshVisible(coast.State, !hide))
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Coasting ghost {0}: #{1} id={2} ut={3:F1}",
                    hide ? "hidden by the warp ghost hide" : "shown again below the ghost-hide rate",
                    index, coast.RecordingId, currentUT));
        }

        private void FinishContinuationCoast(ContinuationCoast coast, ContinuationCoastStep step,
            int index, int takeoverIndex, bool watched, double currentUT, float now)
        {
            string line = string.Format(CultureInfo.InvariantCulture,
                "Continuation coast {0}: #{1} \"{2}\" id={3} takeover=#{4} id={5} ut={6:F1} until={7:F1} watched={8}",
                step, index, coast.VesselName, coast.RecordingId, takeoverIndex, coast.TakeoverRecordingId,
                currentUT, coast.TakeoverUT, watched);
            switch (step)
            {
                case ContinuationCoastStep.HandOver:
                    if (!double.IsNaN(currentUT) && !double.IsNaN(coast.TakeoverEndUT)
                        && currentUT > coast.TakeoverEndUT)
                        ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                            "Continuation coast hands over at the later recording's end: #{0} id={1} takeover=#{2} id={3} " +
                            "ut={4:F1} takeoverEnd={5:F1} watched={6} - its own past-end state follows",
                            index, coast.RecordingId, takeoverIndex, coast.TakeoverRecordingId, currentUT,
                            coast.TakeoverEndUT, watched));
                    if (!double.IsNaN(currentUT) && !double.IsNaN(coast.TakeoverEndUT)
                        && currentUT > coast.TakeoverEndUT)
                        PlaceTakeoverPastItsEnd(takeoverIndex, currentUT);
                    if (watched && !TransferWatchForCoast(takeoverIndex))
                    {
                        ParsekLog.Info("Policy", line + " - watch transfer refused, falling back to the end hold");
                        StartWatchHoldForCoast(now + ContinuationCoastFallbackHoldSeconds);
                        return;
                    }
                    ParsekLog.Info("Policy", line + (watched ? " - watch handed to the later recording" : string.Empty));
                    if (index >= 0)
                        engine.DestroyGhost(index, RecordingAt(index), default(TrajectoryPlaybackFlags), reason: "continuation coast handed to the later recording");
                    return;
                case ContinuationCoastStep.ReleaseTakeoverMissed:
                case ContinuationCoastStep.ReleaseTakeoverLost:
                case ContinuationCoastStep.ReleaseTakeoverHidden:
                    if (watched)
                    {
                        // Fallback: today's end hold, which then destroys the ghost and exits.
                        ParsekLog.Info("Policy", line + " - fallback to the end hold");
                        StartWatchHoldForCoast(now + ContinuationCoastFallbackHoldSeconds);
                        return;
                    }
                    ParsekLog.Info("Policy", line);
                    if (index >= 0)
                        engine.DestroyGhost(index, RecordingAt(index), default(TrajectoryPlaybackFlags),
                            reason: step == ContinuationCoastStep.ReleaseTakeoverLost
                            ? "continuation coast takeover lost"
                            : step == ContinuationCoastStep.ReleaseTakeoverHidden
                            ? "the later flight that takes the ship is hidden"
                            : "continuation coast takeover missed");
                    return;
                case ContinuationCoastStep.ReleaseShipRemoved:
                    ParsekLog.Info("Policy", line);
                    if (index >= 0)
                        engine.DestroyGhost(index, RecordingAt(index), default(TrajectoryPlaybackFlags),
                            reason: "the ship was recovered or is gone");
                    return;
                default:
                    // Inside the recording again (playback draws it) or the ghost is gone.
                    ParsekLog.Info("Policy", line);
                    return;
            }
        }

        /// <summary>
        /// The takeover's ghost was built posed at its own end, which the clock passed: before the
        /// watch moves to it, an orbiting end goes onto its end orbit at the current UT (the orbit
        /// its end spawn and its own coast use), so the camera does not land on a stale pose for
        /// the hand-over frame. Any other end keeps its end pose (on or near the ground).
        /// </summary>
        private void PlaceTakeoverPastItsEnd(int takeoverIndex, double currentUT)
        {
            if (PlaceTakeoverPastItsEndOverrideForTesting != null)
            {
                PlaceTakeoverPastItsEndOverrideForTesting(takeoverIndex, currentUT);
                return;
            }
            var committed = RecordingStore.CommittedRecordings;
            if (takeoverIndex < 0 || takeoverIndex >= committed.Count || committed[takeoverIndex] == null)
                return;
            Recording rec = committed[takeoverIndex];
            if (!engine.TryGetGhostState(takeoverIndex, out GhostPlaybackState st) || st == null
                || st.ghost == null || !GhostPlaybackEngine.HasLoadedGhostVisuals(st))
                return;
            if (!TryResolveContinuationEndOrbit(rec, ChooseCoastSeedUT(currentUT, rec.EndUT),
                    out OrbitSegment segment, out bool encode, out string source))
            {
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Takeover ghost kept at its end pose for the hand-over: #{0} id={1} ut={2:F1} reason={3}",
                    takeoverIndex, rec.RecordingId, currentUT, source ?? "(none)"));
                return;
            }
            continuationCoastSerial++;
            bool placed = host.Positioner.TryPositionContinuationCoast(st.ghost, ref segment, encode, currentUT,
                ContinuationCoastOrbitCacheKeyBase - continuationCoastSerial, rec.RecordingId, st, rec);
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Takeover ghost placed on its end orbit for the hand-over: #{0} id={1} ut={2:F1} orbit={3} body={4} placed={5}",
                takeoverIndex, rec.RecordingId, currentUT, source, segment.bodyName ?? "(none)", placed));
        }

        // The coasting recording, for the coast attitude plan; null when the slot moved.
        private static IPlaybackTrajectory CoastTrajectoryAt(int index, string recordingId)
        {
            IPlaybackTrajectory traj = RecordingAt(index);
            return traj != null && traj.RecordingId == recordingId ? traj : null;
        }

        private static IPlaybackTrajectory RecordingAt(int index)
        {
            var committed = RecordingStore.CommittedRecordings;
            return index >= 0 && index < committed.Count ? committed[index] : null;
        }

        private static int FindCommittedIndexById(IReadOnlyList<Recording> committed, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return -1;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private bool TransferWatchForCoast(int takeoverIndex)
        {
            if (TransferWatchOverrideForTesting != null)
                return TransferWatchOverrideForTesting(takeoverIndex);
            return host.TransferWatchToNextSegmentFromPolicy(takeoverIndex);
        }

        /// <summary>The watched end hold's warp read (test seam: a headless test has no TimeWarp).</summary>
        private float EndHoldWarpRate()
        {
            return WarpRateOverrideForTesting != null ? WarpRateOverrideForTesting() : CurrentWarpRate();
        }

        /// <summary>Starts the watched end hold (test seam: a headless test has no watch controller).</summary>
        private void StartEndWatchHold(float holdUntilRealTime, double pendingContinuationUT, float holdMaxRealTime)
        {
            if (StartEndWatchHoldOverrideForTesting != null)
                StartEndWatchHoldOverrideForTesting(holdUntilRealTime, pendingContinuationUT, holdMaxRealTime);
            else
                host.StartWatchHoldFromPolicy(holdUntilRealTime, pendingContinuationUT, holdMaxRealTime);
        }

        private void StartWatchHoldForCoast(float holdUntilRealTime)
        {
            if (StartWatchHoldOverrideForTesting != null)
                StartWatchHoldOverrideForTesting(holdUntilRealTime);
            else
                host.StartWatchHoldFromPolicy(holdUntilRealTime);
        }

        /// <summary>A destroyed ghost ends its coast (soft cap, scene teardown, a delete).</summary>
        private void DropContinuationCoastForDestroyedState(GhostPlaybackState state)
        {
            if (continuationCoasts.Count == 0 || state == null)
                return;
            string key = null;
            foreach (var kvp in continuationCoasts)
                if (ReferenceEquals(kvp.Value.State, state)) { key = kvp.Key; break; }
            if (key == null)
                return;
            continuationCoasts.Remove(key);
            ParsekLog.Verbose("Policy", "Continuation coast dropped: ghost destroyed id=" + key);
        }
    }
}
