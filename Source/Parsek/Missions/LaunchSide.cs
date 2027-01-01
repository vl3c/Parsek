using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>A ship's place beside a station, in the station's own axes, as the recorder writes it.</summary>
    internal struct PlaceBeside
    {
        internal double RecordedUT;
        internal Vector3d Offset;
        internal Quaternion Rotation;
    }

    /// <summary>
    /// What draws a ship for a stretch of a launch in place of its own path: a real station, and where the ship is beside it
    /// at each recorded date. The ship comes over from its own path between two dates, or goes back to it, so that nothing
    /// jumps where the stretch begins or ends (<see cref="LoopStationAnchor"/>, <see cref="StationLeaveBlend"/>).
    /// </summary>
    internal sealed class LaunchSide
    {
        internal uint StationPid;
        internal string StationGuid;
        /// <summary>As the station flies now, read at the launch: its epoch is the date of the launch.</summary>
        internal OrbitSegment StationOrbit;
        /// <summary>The recorded dates between which the ship comes over to the station; not a number for a ship that is there
        /// from the start.</summary>
        internal double ComesFromUT = double.NaN, ComesUntilUT = double.NaN;
        /// <summary>The recorded dates between which it goes back to its own path; not a number for one that does not.</summary>
        internal double LeavesFromUT = double.NaN, LeavesUntilUT = double.NaN;
        /// <summary>For a launch aimed at where the station is now (<see cref="StationApproachCoast"/>): where the station was
        /// when the ship flew to it, read at the recorded dates, and how far beside that orbit. On its own path the ship is
        /// moved along with it then: it is as far from the real station as it was from the recorded one, or on
        /// <see cref="LaunchStretch.Orbit"/>.</summary>
        internal OrbitSegment? StationThen;
        internal Vector3d StationThenOffset;
        /// <summary>Where no coast reaches the station: the recorded dates between which the ship slides over from its own path, before
        /// them on that and after them moved as far as the station (<see cref="StationApproachCoast.SlidOver"/>), or back to it from
        /// the station it leaves (<see cref="SlidesBack"/>). Not a number for a ship that is moved by all of that.</summary>
        internal double SlidesFromUT = double.NaN, SlidesUntilUT = double.NaN;
        internal bool SlidesBack;
        /// <summary>For a ship that circles before it is back on its own path: how far beside that it circles. It goes over to there from
        /// the station first, and back to its own path from there then (<see cref="SlidesBack"/>).</summary>
        internal StationAside? Aside;
        /// <summary>For a way in to a station that no coast is aimed at: its path is moved over to there by this between the dates of the
        /// slide (<see cref="StationArriveSlide"/>).</summary>
        internal StationWayIn? WayIn;
        /// <summary>How far after the date of the ship's clock the station is where its path moves with it; not a number for a path that
        /// is where the station is.</summary>
        internal double AheadSeconds = double.NaN;
        internal readonly List<PlaceBeside> Places = new List<PlaceBeside>();
        /// <summary>For a ship whose recording has no place beside the station, or one for the last seconds alone: how it comes in, in
        /// the axes that go round with the station (<see cref="OrbitAxes"/>), in the attitude it has on its own path. It ends at the
        /// first of <see cref="Places"/>, or at the station (<see cref="LoopStationAnchor.TryResolveAlongOrbit"/>).</summary>
        internal readonly List<PlaceBeside> Along = new List<PlaceBeside>();
        /// <summary>The station it flies away from is where it was recorded for as long as the ship is beside it, so it goes by
        /// the ship's clock (<see cref="LaunchShip.Hurries"/>).</summary>
        internal bool ByShipsClock;
        /// <summary>That place is another one than the real station's; <see cref="StationOrbit"/> has it.</summary>
        internal bool IsElsewhere;
        /// <summary>The station it is drawn from on what is its own path here: it comes over from one to the other. Null for a
        /// path of its own.</summary>
        internal LaunchSide From;

        /// <summary>How far a place left out may be from the line between the two beside it: 1 cm, and more far away, where
        /// nobody sees both.</summary>
        internal const double SameMeters = 0.01;
        internal const double SamePerMeter = 1.0 / 20000.0;
        /// <summary>On the way in along the orbit the ship is 100 km away and both are on the map.</summary>
        internal const double SameAlongPerMeter = 1.0 / 1000000.0;
        internal const float SameDegrees = 0.2f;
        internal const int MostPlaces = 600;
        private const double ApartSeconds = 1e-3;

        /// <summary>
        /// The places at the dates of the samples, without those that lie on the line between
        /// their neighbours. A date with no place is left out. False for none at all, and for too many. Pure.
        /// </summary>
        /// <param name="samePerMeter">How far beside the line a place may lie for each metre it is away.</param>
        internal static bool TryThin(IReadOnlyList<double> dates, Func<double, PlaceBeside?> at, List<PlaceBeside> into, double samePerMeter = SamePerMeter)
        {
            var all = new List<PlaceBeside>();
            foreach (double ut in dates)
            {
                PlaceBeside? place = at(ut);
                if (place.HasValue && (all.Count == 0 || ut > all[all.Count - 1].RecordedUT + ApartSeconds))
                    all.Add(place.Value);
            }
            into.Clear();
            for (int from = 0; from < all.Count && into.Count <= MostPlaces;)
            {
                into.Add(all[from]);
                // As far on as a line reaches, twice as far at each step, then halved.
                int good = from + 1, step = 1;
                while (good + step < all.Count && IsLine(all, from, good + step, samePerMeter))
                {
                    good += step;
                    step *= 2;
                }
                for (; step > 0; step /= 2)
                    if (good + step < all.Count && IsLine(all, from, good + step, samePerMeter))
                        good += step;
                from = good;
            }
            return into.Count > 0 && into.Count <= MostPlaces;
        }

        private static bool IsLine(List<PlaceBeside> all, int from, int until, double samePerMeter)
        {
            for (int i = from + 1; i < until; i++)
            {
                PlaceBeside on = Between(all[from], all[until], all[i].RecordedUT);
                if ((on.Offset - all[i].Offset).magnitude > SameMeters + samePerMeter * all[i].Offset.magnitude
                    || DegreesBetween(on.Rotation, all[i].Rotation) > SameDegrees)
                    return false;
            }
            return true;
        }

        private static double DegreesBetween(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            return 2.0 * Math.Acos(Math.Min(1.0, dot)) * (180.0 / Math.PI);
        }

        private static PlaceBeside Between(in PlaceBeside a, in PlaceBeside b, double ut)
        {
            double t = b.RecordedUT > a.RecordedUT ? Math.Max(0.0, Math.Min(1.0, (ut - a.RecordedUT) / (b.RecordedUT - a.RecordedUT))) : 0.0;
            return new PlaceBeside
            {
                RecordedUT = ut, Offset = a.Offset + (b.Offset - a.Offset) * t, Rotation = TrajectoryMath.PureSlerp(a.Rotation, b.Rotation, (float)t),
            };
        }
    }
}
