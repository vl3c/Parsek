namespace Parsek
{
    // Where the ghosts of one playback engine are now. A positioner asks its own lane, so a ghost of
    // another engine that replays the same recording id is never found.
    internal interface IGhostWorldLookup
    {
        /// <summary>The rendered world position of the ghost replaying <paramref name="recordingId"/>.
        /// False, with a zero position, when that ghost is not built.</summary>
        bool TryGetGhostWorldByRecordingId(string recordingId, out Vector3d world);
    }
}
