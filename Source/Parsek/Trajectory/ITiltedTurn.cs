namespace Parsek
{
    /// <summary>A turn of recorded flight about an axis that is not the body's pole, so no number of seconds of the body's
    /// spin says it (<c>LaunchSideTurn</c>).</summary>
    internal interface ITiltedTurn
    {
        /// <summary>False on a turn that is one about the pole after all.</summary>
        bool Tilts { get; }

        /// <summary>The turn in the frame stored orbits live in.</summary>
        TrajectoryMath.AxisTurn Whole { get; }

        /// <summary>The turn of a sample on <paramref name="bodyName"/> in that body's own frame as it stands at
        /// <paramref name="ut"/>; false where it has none.</summary>
        bool TiltOf(string bodyName, double ut, out TrajectoryMath.AxisTurn turn);
    }
}
