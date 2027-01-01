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
    /// two docks or undocks, the docked pair as a row with the station's own pid and launch. At a base on the ground (read off
    /// rover-route-recorded) everything that stands or drives is body-fixed samples, the endpoint of the transfer is a landed one
    /// on the surface. The recorder takes no landed vessel for an anchor (ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible),
    /// so the way down to it and up from it are body-fixed samples too; only the first second after an undock is relative to it,
    /// while both ships hop (rover-relay-recorded, rover-relay-c-recorded). The rows are then cut by the product's commit pass.
    /// </summary>
    internal sealed partial class ForgeWriter
    {
        internal const uint ShipPid = 2710511000u, BasePid = 2710519000u;
        private const double BurnHalfSeconds = 10.0, BesideSeconds = 10.0, EdgeSeconds = 0.02;
        /// <summary>In how many recordings a docked stay is recorded in samples all through, as one flown at normal speed
        /// is; the second begins where a kerbal went outside. 0: on an orbit after the first seconds.</summary>
        internal static int SampledStays;
        /// <summary>Of each long coast some stretches are recorded in samples, as they are at normal speed.</summary>
        internal static bool SamplesInCoasts;
        private const double SampledSeconds = 240.0, LeastSliceSeconds = 600.0;
        private const int MostSlices = 12;
        /// <summary>How long after its undock a station is recorded once more, for <see cref="AgainSeconds"/>, as when
        /// the player switches back to it; 0: never. In between the flight knows nothing of it.</summary>
        internal static double StationAgainAfter;
        internal const double AgainSeconds = 20.0;
        /// <summary>A station the ship undocked from is recorded until the ship docks with it again, as one that belongs to the
        /// flight is: that dock has two parents.</summary>
        internal static bool StationStaysRecorded;
        /// <summary>Waits longer than this are not recorded: the player leaves the ship there and flies it on later, in a recording of
        /// its own (<see cref="ForgeWriter"/>'s SavedWaits.cs). 0: all of one flight.</summary>
        internal static double SavesInWaitsOver;
        // Two ships that undock on the ground push each other up, and until they stand again they count as flying.
        private const double HopSeconds = 1.0;
        // How far off the ship is when a base that it undocked from is no longer recorded.
        private const double AwayFromBaseMeters = DistanceThresholds.RelativeFrame.ExitMeters;
        // LANDED, FLYING, SUB_ORBITAL, ORBITING and ESCAPING of Vessel.Situations.
        private const int Landed = 1, Flying = 8, SubOrbital = 16, InOrbit = 32, Escaping = 64;

        private readonly LoopWorld world;
        private readonly ForgeSky sky;
        private readonly string id;
        private readonly RecordingTree tree;
        private readonly List<Recording> rows = new List<Recording>();
        private string besideRow; // the station's own row after the last undock

        private ForgeWriter(LoopWorld world, ForgeSky sky, string id)
        {
            this.world = world;
            this.sky = sky;
            this.id = id;
            tree = new RecordingTree { Id = id, TreeName = "Forged ship" };
        }

        internal static ForgedFlight Write(LoopWorld world, ForgeSky sky, List<Piece> pieces, List<ForgedEvent> events,
            List<ForgedStation> stations, string key, bool fromBase = false, List<double> probesAt = null)
        {
            var w = new ForgeWriter(world, sky, Id(key, 0));
            w.Rows(w.CutAtSaves(CutAt(pieces, probesAt)), stations, probesAt);
            if (fromBase)
                w.rows[0].RouteOriginProof = LoadedAt(BasePid, Id(key, 2000), "Base", pieces[0].Body, pieces[0].Lat, pieces[0].Lon, true);
            foreach (ForgedStation s in stations)
                s.Orbit = s.OnGround ? new OrbitSegment { bodyName = s.Body } : s.Conic.ToSegment(s.Body, pieces[0].StartUT, pieces[pieces.Count - 1].EndUT);
            return new ForgedFlight(w.tree, w.Commit(), stations, events, pieces, sky);
        }

        private static string Id(string key, int salt) => ForgeIds.Id(key, salt);

        private string NextId() => Id(id, rows.Count + tree.BranchPoints.Count + 1);

        // ------------------------------------------------------------------ rows and branch points

        private void Rows(List<Piece> pieces, List<ForgedStation> stations, List<double> probesAt)
        {
            Recording ship = Row(tree.TreeName, ShipPid, Id(id, 1000), pieces[0]);
            tree.RootRecordingId = ship.RecordingId;
            if (pieces[0].Kind == PieceKind.Ground)
            {
                bool home = world.ParentOf(pieces[0].Body) == world.Root && pieces[0].Body == "Kerbin" && !StartsAtStation(pieces);
                ship.StartSituation = home ? "Prelaunch" : "Landed";
                if (home) ship.LaunchSiteName = "Launch Pad";
            }

            int undocks = 0;
            var left = new Dictionary<uint, Recording>(); // by pid, each station's own row since the ship left it
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece p = pieces[i];
                if (probesAt != null && probesAt.Contains(p.StartUT))
                    ship = LeaveAProbe(ship, p, pieces[pieces.Count - 1].EndUT);
                if (unrecorded.Contains(p))
                {
                    ship = FlownOn(ship, p);
                    continue;
                }
                if (p.Kind == PieceKind.Docked)
                {
                    ForgedStation st = p.Station;
                    int k = stations.IndexOf(st);
                    BranchPoint dock = Branch(BranchPointType.Dock, p.StartUT);
                    dock.MergeCause = "DOCK";
                    dock.TargetVesselPersistentId = st.Pid;
                    dock.TargetVesselGuid = st.LaunchGuid;
                    Recording stack = Row(st.Name, st.Pid, st.LaunchGuid, p);
                    if (st.OnGround) stack.StartSituation = "Landed";
                    Join(dock, ship, stack);
                    ship.TerminalStateValue = TerminalState.Docked;
                    ship.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
                    ship.EndpointBodyName = p.Body;
                    if (StationStaysRecorded && left.TryGetValue(st.Pid, out Recording waiting))
                    {
                        Coast(waiting, new Piece { Body = st.Body, Conic = st.Conic }, waiting.TrackSections[waiting.TrackSections.Count - 1].endUT, p.StartUT);
                        dock.ParentRecordingIds.Add(waiting.RecordingId);
                        waiting.ChildBranchPointId = dock.Id;
                        waiting.TerminalStateValue = TerminalState.Docked;
                    }
                    stack.TransferTargetVesselPid = st.Pid;
                    stack.TransferKind = RouteConnectionKind.DockingPort;
                    if (st.OnGround) Samples(stack, p.Body, p.StartUT, p.EndUT, st.At, false, surface: true, of: st);
                    else if (SampledStays > 1)
                    {
                        double outside = p.StartUT + 400.0;
                        Station(stack, st, p.StartUT, outside);
                        stack.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
                        stack.EndpointBodyName = p.Body;
                        BranchPoint eva = Branch(BranchPointType.EVA, outside);
                        eva.SplitCause = "EVA";
                        Recording on = Row(st.Name, st.Pid, st.LaunchGuid, p);
                        Join(eva, stack, on);
                        Station(on, st, outside, p.EndUT);
                        stack = on;
                    }
                    else if (SavesInWaitsOver > 0.0 && p.EndUT - p.StartUT > SavesInWaitsOver)
                    {
                        Station(stack, st, p.StartUT, p.StartUT + AtASaveSeconds);
                        Piece away = Part(p, p.StartUT + AtASaveSeconds, p.EndUT - AtASaveSeconds);
                        away.Conic = st.Conic;
                        stack = FlownOn(stack, away);
                        Station(stack, st, away.EndUT, p.EndUT);
                    }
                    else Station(stack, st, p.StartUT, p.EndUT);
                    stack.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
                    stack.EndpointBodyName = p.Body;
                    stack.RouteConnectionWindows = new List<RouteConnectionWindow> { Transfer(st, p, undocks == 0 && StartsAtStation(pieces)) };
                    if (undocks == 0 && StartsAtStation(pieces))
                        stack.RouteOriginProof = Loaded(st, p);
                    BranchPoint undock = Branch(BranchPointType.Undock, p.EndUT);
                    undock.SplitCause = "UNDOCK";
                    undocks++;
                    Recording beside = Row(st.Name, st.Pid, st.LaunchGuid, p);
                    Join(undock, stack, beside);
                    double until = st.OnGround ? Away(pieces, i) : Math.Min(p.EndUT + BesideSeconds, pieces[pieces.Count - 1].EndUT);
                    Samples(beside, p.Body, p.EndUT, until, st.At, !st.OnGround, surface: st.OnGround, of: st);
                    if (st.OnGround) EndOnGround(beside, p, until, st);
                    else EndInOrbit(beside, p);
                    if (StationAgainAfter > 0.0)
                    {
                        double from = p.EndUT + StationAgainAfter;
                        Recording again = Row(st.Name, st.Pid, st.LaunchGuid, p);
                        Join(Branch(BranchPointType.VesselSwitchContinuation, from), beside, again);
                        Samples(again, p.Body, from, from + AgainSeconds, st.At, false, surface: st.OnGround, of: st);
                        if (st.OnGround) EndOnGround(again, p, from + AgainSeconds, st);
                        else EndInOrbit(again, p);
                    }
                    // Stock gives the ship that leaves a new pid and a new launch id.
                    ship = Row(tree.TreeName, ShipPid + (uint)undocks, Id(id, 1000 + undocks), p);
                    Join(undock, null, ship);
                    besideRow = beside.RecordingId;
                    left[st.Pid] = beside;
                    if (st.OnGround) beside.StartSituation = ship.StartSituation = "Landed";
                    // The next piece starts on the station's own orbit; the first seconds of it are recorded beside the station.
                    if (i + 1 < pieces.Count && pieces[i + 1].Kind == PieceKind.Coast && until < pieces[i + 1].EndUT - 1.0)
                        Beside(ship, besideRow, 0u, st, p.EndUT, until, st.At);
                    continue;
                }
                Write(ship, pieces, i);
            }

            Piece last = pieces[pieces.Count - 1];
            if (last.Kind == PieceKind.Ground) EndOnGround(ship, last, last.EndUT);
            else EndInOrbit(ship, last);
        }

        // Its first dock is its start: nothing but the way to the port is before it.
        private static bool StartsAtStation(List<Piece> pieces)
        {
            Piece[] before = pieces.TakeWhile(p => p.Kind != PieceKind.Docked).ToArray();
            return before.Length < pieces.Count && before.All(p => p.Kind == PieceKind.Approach || p.Kind == PieceKind.Coast || p.Kind == PieceKind.Ground || p.Kind == PieceKind.Drive);
        }

        private static double Off(ForgedStation st, Func<double, Vector3d> path, double ut) => (path(ut) - st.At(ut)).magnitude;

        /// <summary>When a ship that comes down to a base or climbs from it passes this far from it.</summary>
        private static double Passes(Piece p, double metres, bool leaving)
        {
            double lo = p.StartUT, hi = p.EndUT;
            if (Off(p.Station, p.Path, leaving ? hi : lo) <= metres) return leaving ? hi : lo;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Off(p.Station, p.Path, mid) > metres == leaving) hi = mid; else lo = mid;
            }
            return hi;
        }

        // The base is recorded until the ship that undocked from it is away, or to the end of the flight.
        private static double Away(List<Piece> pieces, int docked)
        {
            Piece climb = pieces.Skip(docked + 1).TakeWhile(p => p.Kind == PieceKind.Ground || p.Kind == PieceKind.Climb).FirstOrDefault(p => p.Kind == PieceKind.Climb);
            return climb == null ? pieces[pieces.Count - 1].EndUT : Passes(climb, AwayFromBaseMeters, true);
        }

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

        private void EndOnGround(Recording r, Piece p, double ut, ForgedStation of = null)
        {
            r.TerminalStateValue = TerminalState.Landed;
            r.EndpointPhase = RecordingEndpointPhase.TerminalPosition;
            r.EndpointBodyName = p.Body;
            r.TerminalPosition = new SurfacePosition
            {
                body = p.Body, latitude = p.Lat, longitude = p.Lon, altitude = p.Alt,
                rotation = Point(p.Body, ut, AtRest(p), of).rotation, situation = SurfaceSituation.Landed,
            };
        }

        private void EndInOrbit(Recording r, Piece p) => EndInOrbit(r, p.Conic.ToSegment(p.Body, p.EndUT, p.EndUT + 1.0));

        internal static void EndInOrbit(Recording r, OrbitSegment o)
        {
            r.TerminalStateValue = TerminalState.Orbiting;
            r.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            r.EndpointBodyName = o.bodyName;
            r.TerminalOrbitBody = o.bodyName;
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
            TrajectoryPoint at = Point(p.Body, p.StartUT, st.At);
            return new RouteConnectionWindow
            {
                WindowId = "dock-" + p.StartUT.ToString("R", CultureInfo.InvariantCulture) + "-target-" + st.Pid,
                DockUT = p.StartUT, UndockUT = p.EndUT, TransferTargetVesselPid = st.Pid, EndpointRootPartUId = st.Pid + 1u,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { ShipPid + 100u }, EndpointPartPersistentIds = new List<uint> { st.Pid + 100u },
                DockTransportResources = Fuel(ship, 100.0), UndockTransportResources = Fuel(ship + moved, 100.0),
                DockEndpointResources = Fuel(500.0, 1000.0), UndockEndpointResources = Fuel(500.0 - moved, 1000.0),
                EndpointAtDock = Endpoint(st, at), TransferEndpointSituation = st.OnGround ? Landed : InOrbit,
            };
        }

        private static RouteEndpoint Endpoint(ForgedStation st, TrajectoryPoint at) => new RouteEndpoint
        {
            VesselPersistentId = st.Pid, RootPartUId = st.Pid + 1u, LaunchGuid = st.LaunchGuid, BodyName = st.Body,
            Latitude = at.latitude, Longitude = at.longitude, Altitude = at.altitude, IsSurface = st.OnGround,
        };

        private RouteOriginProof Loaded(ForgedStation st, Piece p)
        {
            TrajectoryPoint at = Point(p.Body, p.StartUT, st.At);
            return LoadedAt(st.Pid, st.LaunchGuid, st.Name, st.Body, at.latitude, at.longitude, st.OnGround);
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
            if (i > 0 && pieces[i - 1].Kind == PieceKind.Docked && pieces[i - 1].Station.OnGround)
            {
                Beside(r, besideRow, 0u, pieces[i - 1].Station, from, from + HopSeconds, p.Kind == PieceKind.Ground ? AtRest(p) : p.Path);
                from += HopSeconds;
            }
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
                    double slice = Math.Max(LeastSliceSeconds, (to - from) / MostSlices);
                    for (; SamplesInCoasts && to - from > 2.0 * slice; from += slice)
                    {
                        Coast(r, p, from, from + slice - SampledSeconds);
                        Samples(r, p.Body, from + slice - SampledSeconds, from + slice, p.Conic.Pos, false);
                    }
                    if (to > from) Coast(r, p, from, to);
                    if (burnsNext) Samples(r, p.Body, to, p.EndUT, p.Conic.Pos, true);
                    return;
                case PieceKind.Approach:
                    ForeignAnchorList.AddOrKeep(ref r.ForeignAnchors, p.Station.Pid, p.Station.LaunchGuid, p.Station.Name, p.StartUT);
                    Beside(r, null, p.Station.Pid, p.Station, from, to, p.Path);
                    return;
                case PieceKind.Drive:
                    Samples(r, p.Body, from, to, p.Path, false, surface: true);
                    return;
                case PieceKind.Descent when p.Station != null:
                case PieceKind.Climb when p.Station != null:
                    Samples(r, p.Body, from, to, p.Path, true);
                    return;
                default:
                    Samples(r, p.Body, from, to, p.Path, p.Kind != PieceKind.Air);
                    return;
            }
        }

        private SegmentEnvironment Environment(string body, double altitude, bool thrust, int situation, double groundSpeed = 100.0)
            => EnvironmentDetector.Classify(sky.Air(body) > 0.0, altitude, sky.Air(body), situation, groundSpeed, thrust,
                sky.Air(body) > 0.0 ? 0.0 : FlightRecorder.ComputeApproachAltitude(world[body]));

        // What stock calls a ship in flight there (Vessel.updateSituation): a closed orbit clear of the air and the ground is
        // ORBITING however low it is, and only then is a stretch low over an airless moon no approach.
        private int InFlight(string body, Func<double, Vector3d> path, double ut, double from, double to)
        {
            double a = Math.Max(from, ut - 0.05), b = Math.Min(to, ut + 0.05), air = sky.Air(body);
            Vector3d at = path(0.5 * (a + b));
            if (at.magnitude - sky.Radius(body) < air)
                return Flying;
            ForgeConic orbit = ForgeConic.FromState(sky.Mu(body), at, (path(b) - path(a)) / (b - a), 0.5 * (a + b));
            if (!(orbit.Ecc < 1.0) || !(orbit.Sma * (1.0 + orbit.Ecc) < world[body].sphereOfInfluence))
                return Escaping;
            return orbit.Sma * (1.0 - orbit.Ecc) - sky.Radius(body) < air ? SubOrbital : InOrbit;
        }

        private void Coast(Recording r, Piece p, double from, double to)
        {
            r.TrackSections.Add(new TrackSection
            {
                environment = Environment(p.Body, p.Conic.Pos(from).magnitude - sky.Radius(p.Body), false, InFlight(p.Body, p.Conic.Pos, from, from, to)),
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint, startUT = from, endUT = to,
                checkpoints = new List<OrbitSegment> { p.Conic.ToSegment(p.Body, from, to) }, frames = new List<TrajectoryPoint>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            });
        }

        private void Station(Recording stack, ForgedStation st, double from, double to)
        {
            double samples = Math.Min(from + BesideSeconds, to);
            Samples(stack, st.Body, from, samples, st.At, false, of: st);
            if (to - samples > 2.0 && SampledStays > 0) Samples(stack, st.Body, samples, to, st.At, false, of: st);
            else if (to - samples > 2.0) Coast(stack, new Piece { Body = st.Body, Conic = st.Conic }, samples, to);
        }

        // Body-fixed samples, cut where the recorder's own reading of the surroundings changes.
        private void Samples(Recording r, string body, double from, double to, Func<double, Vector3d> path, bool thrust,
            bool surface = false, ForgedStation of = null)
        {
            if (!(to > from)) return;
            int count = Math.Max(2, Math.Min(150, (int)Math.Ceiling((to - from) / (surface ? 20.0 : 2.0)) + 1));
            // Standing or driving is one thing for a whole stretch.
            double middle = 0.5 * (from + to), speed = !surface ? 0.0
                : (sky.ToGround(body, path(middle + 0.05), middle + 0.05) - sky.ToGround(body, path(middle - 0.05), middle - 0.05)).magnitude / 0.1;
            if (surface) count = speed > 0.1 ? 16 : Math.Min(count, 6);
            TrackSection s = default(TrackSection);
            for (int i = 0; i < count; i++)
            {
                double ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                TrajectoryPoint pt = Point(body, ut, path, of);
                SegmentEnvironment env = surface ? Environment(body, pt.altitude, thrust, Landed, speed)
                    : Environment(body, pt.altitude, thrust, InFlight(body, path, ut, from, to));
                if (i > 0 && env != s.environment && i < count - 1)
                {
                    s.frames.Add(pt);
                    Close(r, s, ut);
                    i++;
                    s = Open(env, ut);
                    s.frames.Add(pt);
                    ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                    pt = Point(body, ut, path, of);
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
            TrackSection s = Open(Environment(st.Body, Point(st.Body, from, path).altitude, st.OnGround, InFlight(st.Body, path, from, from, to)), from);
            s.referenceFrame = ReferenceFrame.Relative;
            s.anchorVesselId = anchorPid;
            s.anchorRecordingId = anchorRow;
            s.bodyFixedFrames = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
            {
                double ut = i == count - 1 ? to : from + (to - from) * i / (count - 1);
                TrajectoryPoint pt = Point(st.Body, ut, path);
                s.bodyFixedFrames.Add(pt);
                Quaternion axes = Attitude(st, ut);
                Vector3d off = TrajectoryMath.ComputeRelativeLocalOffset(Swizzle(path(ut)), Swizzle(st.At(ut)), axes);
                pt.latitude = off.x; pt.longitude = off.y; pt.altitude = off.z;
                pt.rotation = TrajectoryMath.ComputeRelativeLocalRotation(TrajectoryMath.PureMultiply(BodyAttitude(st.Body, ut), pt.rotation), axes);
                s.frames.Add(pt);
            }
            Close(r, s, to);
        }

        // ------------------------------------------------------------------ one sample

        /// <summary>The stations keep still against the stars, with the axes of the stored frame.</summary>
        internal static readonly Quaternion StationAttitude = new Quaternion(0f, 0f, 0f, 1f);

        /// <summary>A base turns with its ground, with the axes of the ground.</summary>
        private Quaternion Attitude(ForgedStation st, double ut) => st.OnGround ? BodyAttitude(st.Body, ut) : StationAttitude;

        private static Vector3d Swizzle(Vector3d v) => new Vector3d(v.x, v.z, v.y);

        // The body's own turn, body-fixed axes to the stored frame's, both with north as y.
        private Quaternion BodyAttitude(string body, double ut)
        {
            double half = -0.5 * sky.RotationDeg(body, ut) * Math.PI / 180.0;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        private Func<double, Vector3d> AtRest(Piece p)
            => ut => sky.ToSky(p.Body, ForgeSky.Dir(p.Lat, p.Lon), ut) * (sky.Radius(p.Body) + p.Alt);

        private TrajectoryPoint Point(string body, double ut, Func<double, Vector3d> path, ForgedStation of = null)
        {
            Vector3d r = path(ut), v = (path(ut + 0.05) - path(ut - 0.05)) / 0.1, g = sky.ToGround(body, r, ut);
            Quaternion attitude = of != null ? Attitude(of, ut) : StationAttitude;
            if (of == null)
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
            var written = new HashSet<string>(rows.Select(r => r.RecordingId));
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
            ForgeIds.Settle(tree, committed, written);
            return committed;
        }
    }
}
