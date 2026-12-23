using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    internal sealed partial class FlightGlobalsBodyInfo : IBodyOrbitLimitsSource
    {
        public bool TryGetOrbitLimits(string bodyName, out BodyOrbitLimits limits)
        {
            limits = default(BodyOrbitLimits);
            CelestialBody body = Find(bodyName);
            if (object.ReferenceEquals(body, null))
                return false;
            limits = ReadOrbitLimitsCore(body);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static BodyOrbitLimits ReadOrbitLimitsCore(CelestialBody body)
        {
            var moons = new List<MoonBand>();
            for (int i = 0; i < (body.orbitingBodies?.Count ?? 0); i++)
            {
                CelestialBody moon = body.orbitingBodies[i];
                moons.Add(new MoonBand
                {
                    Name = moon.bodyName,
                    PeriapsisRadius = moon.orbit.PeR,
                    ApoapsisRadius = moon.orbit.ApR,
                    SoiRadius = moon.sphereOfInfluence,
                });
            }
            return new BodyOrbitLimits
            {
                BodyName = body.bodyName,
                Radius = body.Radius,
                GravParameter = body.gravParameter,
                HasAtmosphere = body.atmosphere,
                AtmosphereDepth = body.atmosphereDepth,
                SoiRadius = body.sphereOfInfluence,
                Moons = moons.ToArray(),
            };
        }
    }
}
