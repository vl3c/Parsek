namespace Parsek
{
    /// <summary>
    /// The one test for a FOREIGN-ANCHORED Relative section: a section the active recorder wrote
    /// against a live vessel outside the recording's tree (another mission's station). It names
    /// the vessel by pid only (<see cref="TrackSection.anchorVesselId"/> non-zero,
    /// <see cref="TrackSection.anchorRecordingId"/> empty), because no recording of the tree is
    /// that vessel. The launch guid that makes the pid an identity lives on the recording's
    /// <c>FOREIGN_ANCHOR</c> node (<c>ForeignAnchors</c>).
    ///
    /// <para>A recording that carries the whole-recording live loop anchor
    /// (<c>Recording.LoopAnchorVesselId</c> non-zero, the RL-1 shape) also writes pid-only
    /// Relative sections; those belong to the loop contract and are NOT foreign-anchored here,
    /// so every existing loop reader keeps its path.</para>
    ///
    /// <para>Readers: the non-loop engine draws such a section from its body-fixed frames (the
    /// same samples an Absolute approach would have held), the anchor resolver resolves a pose
    /// inside one from those frames, the Space Center and map state-vector paths read the
    /// body-fixed shadow, and the loop positioner leaves it to the body-fixed fallback without a
    /// warning (live anchoring in a loop is a later step). Pure.</para>
    /// </summary>
    internal static class ForeignAnchorSection
    {
        internal static bool IsForeignAnchored(TrackSection section, uint loopAnchorVesselId)
        {
            return section.referenceFrame == ReferenceFrame.Relative
                && section.anchorVesselId != 0u
                && string.IsNullOrWhiteSpace(section.anchorRecordingId)
                && loopAnchorVesselId == 0u;
        }
    }
}
