using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// How the windows of a flight round the Sun are aimed at a moon of its target that a turn alone does not lead
    /// to: what the resolver asks of it. The one that reads it out of the recordings is <c>MoonArrivalAim</c>; the
    /// re-aim code names only this, so it does not come to depend on the recordings through its plan.
    /// All angles are the turn of the path about the planet's axis, in degrees from the recorded flight; the shift is how
    /// much later than recorded the window reaches the planet's edge
    /// (<see cref="LandingTurnHold.Terms.ArrivalShiftSeconds"/>).
    /// </summary>
    internal interface IMoonAim
    {
        /// <summary>Whether every ship can be aimed at the moon on a path turned by <paramref name="pathDeg"/>, for a
        /// burn it may make.</summary>
        bool Meets(double arrivalShiftSeconds, double pathDeg);

        /// <summary>Whether they can for any burn at all, short of doubling back at the moon's edge: for a launch that
        /// would jump at the planet's edge otherwise.</summary>
        bool Reaches(double arrivalShiftSeconds, double pathDeg);

        /// <summary>How many degrees further than the path the part at the moon turns.</summary>
        double MoonExtraDegrees(double arrivalShiftSeconds, double pathDeg);

        /// <summary>How many degrees further than the path the way on turns from <paramref name="fromUT"/> on: that of a
        /// ship that waits there in the orbit it flies. 0 for one that does not.</summary>
        double WayOnExtraDegrees(double arrivalShiftSeconds, double pathDeg, out double fromUT);

        /// <summary>The orbits of a recording, already turned by <paramref name="pathDeg"/>, with its coasts to and
        /// from the moon aimed again; or the list itself.</summary>
        List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double arrivalShiftSeconds, double pathDeg);

        /// <summary>The recording as it is before that turn, its samples on those coasts moved onto them; or itself. What
        /// <see cref="WayOnExtraDegrees"/> turns further is left to the clock's turn (<c>LaunchSideTurn</c>).</summary>
        IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double arrivalShiftSeconds, double pathDeg);

        /// <summary>Everything the answers above hang on that differs between two plans of the same recordings, for the
        /// name a window's result is kept under (<see cref="ReaimWindowDigest"/>).</summary>
        IEnumerable<double> TellsApart { get; }

        /// <summary>The words that say what a window turned by <paramref name="pathDeg"/> asks of its ships.</summary>
        string Describe(double arrivalShiftSeconds, double pathDeg);
    }
}
