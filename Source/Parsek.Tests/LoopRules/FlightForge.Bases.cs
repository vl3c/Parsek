using System;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The stops of a forged flight at a base on the ground, in the shape of the committed <c>rover-route-recorded</c>: the ship
    /// comes down beside the base, drives to it, docks, hands its cargo over, undocks and stands there until it climbs or the
    /// flight ends. A flight that starts at a base has that drive and dock on record, as one that starts at a station has its
    /// own dock with it.
    /// </summary>
    internal sealed partial class FlightForge
    {
        private const double BesideBaseMeters = 30.0, DriveSeconds = 30.0, StandSeconds = 10.0;

        private ForgedStation atBase, leaving;

        private static bool Lands(Stop s) => s.Kind == StopKind.Ground || s.Kind == StopKind.Base;

        private double BesideDeg(string b, double latitude) => ForgeConic.Deg(BesideBaseMeters / (sky.Radius(b) * ForgeSky.Cos(latitude)));

        /// <summary>Where the ship is to touch the ground: the place asked for, and for a base a few steps west of it.</summary>
        private void Site(Stop s)
        {
            lat = s.Lat;
            lon = s.Kind == StopKind.Base && !double.IsNaN(s.Lat) ? s.Lon - BesideDeg(s.Body, s.Lat) : s.Lon;
        }

        private void StartAtBase(Stop s)
        {
            at = At.Ground;
            alt = s.Altitude;
            Site(s);
            double before = StandSeconds + DriveSeconds + s.WaitSeconds;
            now = ReadyBy(1, now + before) - before;
            Stand();
            DriveTo(s);
            Stay(1, s.WaitSeconds, timed: true);
        }

        private void Stand()
        {
            Add(new Piece { Kind = PieceKind.Ground, Body = body, StartUT = now, EndUT = now + StandSeconds, Lat = lat, Lon = lon, Alt = alt });
            now += StandSeconds;
        }

        /// <summary>Over the ground to the base and into its port. A base met for the first time with no place asked for stands
        /// where this flight came down.</summary>
        private void DriveTo(Stop s)
        {
            ForgedStation st = Known(s.Name);
            if (st == null)
            {
                double la = double.IsNaN(s.Lat) ? lat : s.Lat, lo = double.IsNaN(s.Lat) ? lon + BesideDeg(body, lat) : s.Lon;
                st = NewStation(s, OnTheGround(body, la, lo, alt));
                st.OnGround = true;
                st.Lat = la;
                st.Lon = lo;
                st.Alt = alt;
            }
            Vector3d from = ForgeSky.Dir(lat, lon), to = ForgeSky.Dir(st.Lat, st.Lon);
            double start = now, height = alt;
            string b = body;
            if (pieces.Count > 0 && pieces[pieces.Count - 1].Kind == PieceKind.Descent) pieces[pieces.Count - 1].Station = st;
            Add(new Piece
            {
                Kind = PieceKind.Drive, Body = b, StartUT = now, EndUT = now + DriveSeconds, Station = st, Lat = st.Lat, Lon = st.Lon, Alt = alt,
                Path = ut =>
                {
                    double x = (ut - start) / DriveSeconds, on = x * x * (3.0 - 2.0 * x);
                    return sky.ToSky(b, ((1.0 - on) * from + on * to).normalized, ut) * (sky.Radius(b) + height);
                },
            });
            now += DriveSeconds;
            lat = st.Lat;
            lon = st.Lon;
            atBase = st;
            AddEvent(ForgedEventKind.Dock, now, st.Pid);
        }

        // Docked to the base until the time given, then undocked and at rest beside it.
        private void StayAtBase(double until)
        {
            Add(new Piece
            {
                Kind = PieceKind.Docked, Body = body, StartUT = now, EndUT = until, Station = atBase, Path = atBase.At, Lat = lat, Lon = lon, Alt = alt,
            });
            AddEvent(ForgedEventKind.Undock, until, atBase.Pid);
            now = until;
            leaving = atBase;
            atBase = null;
            Stand();
            least = now;
        }

        private Func<double, Vector3d> OnTheGround(string b, double latitude, double longitude, double altitude)
            => ut => sky.ToSky(b, ForgeSky.Dir(latitude, longitude), ut) * (sky.Radius(b) + altitude);
    }
}
