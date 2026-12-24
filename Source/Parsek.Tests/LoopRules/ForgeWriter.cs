using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.Tests.LoopRules
{
    using Piece = FlightForge.Piece;
    using PieceKind = FlightForge.PieceKind;

    /// <summary>
    /// Writes a forged flight the way the recorder and the commit write a real one (shapes read off the committed fixtures
    /// mun-landing-recorded, station-phasing-recorded and duna-direct-recorded): coasts as orbital checkpoints, everything
    /// under power or in air as body-fixed samples, the way to and from a station as samples relative to it, one row between
    /// two docks or undocks, the docked pair as a row with the station's own pid and launch. The rows are then cut by the
    /// product's commit pass.
    /// </summary>
    internal sealed class ForgeWriter
    {
        internal const uint ShipPid = 2710511000u, BasePid = 2710519000u;
        private const double BurnHalfSeconds = 10.0, BesideSeconds = 10.0, EdgeSeconds = 0.02;

        private readonly LoopWorld world;
        private readonly ForgeSky sky;
        private readonly string id;
        private readonly RecordingTree tree;
        private readonly List<Recording> rows = new List<Recording>();

        private ForgeWriter(LoopWorld world, ForgeSky sky, string id)
        {
            this.world = world;
            this.sky = sky;
            this.id = id;
            tree = new RecordingTree { Id = id, TreeName = "Forged ship" };
        }

        internal static ForgedFlight Write(LoopWorld world, ForgeSky sky, List<Piece> pieces, List<ForgedEvent> events,
            List<ForgedStation> stations, bool fromBase = false)
        {
            string key = string.Join("|", events.Select(e => e.Kind + e.Body + e.UT.ToString("R", CultureInfo.InvariantCulture)));
            var w = new ForgeWriter(world, sky, Id(key, 0));
            w.Rows(pieces, stations);
            if (fromBase)
                w.rows[0].RouteOriginProof = LoadedAt(BasePid, Id(key, 2000), "Base", pieces[0].Body, pieces[0].Lat, pieces[0].Lon, true);
            foreach (ForgedStation s in stations) s.Orbit = s.Conic.ToSegment(s.Body, pieces[0].StartUT, pieces[pieces.Count - 1].EndUT);
            return new ForgedFlight(w.tree, w.Commit(), stations, events, pieces, sky);
        }

        // The same flight has the same ids in every run.
        private static string Id(string key, int salt)
        {
            ulong a = 14695981039346656037UL + (ulong)salt, b = 1099511628211UL * (ulong)(salt + 7);
            foreach (char c in key) { a = (a ^ c) * 1099511628211UL; b = (b + c) * 6364136223846793005UL + a; }
            return a.ToString("x16") + b.ToString("x16");
        }

        private string NextId() => Id(id, rows.Count + tree.BranchPoints.Count + 1);

        // ------------------------------------------------------------------ rows and branch points

        private void Rows(List<Piece> pieces, List<ForgedStation> stations)
        {
            Recording ship = Row(tree.TreeName, ShipPid, Id(id, 1000), pieces[0]);
            tree.RootRecordingId = ship.RecordingId;
            if (pieces[0].Kind == PieceKind.Ground)
            {
                bool home = world.ParentOf(pieces[0].Body) == world.Root && pieces[0].Body == "Kerbin";
                ship.StartSituation = home ? "Prelaunch" : "Landed";
                if (home) ship.LaunchSiteName = "Launch Pad";
            }

            Recording beside = null; // the station's own row after the last undock
            int undocks = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece p = pieces[i];
                if (p.Kind == PieceKind.Docked)
                {
                    ForgedStation st = p.Station;
                    int k = stations.IndexOf(st);
                    BranchPoint dock = Branch(BranchPointType.Dock, p.StartUT);
                    dock.MergeCause = "DOCK";
                    dock.TargetVesselPersistentId = st.Pid;
                    dock.TargetVesselGuid = st.LaunchGuid;
                    Recording stack = Row(st.Name, st.Pid, st.LaunchGuid, p);
                    Join(dock, ship, stack);
                    ship.TerminalStateValue = TerminalState.Docked;
                    ship.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
                    ship.EndpointBodyName = p.Body;
                    stack.TransferTargetVesselPid = st.Pid;
                    stack.TransferKind = RouteConnectionKind.DockingPort;
                    Station(stack, st, p.StartUT, p.EndUT);
                    stack.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
                    stack.EndpointBodyName = p.Body;
                    stack.RouteConnectionWindows = new List<RouteConnectionWindow> { Transfer(st, p, undocks == 0 && StartsAtStation(pieces)) };
                    if (undocks == 0 && StartsAtStation(pieces))
                        stack.RouteOriginProof = Loaded(st, p);
                    BranchPoint undock = Branch(BranchPointType.Undock, p.EndUT);
                    undock.SplitCause = "UNDOCK";
                    undocks++;
                    beside = Row(st.Name, st.Pid, st.LaunchGuid, p);
                    Join(undock, stack, beside);
                    double left = Math.Min(p.EndUT + BesideSeconds, pieces[pieces.Count - 1].EndUT);
                    Samples(beside, p.Body, p.EndUT, left, st.Conic.Pos, true, station: true);
                    EndInOrbit(beside, p);
                    // Stock gives the ship that leaves a new pid and a new launch id.
                    ship = Row(tree.TreeName, ShipPid + (uint)undocks, Id(id, 1000 + undocks), p);
                    Join(undock, null, ship);
                    // The next piece starts on the station's own orbit; the first seconds of it are recorded beside the station.
                    if (i + 1 < pieces.Count && pieces[i + 1].Kind == PieceKind.Coast && left < pieces[i + 1].EndUT - 1.0)
                        Beside(ship, beside.RecordingId, 0u, st, p.EndUT, left, st.Conic.Pos);
                    continue;
                }
                Write(ship, pieces, i);
            }

            Piece last = pieces[pieces.Count - 1];
            if (last.Kind == PieceKind.Ground)
            {
                ship.TerminalStateValue = TerminalState.Landed;
                ship.EndpointPhase = RecordingEndpointPhase.TerminalPosition;
                ship.EndpointBodyName = last.Body;
                ship.TerminalPosition = new SurfacePosition
                {
                    body = last.Body, latitude = last.Lat, longitude = last.Lon, altitude = last.Alt,
                    rotation = Point(last.Body, last.EndUT, AtRest(last)).rotation, situation = SurfaceSituation.Landed,
                };
            }
            else EndInOrbit(ship, last);
        }

        private static bool StartsAtStation(List<Piece> pieces) => pieces.TakeWhile(p => p.Kind != PieceKind.Docked).All(p => p.Kind == PieceKind.Approach || p.Kind == PieceKind.Coast);

        private Recording Row(string name, uint pid, string guid, Piece at)
        {
            var r = new Recording
            {
                RecordingId = NextId(), TreeId = tree.Id, VesselName = name, VesselPersistentId = pid, RecordedVesselGuid = guid,
                StartBodyName = at.Body, StartSituation = "Orbiting", TreeOrder = rows.Count, TrackSections = new List<TrackSection>(),
            };
            rows.Add(r);
            return r;
        }

        private BranchPoint Branch(BranchPointType type, double ut)
        {
            var b = new BranchPoint { Id = "bp" + NextId().Substring(2), Type = type, UT = ut };
            tree.BranchPoints.Add(b);
            return b;
        }

        private static void Join(BranchPoint b, Recording parent, Recording child)
        {
            if (parent != null)
            {
                b.ParentRecordingIds.Add(parent.RecordingId);
                parent.ChildBranchPointId = b.Id;
            }
            b.ChildRecordingIds.Add(child.RecordingId);
            child.ParentBranchPointId = b.Id;
        }

        private void EndInOrbit(Recording r, Piece p)
        {
            OrbitSegment o = p.Conic.ToSegment(p.Body, p.EndUT, p.EndUT + 1.0);
            r.TerminalStateValue = TerminalState.Orbiting;
            r.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            r.EndpointBodyName = p.Body;
            r.TerminalOrbitBody = p.Body;
            r.TerminalOrbitInclination = o.inclination;
            r.TerminalOrbitEccentricity = o.eccentricity;
            r.TerminalOrbitSemiMajorAxis = o.semiMajorAxis;
            r.TerminalOrbitLAN = o.longitudeOfAscendingNode;
            r.TerminalOrbitArgumentOfPeriapsis = o.argumentOfPeriapsis;
            r.TerminalOrbitMeanAnomalyAtEpoch = o.meanAnomalyAtEpoch;
            r.TerminalOrbitEpoch = o.epoch;
        }

        // What makes a dock a stop of a supply route: fuel that moved. A flight that starts at a station takes it on there.
        private RouteConnectionWindow Transfer(ForgedStation st, Piece p, bool takesOn)
        {
            Dictionary<string, ResourceAmount> Fuel(double amount, double max) => new Dictionary<string, ResourceAmount>
            { ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = max } };
            double moved = takesOn ? 100.0 : -10.0, ship = takesOn ? 0.0 : 60.0;
            TrajectoryPoint at = Point(p.Body, p.StartUT, st.Conic.Pos);
            return new RouteConnectionWindow
            {
                WindowId = "dock-" + p.StartUT.ToString("R", CultureInfo.InvariantCulture) + "-target-" + st.Pid,
                DockUT = p.StartUT, UndockUT = p.EndUT, TransferTargetVesselPid = st.Pid, EndpointRootPartUId = st.Pid + 1u,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { ShipPid + 100u }, EndpointPartPersistentIds = new List<uint> { st.Pid + 100u },
                DockTransportResources = Fuel(ship, 100.0), UndockTransportResources = Fuel(ship + moved, 100.0),
                DockEndpointResources = Fuel(500.0, 1000.0), UndockEndpointResources = Fuel(500.0 - moved, 1000.0),
                EndpointAtDock = Endpoint(st, at), TransferEndpointSituation = 32,
            };
        }

        private static RouteEndpoint Endpoint(ForgedStation st, TrajectoryPoint at) => new RouteEndpoint
        {
            VesselPersistentId = st.Pid, RootPartUId = st.Pid + 1u, LaunchGuid = st.LaunchGuid, BodyName = st.Body,
            Latitude = at.latitude, Longitude = at.longitude, Altitude = at.altitude,
        };

        private RouteOriginProof Loaded(ForgedStation st, Piece p)
        {
            TrajectoryPoint at = Point(p.Body, p.StartUT, st.Conic.Pos);
            return LoadedAt(st.Pid, st.LaunchGuid, st.Name, st.Body, at.latitude, at.longitude, false);
        }

        private static RouteOriginProof LoadedAt(uint pid, string guid, string name, string body, double lat, double lon, bool onGround)
            => new RouteOriginProof
            {
                StartDockedOriginVesselPid = pid, StartDockedOriginVesselGuid = guid, StartDockedOriginRootPartUId = pid + 1u,
                StartDockedOriginVesselName = name, StartDockedOriginBindState = StartDockedOriginBindState.BoundAtUndock,
                StartDockedOriginPickupValidated = true, StartDockedOriginPickupKind = OriginPickupKind.Gain,
                StartDockedOriginBodyName = body, StartDockedOriginLatitude = lat, StartDockedOriginLongitude = lon, StartDockedOriginIsSurface = onGround,
            };

        // ------------------------------------------------------------------ sections

        private static bool Burns(List<Piece> pieces, int i)
            => i > 0 && i < pieces.Count && pieces[i].Kind == PieceKind.Coast && pieces[i].BurnAtStart > 0.0 && pieces[i].Body == pieces[i - 1].Body;

        private static double Half(Piece p) => Math.Min(BurnHalfSeconds, 0.25 * (p.EndUT - p.StartUT));

        private void Write(Recording r, List<Piece> pieces, int i)
        {
            Piece p = pieces[i];
            double from = r.TrackSections.Count > 0 ? Math.Max(p.StartUT, r.TrackSections[r.TrackSections.Count - 1].endUT) : p.StartUT, to = p.EndUT;
            switch (p.Kind)
            {
                case PieceKind.Ground:
                    Samples(r, p.Body, from, to, AtRest(p), false, surface: true);
                    return;
                case PieceKind.Coast:
                    if (Burns(pieces, i))
                    {
                        double end = p.StartUT + Half(p);
                        Samples(r, p.Body, from, end, p.Conic.Pos, true);
                        from = end;
                    }
                    // At the edge of a sphere stock leaves time warp for a moment, and the recorder samples the ship there.
                    else if (i > 0 && pieces[i - 1].Body != p.Body)
                    {
                        Samples(r, p.Body, from, from + EdgeSeconds, p.Conic.Pos, false);
                        from += EdgeSeconds;
                    }
                    bool burnsNext = Burns(pieces, i + 1);
                    if (burnsNext) to = p.EndUT - Half(p);
                    if (to > from) Coast(r, p, from, to);
                    if (burnsNext) Samples(r, p.Body, to, p.EndUT, p.Conic.Pos, true);
                    return;
                case PieceKind.Approach:
                    ForeignAnchorList.AddOrKeep(ref r.ForeignAnchors, p.Station.Pid, p.Station.LaunchGuid, p.Station.Name, p.StartUT);
                    Beside(r, null, p.Station.Pid, p.Station, from, to, p.Path);
                    return;
                default:
                    Samples(r, p.Body, from, to, p.Path, p.Kind != PieceKind.Air);
                    return;
            }
        }

        private SegmentEnvironment Environment(string body, double altitude, bool thrust, bool surface)
            => EnvironmentDetector.Classify(sky.Air(body) > 0.0, altitude, sky.Air(body), surface ? 1 : 8, surface ? 0.0 : 100.0, thrust,
                sky.Air(body) > 0.0 ? 0.0 : FlightRecorder.ComputeApproachAltitude(world[body]));

        private void Coast(Recording r, Piece p, double from, double to)
        {
            r.TrackSections.Add(new TrackSection
            {
                environment = Environment(p.Body, p.Conic.Pos(from).magnitude - sky.Radius(p.Body), false, false),
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint, startUT = from, endUT = to,
                checkpoints = new List<OrbitSegment> { p.Conic.ToSegment(p.Body, from, to) }, frames = new List<TrajectoryPoint>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            });
        }

        private void Station(Recording stack, ForgedStation st, double from, double to)
        {
            double samples = Math.Min(from + BesideSeconds, to);
            Samples(stack, st.Body, from, samples, st.Conic.Pos, false, station: true);
            if (to - samples > 2.0) Coast(stack, new Piece { Body = st.Body, Conic = st.Conic }, samples, to);
        }

        // Body-fixed samples, cut where the recorder's own reading of the surroundings changes.
        private void Samples(Recording r, string body, double from, double to, Func<double, Vector3d> path, bool thrust,
            bool surface = false, bool station = false)
        {
            if (!(to > from)) return;
            int count = Math.Max(2, Math.Min(150, (int)Math.Ceiling((to - from) / (surface ? 20.0 : 2.0)) + 1));
            if (surface) count = Math.Min(count, 6);
            TrackSection s = default(TrackSection);
            for (int i = 0; i < count; i++)
            {
                double ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                TrajectoryPoint pt = Point(body, ut, path, station);
                SegmentEnvironment env = Environment(body, pt.altitude, thrust, surface);
                if (i > 0 && env != s.environment && i < count - 1)
                {
                    s.frames.Add(pt);
                    Close(r, s, ut);
                    i++;
                    s = Open(env, ut);
                    s.frames.Add(pt);
                    ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                    pt = Point(body, ut, path, station);
                }
                if (s.frames == null) s = Open(env, ut);
                s.frames.Add(pt);
            }
            Close(r, s, to);
        }

        private static TrackSection Open(SegmentEnvironment env, double ut) => new TrackSection
        {
            environment = env, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Active, startUT = ut,
            frames = new List<TrajectoryPoint>(),
        };

        private static void Close(Recording r, TrackSection s, double ut)
        {
            s.endUT = ut;
            List<TrajectoryPoint> fixedFrames = s.bodyFixedFrames ?? s.frames;
            s.sampleRateHz = (float)(s.frames.Count / Math.Max(1e-3, s.endUT - s.startUT));
            s.minAltitude = (float)fixedFrames.Min(f => f.altitude);
            s.maxAltitude = (float)fixedFrames.Max(f => f.altitude);
            r.TrackSections.Add(s);
        }

        // Samples relative to a station: to one that is not on record by its pid, after an undock by its own row.
        private void Beside(Recording r, string anchorRow, uint anchorPid, ForgedStation st, double from, double to, Func<double, Vector3d> path)
        {
            int count = Math.Max(3, Math.Min(150, (int)Math.Ceiling(to - from) + 1));
            TrackSection s = Open(SegmentEnvironment.ExoBallistic, from);
            s.referenceFrame = ReferenceFrame.Relative;
            s.anchorVesselId = anchorPid;
            s.anchorRecordingId = anchorRow;
            s.bodyFixedFrames = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
            {
                double ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                TrajectoryPoint pt = Point(st.Body, ut, path);
                s.bodyFixedFrames.Add(pt);
                Vector3d off = TrajectoryMath.ComputeRelativeLocalOffset(Swizzle(path(ut)), Swizzle(st.Conic.Pos(ut)), StationAttitude);
                pt.latitude = off.x; pt.longitude = off.y; pt.altitude = off.z;
                pt.rotation = TrajectoryMath.ComputeRelativeLocalRotation(TrajectoryMath.PureMultiply(BodyAttitude(st.Body, ut), pt.rotation), StationAttitude);
                s.frames.Add(pt);
            }
            Close(r, s, to);
        }

        // ------------------------------------------------------------------ one sample

        /// <summary>The stations keep still against the stars, with the axes of the stored frame.</summary>
        internal static readonly Quaternion StationAttitude = new Quaternion(0f, 0f, 0f, 1f);

        private static Vector3d Swizzle(Vector3d v) => new Vector3d(v.x, v.z, v.y);

        // The body's own turn, body-fixed axes to the stored frame's, both with north as y.
        private Quaternion BodyAttitude(string body, double ut)
        {
            double half = -0.5 * sky.RotationDeg(body, ut) * Math.PI / 180.0;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        private Func<double, Vector3d> AtRest(Piece p)
            => ut => sky.ToSky(p.Body, ForgeSky.Dir(p.Lat, p.Lon), ut) * (sky.Radius(p.Body) + p.Alt);

        private TrajectoryPoint Point(string body, double ut, Func<double, Vector3d> path, bool station = false)
        {
            Vector3d r = path(ut), v = (path(ut + 0.05) - path(ut - 0.05)) / 0.1, g = sky.ToGround(body, r, ut);
            Quaternion attitude = StationAttitude;
            if (!station)
            {
                Vector3d ahead = v - sky.SpinVelocity(body, r), north = new Vector3d(0.0, 0.0, 1.0);
                attitude = TrajectoryMath.PureLookRotation((Vector3)Swizzle(ahead.magnitude > 1.0 ? ahead : north), (Vector3)Swizzle(r.normalized));
            }
            double m = g.magnitude;
            return new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = ForgeConic.Deg(Math.Asin(g.z / m)), longitude = ForgeConic.Deg(Math.Atan2(g.y, g.x)),
                altitude = m - sky.Radius(body), velocity = (Vector3)Swizzle(v), recordedGroundClearance = double.NaN,
                rotation = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(BodyAttitude(body, ut)), attitude),
            };
        }

        // ------------------------------------------------------------------ the commit

        private List<Recording> Commit()
        {
            if (RecordingStore.CommittedRecordings.Count > 0)
                throw new InvalidOperationException("a flight is forged with an empty RecordingStore");
            foreach (Recording r in rows)
            {
                r.ExplicitStartUT = r.TrackSections[0].startUT;
                r.ExplicitEndUT = r.TrackSections[r.TrackSections.Count - 1].endUT;
                if (!TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(r, allowRelativeSections: true))
                    throw new InvalidOperationException("the sections of " + r.RecordingId + " carry no whole flight");
                r.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                tree.AddOrReplaceRecording(r);
                RecordingOptimizer.StampSplitRulesAtCommit(r, "forged flight");
            }
            SplitRuleV4.MarkCommitEnds(tree, null);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in rows) RecordingStore.AddRecordingWithTreeForTesting(r);
            CommittedListOptimizer.RunOptimizationPass();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            RecordingStore.ResetForTesting();
            return committed;
        }
    }
}
