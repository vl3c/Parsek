namespace Parsek
{
    /// <summary>
    /// What a turn about a tilted moon's orbit needs: the orbit's normal in the frame stored elements live
    /// in, and each body's rotation angle at UT 0, which places its ground in that frame.
    /// <para>A flight that starts on the moon's own ground (<see cref="GroundMoon"/>) has two axes. The
    /// ground turns about the moon's pole, so the climb and every orbit round the moon do too, and the pad
    /// joins them exactly. The moon's place turns about its orbit's normal. The ship therefore passes the
    /// edge of the moon's sphere at a point neither turn alone gives, and what it flew round the planet is
    /// turned with the moon and then swung the last fraction of a degree onto that point.</para>
    /// </summary>
    internal sealed class LaunchTurnAxis
    {
        private static readonly Vector3d Pole = new Vector3d(0.0, 0.0, 1.0);

        internal Vector3d Normal { get; }
        internal double PlanetInitialRotationDeg { get; }
        internal double MoonInitialRotationDeg { get; }

        /// <summary>The moon whose ground the flight starts on, null for a start in orbit.</summary>
        internal string GroundMoon { get; private set; }
        /// <summary>The recorded moon exit, read with <see cref="GroundMoon"/> only: the moon from the
        /// planet, and the ship from the moon.</summary>
        internal Vector3d MoonAtExit { get; private set; }
        internal Vector3d ShipAtExit { get; private set; }

        internal LaunchTurnAxis(Vector3d normal, double planetInitialRotationDeg, double moonInitialRotationDeg)
        {
            Normal = normal;
            PlanetInitialRotationDeg = planetInitialRotationDeg;
            MoonInitialRotationDeg = moonInitialRotationDeg;
        }

        /// <summary>The same axis for a flight that starts on <paramref name="moon"/>'s ground.</summary>
        internal LaunchTurnAxis FromGround(string moon, Vector3d moonAtExit, Vector3d shipAtExit)
            => new LaunchTurnAxis(Normal, PlanetInitialRotationDeg, MoonInitialRotationDeg)
                { GroundMoon = moon, MoonAtExit = moonAtExit, ShipAtExit = shipAtExit };

        /// <summary>True for the orbits that turn about their body's own pole: those round
        /// <see cref="GroundMoon"/>.</summary>
        internal bool IsAboutPole(string bodyName)
            => GroundMoon != null && string.Equals(bodyName, GroundMoon, System.StringComparison.Ordinal);

        /// <summary>The turn, in the frame stored elements live in, of what was flown round
        /// <paramref name="bodyName"/>. Pure.</summary>
        internal TrajectoryMath.AxisTurn Turn(double degrees, string bodyName)
        {
            if (IsAboutPole(bodyName))
                return TrajectoryMath.AxisTurn.About(Pole, degrees);
            TrajectoryMath.AxisTurn withMoon = TrajectoryMath.AxisTurn.About(Normal, degrees);
            if (GroundMoon == null)
                return withMoon;
            Vector3d moon = withMoon.Rotate(MoonAtExit);
            return TrajectoryMath.AxisTurn.Shortest(
                moon + withMoon.Rotate(ShipAtExit),
                moon + TrajectoryMath.AxisTurn.About(Pole, degrees).Rotate(ShipAtExit)).After(withMoon);
        }
    }
}
