namespace Parsek
{
    /// <summary>
    /// What a turn about a tilted moon's orbit needs: the orbit's normal in the frame stored elements live
    /// in, and each body's rotation angle at UT 0, which places its ground in that frame.
    /// </summary>
    internal sealed class LaunchTurnAxis
    {
        internal Vector3d Normal { get; }
        internal double PlanetInitialRotationDeg { get; }
        internal double MoonInitialRotationDeg { get; }

        internal LaunchTurnAxis(Vector3d normal, double planetInitialRotationDeg, double moonInitialRotationDeg)
        {
            Normal = normal;
            PlanetInitialRotationDeg = planetInitialRotationDeg;
            MoonInitialRotationDeg = moonInitialRotationDeg;
        }

        /// <summary>The turn in the frame stored elements live in, for the recorded orbits.</summary>
        internal TrajectoryMath.AxisTurn Turn(double degrees) => TrajectoryMath.AxisTurn.About(Normal, degrees);
    }
}
