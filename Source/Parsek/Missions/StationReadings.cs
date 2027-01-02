using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The body and station source of the builds of one looped mission or route: the live one, with what its stations answered
    /// noted, or the same builds asked again by what was noted before (<see cref="AskedAgain"/>), whatever the stations do by
    /// now. A unit follows from the recordings, the settings and these readings alone, so they are what a save keeps of the
    /// ship that is on its way (<c>MissionLoopUnitBuilder.SaveRuns</c>). Bodies are always the live ones.
    /// </summary>
    internal sealed class StationReadings : IBodyInfo, IStationGeometrySource, IMoonOrbitSource, IBodyOrbitLimitsSource, Reaim.ITourBodies, ILaunchClock
    {
        private const string StationNode = "STATION";

        private readonly IBodyInfo bodies;
        private readonly IStationGeometrySource live;
        private readonly bool answersAsSaved;
        private readonly double askedUT;
        private readonly Dictionary<(uint pid, string guid), StationLiveOrbit> read = new Dictionary<(uint pid, string guid), StationLiveOrbit>();

        private StationReadings(IBodyInfo bodies, bool answersAsSaved, double savedUT)
        {
            this.bodies = bodies;
            live = (IStationGeometrySource)bodies;
            this.answersAsSaved = answersAsSaved;
            askedUT = answersAsSaved ? savedUT : ((ILaunchClock)bodies).NowUT;
        }

        /// <summary><paramref name="source"/> with its answers noted; itself where it reads no stations, or not all that this one passes on.</summary>
        internal static IBodyInfo Noting(IBodyInfo source, Reaim.KeptWindows windows = default)
            => source is IStationGeometrySource && source is IMoonOrbitSource && source is IBodyOrbitLimitsSource && source is Reaim.ITourBodies
                && source is ILaunchClock ? new StationReadings(source, false, double.NaN) { Windows = windows } : source;

        /// <summary>The launch a route's chain was counted from in these builds, which goes on to the next one with every run the
        /// route has sent (<see cref="Mission.RouteLadderBase"/>, <see cref="Mission.RouteLadderBaseDeferred"/>).</summary>
        internal StationLadderBase CountedFrom;
        internal bool CountedFromIsDeferred;

        /// <summary><see cref="Mission.KeptWindows"/> of these builds.</summary>
        internal Reaim.KeptWindows Windows;

        /// <summary>When the build asked, by the game's clock.</summary>
        public double NowUT => answersAsSaved ? askedUT : ((ILaunchClock)bodies).NowUT;

        public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
        {
            (uint, string) key = (vesselPid, recordedGuid ?? "");
            if (answersAsSaved)
                return read.TryGetValue(key, out StationLiveOrbit saved) ? saved : new StationLiveOrbit { ReadUT = askedUT };
            StationLiveOrbit answer = live.ReadStationOrbit(vesselPid, recordedGuid);
            read[key] = answer;
            return answer;
        }

        public bool TryGetVesselOrbit(uint vesselPid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
        {
            StationLiveOrbit answer = ReadStationOrbit(vesselPid, recordedVesselGuid);
            return answersAsSaved
                ? FlightGlobalsBodyInfo.TryAsPhaseAnchor(answer, out periodSeconds, out orbitBodyName)
                : bodies.TryGetVesselOrbit(vesselPid, recordedVesselGuid, out periodSeconds, out orbitBodyName);
        }

        public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string bodyName) => live.BodyRotationOf(bodyName);
        public StationLiveOrbit ReadBodyOrbit(string bodyName) => ((IMoonOrbitSource)bodies).ReadBodyOrbit(bodyName);
        public bool TryGetOrbitLimits(string bodyName, out BodyOrbitLimits limits) => ((IBodyOrbitLimitsSource)bodies).TryGetOrbitLimits(bodyName, out limits);
        Reaim.TourBody Reaim.ITourBodies.Find(string name) => ((Reaim.ITourBodies)bodies).Find(name);
        string Reaim.ITourBodies.HomeName => ((Reaim.ITourBodies)bodies).HomeName;

        public double RotationPeriod(string bodyName) => bodies.RotationPeriod(bodyName);
        public double OrbitPeriod(string bodyName) => bodies.OrbitPeriod(bodyName);
        public string ReferenceBodyName(string bodyName) => bodies.ReferenceBodyName(bodyName);
        public double SoiRadius(string bodyName) => bodies.SoiRadius(bodyName);
        public double OrbitalVelocity(string bodyName) => bodies.OrbitalVelocity(bodyName);
        public double GravParameter(string bodyName) => bodies.GravParameter(bodyName);
        public double Radius(string bodyName) => bodies.Radius(bodyName);

        /// <summary>The orbits of the stations by pid, as <c>StationLaunchCommitment.LoopRun.Stations</c> has them.</summary>
        internal Dictionary<uint, StationLiveOrbit> ByPid()
        {
            var stations = new Dictionary<uint, StationLiveOrbit>();
            foreach (KeyValuePair<(uint pid, string guid), StationLiveOrbit> station in read)
                stations[station.Key.pid] = station.Value;
            return stations;
        }

        // ------------------------------------------------------------------ the save

        internal void SaveInto(ConfigNode node)
        {
            var ic = CultureInfo.InvariantCulture;
            node.AddValue("readUT", askedUT.ToString("R", ic));
            if (CountedFromIsDeferred)
                node.AddValue("deferred", "True");
            StationLaunchCommitment.SaveBase(node, CountedFrom);
            StationLaunchCommitment.SaveWindows(node, Windows);
            foreach (KeyValuePair<(uint pid, string guid), StationLiveOrbit> station in read)
            {
                StationLiveOrbit at = station.Value;
                ConfigNode n = node.AddNode(StationNode);
                n.AddValue("pid", station.Key.pid.ToString(ic));
                if (station.Key.guid.Length > 0)
                    n.AddValue("guid", station.Key.guid);
                n.AddValue("ut", at.ReadUT.ToString("R", ic));
                if (!at.Found)
                    continue;
                n.AddValue("match", ((int)at.Match).ToString(ic));
                n.AddValue("vesselPid", at.VesselPid.ToString(ic));
                n.AddValue("launch", at.LaunchGuid ?? "");
                n.AddValue("packed", at.Packed ? "True" : "False");
                if (at.AsRecorded)
                    n.AddValue("asRecorded", "True");
                if (at.OnSurface)
                {
                    n.AddValue("lat", at.Latitude.ToString("R", ic));
                    n.AddValue("lon", at.Longitude.ToString("R", ic));
                }
                Quaternion q = at.SurfaceAttitude;
                n.AddValue("attitude", string.Join(",", q.x.ToString("R", ic), q.y.ToString("R", ic), q.z.ToString("R", ic), q.w.ToString("R", ic)));
                if (!string.IsNullOrEmpty(at.Elements.bodyName))
                    TrajectoryTextSidecarCodec.SerializeOrbitSegment(n, at.Elements, ic);
            }
        }

        /// <summary>When the builds asked.</summary>
        internal double AskedUT => askedUT;

        /// <summary>What <see cref="SaveInto"/> wrote, with the bodies of this one; null where it cannot be read.</summary>
        internal StationReadings AskedAgain(ConfigNode node)
        {
            IBodyInfo source = bodies;
            var ic = CultureInfo.InvariantCulture;
            const NumberStyles ns = NumberStyles.Float;
            if (!double.TryParse(node?.GetValue("readUT"), ns, ic, out double savedUT))
                return null;
            var readings = new StationReadings(source, true, savedUT)
            {
                CountedFrom = StationLaunchCommitment.LoadBase(node), CountedFromIsDeferred = node.GetValue("deferred") == "True",
                Windows = StationLaunchCommitment.LoadWindows(node),
            };
            foreach (ConfigNode n in node.GetNodes(StationNode))
            {
                if (!uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out uint pid))
                    return null;
                double.TryParse(n.GetValue("ut"), ns, ic, out double readUT);
                var at = new StationLiveOrbit { ReadUT = readUT };
                if (int.TryParse(n.GetValue("match"), NumberStyles.Integer, ic, out int match))
                {
                    at.Found = true;
                    at.Match = (LiveStationMatch)match;
                    uint.TryParse(n.GetValue("vesselPid"), NumberStyles.Integer, ic, out at.VesselPid);
                    at.LaunchGuid = string.IsNullOrEmpty(n.GetValue("launch")) ? null : n.GetValue("launch");
                    at.Packed = n.GetValue("packed") == "True";
                    at.AsRecorded = n.GetValue("asRecorded") == "True";
                    at.OnSurface = double.TryParse(n.GetValue("lat"), ns, ic, out at.Latitude) & double.TryParse(n.GetValue("lon"), ns, ic, out at.Longitude);
                    string[] q = (n.GetValue("attitude") ?? "").Split(',');
                    if (q.Length == 4 && float.TryParse(q[0], ns, ic, out float x) && float.TryParse(q[1], ns, ic, out float y)
                        && float.TryParse(q[2], ns, ic, out float z) && float.TryParse(q[3], ns, ic, out float w))
                        at.SurfaceAttitude = new Quaternion(x, y, z, w);
                    ConfigNode orbit = n.GetNode("ORBIT_SEGMENT");
                    if (orbit != null)
                    {
                        at.Elements = TrajectoryTextSidecarCodec.DeserializeOrbitSegment(orbit, ns, ic);
                        // The size of a body is the game's, not the save's (IBodyInfo.GravParameter).
                        at.BodyGravParameter = source.GravParameter(at.Elements.bodyName);
                        at.BodyRadius = source.Radius(at.Elements.bodyName);
                        if (((IBodyOrbitLimitsSource)source).TryGetOrbitLimits(at.Elements.bodyName, out BodyOrbitLimits limits))
                        {
                            at.BodyHasAtmosphere = limits.HasAtmosphere;
                            at.BodyAtmosphereDepth = limits.AtmosphereDepth;
                        }
                    }
                }
                readings.read[(pid, n.GetValue("guid") ?? "")] = at;
            }
            return readings;
        }
    }
}
