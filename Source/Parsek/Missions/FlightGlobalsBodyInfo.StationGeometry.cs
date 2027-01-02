using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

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
        /// side, else the ship it is docked to), loaded or on rails, read once: identity, surface flag and orbit elements in
        /// KSP-native units. Not found when no live vessel is it (a Parsek ghost or the drone
        /// never resolves).</summary>
        StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid);
    }

    /// <summary>The game's clock for a loop-unit build, beside <see cref="IStationGeometrySource"/>: a launch
    /// that has left is told from one still to come by it. Not a number when there is no clock.</summary>
    internal interface ILaunchClock
    {
        double NowUT { get; }
    }

    internal sealed partial class FlightGlobalsBodyInfo : IStationGeometrySource, ILaunchClock
    {
        public double NowUT => object.ReferenceEquals(Planetarium.fetch, null) ? double.NaN : ReadUniversalTimeCore();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUniversalTimeCore() => Planetarium.GetUniversalTime();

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
            // (ghost-map and drone vessels never resolve). Between two scenes the last reading holds.
            if (TryHoldBetweenScenes(vesselPid, recordedGuid, out StationLiveOrbit held))
                return held;
            Vessel v = FindStationVessel(vesselPid, recordedGuid, out LiveStationMatch match, out UnityEngine.Quaternion turn);
            return NoteStationReading(vesselPid, recordedGuid, v, match, turn);
        }

        /// <summary>The reading of a found station (or none), remembered for the next scene change.</summary>
        private StationLiveOrbit NoteStationReading(uint vesselPid, string recordedGuid, Vessel v, LiveStationMatch match, UnityEngine.Quaternion turn)
        {
            var live = default(StationLiveOrbit);
            if (!object.ReferenceEquals(v, null))
            {
                live = ReadStationOrbitCore(v);
                live.NoteFoundBy(match, recordedGuid);
                if (match == LiveStationMatch.Part)
                    live.SurfaceAttitude = TrajectoryMath.PureMultiply(live.SurfaceAttitude, turn);
            }
            else
                live.ReadUT = ReadClockCore();
            stationHold.Note(stationIdentities.For(vesselPid, recordedGuid), live);
            return live;
        }

        // The last reading of each station, answered while KSP has no vessel in the scene
        // (StationReadHold), and the identities its lookup in the game's own vessel list uses
        // (their own once-per-change log, so the live lookup's stays about live vessels).
        private readonly StationReadHold stationHold = new StationReadHold();
        private readonly LiveStationIdentityCache savedStationIdentities =
            new LiveStationIdentityCache("MissionPeriodicity", "station-orbit-between-scenes");

        private bool TryHoldBetweenScenes(uint vesselPid, string recordedGuid, out StationLiveOrbit held)
        {
            held = default(StationLiveOrbit);
            if (LiveStationVessels.SceneHasVessels())
                return false;
            return stationHold.TryHold(stationIdentities.For(vesselPid, recordedGuid),
                LiveStationVessels.GameHasStation(savedStationIdentities.For(vesselPid, recordedGuid)),
                out held);
        }

        /// <summary>
        /// A held reading as the phase anchor <c>TryGetVesselOrbit</c> answers with: its period
        /// and body, under that method's own rules (a closed orbit clear of the surface and the
        /// air; a landed station is no phase reference).
        /// </summary>
        internal static bool TryAsPhaseAnchor(
            in StationLiveOrbit reading, out double periodSeconds, out string orbitBodyName)
        {
            periodSeconds = double.NaN;
            orbitBodyName = null;
            OrbitSegment e = reading.Elements;
            if (!reading.Found || reading.OnSurface || string.IsNullOrEmpty(e.bodyName)
                || !TwoBodyOrbit.AreSegmentElementsPropagatable(e, reading.BodyGravParameter)
                || !(e.eccentricity < 1.0))
                return false;
            if (!MissionPeriodicity.IsPhaseAnchorEligible(
                    e.semiMajorAxis * (1.0 - e.eccentricity) - reading.BodyRadius,
                    reading.BodyHasAtmosphere, reading.BodyAtmosphereDepth))
                return false;
            periodSeconds = 2.0 * Math.PI
                * Math.Sqrt(e.semiMajorAxis * e.semiMajorAxis * e.semiMajorAxis / reading.BodyGravParameter);
            orbitBodyName = e.bodyName;
            return true;
        }

        // The recorded station identities this seam resolves (every anchor of every looping
        // mission and route, probed by the per-frame loop signature), kept across calls so the
        // guid is parsed once, the guids joined to it are read once per link-row version and the
        // rule that found the station is logged once per change.
        private readonly LiveStationIdentityCache stationIdentities =
            new LiveStationIdentityCache("MissionPeriodicity", "station-orbit");

        /// <summary>The live vessel that IS the recorded (pid, guid): <see cref="LiveStationVessels.Find"/>.</summary>
        private Vessel FindStationVessel(uint vesselPid, string recordedGuid, out LiveStationMatch match, out UnityEngine.Quaternion turn)
        {
            LiveStationIdentity identity = stationIdentities.For(vesselPid, recordedGuid);
            return LiveStationVessels.Find(identity, out match, out _, out turn);
        }

        // The text of each live launch guid, kept because the loop signature reads every station
        // every frame.
        private readonly Dictionary<Guid, string> guidTexts = new Dictionary<Guid, string>();

        private string GuidText(Guid id)
        {
            if (guidTexts.TryGetValue(id, out string text))
                return text;
            if (guidTexts.Count >= LiveStationIdentityCache.DefaultCapacity)
                guidTexts.Clear();
            text = id.ToString();
            guidTexts[id] = text;
            return text;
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
        private StationLiveOrbit ReadStationOrbitCore(Vessel v)
        {
            var live = new StationLiveOrbit
            {
                Found = true,
                LaunchGuid = GuidText(v.id),
                VesselName = v.vesselName,
                VesselPid = v.persistentId,
                SurfaceAttitude = ReadSurfaceAttitude(v),
                OnSurface = MissionPeriodicity.IsSurfaceAnchorSituation(v.LandedOrSplashed, v.situation),
                Latitude = v.latitude,
                Longitude = v.longitude,
                Packed = v.packed,
                ReadUT = Planetarium.GetUniversalTime(),
            };
            ReadOrbitInto(v.orbit, ref live);
            return live;
        }

        // The vesselTransform is what the recorder and the flight scene hold an offset against.
        private static UnityEngine.Quaternion ReadSurfaceAttitude(Vessel v)
        {
            CelestialBody body = v.mainBody;
            UnityEngine.Transform own = v.vesselTransform;
            return body == null || own == null ? default(UnityEngine.Quaternion)
                : TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(body.bodyTransform.rotation), own.rotation);
        }

        // When a station was found gone: a loop finishes its run under way by this clock.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadClockCore() => Planetarium.GetUniversalTime();

        // The orbit's elements and the body it is round; left unset for a null orbit.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadOrbitInto(Orbit orbit, ref StationLiveOrbit live)
        {
            CelestialBody refBody = object.ReferenceEquals(orbit, null) ? null : orbit.referenceBody;
            if (object.ReferenceEquals(refBody, null))
                return;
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
        }
    }
}
