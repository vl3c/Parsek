using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    internal enum StopKind { Ground, Orbit, Station, FlyBy, AirBrake, End, Base, Burn }

    /// <summary>One thing a forged flight does, in order. Heights are metres above the body's radius.</summary>
    internal sealed class Stop
    {
        internal StopKind Kind;
        internal string Body, Name;
        /// <summary>NaN: wherever the way in comes down.</summary>
        internal double Lat = double.NaN, Lon = double.NaN;
        internal double Altitude, IncDeg = double.NaN, Ecc, WaitSeconds, Laps;
        /// <summary>When the trip from another body to this stop leaves and arrives (<see cref="On"/>); null: the cheapest times.</summary>
        internal double[] Times;
        /// <summary>One and a half laps into this orbit the ship undocks a probe of its own, which stays there
        /// (<see cref="LeavesAProbe"/>).</summary>
        internal bool ProbeStays;
        /// <summary>The persistentId of the station made here; 0 for one of the forge's own.</summary>
        internal uint StationPid;

        internal Stop LeavesAProbe()
        {
            ProbeStays = true;
            return this;
        }

        /// <summary>The same stop, its trip flown at these times. For a trip whose cheapest times stand on the edge of there being no
        /// way at all: the last digits of a number, which Windows and mono round differently, would decide where the search ends.</summary>
        internal Stop On(double leaveUT, double arriveUT)
        {
            Times = new[] { leaveUT, arriveUT };
            return this;
        }

        /// <summary>On the ground: the first stop is the launch place. A later one with no place lands where the way in comes
        /// down. The stay is at least <paramref name="waitSeconds"/>, longer when the next flight has to wait for its window.
        /// </summary>
        internal static Stop Ground(string body, double lat = double.NaN, double lon = double.NaN, double waitSeconds = 60.0)
            => new Stop { Kind = StopKind.Ground, Body = body, Lat = lat, Lon = lon, WaitSeconds = waitSeconds, Altitude = 70.0 };

        /// <summary>A base on the ground the flight starts docked to and takes its cargo on at, as a refinery does.</summary>
        internal static Stop Base(string body, double lat, double lon)
            => new Stop { Kind = StopKind.Ground, Name = "Base", Body = body, Lat = lat, Lon = lon, WaitSeconds = 60.0, Altitude = 70.0 };

        /// <summary>An orbit the ship flies on the way, at least <paramref name="laps"/> laps of it. NaN tilt: the plane it
        /// comes in on (from the ground: due east). A tilt is for an orbit it climbs into, or changes to from another one round
        /// the same body.</summary>
        internal static Stop Orbit(string body, double altitude, double laps = 1.0, double inc = double.NaN, double ecc = 0.0)
            => new Stop { Kind = StopKind.Orbit, Body = body, Altitude = altitude, Laps = laps, IncDeg = inc, Ecc = ecc };

        /// <summary>A station the ship docks with. The first stop with a name places the station where this flight meets it; a
        /// later stop with the same name (<see cref="Again"/>) meets it where it then is. The ship always undocks again.</summary>
        internal static Stop Station(string name, string body, double altitude, double inc = double.NaN, double ecc = 0.0,
            double waitSeconds = 600.0)
            => new Stop { Kind = StopKind.Station, Name = name, Body = body, Altitude = altitude, IncDeg = inc, Ecc = ecc, WaitSeconds = waitSeconds };

        internal static Stop Again(string name, double waitSeconds = 600.0)
            => new Stop { Kind = StopKind.Station, Name = name, WaitSeconds = waitSeconds };

        /// <summary>A base on the ground the ship docks with, and undocks from again. The first stop with a name places it: with no
        /// place asked for, where the way in comes down.</summary>
        internal static Stop AtBase(string name, string body, double lat = double.NaN, double lon = double.NaN, double waitSeconds = 600.0)
            => new Stop { Kind = StopKind.Base, Name = name, Body = body, Lat = lat, Lon = lon, WaitSeconds = waitSeconds, Altitude = 70.0 };

        /// <summary>Back down to a base of an earlier stop.</summary>
        internal static Stop AgainAtBase(string name, double waitSeconds = 600.0) => AtBase(name, null, waitSeconds: waitSeconds);

        /// <summary>A pass without a stop. Its lowest point is where the bend needs it, not below <paramref name="leastAltitude"/>.
        /// </summary>
        internal static Stop FlyBy(string body, double leastAltitude) => new Stop { Kind = StopKind.FlyBy, Body = body, Altitude = leastAltitude };

        /// <summary>A burn of <paramref name="metersPerSecond"/> far from any planet, after <paramref name="share"/> of the time from the
        /// stop before it to the one after: the ship passes the way without it on the outside, and by
        /// <paramref name="up"/> of that much above it. Comes after a pass.</summary>
        internal static Stop BurnOnTheWay(string body, double metersPerSecond, double share, double up = 0.0)
            => new Stop { Kind = StopKind.Burn, Body = body, Altitude = metersPerSecond, Laps = share, Ecc = up };

        /// <summary>It is flown through on the way to the stop after it.</summary>
        internal bool IsOnTheWay => Kind == StopKind.FlyBy || Kind == StopKind.Burn;

        /// <summary>Slows down in the air at <paramref name="altitude"/> into an orbit that rises to
        /// <paramref name="apoapsisAltitude"/>.</summary>
        internal static Stop AirBrake(string body, double altitude, double apoapsisAltitude, double laps = 0.5)
            => new Stop { Kind = StopKind.AirBrake, Body = body, Altitude = altitude, Ecc = apoapsisAltitude, Laps = laps };

        /// <summary>The recording goes on for this long in the state it is in, and ends.</summary>
        internal static Stop End(double afterSeconds = 60.0) => new Stop { Kind = StopKind.End, WaitSeconds = afterSeconds };
    }

    internal enum ForgedEventKind { Liftoff, Burn, SoiExit, SoiEntry, Pass, Dock, Undock, Landing, End }

    /// <summary>What truly happens in a forged flight: when, near which body, and where (body-fixed for the ground, else the
    /// place relative to the body in the stored frame of <see cref="ForgeConic"/>).</summary>
    internal struct ForgedEvent
    {
        internal ForgedEventKind Kind;
        internal double UT;
        internal string Body;
        internal Vector3d Place;
        internal double Lat, Lon, Alt;
        /// <summary>The station of a dock or undock, 0 otherwise.</summary>
        internal uint StationPid;
        /// <summary>The speed change of a burn, m/s.</summary>
        internal double Burn;

        public override string ToString() => FormattableString.Invariant($"{Kind} {Body} UT={UT:F1}")
            + (StationPid != 0 ? " station=" + StationPid : "") + (Burn > 0.0 ? FormattableString.Invariant($" {Burn:F0} m/s") : "")
            + FormattableString.Invariant($" lat={Lat:F2} lon={Lon:F2} alt={Alt:F0}");
    }

    /// <summary>A vessel the flight docks with: a station in orbit, or a base on the ground.</summary>
    internal sealed class ForgedStation
    {
        internal string Name, Body, LaunchGuid;
        internal uint Pid;
        /// <summary>Where it is at a time, relative to its body in the stored frame.</summary>
        internal Func<double, Vector3d> At;
        /// <summary>Of a station in orbit.</summary>
        internal ForgeConic Conic;
        internal OrbitSegment Orbit;
        /// <summary>Of a base (degrees, metres).</summary>
        internal bool OnGround;
        internal double Lat, Lon, Alt;
        /// <summary>It is in the record only: the save it is flown in has no such vessel any more.</summary>
        internal bool Gone;

        internal ForgedStation Copy() => (ForgedStation)MemberwiseClone();
    }

    /// <summary>
    /// Makes a flight that really could be flown in a <see cref="LoopWorld"/> at its time, from a list of stops: two-body orbits
    /// in every sphere of influence, aimed at where the bodies truly are and joined at the edges, burns as jolts of speed at one
    /// place, climbs and descents as smooth paths over the ground, docks where the station truly is.
    /// <see cref="ForgeWriter"/> then writes it as the recorder and the commit do.
    /// </summary>
    internal sealed partial class FlightForge
    {
        internal enum PieceKind { Ground, Climb, Coast, Air, Descent, Approach, Docked, Drive }

        /// <summary>One stretch of the flight round one body. <see cref="Path"/> is null on a coast and at rest on the ground.</summary>
        internal sealed class Piece
        {
            internal PieceKind Kind;
            internal string Body;
            internal double StartUT, EndUT;
            internal ForgeConic Conic;
            internal Func<double, Vector3d> Path;
            /// <summary>The station it is docked to or closes in on; the base it comes down to or climbs from.</summary>
            internal ForgedStation Station;
            /// <summary>The place on the ground (degrees, metres).</summary>
            internal double Lat, Lon, Alt;
            /// <summary>The ship fires its engine at this piece's start.</summary>
            internal double BurnAtStart;

            internal Piece Copy() => (Piece)MemberwiseClone();
        }

        private enum At { Ground, Orbit, Docked }

        private readonly LoopWorld world;
        private readonly ForgeSky sky;
        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<ForgedEvent> events = new List<ForgedEvent>();
        private readonly List<ForgedStation> stations = new List<ForgedStation>();
        private readonly List<double> probesAt = new List<double>();
        private Stop[] stops;

        private At at;
        private double now;
        private string body;
        private ForgeConic conic;
        private double lat, lon, alt;
        private double burnNow;
        private double least; // earliest time the next burn may be
        private double[] plan; // the times of the next trip's nodes, when the stay before it was timed for its window
        private double level; // times that cost no more than this above the best ones so far are taken as well (m/s)

        private const double MaxAcceleration = 12.0;
        private const double LevelMetersPerSecond = 1e-7;
        private const double ApproachStartMeters = 2000.0, TrailSeconds = 150.0;
        private static readonly Vector3d Up = new Vector3d(0.0, 0.0, 1.0);

        private FlightForge(LoopWorld world, Stop[] stops) { this.world = world; sky = new ForgeSky(world); this.stops = stops; }

        /// <summary>The flight, in its first window from <paramref name="notBeforeUT"/> on. Its rows are cut by the product's own
        /// commit pass, which needs an empty <see cref="RecordingStore"/> and leaves it empty.</summary>
        internal static ForgedFlight Forge(LoopWorld world, double notBeforeUT, params Stop[] stops) => Forge(world, notBeforeUT, false, stops);

        /// <summary><paramref name="takesLevel"/>: see <see cref="ForgedFlights.Entry.TakesLevel"/>.</summary>
        internal static ForgedFlight Forge(LoopWorld world, double notBeforeUT, bool takesLevel, params Stop[] stops)
        {
            string key = ForgeIds.Key(notBeforeUT, stops); // a stop met again takes its station's body while the flight is made
            Made m = Work(world, notBeforeUT, takesLevel, stops);
            return ForgeWriter.Write(world, m.Sky, m.Pieces, m.Events, m.Stations, key, stops[0].Kind == StopKind.Ground && stops[0].Name != null, m.ProbesAt);
        }

        /// <summary>From a place on the ground into an orbit that is already known, and round it to its lowest point: the last
        /// time before that the place is under it.</summary>
        internal static void ClimbTo(ForgeSky sky, Stop ground, ForgeConic orbit, List<Piece> pieces, List<ForgedEvent> events)
        {
            var f = new FlightForge(sky.World, new[] { ground }) { body = ground.Body, at = At.Ground, lat = ground.Lat, lon = ground.Lon, alt = ground.Altitude };
            double r = orbit.PeR, seconds = f.PathSeconds(f.body, r - sky.Radius(f.body), orbit.Vel(orbit.PeriapsisUT).magnitude - sky.SpinRate(f.body) * r);
            double from = orbit.PeriapsisUT - orbit.Period - seconds, over = from;
            // The ground turns while the ship goes round, so where the place is and when the ship is over it go together.
            for (int i = 0; i < 30; i++) over = TimeAt(orbit, sky.ToSky(f.body, ForgeSky.Dir(f.lat, f.lon), over), from);
            f.conic = orbit;
            f.now = over - 0.5 * seconds;
            f.Add(new Piece { Kind = PieceKind.Ground, Body = f.body, StartUT = f.now - ground.WaitSeconds, EndUT = f.now, Lat = f.lat, Lon = f.lon, Alt = f.alt });
            f.Climb(orbit, seconds);
            f.Coast(orbit.PeriapsisUT);
            pieces.AddRange(f.pieces);
            events.AddRange(f.events);
        }

        private static InvalidOperationException Cannot(string why) => new InvalidOperationException("this flight cannot be forged: " + why);

        // ------------------------------------------------------------------ the flight, stop by stop

        private void Fly(double ut)
        {
            now = ut;
            Stop first = stops[0];
            body = first.Body;
            switch (first.Kind)
            {
                case StopKind.Ground:
                    at = At.Ground; lat = first.Lat; lon = first.Lon; alt = first.Altitude;
                    if (double.IsNaN(lat)) { lat = 0.0; lon = 0.0; }
                    now = ReadyBy(1, now + first.WaitSeconds) - first.WaitSeconds;
                    Stay(1, first.WaitSeconds, timed: true);
                    break;
                case StopKind.Orbit:
                    conic = StartOrbitConic(first, sky.Radius(body) + first.Altitude);
                    at = At.Orbit;
                    now = ReadyBy(1, now + first.Laps * conic.Period) - first.Laps * conic.Period;
                    conic = StartOrbitConic(first, sky.Radius(body) + first.Altitude);
                    least = now + first.Laps * conic.Period;
                    break;
                case StopKind.Station:
                    // A flight that starts at a station has its own dock with it on record, as the route fixtures do.
                    conic = StartOrbitConic(first, sky.Radius(body) + first.Altitude);
                    at = At.Orbit;
                    now = ReadyBy(1, now + TrailSeconds + first.WaitSeconds) - TrailSeconds - first.WaitSeconds;
                    conic = StartOrbitConic(first, sky.Radius(body) + first.Altitude);
                    least = now;
                    Trail(first);
                    Stay(1, first.WaitSeconds, timed: true);
                    break;
                case StopKind.Base: StartAtBase(first); break;
                default: throw Cannot("it starts with " + first.Kind);
            }

            for (int i = 1; i < stops.Length; i++)
            {
                Stop s = stops[i];
                if (s.Kind == StopKind.End) { End(s); return; }
                if (s.Name != null && s.Body == null)
                {
                    ForgedStation known = Known(s.Name) ?? throw Cannot("no earlier station " + s.Name);
                    s.Body = known.Body;
                    if (s.Kind == StopKind.Base) { s.Lat = known.Lat; s.Lon = known.Lon; }
                }
                if (s.IsOnTheWay)
                {
                    int j = i;
                    while (stops[j].IsOnTheWay) j++;
                    GoTo(i, j);
                    i = j;
                    s = stops[j];
                }
                else if (s.Body != body) GoTo(i, i);
                else SameBody(i);
                if (s.Kind == StopKind.Base) DriveTo(s);
                if (s.ProbeStays) probesAt.Add(now + 1.5 * conic.Period);
                if (Lands(s) || s.Kind == StopKind.Station) Stay(i + 1, s.WaitSeconds);
            }
            End(Stop.End());
        }

        private ForgeConic StartOrbitConic(Stop s, double rp)
        {
            Vector3d p = new Vector3d(1.0, 0.0, 0.0);
            Vector3d n = ForgeSky.TiltedNormalThrough(p, double.IsNaN(s.IncDeg) ? 0.0 : s.IncDeg, true);
            return ForgeConic.FromPeriapsis(sky.Mu(body), rp / (1.0 - s.Ecc), s.Ecc, p, Vector3d.Cross(n, p), now);
        }

        private ForgedStation Known(string name) => stations.Find(x => x.Name == name);

        // The stay at the stop just reached: the wait asked for, and for a trip that needs a window the wait for it.
        // The first stay is timed before the recording starts, so a recording never opens with the wait for its window.
        private void Stay(int next, double wait, bool timed = false)
        {
            double until = timed ? now + wait : ReadyBy(next, now + wait);
            if (atBase != null) { StayAtBase(until); return; }
            if (at == At.Ground)
                Add(new Piece { Kind = PieceKind.Ground, Body = body, StartUT = now, EndUT = until, Lat = lat, Lon = lon, Alt = alt });
            else
            {
                ForgedStation st = pieces[pieces.Count - 1].Station;
                Add(new Piece { Kind = PieceKind.Docked, Body = body, StartUT = now, EndUT = until, Conic = st.Conic, Station = st });
                AddEvent(ForgedEventKind.Undock, until, st.Pid);
                at = At.Orbit;
            }
            now = until;
            least = until + (at == At.Orbit ? 60.0 : 0.0);
        }

        private string BodyOf(Stop s) => s.Body ?? Known(s.Name)?.Body;

        /// <summary>When to leave the place the ship is at, not before <paramref name="until"/>, so that the next trip to
        /// another body starts in its window with the asked laps before it.</summary>
        private double ReadyBy(int next, double until)
        {
            int i = next;
            ForgeConic from = conic;
            double laps = 0.0;
            if (at == At.Ground)
                from = OrbitOverSite(sky.Radius(body) + LowOrbit(body), Math.Abs(lat), until, out _);
            if (i < stops.Length && stops[i].Kind == StopKind.Orbit && BodyOf(stops[i]) == body)
            {
                laps = stops[i].Laps;
                from = ForgeConic.Circle(from.Mu, sky.Radius(body) + stops[i].Altitude, from.P, from.W, until);
                i++;
            }
            if (i >= stops.Length || stops[i].Kind == StopKind.End || BodyOf(stops[i]) == body) return until;
            int j = i;
            while (stops[j].IsOnTheWay) j++;
            double lead = (laps + 0.6) * from.Period + (at == At.Ground ? 400.0 : 60.0);
            ForgeTransfer way = Search(from, i, j, until + lead, null, null);
            plan = way.Nodes.Select(n => n.UT).ToArray();
            return Math.Max(until, plan[0] - lead);
        }

        private void End(Stop s)
        {
            double until = now + s.WaitSeconds;
            if (at == At.Orbit) Coast(Math.Max(until, least));
            else pieces[pieces.Count - 1].EndUT = now = until;
            AddEvent(ForgedEventKind.End, now, 0);
        }

        // ------------------------------------------------------------------ round one body

        private void SameBody(int i)
        {
            Stop s = stops[i];
            double rp = sky.Radius(body) + s.Altitude;
            ForgedStation known = s.Kind == StopKind.Station ? Known(s.Name) : null;
            if (at == At.Ground)
            {
                double low = LowOrbit(body);
                double r = s.Kind == StopKind.Orbit ? rp
                    : s.Kind == StopKind.Station ? sky.Radius(body) + Math.Max(low, 0.8 * (known != null ? known.Conic.PeR - sky.Radius(body) : s.Altitude))
                    : sky.Radius(body) + low;
                if (known != null) ClimbInto(known.Conic.W, r);
                else Climb(r, Lands(s) && !double.IsNaN(s.Lat) ? Math.Abs(s.Lat) + 0.5 : s.IncDeg);
                if (s.Kind == StopKind.Orbit)
                {
                    least = now + s.Laps * conic.Period;
                    if (s.Ecc > 0.0) Burn(Math.Max(least, now + 60.0), ForgeConic.FromPeriapsis(conic.Mu, rp / (1.0 - s.Ecc), s.Ecc, Vector3d.zero, Vector3d.zero, 0.0));
                    return;
                }
                least = now + 60.0;
            }
            switch (s.Kind)
            {
                case StopKind.Orbit:
                    ToOrbit(rp, s.Ecc);
                    if (!double.IsNaN(s.IncDeg) && Math.Abs(s.IncDeg - TiltDeg) > 0.01) ToTilt(s.IncDeg);
                    least = now + s.Laps * conic.Period;
                    break;
                case StopKind.Station when known == null: ToNewStation(s, rp); break;
                case StopKind.Station: ToStation(known); break;
                case StopKind.Ground:
                case StopKind.Base: Deorbit(s); break;
                default: throw Cannot(s.Kind + " at the body the ship is already at");
            }
        }

        private double LowOrbit(string b) => Math.Max(sky.Air(b) + 12000.0, sky.Radius(b) > 150000.0 ? 20000.0 : 0.15 * sky.Radius(b));

        /// <summary>Burns at <paramref name="ut"/> along the flight into an orbit with this shape, keeping the plane; the burn is
        /// at one end of it.</summary>
        private void Burn(double ut, ForgeConic shape)
        {
            Coast(ut);
            conic.State(ut, out Vector3d r, out Vector3d v);
            double rm = r.magnitude, speed = Math.Sqrt(shape.Mu * (2.0 / rm - 1.0 / shape.Sma));
            Vector3d along = Vector3d.Cross(conic.W, r / rm);
            SetOrbit(ForgeConic.FromState(shape.Mu, r, speed * along, ut), (speed * along - v).magnitude);
        }

        private void SetOrbit(ForgeConic c, double burn)
        {
            burnNow = burn;
            if (burn > 0.0) AddEvent(ForgedEventKind.Burn, now, 0, burn, c);
            conic = c;
        }

        private double NextPeriapsis(double from)
            => conic.Ecc < 1e-6 ? from : conic.PeriapsisUT + conic.Period * Math.Ceiling((from - conic.PeriapsisUT) / conic.Period);

        private void ToOrbit(double rp, double ecc)
        {
            double t = NextPeriapsis(least), r1 = conic.Pos(t).magnitude, sma = 0.5 * (r1 + rp);
            if (Math.Abs(r1 - rp) > 1.0)
            {
                Burn(t, new ForgeConic { Mu = conic.Mu, Sma = sma });
                t += 0.5 * conic.Period;
            }
            Burn(t, new ForgeConic { Mu = conic.Mu, Sma = rp / (1.0 - ecc) });
        }

        private double TiltDeg => Vector3d.Angle(conic.W, new Vector3d(0.0, 0.0, 1.0));

        // Burns out of the plane of a round orbit where that one next crosses the equator.
        private void ToTilt(double incDeg)
        {
            double lap = conic.Period, t = now + 60.0, step = lap / 720.0;
            while (conic.Pos(t).z * conic.Pos(t + step).z > 0.0) t += step;
            for (double half = 0.5 * step; half > 1e-6; half *= 0.5)
                if (conic.Pos(t).z * conic.Pos(t + half).z > 0.0) t += half;
            Coast(t);
            conic.State(t, out Vector3d r, out Vector3d v);
            Vector3d normal = ForgeSky.TiltedNormalThrough(r, incDeg, v.z > 0.0);
            ForgeConic level = ForgeConic.Circle(conic.Mu, r.magnitude, r / r.magnitude, normal, t);
            SetOrbit(level, (level.Vel(t) - v).magnitude);
        }

        /// <summary>The ship climbs or drops to the station's lowest point; the station is put where they meet.</summary>
        private void ToNewStation(Stop s, double rp)
        {
            double t = NextPeriapsis(least);
            double inc = ForgeConic.Deg(Math.Acos(Math.Max(-1.0, Math.Min(1.0, conic.W.z))));
            bool turnsPlane = !double.IsNaN(s.IncDeg) && Math.Abs(s.IncDeg - inc) > 0.01;
            if (turnsPlane && inc > 0.01 && conic.Ecc < 1e-6) t = NextLevelCrossing(t);
            double r1 = conic.Pos(t).magnitude;
            if (Math.Abs(r1 - rp) < 1000.0 && !turnsPlane) { Trail(s); return; }
            Burn(t, new ForgeConic { Mu = conic.Mu, Sma = 0.5 * (r1 + rp) });
            double meet = t + 0.5 * conic.Period;
            Vector3d there = conic.Pos(meet).normalized;
            Vector3d n = turnsPlane ? ForgeSky.TiltedNormalThrough(there, s.IncDeg, true) : conic.W;
            // Stretched by less than nothing: met at the highest place of its orbit, not the lowest.
            Vector3d ahead = Vector3d.Cross(n, there);
            ForgeConic goes = s.Ecc < 0.0 ? ForgeConic.FromState(conic.Mu, rp * there, Math.Sqrt(conic.Mu * (1.0 + s.Ecc) / rp) * ahead, meet)
                : ForgeConic.FromPeriapsis(conic.Mu, rp / (1.0 - s.Ecc), s.Ecc, there, ahead, meet);
            Dock(NewStation(s, goes.Pos, goes), meet);
        }

        private double NextLevelCrossing(double from)
        {
            Vector3d w = conic.W, node = new Vector3d(-w.y, w.x, 0.0).normalized;
            return TimeAt(conic, node, from) is double a && TimeAt(conic, -1.0 * node, from) is double b ? Math.Min(a, b) : from;
        }

        private static double TimeAt(ForgeConic c, Vector3d dir, double from)
        {
            double ut = from, back = 0.0;
            for (int i = 0; i < 40; i++)
            {
                c.State(ut, out Vector3d r, out Vector3d v);
                Vector3d d = r.normalized, ahead = Vector3d.Cross(c.W, d);
                double angle = Math.Atan2(Vector3d.Dot(dir, ahead), Vector3d.Dot(dir, d));
                if (i == 0 && angle < 0.0) back = 2.0 * Math.PI;
                double step = (angle + back) / (Vector3d.Dot(v, ahead) / r.magnitude);
                back = 0.0;
                ut += step;
                if (Math.Abs(step) < 1e-9) break;
            }
            return ut < from - 1e-3 ? ut + c.Period : ut;
        }

        /// <summary>The station flies 1 km ahead on the ship's own orbit (a trip that ends right beside it).</summary>
        private void Trail(Stop s)
        {
            Coast(Math.Max(now, least));
            ForgeConic c = conic;
            c.PeriapsisUT -= 1000.0 / c.Vel(now).magnitude;
            Dock(NewStation(s, c.Pos, c), double.NaN);
        }

        private ForgedStation NewStation(Stop s, Func<double, Vector3d> place, ForgeConic c = default(ForgeConic))
        {
            int k = stations.Count;
            var st = new ForgedStation
            {
                Name = s.Name, Body = body, Pid = s.StationPid != 0 ? s.StationPid : 2710512000u + 1000u * (uint)k,
                LaunchGuid = new Guid(0x5a7a0000 + k, 0x10, 0x4e, 1, 2, 3, 4, 5, 6, 7, 8).ToString("N"), At = place, Conic = c,
            };
            stations.Add(st);
            return st;
        }

        /// <summary>To a station that is already flying: the cheapest arc of the next laps that meets it.</summary>
        private void ToStation(ForgedStation st)
        {
            ForgeConic goal = st.Conic;
            double p1 = conic.Period, p2 = goal.Period, together = 1.0 / Math.Max(1e-12, Math.Abs(1.0 / p1 - 1.0 / p2));
            if (together > 60.0 * p1)
            {
                // Two orbits that hardly drift apart: a lower one first, to catch up.
                ToOrbit(sky.Radius(body) + Math.Max(LowOrbit(body), 0.75 * (conic.PeR - sky.Radius(body))), 0.0);
                least = now + 60.0;
                p1 = conic.Period;
                together = 1.0 / Math.Abs(1.0 / p1 - 1.0 / p2);
            }
            double half = 0.5 * Math.Pow(0.5 * (conic.Sma + goal.Sma) / conic.Sma, 1.5) * p1;
            double bestCost = double.PositiveInfinity, bestT = least, bestTof = half;
            double Cost(double t, double tof)
            {
                conic.State(t, out Vector3d r1, out Vector3d v1);
                goal.State(t + tof, out Vector3d r2, out Vector3d v2);
                r2 *= 1.0 + ForgeTransfer.ShakeForTesting;
                if (t < least || !(tof > 0.0) || !UvLambert.Solve(conic.Mu, r1, r2, tof, true, conic.W, out Vector3d a, out Vector3d b))
                    return double.PositiveInfinity;
                var c = ForgeConic.FromState(conic.Mu, r1, a, t);
                if (c.PeR < sky.Radius(body) + sky.Air(body) + 1000.0) return double.PositiveInfinity;
                return (a - v1).magnitude + (b - v2).magnitude;
            }
            for (double t = least; t < least + Math.Min(together, 60.0 * p1) + p1; t += p1 / 16.0)
                foreach (double f in new[] { 0.8, 0.9, 0.97, 1.03, 1.1 })
                {
                    double c = Cost(t, f * half);
                    if (c < bestCost) { bestCost = c; bestT = t; bestTof = f * half; }
                }
            if (double.IsInfinity(bestCost)) throw Cannot("no way to " + st.Name);
            Refine(ref bestT, ref bestTof, p1 / 32.0, half / 32.0, Cost);
            Coast(bestT);
            conic.State(bestT, out Vector3d from, out Vector3d speed);
            if (!ForgeSky.TryArc(conic.Mu, from, bestT, goal.Pos(bestT + bestTof), bestT + bestTof, conic.W, out ForgeConic arc)) throw Cannot("no arc to " + st.Name);
            SetOrbit(arc, (arc.Vel(bestT) - speed).magnitude);
            Dock(st, bestT + bestTof);
        }

        private static void Refine(ref double x, ref double y, double dx, double dy, Func<double, double, double> cost)
        {
            double best = cost(x, y);
            for (int k = 0; k < 60 && Math.Abs(dx) > 1e-3; k++)
            {
                bool better = false;
                foreach (double[] d in new[] { new[] { dx, 0.0 }, new[] { -dx, 0.0 }, new[] { 0.0, dy }, new[] { 0.0, -dy } })
                {
                    double c = cost(x + d[0], y + d[1]);
                    if (c < best) { best = c; x += d[0]; y += d[1]; better = true; break; }
                }
                if (!better) { dx *= 0.5; dy *= 0.5; }
            }
        }

        /// <summary>The last part to the station: from 2 km out the ship slows down evenly until it is there. With no meeting
        /// time it closes in from where it is.</summary>
        private void Dock(ForgedStation st, double meetUT)
        {
            ForgeConic ship = conic, goal = st.Conic;
            double start = now, seconds = TrailSeconds;
            if (!double.IsNaN(meetUT))
            {
                double lo = Math.Max(now, meetUT - 0.25 * ship.Period), hi = meetUT;
                if ((ship.Pos(lo) - goal.Pos(lo)).magnitude > ApproachStartMeters)
                    for (int i = 0; i < 60; i++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if ((ship.Pos(mid) - goal.Pos(mid)).magnitude > ApproachStartMeters) lo = mid; else hi = mid;
                    }
                start = Math.Min(lo, meetUT - 20.0);
                ship.State(start, out Vector3d r0, out Vector3d v0);
                goal.State(start, out Vector3d s0, out Vector3d w0);
                seconds = 2.0 * (r0 - s0).magnitude / Math.Max(0.5, (v0 - w0).magnitude);
                Coast(start);
            }
            Vector3d off = ship.Pos(start) - goal.Pos(start), rate = ship.Vel(start) - goal.Vel(start);
            Add(new Piece
            {
                Kind = PieceKind.Approach, Body = body, StartUT = start, EndUT = start + seconds, Station = st, Conic = ship,
                Path = ut =>
                {
                    double x = (ut - start) / seconds, a = (1.0 + 2.0 * x) * (1.0 - x) * (1.0 - x), b = x * (1.0 - x) * (1.0 - x) * seconds;
                    return goal.Pos(ut) + a * off + b * rate;
                },
            });
            now = start + seconds;
            conic = goal;
            at = At.Docked;
            AddEvent(ForgedEventKind.Dock, now, st.Pid);
        }

        // ------------------------------------------------------------------ up and down

        private double PathSeconds(string b, double height, double groundSpeed)
            => Math.Max(60.0, Math.Max(groundSpeed / MaxAcceleration, 2.0 * height / groundSpeed));

        /// <summary>Due east (or into the plane asked for) up to a round orbit, at once.</summary>
        private void Climb(double r, double incDeg)
        {
            double inc = Math.Max(Math.Abs(lat), double.IsNaN(incDeg) ? 0.0 : incDeg);
            ForgeConic c = OrbitOverSite(r, inc, now, out double seconds);
            Climb(c, seconds);
        }

        private ForgeConic OrbitOverSite(double r, double inc, double liftoffUT, out double seconds)
        {
            double speed = Math.Sqrt(sky.Mu(body) / r);
            seconds = PathSeconds(body, r - sky.Radius(body), Math.Max(1.0, speed - sky.SpinRate(body) * r));
            double over = liftoffUT + 0.5 * seconds;
            Vector3d site = sky.ToSky(body, ForgeSky.Dir(lat, lon), over);
            return ForgeConic.Circle(sky.Mu(body), r, site, ForgeSky.TiltedNormalThrough(site, inc, lat <= 0.0), over);
        }

        /// <summary>Into the plane of an orbit that is already there: waits on the ground until the plane passes over.</summary>
        private void ClimbInto(Vector3d normal, double r)
        {
            double speed = Math.Sqrt(sky.Mu(body) / r), seconds = PathSeconds(body, r - sky.Radius(body), speed);
            double Off(double ut) => ForgeConic.Deg(Math.Asin(Vector3d.Dot(normal, sky.ToSky(body, ForgeSky.Dir(lat, lon), ut + 0.5 * seconds))));
            double lift = now, day = 2.0 * Math.PI / Math.Max(1e-12, sky.SpinRate(body)), prior = Off(now);
            if (Math.Abs(prior) > 1.0)
            {
                double t = now, step = day / 400.0;
                for (int i = 0; i < 420; i++, t += step)
                {
                    double next = Off(t + step);
                    if (prior > 0.0 && next <= 0.0) { lift = t + step * prior / (prior - next); break; }
                    prior = next;
                }
                if (Math.Abs(Off(lift)) > 1.0) throw Cannot("the station's plane never passes over the launch place");
            }
            pieces[pieces.Count - 1].EndUT = now = lift;
            Vector3d site = sky.ToSky(body, ForgeSky.Dir(lat, lon), lift + 0.5 * seconds);
            Vector3d inPlane = (site - Vector3d.Dot(site, normal) * normal).normalized;
            Climb(ForgeConic.Circle(sky.Mu(body), r, inPlane, normal, lift + 0.5 * seconds), seconds);
        }

        // The ship leaves the ground at rest and is on the orbit after the given seconds: it moves along the orbit's own track over
        // the turning ground, at first slowly, and is over the launch place in the middle of the orbit's stretch.
        private void Climb(ForgeConic c, double seconds)
        {
            double t0 = now, t1 = now + seconds, r0 = sky.Radius(body) + alt;
            string b = body;
            Vector3d site = ForgeSky.Dir(lat, lon), first = sky.ToGround(b, c.Pos(t0 + 0.5 * seconds), t0 + 0.5 * seconds).normalized;
            double[] rise = Rise(c, t1, r0, seconds);
            AddEvent(ForgedEventKind.Liftoff, now, 0);
            Add(new Piece
            {
                Kind = PieceKind.Climb, Body = b, StartUT = t0, EndUT = t1, Conic = c, Lat = lat, Lon = lon, Alt = alt, Station = leaving,
                Path = ut =>
                {
                    double x = (ut - t0) / seconds, on = t0 + 0.5 * seconds * (1.0 + x * x), ease = 1.0 - x * x * (3.0 - 2.0 * x);
                    Vector3d dir = (sky.ToGround(b, c.Pos(on), on).normalized + ease * (site - first)).normalized;
                    return sky.ToSky(b, dir, ut) * Radial(rise, x);
                },
            });
            leaving = null;
            now = t1;
            at = At.Orbit;
            conic = c;
            burnNow = 0.0;
            least = now;
        }

        // Radius over the unit interval from rest at one end to the orbit's radius and climb rate at the other.
        private static double[] Rise(ForgeConic c, double ut, double ground, double seconds)
        {
            c.State(ut, out Vector3d r, out Vector3d v);
            return new[] { ground, r.magnitude, Vector3d.Dot(v, r.normalized) * seconds };
        }

        private static double Radial(double[] k, double x)
        {
            double x2 = x * x, x3 = x2 * x;
            return k[0] * (2.0 * x3 - 3.0 * x2 + 1.0) + k[1] * (3.0 * x2 - 2.0 * x3) + k[2] * (x3 - x2);
        }

        /// <summary>Down from the orbit the ship is on now, whose track is over the landing place at
        /// <paramref name="overUT"/>.</summary>
        private void Descend(double overUT, double height)
        {
            ForgeConic c = conic;
            string b = body;
            c.State(overUT, out Vector3d ro, out Vector3d vo);
            double seconds = PathSeconds(b, ro.magnitude - sky.Radius(b), Math.Max(1.0, (vo - sky.SpinVelocity(b, ro)).magnitude));
            double t0 = Math.Max(now, overUT - 0.5 * seconds);
            seconds = 2.0 * (overUT - t0);
            // Air is no coast: the ship is out of time warp there and the recorder samples it.
            double top = sky.Radius(b) + sky.Air(b);
            if (sky.Air(b) > 0.0 && c.Pos(t0).magnitude < top)
            {
                double lo = Math.Max(now, c.Ecc < 1.0 ? t0 - 0.4 * c.Period : now), hi = t0;
                for (int i = 0; i < 80; i++)
                {
                    double mid = 0.5 * (lo + hi);
                    if (c.Pos(mid).magnitude > top) lo = mid; else hi = mid;
                }
                Coast(lo);
                if (t0 - lo > 1.0) Add(new Piece { Kind = PieceKind.Air, Body = b, StartUT = lo, EndUT = t0, Conic = c, Path = c.Pos });
                now = t0 = Math.Max(t0, lo);
            }
            else Coast(t0);
            Vector3d last = sky.ToGround(b, ro, overUT).normalized;
            if (double.IsNaN(lat)) { lat = ForgeConic.Deg(Math.Asin(last.z)); lon = ForgeConic.Deg(Math.Atan2(last.y, last.x)); }
            Vector3d site = ForgeSky.Dir(lat, lon);
            if ((site - last).magnitude > 0.06) throw Cannot(FormattableString.Invariant($"the way down passes {ForgeConic.Deg((site - last).magnitude):F1} degrees beside the landing place"));
            double[] fall = Rise(c, t0, sky.Radius(b) + height, seconds);
            alt = height;
            Add(new Piece
            {
                Kind = PieceKind.Descent, Body = b, StartUT = t0, EndUT = t0 + seconds, Conic = c, Lat = lat, Lon = lon, Alt = alt,
                Path = ut =>
                {
                    double x = (ut - t0) / seconds, on = t0 + seconds * (x - 0.5 * x * x), ease = x * x * (3.0 - 2.0 * x);
                    Vector3d dir = (sky.ToGround(b, c.Pos(on), on).normalized + ease * (site - last)).normalized;
                    return sky.ToSky(b, dir, ut) * Radial(new[] { fall[0], fall[1], -fall[2] }, 1.0 - x);
                },
            });
            now = t0 + seconds;
            at = At.Ground;
            AddEvent(ForgedEventKind.Landing, now, 0);
        }

        private double LandingPeriapsis(string b) => sky.Radius(b) + (sky.Air(b) > 0.0 ? 0.3 * sky.Air(b) : Math.Min(8000.0, 0.05 * sky.Radius(b)));

        /// <summary>One burn against the flight, half a lap down to just over the ground, over the landing place there.</summary>
        private void Deorbit(Stop s)
        {
            double rl = LandingPeriapsis(body), t = NextPeriapsis(least);
            ForgeConic from = conic;
            ForgeConic Down(double ut)
            {
                from.State(ut, out Vector3d r, out _);
                double rm = r.magnitude;
                return ForgeConic.FromState(from.Mu, r, Math.Sqrt(2.0 * from.Mu * rl / (rm * (rm + rl))) * Vector3d.Cross(from.W, r / rm), ut);
            }
            double Beside(double ut)
            {
                ForgeConic d = Down(ut);
                double over = ut + 0.5 * d.Period;
                return (sky.ToGround(body, d.Pos(over), over).normalized - ForgeSky.Dir(s.Lat, s.Lon)).magnitude;
            }
            if (!double.IsNaN(s.Lat))
            {
                double step = from.Period / 90.0, bestT = t, best = double.PositiveInfinity;
                double spin = sky.SpinRate(body), limit = Math.Max(3.0 * from.Period, 12.0 * Math.PI / Math.Max(1e-12, Math.Abs(spin)));
                for (double u = t; u < t + Math.Min(limit, 400.0 * from.Period); u += step)
                {
                    double b = Beside(u);
                    if (b < best) { best = b; bestT = u; }
                    else if (best < 0.03 && b > 0.06) break;
                }
                double unused = 0.0;
                Refine(ref bestT, ref unused, step, 0.0, (x, _) => Beside(x));
                t = Math.Max(t, bestT);
            }
            ForgeConic down = Down(t);
            Burn(t, down);
            Site(s);
            Descend(t + 0.5 * down.Period, s.Altitude);
        }

        // ------------------------------------------------------------------ writing it down

        private void Coast(double until)
        {
            if (until <= now) { if (until < now - 1e-6) throw Cannot("it would have to go back in time by " + (now - until) + " s"); return; }
            Add(new Piece { Kind = PieceKind.Coast, Body = body, StartUT = now, EndUT = until, Conic = conic, BurnAtStart = burnNow });
            burnNow = 0.0;
            now = until;
        }

        private void Add(Piece p)
        {
            if (p.EndUT - p.StartUT > 0.0) pieces.Add(p);
        }

        private void AddEvent(ForgedEventKind kind, double ut, uint station, double burn = 0.0, ForgeConic? on = null)
        {
            Vector3d place = at == At.Ground ? OnTheGround(body, lat, lon, alt)(ut) : (on ?? conic).Pos(ut);
            Vector3d ground = sky.ToGround(body, place, ut);
            events.Add(new ForgedEvent
            {
                Kind = kind, UT = ut, Body = body, Place = place, StationPid = station, Burn = burn,
                Lat = ForgeConic.Deg(Math.Asin(ground.z / ground.magnitude)), Lon = ForgeConic.Deg(Math.Atan2(ground.y, ground.x)),
                Alt = ground.magnitude - sky.Radius(body),
            });
        }
    }
}
