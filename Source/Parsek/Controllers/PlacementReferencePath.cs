using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The recording that says where a ship is at one moment.</summary>
    internal struct PathRecording
    {
        public Recording Recording;
        /// <summary>The moment is past this recording's end: the ship waits on its end orbit.</summary>
        public bool PastItsEnd;
    }

    /// <summary>
    /// Where the ship beside the player is, from the ghost drawn at the click to the moment it
    /// becomes real (design docs/dev/design-realspawn-time-jump-move.md 4.2). The ghost is often not
    /// the recording that spawns: a station that later flights use is drawn from an earlier flight, or
    /// is a stand-in that waits for the next one. Its orbit is read in this order: the orbit a waiting
    /// ghost is kept on, the recording that covers the moment, and at the click alone the drawn
    /// ghost's own measured place and speed, so a Warp in reach is never refused for want of a
    /// recorded orbit (<see cref="TimeJumpReference.TryResolveOnPath"/>).
    /// </summary>
    internal sealed class PlacementReferencePath
    {
        internal const string SourceKeptOrbit = "kept-orbit";
        internal const string SourceEndOrbit = "end-orbit";
        internal const string SourceDrawn = "drawn";

        /// <summary><see cref="NearbySpawnCandidate.drawnKey"/>.</summary>
        internal string DrawnKey;
        /// <summary>The orbit of a ghost that waits, good until <see cref="WaitsUntilUT"/>.</summary>
        internal OrbitSegment? WaitsOn;
        internal double WaitsUntilUT = double.NaN;
        internal bool HasMeasuredState;
        internal Vector3d MeasuredPosition;
        /// <summary>World velocity of the ghost against the player's vessel.</summary>
        internal Vector3d MeasuredRelativeVelocity;
        /// <summary>A hold puts the waiting ship back, no recording's end does (null otherwise): the orbit it comes
        /// back on is the hold's copy's.</summary>
        internal HeldShipRelease Release;
        internal Func<double, PathRecording> RecordingAt;
        /// <summary>The recordings from the drawn one to the one that spawns, in order.</summary>
        internal Func<IReadOnlyList<Recording>> Flights;
    }
}
