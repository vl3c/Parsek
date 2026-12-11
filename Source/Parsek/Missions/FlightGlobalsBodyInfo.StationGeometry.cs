using System.Runtime.CompilerServices;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// The live reads the station meeting geometry needs (todo LOOPED-DOCK-LIVE-STATION): a body's
    /// rotation constants and a station vessel's current orbit elements. A separate seam from
    /// <see cref="IBodyInfo"/> so the many test fakes of that interface stay untouched; a caller
    /// asks <c>bodyInfo as IStationGeometrySource</c> and does nothing when it is null.
    /// </summary>
    internal interface IStationGeometrySource
    {
        /// <summary>The body's <see cref="TrajectoryMath.BoundaryFrame.BodyRotation"/> constants;
        /// null when the body is unknown or its constants are unusable.</summary>
        BodyRotation? BodyRotationOf(string bodyName);

        /// <summary>The live vessel with <paramref name="vesselPid"/>, loaded or on rails, read
        /// once: identity, surface flag and orbit elements in KSP-native units. Not found when no
        /// such vessel exists (a Parsek ghost or drone never resolves).</summary>
        StationLiveOrbit ReadStationOrbit(uint vesselPid);
    }

    internal sealed partial class FlightGlobalsBodyInfo : IStationGeometrySource
    {
        public BodyRotation? BodyRotationOf(string bodyName)
        {
            CelestialBody body = Find(bodyName);
            if (object.ReferenceEquals(body, null))
                return null;
            BodyRotation rotation = ReadBodyRotationCore(body);
            if (!TrajectoryMath.BoundaryFrame.IsUsable(rotation))
                return null;
            return rotation;
        }

        public StationLiveOrbit ReadStationOrbit(uint vesselPid)
        {
            if (vesselPid == 0)
                return default(StationLiveOrbit);
            // The same pid resolution TryGetVesselOrbit and loop playback use (ghost-map and
            // drone vessels never resolve).
            Vessel v = FlightRecorder.FindVesselByPid(vesselPid);
            if (object.ReferenceEquals(v, null))
                return default(StationLiveOrbit);
            return ReadStationOrbitCore(v);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static BodyRotation ReadBodyRotationCore(CelestialBody body)
        {
            return new BodyRotation
            {
                BodyName = body.bodyName,
                Radius = body.Radius,
                GravParameter = body.gravParameter,
                RotationPeriod = body.rotationPeriod,
                InitialRotationDeg = body.initialRotation,
                Rotates = body.rotates,
                FixedRotationAngleDeg = body.rotationAngle,
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static StationLiveOrbit ReadStationOrbitCore(Vessel v)
        {
            var live = new StationLiveOrbit
            {
                Found = true,
                LaunchGuid = v.id.ToString(),
                OnSurface = MissionPeriodicity.IsSurfaceAnchorSituation(v.LandedOrSplashed, v.situation),
                Packed = v.packed,
            };
            Orbit orbit = v.orbit;
            CelestialBody refBody = object.ReferenceEquals(orbit, null) ? null : orbit.referenceBody;
            if (object.ReferenceEquals(refBody, null))
                return live;
            live.Elements = new OrbitSegment
            {
                bodyName = refBody.bodyName,
                inclination = orbit.inclination,
                eccentricity = orbit.eccentricity,
                semiMajorAxis = orbit.semiMajorAxis,
                longitudeOfAscendingNode = orbit.LAN,
                argumentOfPeriapsis = orbit.argumentOfPeriapsis,
                meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch,
                epoch = orbit.epoch,
            };
            live.BodyGravParameter = refBody.gravParameter;
            live.BodyRadius = refBody.Radius;
            live.BodyHasAtmosphere = refBody.atmosphere;
            live.BodyAtmosphereDepth = refBody.atmosphereDepth;
            return live;
        }
    }
}
