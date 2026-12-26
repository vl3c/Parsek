using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    internal sealed partial class FlightGlobalsBodyInfo : ITourBodies
    {
        string ITourBodies.HomeName => HomeWorld.HomeBodyName;

        TourBody ITourBodies.Find(string bodyName)
        {
            CelestialBody body = Find(bodyName);
            return object.ReferenceEquals(body, null) ? null : ReadTourBodyCore(body);
        }

        /// <summary>A body as a tour asks for it, its orbit in the frame recorded orbits are stored in: stock's elements
        /// count the node from <c>Planetarium.right</c>, as an <see cref="OrbitSegment"/>'s do.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TourBody ReadTourBodyCore(CelestialBody body)
        {
            CelestialBody parent = body.referenceBody;
            bool root = object.ReferenceEquals(parent, null) || object.ReferenceEquals(parent, body);
            var read = new TourBody
            {
                Name = body.bodyName,
                Parent = root ? null : parent.bodyName,
                Mu = body.gravParameter,
                SoiRadius = body.sphereOfInfluence,
                ClearRadius = body.Radius + System.Math.Max(body.atmosphere ? body.atmosphereDepth : 0.0, OrbitClearance.ResolveMaxTerrainAltitude(body)),
                DaySeconds = body.rotates ? body.rotationPeriod : 0.0,
                InitialRotationDeg = body.initialRotation,
            };
            Orbit orbit = root ? null : body.orbit;
            if (orbit != null && !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(new OrbitSegment
                {
                    bodyName = parent.bodyName, semiMajorAxis = orbit.semiMajorAxis, eccentricity = orbit.eccentricity,
                    inclination = orbit.inclination, longitudeOfAscendingNode = orbit.LAN,
                    argumentOfPeriapsis = orbit.argumentOfPeriapsis, meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch, epoch = orbit.epoch,
                }, parent.gravParameter, out read.Orbit))
                return null;
            return read;
        }
    }
}
