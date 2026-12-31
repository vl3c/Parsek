using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The state one flight playback engine positions its ghosts with. ParsekFlight builds the lane
    // of the player's own flights (ParsekFlight.Lane); a second engine in the same scene needs a
    // lane of its own, because the keys below are built from recording indices or ids that repeat
    // from one engine to the next.
    internal sealed class ParsekFlightPlaybackLane
    {
        // The watch and the ghosts the positioner asks about: this lane's own, never null on a lane
        // that positions ghosts.
        internal readonly IGhostLaneWatch Watch;
        internal readonly IGhostWorldLookup GhostWorlds;

        // The timeline whose recordings this lane resolves by id (focus trees, anchor and parent
        // recordings, tail-lift plans). Recording and tree ids of another timeline never resolve
        // through it, so a lane states its catalog and has no default. Never null on a lane that
        // positions ghosts.
        internal readonly IPlaybackCatalog Catalog;

        // What to add to the altitude of a sample (playback id, body, UT), in metres: raises or lowers this lane's landed
        // ghosts onto the ground of this PC where the catalog finds none of its flights. Null on the lane of the player's own.
        internal Func<string, CelestialBody, double, double> GroundLift;

        internal ParsekFlightPlaybackLane(
            IGhostLaneWatch watch, IGhostWorldLookup ghostWorlds, IPlaybackCatalog catalog)
        {
            Watch = watch;
            GhostWorlds = ghostWorlds;
            Catalog = catalog;
        }

        // Cache to avoid reconstructing Orbit objects every frame
        internal FlightOrbitCache orbitCache = new FlightOrbitCache();

        // Diagnostic logging guards (log once per state transition, not per frame). A new set joins
        // ClearForTeardown. The two below hold orbit cache keys, so ClearIndexKeyedState drops them too;
        // loggedRelativeStart and loggedAnchorNotFound are built from a recording index as well but
        // outlast an index shift: a stale key there costs one diagnostic line.
        internal HashSet<long> loggedOrbitSegments = new HashSet<long>();
        internal HashSet<long> loggedOrbitRotationSegments = new HashSet<long>();

        // Tracks which (recording index, anchor PID) combos have been logged for loop-relative playback start.
        internal readonly HashSet<long> loggedRelativeStart = new HashSet<long>();
        internal readonly HashSet<string> loggedRecordedRelativeStart =
            new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> loggedRelativeBodyFixedPrimaryStart =
            new HashSet<string>(StringComparer.Ordinal);
        // Tracks which anchor-not-found warnings have been logged
        internal readonly HashSet<long> loggedAnchorNotFound = new HashSet<long>();
        // Phase 4 HR-9: per-(recordingId, sectionIndex) dedup so an unrecognised
        // FrameTag warns once per session instead of every per-frame dispatch.
        internal readonly HashSet<string> unknownFrameTagWarned =
            new HashSet<string>(StringComparer.Ordinal);

        // This frame's loop units: the set the playback host pushed into the engine (SetLoopUnits),
        // the positioner's member lookup and the map's per-instance reads. The playback host keeps
        // the signature-cached build behind it (builtLoopUnits).
        internal GhostPlaybackLogic.LoopUnitSet cachedLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;

        // The turn-back bodies this lane's own engine last drove an index with; null until that engine
        // is built.
        internal Func<int, LoopTurnBackBodies> LoopTurnBackBodiesOf;

        // The attitude seam ease the final writer applies (design-ghost-attitude-seams.md). It follows
        // the ghost this lane's watch names and caches coast plans by recording id.
        internal readonly GhostAttitudeSeams AttitudeSeams = new GhostAttitudeSeams();

        // One ghost's last positioning inputs (ParsekFlight's floating-origin correction).
        internal struct GhostPosEntry
        {
            public GameObject ghost;
            public ParsekFlight.GhostPosMode mode;
            public string recordingId;
            public int recordingIndex;
            public bool hasRecordingIndex;

            // PointInterp fields
            public CelestialBody bodyBefore;
            public CelestialBody bodyAfter;
            public double latBefore, lonBefore, altBefore;
            public double latAfter, lonAfter, altAfter;
            public float t;
            public double pointUT;
            public double pointDeltaTimeSeconds;
            // The pair is drawn on its coast arc (CoastArc); LateUpdate rebuilds the arc from
            // the two positions it re-reads.
            public bool coastArc;
            public CoastArcKick coastArcKick;
            // A turn that tilts, when both ends take the same one: the ends then stay as recorded and
            // the point between them is turned whole, as every read of the place turns it.
            public BodyFixedTurn pairTurn;
            public Quaternion interpolatedRot;
            public Vector3 velocityBefore;
            public Vector3 velocityAfter;

            // SinglePoint fields (also used body/lat/lon/alt from "before")
            // (uses bodyBefore, latBefore, lonBefore, altBefore, pointUT, interpolatedRot)


            // Orbit fields
            public long orbitCacheKey;
            // The orbit the ghost was placed on. The re-apply reads this one, never the kept orbits: another launch of
            // the same row can stand on the same leg with an orbit of its own.
            public Orbit orbit;
            public double orbitUT;
            // The coast lead the orbit was read with (LoopTurnBack.CoastLeadSeconds): the re-apply
            // reads the orbit at OrbitDrawUT, and orbitUT stays the recorded UT.
            public double orbitLeadSeconds;
            internal double OrbitDrawUT => orbitUT + orbitLeadSeconds;
            // What the orbit was drawn moved by to meet its recorded points (OrbitPointJoin), a world vector.
            public Vector3d orbitJoinOffset;
            // An orbit placement that knows the ship's centre of mass (OrbitPointJoin.TryMassCentre): the centre in the
            // root part's axes, and the world vector to it from the place this entry gives. The final writer turns the
            // ship about it (GhostMassCentre). False: this entry's place is the root part's for its own attitude.
            public bool hasMassCentre;
            public Vector3 massCentre;
            public Vector3 massArm;
            // What the placement itself already moved the root by for it.
            public Vector3 placedMassShift;
            public Vector3d orbitContinuityOffset;
            public bool hasOrbitContinuityOffset;
            public double orbitContinuityAnchorUT;
            public double orbitContinuityBlendSeconds;

            // Orbital rotation fields (Phase: orbital-rotation)
            public Quaternion orbitFrameRot;       // Orbital-frame-relative rotation from segment
            public bool hasOrbitFrameRot;          // True if segment has rotation data
            public CelestialBody orbitBody;        // Body reference for radial-out computation in LateUpdate
            public Vector3 orbitAngularVelocity;   // Vessel-local angular velocity (rad/s)
            public bool isSpinning;                // True if above spin threshold
            public double orbitSegmentStartUT;     // Segment start UT for computing dt
            public Quaternion boundaryWorldRot;    // Pre-computed boundary world rotation (for spinning case)

            // Surface fields
            public Quaternion surfaceRot; // body-relative rotation

            // The placement's recorded ground clearance (origin height above the PQS
            // terrain when recorded) for a sample recorded on the ground; read by the
            // terrain floor (ResolveGroundedGhostClearance). false = no such sample.
            public bool hasRecordedGroundClearance;
            public double recordedGroundClearance;

            // Relative fields
            public uint anchorVesselId;           // anchor vessel PID for re-lookup in LateUpdate
            public double relDx, relDy, relDz;    // interpolated offset (meters)
            public Quaternion relativeRot;         // interpolated relative rotation
            public string relativeBodyName;        // body name for altitude computation
            public ParsekFlight.RelativeAnchorPoseSnapshot relativeRecordedAnchorPose;
            public string relativeAnchorRecordingId;
            public bool relativeLoopLiveAnchor;     // true only for loop playback's explicit live-PID contract
            // A station-locked loop's docking ship drawn against the live station (looped station
            // dock step 5): the LateUpdate reapply re-reads the station by pid plus this guid.
            public bool relativeStationApproach;
            public string relativeStationApproachGuid;
            // The loop turn-back the recorded anchor pose was resolved with (todo
            // LOOP-BODY-FIXED-PHASE-MISMATCH), so the LateUpdate re-resolve turns it the same way.
            public LoopTurnBack relativeLoopTurnBack;

            // Phase 1-3 lookup key for LateUpdate re-evaluation (design doc
            // §6.1 / §6.2 / §6.3 / §6.4 / §7.1 / §8 / §18 Phase 1-3 + Phase 4).
            // The LateUpdate FloatingOrigin re-positioning recomputes the
            // ghost's world position from lat/lon/alt. Without re-evaluation
            // here, two regressions return:
            //   1. Phase 2+3 anchor ε would snap back to the un-corrected
            //      lerp position (LateUpdate must re-add ε every late frame).
            //      Phase 3 makes ε time-varying along a both-end lerp interval
            //      (§6.4), so caching a single Vector3d at registration time
            //      would freeze the lerp progression for every late-frame
            //      within the segment.
            //   2. Phase 1+4 spline positioning would be discarded — the raw
            //      latBefore/After lerp would overwrite the spline-positioned
            //      transform every LateUpdate. The same lookup key drives the
            //      spline re-eval and the anchor re-add, so both are stored
            //      together. An empty recordingId or negative sectionIndex
            //      means the registration-time guards (no recording context
            //      passed in, or both gates closed) skipped both paths.
            public string anchorRecordingId;
            public int anchorSectionIndex;

            // True when the placement showed a controllable ghost's ALIGNED attitude (nose along
            // the orbital velocity); false for the recorded attitude. Set by each placement site,
            // read only by the final writer's seam ease (GhostAttitudeSeams).
            public bool attitudeAligned;
            // The aligned placement's coast run, segment and pre-turn target
            // (design-ghost-attitude-seams.md 5), read by the same seam ease.
            public GhostCoastPlacement coast;
            // How far the ending ghost was moved on past its last sample at a seam (SeamCarry);
            // zero for every other placement.
            public Vector3d seamCarryOffset;
        }

        internal readonly List<GhostPosEntry> ghostPosEntries = new List<GhostPosEntry>();

        // Every ghost in ghostPosEntries, perhaps more (an entry taken off the list stays here until the list
        // is empty), so placing a ghost for the first time in a frame searches no list of large structs.
        private readonly HashSet<GameObject> ghostsWithPosEntry = new HashSet<GameObject>();
        internal int ghostPreCullReapplyFrame = -1;
        internal int ghostLateUpdateReapplyFrame = -1;

        internal void AddOrReplaceGhostPosEntry(GhostPosEntry entry)
        {
            if (entry.ghost == null)
                return;

            if (ghostPosEntries.Count == 0)
                ghostsWithPosEntry.Clear();
            bool mayBeListed = !ghostsWithPosEntry.Add(entry.ghost);

            int removed = 0;
            for (int i = mayBeListed ? ghostPosEntries.Count - 1 : -1; i >= 0; i--)
            {
                if (ghostPosEntries[i].ghost != entry.ghost)
                    continue;

                ghostPosEntries.RemoveAt(i);
                removed++;
            }

            if (removed > 0)
            {
                ParsekLog.VerboseRateLimited(
                    "Playback",
                    "ghost-pos-entry-replaced|" + (entry.recordingId ?? "<no-rec>"),
                    "Ghost position reapply entry replaced: recording="
                    + ShortRecordingId(entry.recordingId)
                    + " mode=" + entry.mode
                    + " removed=" + removed.ToString(CultureInfo.InvariantCulture)
                    + " reason=same-frame-latest-position-wins",
                    5.0);
            }

            ghostPosEntries.Add(entry);
        }

        // The lane's resets. Three members are deliberately in none of them: the position entries
        // (emptied every frame, by Update and after the camera pre-cull), the loop units (set again
        // every frame) and the attitude seams (they prune their own ghosts). A positioner's own caches
        // go through ParsekFlightGhostPositioner.ClearOrbitPlaybackCaches, which a site calls first.

        /// <summary>Drops every cached orbit with the elements it was built from.</summary>
        internal void ClearOrbitCache()
        {
            orbitCache?.Clear();
        }

        /// <summary>Every ghost of this lane is gone: the orbit cache and all seven log-once
        /// sets.</summary>
        internal void ClearForTeardown(string reason)
        {
            int logKeys = loggedOrbitSegments.Count + loggedOrbitRotationSegments.Count
                + loggedRelativeStart.Count + loggedRecordedRelativeStart.Count
                + loggedRelativeBodyFixedPrimaryStart.Count + loggedAnchorNotFound.Count
                + unknownFrameTagWarned.Count;
            ClearOrbitCache();
            loggedOrbitSegments.Clear();
            loggedOrbitRotationSegments.Clear();
            loggedRelativeStart.Clear();
            loggedRecordedRelativeStart.Clear();
            loggedRelativeBodyFixedPrimaryStart.Clear();
            loggedAnchorNotFound.Clear();
            unknownFrameTagWarned.Clear();
            ParsekLog.Verbose("Flight", "Playback lane cleared: reason=" + (reason ?? "(none)")
                + " logKeys=" + logKeys.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The recording indices the orbit keys are built from no longer name the same
        /// recordings: the orbit cache and the two orbit log-once sets. <paramref name="index"/> is
        /// where the list shifted, -1 when no index did (the manual preview's stop).</summary>
        internal void ClearIndexKeyedState(string reason, int index)
        {
            int logKeys = loggedOrbitSegments.Count + loggedOrbitRotationSegments.Count;
            ClearOrbitCache();
            loggedOrbitSegments.Clear();
            loggedOrbitRotationSegments.Clear();
            ParsekLog.Verbose("Flight", "Playback lane index keys cleared: reason=" + (reason ?? "(none)")
                + " index=" + index.ToString(CultureInfo.InvariantCulture)
                + " logKeys=" + logKeys.ToString(CultureInfo.InvariantCulture));
        }

        internal static string ShortRecordingId(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return "-";
            return recordingId.Length <= 8 ? recordingId : recordingId.Substring(0, 8);
        }
    }
}
