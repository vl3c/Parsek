using System;
using System.Collections.Generic;

namespace Parsek
{
    // The state one flight playback engine positions its ghosts with. ParsekFlight builds the lane
    // of the player's own flights (ParsekFlight.Lane); a second engine in the same scene needs a
    // lane of its own, because the keys below are built from recording indices or ids that repeat
    // from one engine to the next.
    internal sealed class ParsekFlightPlaybackLane
    {
        // Cache to avoid reconstructing Orbit objects every frame
        internal Dictionary<long, Orbit> orbitCache = new Dictionary<long, Orbit>();
        // The elements each orbitCache entry was built from (same keys); a key whose segment
        // changed under it (a re-aimed loop window) rebuilds instead of reusing the old conic.
        internal readonly Dictionary<long, OrbitCacheElements> orbitCacheSources =
            new Dictionary<long, OrbitCacheElements>();

        // Diagnostic logging guards (log once per state transition, not per frame)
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
        // Cleared in the same Cleanup hooks as the other per-session log state.
        internal readonly HashSet<string> unknownFrameTagWarned =
            new HashSet<string>(StringComparer.Ordinal);
    }
}
