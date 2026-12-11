using System.Collections.Generic;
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

        /// <summary>The live vessel that IS the recorded station (<paramref name="vesselPid"/>
        /// plus <paramref name="recordedGuid"/>, resolved by <see cref="LiveStationIdentity"/>:
        /// the guid on any pid, else a guid linked to it, else the pid with a guid unknown on one
        /// side), loaded or on rails, read once: identity, surface flag and orbit elements in
        /// KSP-native units. Not found when no live vessel is it (a Parsek ghost or the drone
        /// never resolves).</summary>
        StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid);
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

        public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
        {
            if (vesselPid == 0)
                return default(StationLiveOrbit);
            // The same identity resolution TryGetVesselOrbit and the loop's live approach use
            // (ghost-map and drone vessels never resolve).
            Vessel v = FindStationVessel(vesselPid, recordedGuid, out LiveStationMatch match);
            if (object.ReferenceEquals(v, null))
                return default(StationLiveOrbit);
            StationLiveOrbit live = ReadStationOrbitCore(v);
            live.Match = match;
            return live;
        }

        // The recorded station identities this seam resolves, kept across calls so the guid is
        // parsed once, each live guid's link verdict is computed once per link-row version and
        // the rule that found the station is logged once per change.
        private const int MaxStationIdentities = 32;
        private readonly List<LiveStationIdentity> stationIdentities = new List<LiveStationIdentity>();

        /// <summary>The live vessel that IS the recorded (pid, guid): <see cref="LiveStationVessels.Find"/>.</summary>
        private Vessel FindStationVessel(uint vesselPid, string recordedGuid, out LiveStationMatch match)
        {
            LiveStationIdentity identity = LiveStationIdentity.For(
                stationIdentities, vesselPid, recordedGuid, MaxStationIdentities,
                "MissionPeriodicity", "station-orbit");
            return LiveStationVessels.Find(identity, out match, out _);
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
