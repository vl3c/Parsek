namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// How far before its activation start a pre-start-held slot is drawn at its first point
        /// (the Mission Rewatch countdown is 10 s; the window is wider so a flight start that took
        /// a few seconds longer still shows it).
        /// </summary>
        internal const double PreStartHoldWindowSeconds = 60.0;

        /// <summary>
        /// Pure: a slot the host holds before its start is drawn standing at its first point while
        /// the clock is before its activation start and inside <see cref="PreStartHoldWindowSeconds"/>.
        /// </summary>
        internal static bool IsInPreStartHoldWindow(bool held, double currentUT, double activationStartUT)
        {
            if (!held)
                return false;
            if (double.IsNaN(currentUT) || double.IsNaN(activationStartUT)
                || double.IsInfinity(currentUT) || double.IsInfinity(activationStartUT))
                return false;
            return currentUT < activationStartUT
                && currentUT >= activationStartUT - PreStartHoldWindowSeconds;
        }

        /// <summary>
        /// Pure: a part a kerbal placed on the ground (a GroundPartPlaced tree member) whose
        /// recording starts at the placement (<paramref name="holdStartUT"/>, the trajectory's
        /// StartUT) but whose first playable sample comes later (a save taken before the
        /// recorder's sections were written, then loaded) is drawn standing at that first
        /// sample from the placement on, instead of appearing only when the sample is reached.
        /// The first sample must be on the surface: a part that sits on the ground does not move,
        /// so its first recorded pose is where it stood. False outside
        /// [holdStartUT, activationStartUT) and for non-finite values.
        /// </summary>
        internal static bool IsInPlacedPartHoldWindow(
            bool placedPart, bool firstSampleOnSurface,
            double currentUT, double holdStartUT, double activationStartUT)
        {
            if (!placedPart || !firstSampleOnSurface)
                return false;
            if (double.IsNaN(currentUT) || double.IsNaN(holdStartUT) || double.IsNaN(activationStartUT)
                || double.IsInfinity(currentUT) || double.IsInfinity(holdStartUT)
                || double.IsInfinity(activationStartUT))
                return false;
            return holdStartUT < activationStartUT
                && currentUT >= holdStartUT
                && currentUT < activationStartUT;
        }

        /// <summary>
        /// Pure: the track section that holds the first playable sample (at
        /// <paramref name="activationStartUT"/>) is a surface section (landed or splashed,
        /// moving or stationary). False when no section covers it.
        /// </summary>
        internal static bool IsFirstSampleOnSurface(
            System.Collections.Generic.List<TrackSection> sections, double activationStartUT)
        {
            if (sections == null || sections.Count == 0)
                return false;
            int idx = TrajectoryMath.FindTrackSectionForUT(sections, activationStartUT);
            if (idx < 0)
                idx = TrajectoryMath.FindTrackSectionForUT(sections, activationStartUT + 1e-6);
            if (idx < 0)
                return false;
            SegmentEnvironment env = sections[idx].environment;
            return env == SegmentEnvironment.SurfaceStationary
                || env == SegmentEnvironment.SurfaceMobile;
        }
    }
}
