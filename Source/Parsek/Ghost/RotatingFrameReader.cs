using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Live read of the world-frame regime for the render tracers' motion checks
    /// (<see cref="RotatingFrameCompensation"/>): <c>FlightGlobals.RefFrameIsRotating</c>, the
    /// main body's name and world position, and <c>Planetarium.InverseRotAngle</c>. Every game
    /// read sits in the <c>NoInlining</c> core, so a headless caller (xUnit) gets the default
    /// sample (not rotating) and the tracers measure exactly as they did before.
    /// </summary>
    internal static class RotatingFrameReader
    {
        internal static RotatingFrameSample Read()
        {
            try
            {
                return ReadCore();
            }
            catch
            {
                return default(RotatingFrameSample);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RotatingFrameSample ReadCore()
        {
            CelestialBody main = FlightGlobals.currentMainBody;
            if (main == null || Planetarium.fetch == null)
                return default(RotatingFrameSample);
            return new RotatingFrameSample
            {
                Rotating = FlightGlobals.RefFrameIsRotating,
                MainBodyName = main.bodyName,
                InverseRotAngleDeg = Planetarium.InverseRotAngle,
                MainBodyPosition = main.position,
            };
        }
    }
}
