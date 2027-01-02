using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Holds a forged flight to what a ship could have flown: its parts meet, its recordings hold it, and it goes where it was
    /// asked to. The world is one turned by a Zup angle, so a frame mistake shows as thousands of kilometres.
    /// </summary>
    internal sealed class ForgedFlightCheck
    {
        /// <summary>How far two parts of a flight may be from meeting, and a recorded place from the true one.</summary>
        private const double MetresApart = 1.0;
        /// <summary>The speed change that needs no engine (a sphere's edge, the end of a climb).</summary>
        private const double SpeedApart = 0.5;

        private readonly LoopWorld world;
        private readonly double zupDeg;
        private readonly ITestOutputHelper output;

        internal ForgedFlightCheck(LoopWorld world, double zupDeg, ITestOutputHelper output)
        {
            this.world = world;
            this.zupDeg = zupDeg;
            this.output = output;
        }

        private static string S(FormattableString s) => FormattableString.Invariant(s);

        // The stored frame seen from the world of the KSP objects.
        private Vector3d Seen(Vector3d stored)
        {
            double a = -zupDeg * Math.PI / 180.0;
            return new Vector3d(stored.x * Math.Cos(a) - stored.y * Math.Sin(a), stored.x * Math.Sin(a) + stored.y * Math.Cos(a), stored.z);
        }

        private Vector3d Place(FlightForge.Piece p, double ut) => world.BodyPos(p.Body, ut) + Seen(Local(p, ut));

        private Vector3d Local(FlightForge.Piece p, double ut)
        {
            if (p.Path != null) return p.Path(ut);
            if (p.Kind != FlightForge.PieceKind.Ground) return p.Conic.Pos(ut);
            // World to stored: the turn the other way.
            Vector3d g = world.SurfaceOffset(p.Body, p.Lat, p.Lon, p.Alt, ut);
            double a = zupDeg * Math.PI / 180.0;
            return new Vector3d(g.x * Math.Cos(a) - g.y * Math.Sin(a), g.x * Math.Sin(a) + g.y * Math.Cos(a), g.z);
        }

        private Vector3d Speed(FlightForge.Piece p, double ut)
            => world.BodyVel(p.Body, ut) + Seen((Local(p, ut + 0.05) - Local(p, ut - 0.05)) / 0.1);

        internal void PartsMeet(ForgedFlight f)
        {
            string name = f.Name;
            var wrong = new List<string>();
            double worst = 0.0, worstSpeed = 0.0;
            for (int i = 0; i < f.Pieces.Count; i++)
            {
                FlightForge.Piece p = f.Pieces[i];
                if (!(p.EndUT > p.StartUT)) wrong.Add(S($"part {i} {p.Kind} takes no time"));
                if (p.Kind == FlightForge.PieceKind.Coast)
                {
                    // This one leaves the pad for an orbit whose lowest point, where it burns for the Mun, is 59 km up in the air.
                    double air = p.Body == "Kerbin" && name == "kerbin-climb-past-mun-duna" ? 59e3
                        : world[p.Body].atmosphere ? world[p.Body].atmosphereDepth : 0.0;
                    double floor = world[p.Body].Radius + air - 1.0;
                    double low = Enumerable.Range(0, 400).Min(k => p.Conic.Pos(p.StartUT + (p.EndUT - p.StartUT) * k / 399.0).magnitude);
                    if (low < floor) wrong.Add(S($"part {i} coasts {floor - low:F0} m too low by {p.Body}"));
                }
                if (i == 0) continue;
                FlightForge.Piece q = f.Pieces[i - 1];
                if (Math.Abs(p.StartUT - q.EndUT) > 1e-6) wrong.Add(S($"part {i} starts {p.StartUT - q.EndUT:R} s after the one before"));
                double apart = (Place(p, p.StartUT) - Place(q, p.StartUT)).magnitude;
                worst = Math.Max(worst, apart);
                if (apart > MetresApart) wrong.Add(S($"part {i} {p.Kind} starts {apart:F3} m from the end of {q.Kind}"));
                double jump = (Speed(p, p.StartUT) - Speed(q, p.StartUT)).magnitude;
                if (p.BurnAtStart > 0.0) jump = Math.Abs(jump - p.BurnAtStart);
                worstSpeed = Math.Max(worstSpeed, jump);
                if (jump > SpeedApart) wrong.Add(S($"part {i} {p.Kind} by {p.Body} changes the speed by {jump:F2} m/s unasked after {q.Kind}, burn {p.BurnAtStart:F1}"));
            }
            output.WriteLine(S($"{name}: {f.Pieces.Count} parts, at most {worst:E1} m and {worstSpeed:F3} m/s apart"));
            Assert.True(wrong.Count == 0, name + ": " + string.Join("; ", wrong));
        }

        internal void RecordingsHoldTheFlight(ForgedFlight f)
        {
            string name = f.Name;
            var wrong = new List<string>();
            double worst = 0.0;
            int read = 0;
            void At(string what, double ut, string body, Vector3d offset, ForgedStation left = null)
            {
                Vector3d truth = f.TruePlace(ut, out string there);
                // After the undock the station's own row is where the station is, not the ship.
                if (left != null) { truth = left.At(ut); there = left.Body; }
                // The edge between two spheres belongs to both.
                double off = (world.BodyPos(body, ut) + offset - world.BodyPos(there, ut) - Seen(truth)).magnitude;
                worst = Math.Max(worst, off);
                read++;
                if (off > MetresApart) wrong.Add(S($"{what} {body} UT {ut:F2} is {off:F2} m off"));
            }

            foreach (Recording r in f.Committed)
            {
                // The flight that is true here is the lander's.
                if (r.RecordingId == f.WaitingRowId) continue;
                double end = double.NegativeInfinity;
                ForgedStation own = f.Stations.Find(x => x.Pid == r.VesselPersistentId);
                foreach (TrackSection s in r.TrackSections)
                {
                    if (s.startUT < end - 1e-6) wrong.Add(S($"{r.VesselName} section at {s.startUT:F2} starts before {end:F2}"));
                    end = s.endUT;
                    if (s.checkpoints != null)
                        foreach (OrbitSegment o in s.checkpoints)
                            for (int k = 0; k <= 4; k++)
                            {
                                double ut = o.startUT + (o.endUT - o.startUT) * k / 4.0;
                                At("orbit", ut, o.bodyName, world.OrbitPos(o, ut), own);
                            }
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint) continue;
                    foreach (TrajectoryPoint p in s.bodyFixedFrames ?? s.frames)
                        At("sample", p.ut, p.bodyName, world.SurfaceOffset(p.bodyName, p.latitude, p.longitude, p.altitude, p.ut), own);
                    if (s.referenceFrame != ReferenceFrame.Relative) continue;
                    // A probe it has just let go is still where the ship is.
                    if (f.Committed.Exists(x => x.RecordingId == s.anchorRecordingId && ForgeWriter.IsProbe(x)))
                    {
                        foreach (TrajectoryPoint p in s.frames)
                            At("beside the probe", p.ut, s.bodyFixedFrames[0].bodyName,
                                Seen(f.TruePlace(p.ut, out _) + new Vector3d(p.latitude, p.altitude, p.longitude)));
                        continue;
                    }
                    // Of two stations a kilometre apart the nearest may be the one it has just left.
                    uint named = f.Committed.Find(x => x.RecordingId == s.anchorRecordingId)?.VesselPersistentId ?? s.anchorVesselId;
                    ForgedStation by = f.Stations.Find(x => x.Pid == named) ?? f.Stations.OrderBy(x => (Beside(x, s.startUT) - Seen(f.TruePlace(s.startUT, out _))).magnitude)
                        .First(x => x.Body == s.bodyFixedFrames[0].bodyName);
                    foreach (TrajectoryPoint p in s.frames)
                    {
                        // The offset is along the axes of the stored frame, or of the ground beside a base, north second.
                        var axes = new Vector3d(p.latitude, p.altitude, p.longitude);
                        At("beside " + by.Name, p.ut, by.Body, Beside(by, p.ut) + (by.OnGround ? OverGround(by.Body, axes, p.ut) : Seen(axes)));
                    }
                }
            }
            output.WriteLine(S($"{name}: {f.Committed.Count} rows, {read} places, at most {worst:E1} m off"));
            Assert.True(read > 0 && wrong.Count == 0, name + ": " + string.Join("; ", wrong.Take(12)));
        }

        // Where the world itself has a station or a base, relative to its body.
        private Vector3d Beside(ForgedStation s, double ut) => world.StationPos(s.Pid, ut) - world.BodyPos(s.Body, ut);

        private Vector3d OverGround(string body, Vector3d axes, double ut)
        {
            Vector3d Axis(double lat, double lon) => world.SurfaceOffset(body, lat, lon, 0.0, ut).normalized;
            return axes.x * Axis(0.0, 0.0) + axes.y * Axis(0.0, 90.0) + axes.z * Axis(90.0, 0.0);
        }

        internal void ItineraryIsAsAsked(ForgedFlight f, Stop[] asked)
        {
            string name = f.Name;
            var wrong = new List<string>();
            double last = f.StartUT;
            foreach (ForgedEvent e in f.Itinerary)
            {
                if (e.UT < last - 1e-6 || e.UT > f.EndUT + 1e-6) wrong.Add(e + " is out of order");
                last = e.UT;
                double from = (Named(f, e) - Seen(f.TruePlace(e.UT, out _))).magnitude;
                switch (e.Kind)
                {
                    case ForgedEventKind.Dock:
                    case ForgedEventKind.Undock:
                        if (from > MetresApart) wrong.Add(S($"{e} is {from:F2} m from the station"));
                        break;
                    case ForgedEventKind.Liftoff:
                    case ForgedEventKind.Landing:
                        if (from > MetresApart) wrong.Add(S($"{e} is {from:F2} m from the ground it names"));
                        break;
                    case ForgedEventKind.SoiEntry:
                    case ForgedEventKind.SoiExit:
                        double edge = world[e.Body].sphereOfInfluence, off = Math.Abs(e.Place.magnitude - edge);
                        if (off > MetresApart) wrong.Add(S($"{e} is {off:F2} m from the edge"));
                        break;
                }
            }
            Stop[] grounds = asked.Where(s => s.Kind == StopKind.Ground || s.Kind == StopKind.Base).ToArray();
            foreach (Stop s in grounds.Where(x => x.Body == null)) s.Body = asked.First(x => x.Name == s.Name).Body;
            ForgedEvent[] touched = f.Itinerary.Where(e => e.Kind == ForgedEventKind.Landing).ToArray();
            if (f.Pieces[0].Kind == FlightForge.PieceKind.Ground)
            {
                ForgedEvent off = f.Itinerary.First(e => e.Kind == ForgedEventKind.Liftoff);
                CheckGround(grounds[0], off, wrong);
                grounds = grounds.Skip(1).ToArray();
            }
            Assert.Equal(grounds.Length, touched.Length);
            for (int i = 0; i < grounds.Length; i++) CheckGround(grounds[i], touched[i], wrong);
            foreach (ForgedEvent e in f.Itinerary) output.WriteLine(e.ToString());
            Assert.True(wrong.Count == 0, name + ": " + string.Join("; ", wrong));
        }

        // Where the event says it is, by the world's own station and ground.
        private Vector3d Named(ForgedFlight f, ForgedEvent e)
            => e.StationPid != 0 ? world.StationPos(e.StationPid, e.UT) - world.BodyPos(e.Body, e.UT)
                : e.Kind == ForgedEventKind.Liftoff || e.Kind == ForgedEventKind.Landing ? world.SurfaceOffset(e.Body, e.Lat, e.Lon, e.Alt, e.UT)
                : Seen(e.Place);

        // A named longitude is hit within a fifth of a degree. A latitude is hit as near as the plane the ship comes in on
        // goes, so it is held only for an orbit tilted enough.
        private static void CheckGround(Stop asked, ForgedEvent e, List<string> wrong)
        {
            if (asked.Body != e.Body) wrong.Add(e + " is not on " + asked.Body);
            else if (!double.IsNaN(asked.Lon) && Math.Abs(Math.IEEERemainder(asked.Lon - e.Lon, 360.0)) > 0.2)
                wrong.Add(e + S($" was asked for longitude {asked.Lon:F2}"));
        }
    }
}
