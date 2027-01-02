using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The launches of a listed loop (<see cref="StandingLoop.IsListed"/>) from share to share. A row lists
    /// <see cref="MostAhead"/> launches ahead of the clock and is left alone until <see cref="FewAhead"/> are left; then it
    /// gets as many again and loses its oldest. A launch that was written stays as it was written for as long as the loop is
    /// the same one. Pure.
    /// </summary>
    internal static class LoopLaunches
    {
        internal const int MostAhead = 12;
        internal const int FewAhead = 4;
        internal const int MostPast = 40;
        /// <summary>In all: after some rewinds nearly every launch lies ahead of the clock.</summary>
        internal const int Most = MostPast + MostAhead;

        /// <summary>
        /// A launch planned again is the one that was written when no date of it moved by more than this, in seconds, and no
        /// angle by more than <see cref="NoiseDegrees"/>. A plan made twice comes out the same to the last digit (all committed
        /// loops), so this is only for a build or a planet pack that counts a little differently: nobody can see it from
        /// another game, and a changed loop moves its launches by far more.
        /// </summary>
        internal const double NoiseSeconds = 0.1;
        internal const double NoiseDegrees = 0.01;
        /// <summary>Of the size of an orbit, and its eccentricity.</summary>
        internal const double NoiseOfOrbit = 1e-6;

        /// <summary>Two launches fly the same way when each part is the same to this: the error of finding its date, and none of
        /// the place, which is the date less the recorded one.</summary>
        private const double SameEdgeSeconds = 5e-4;
        private const double SamePlaceSeconds = 1e-4;
        private const double SameTurnDegrees = 1e-9;
        private const double SameAlongDegrees = 1e-3;

        internal static int Ahead(StandingLoop loop, double nowUT) => loop.Launches.Count(l => l.UT > nowUT);

        /// <summary>
        /// The row as the next standing has it when the player still flies the same loop: <paramref name="row"/> itself while
        /// enough launches are ahead. Null when the plan is another loop, also when its next launch leaves before the row's last
        /// one is over, which is only so when that one is no longer in the plan.
        /// </summary>
        /// <param name="plan">The launches that are known now, one after the other with none left out between them.</param>
        internal static StandingLoop GoOn(StandingLoop row, StandingLoop plan, double nowUT)
        {
            if (!row.IsListed || !plan.IsListed || !HidesTheSame(row, plan) || !IsSameLoop(row, plan, nowUT))
                return null;
            double first = row.Launches[0].UT, last = row.Launches[row.Launches.Count - 1].UT;
            bool runsLow = Ahead(row, nowUT) <= FewAhead;
            // After a rewind over more launches than are kept, those of the new date are missing at the front.
            bool startsLate = plan.Launches[0].UT < first - NoiseSeconds;
            if (!runsLow && !startsLate)
                return row;
            StandingLoop next = CopyWithout(row, l => false);
            foreach (StandingLoopLaunch launch in plan.Launches)
            {
                if (launch.UT < first - NoiseSeconds || (runsLow && launch.UT > last + NoiseSeconds && Ahead(next, nowUT) < MostAhead))
                    Add(next, plan.LoopWays[launch.Way], launch);
            }
            if (next.Launches.Count == row.Launches.Count)
                return row;
            foreach (StandingLoopHides hides in plan.Hides)
                AddHides(next, hides.RecordingIds.Where(id => next.HiddenPartsOf(id) == null), hides.Parts);
            next.Launches.Sort((a, b) => a.UT.CompareTo(b.UT));
            for (int i = 1; i < next.Launches.Count; i++)
            {
                if (LeavesTooSoon(next, next.Launches[i - 1], next.Launches[i].UT))
                    return null;
            }
            next = KeepPast(next, nowUT, MostPast);
            // Those furthest ahead come back when they are wanted.
            return next.Launches.Count <= Most ? next : CopyWithout(next, l => l.UT >= next.Launches[Most].UT);
        }

        /// <summary>How far two parts of a ship may reach into each other, in seconds: the reader of the own
        /// game finds the date of a change to a thousandth (<c>LaunchStretchReader</c>).</summary>
        internal const double PartSlack = 2e-3;

        /// <summary>
        /// How far two launches may reach into each other, in seconds: the date a launch leaves at and the one it is over at
        /// were both written as an earlier plan had them, up to <see cref="NoiseSeconds"/> beside the plan the next one is of.
        /// </summary>
        internal const double LaunchSlack = 2.0 * NoiseSeconds + PartSlack;

        /// <summary>Whether a launch after <paramref name="before"/> leaves before that one is over, for a writer and a reader alike.</summary>
        internal static bool LeavesTooSoon(StandingLoop loop, StandingLoopLaunch before, double launchUT)
            => launchUT < loop.LoopWays[before.Way].OverUT(before) - LaunchSlack;

        /// <summary>The row with no more than <paramref name="most"/> launches that have left.</summary>
        internal static StandingLoop KeepPast(StandingLoop row, double nowUT, int most)
        {
            int over = row.Launches.Count - Ahead(row, nowUT) - most;
            // One row has one launch at least.
            over = Math.Min(over, row.Launches.Count - 1);
            if (over <= 0)
                return row;
            double from = row.Launches[over].UT;
            return CopyWithout(row, l => l.UT < from);
        }

        /// <summary>The row with no more than <paramref name="most"/> launches that are to come.</summary>
        internal static StandingLoop KeepAhead(StandingLoop row, double nowUT, int most)
        {
            int over = Math.Min(Ahead(row, nowUT) - most, row.Launches.Count - 1);
            if (over <= 0)
                return row;
            double from = row.Launches[row.Launches.Count - over].UT;
            return CopyWithout(row, l => l.UT >= from);
        }

        /// <summary>A copy without some launches, and without the ways no launch is left of.</summary>
        internal static StandingLoop CopyWithout(StandingLoop row, Func<StandingLoopLaunch, bool> leaveOut)
        {
            var copy = new StandingLoop
            {
                TreeId = row.TreeId, FirstUT = row.FirstUT, EverySeconds = row.EverySeconds, StartUT = row.StartUT, FromUT = row.FromUT, UntilUT = row.UntilUT,
                Number = row.Number,
            };
            copy.Ships.AddRange(row.Ships);
            foreach (StandingLoopLaunch launch in row.Launches)
            {
                if (!leaveOut(launch))
                    Add(copy, row.LoopWays[launch.Way], launch);
            }
            foreach (StandingLoopHides hides in row.Hides)
                AddHides(copy, hides.RecordingIds, hides.Parts);
            return copy;
        }

        /// <summary>Adds the hidden parts of those of the recordings that the row shows.</summary>
        internal static void AddHides(StandingLoop row, IEnumerable<string> recordingIds, IEnumerable<uint> parts)
        {
            var hides = new StandingLoopHides();
            hides.RecordingIds.AddRange(recordingIds.Where(id => row.RecordingIds().Contains(id)).OrderBy(id => id, StringComparer.Ordinal));
            hides.Parts.AddRange(parts.OrderBy(pid => pid));
            if (hides.RecordingIds.Count > 0 && hides.Parts.Count > 0)
                row.Hides.Add(hides);
        }

        // Of a recording that both show: the row may have a way that is in the plan no more.
        private static bool HidesTheSame(StandingLoop row, StandingLoop plan)
        {
            var planned = new HashSet<string>(plan.RecordingIds());
            foreach (string id in row.RecordingIds())
                if (planned.Contains(id) && !(row.HiddenPartsOf(id) ?? NoParts).SequenceEqual(plan.HiddenPartsOf(id) ?? NoParts))
                    return false;
            return true;
        }

        private static readonly List<uint> NoParts = new List<uint>();

        /// <summary>Adds a launch at the end, with its way when none of the row's is the same.</summary>
        internal static void Add(StandingLoop row, StandingLoopWay way, StandingLoopLaunch launch)
        {
            int at = row.LoopWays.FindIndex(w => IsSameWay(w, way, SameEdgeSeconds, SamePlaceSeconds, SameTurnDegrees, SameAlongDegrees));
            if (at < 0)
            {
                at = row.LoopWays.Count;
                row.LoopWays.Add(way);
            }
            var added = new StandingLoopLaunch { UT = launch.UT, TurnDegrees = launch.TurnDegrees, Way = at };
            added.Orbits.AddRange(launch.Orbits);
            added.Tilts.AddRange(launch.Tilts);
            foreach (KeyValuePair<string, List<StationHurry>> of in launch.Hurries)
                added.Hurries.Add(of.Key, of.Value);
            foreach (KeyValuePair<string, ShipAside> of in launch.Asides)
                added.Asides.Add(of.Key, of.Value);
            row.Launches.Add(added);
        }

        /// <summary>
        /// Every launch in the time that both tell of is in both. Where the plan begins after the row's last launch there is no
        /// such time, and the row takes the new launches: its old ones were told as the loop was then. With one of those still
        /// ahead it is another loop, since that one is in the plan no more.
        /// </summary>
        private static bool IsSameLoop(StandingLoop row, StandingLoop plan, double nowUT)
        {
            double from = Math.Max(row.Launches[0].UT, plan.Launches[0].UT) - NoiseSeconds;
            double until = Math.Min(row.Launches[row.Launches.Count - 1].UT, plan.Launches[plan.Launches.Count - 1].UT) + NoiseSeconds;
            List<StandingLoopLaunch> a = row.Launches.FindAll(l => l.UT >= from && l.UT <= until), b = plan.Launches.FindAll(l => l.UT >= from && l.UT <= until);
            if (a.Count == 0 && b.Count == 0)
                return plan.Launches[0].UT > row.Launches[0].UT && Ahead(row, nowUT) == 0;
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!IsSameLaunch(row, a[i], plan, b[i]))
                    return false;
            }
            return true;
        }

        private static bool IsSameLaunch(StandingLoop row, StandingLoopLaunch a, StandingLoop plan, StandingLoopLaunch b)
        {
            bool toAStation = row.LoopWays[a.Way].Ships.Exists(s => s.Besides.Count > 0);
            double seconds = toAStation ? StationSeconds : NoiseSeconds;
            if (Math.Abs(a.UT - b.UT) > NoiseSeconds || !IsSameAngle(a.TurnDegrees, b.TurnDegrees, NoiseDegrees)
                || !IsSameWay(row.LoopWays[a.Way], plan.LoopWays[b.Way], seconds, seconds, NoiseDegrees, StationDegrees, toAStation ? StationHandOverSeconds : BesideSeconds, FliesTheSame))
                return false;
            foreach (StandingLoopWayShip ship in row.LoopWays[a.Way].Ships)
                if (!HurriesTheSame(a.HurriesOf(ship.RecordingId), b.HurriesOf(ship.RecordingId)) || !BeginsTheSame(a.AsideOf(ship.RecordingId), b.AsideOf(ship.RecordingId)))
                    return false;
            // Those of one body are told apart by their place among them.
            return a.Tilts.Count == b.Tilts.Count && a.Tilts.TrueForAll(t =>
            {
                List<StandingLoopTilt> of = a.Tilts.FindAll(u => u.BodyName == t.BodyName), with = b.Tilts.FindAll(u => u.BodyName == t.BodyName);
                return of.Count == with.Count && IsSameTilt(t, with[of.IndexOf(t)]);
            });

            // Not by number: the orbit of one station can stand twice in a launch, read in two ways that differ by a hair.
            bool FliesTheSame(int of, int with)
            {
                if (of < 0 || with < 0)
                    return of == with;
                return toAStation ? IsSameStation(a.Orbits[of], b.Orbits[with]) : IsSameOrbit(a.Orbits[of], b.Orbits[with]);
            }
        }

        // What a launch to a station does follows the place of that station, which may be a little beside the one the row was written with
        // (StationDegrees): when it arrives, the orbit that takes it there and how it hurries.
        private const double StationSeconds = 1.0;
        // A late ship is given its hand-over so much earlier for each second (LoopStationAnchor.EarlierHandOverEndUT).
        private const double StationHandOverSeconds = 2.7 * StationSeconds;

        // How far beside its orbit a ship begins to go round it follows the place of the station and how that is turned. From beside
        // the real one a rival's ship steps by what this is off.
        private const double AsideMeters = 100.0;

        private static bool BeginsTheSame(ShipAside? a, ShipAside? b)
            => ((a?.Offset ?? Vector3d.zero) - (b?.Offset ?? Vector3d.zero)).magnitude <= AsideMeters
                && (!a.HasValue || !b.HasValue || (Math.Abs(a.Value.FromUT - b.Value.FromUT) <= StationSeconds && Math.Abs(a.Value.UntilUT - b.Value.UntilUT) <= StationSeconds));

        // By where it is, not hurry by hurry: a hair of one may be told at one share and not at the next.
        private static bool HurriesTheSame(List<StationHurry> a, List<StationHurry> b)
        {
            foreach (List<StationHurry> of in new[] { a, b })
                for (int i = 0; of != null && i < of.Count; i++)
                    if (IsElsewhere(of[i].FromUT) || IsElsewhere(0.5 * (of[i].FromUT + of[i].UntilUT)) || IsElsewhere(of[i].UntilUT))
                        return false;
            return true;

            bool IsElsewhere(double ut) => Math.Abs(StationHurry.At(a, ut) - StationHurry.At(b, ut)) > StationSeconds;
        }

        // A small turn about any axis is nearly none: the two are held together by their axes made as long as the angle. It follows the
        // orbit of a station.
        private static bool IsSameTilt(StandingLoopTilt a, StandingLoopTilt b)
        {
            const double rad = Math.PI / 180.0;
            double up = a.Degrees * Math.Sin(a.AxisLatitude * rad) - b.Degrees * Math.Sin(b.AxisLatitude * rad), p = a.Degrees * Math.Cos(a.AxisLatitude * rad), q = b.Degrees * Math.Cos(b.AxisLatitude * rad);
            double x = p * Math.Cos(a.AxisLongitude * rad) - q * Math.Cos(b.AxisLongitude * rad), y = p * Math.Sin(a.AxisLongitude * rad) - q * Math.Sin(b.AxisLongitude * rad);
            return a.BodyName == b.BodyName && Math.Sqrt(x * x + y * y + up * up) <= StationDegrees;
        }

        // How far a station may be from where the row has it, in degrees round its planet: about a kilometre in a low orbit. One that is
        // loaded shakes, and where it is drawn is asked of the station itself.
        private const double StationDegrees = 0.1;
        private const double StationOfOrbit = 1e-3;

        private static bool IsSameStation(OrbitSegment a, OrbitSegment b)
            => SamePlaceOnOrbit.IsSame(a, b, StationOfOrbit, StationDegrees, NoiseSeconds);

        private static bool IsSameWay(StandingLoopWay a, StandingLoopWay b, double edge, double place, double degrees, double alongDegrees, double handOver = BesideSeconds,
            Func<int, int, bool> sameOrbit = null)
        {
            if (a == b && sameOrbit == null)
                return true;
            if (a.Ships.Count != b.Ships.Count)
                return false;
            for (int i = 0; i < a.Ships.Count; i++)
            {
                List<StandingLoopPart> of = a.Ships[i].Parts, with = b.Ships[i].Parts;
                List<StandingLoopBeside> beside = a.Ships[i].Besides, besides = b.Ships[i].Besides;
                if (a.Ships[i].RecordingId != b.Ships[i].RecordingId || of.Count != with.Count || beside.Count != besides.Count)
                    return false;
                for (int k = 0; k < beside.Count; k++)
                    if (!IsSameBeside(beside[k], besides[k], alongDegrees, handOver, sameOrbit))
                        return false;
                for (int k = 0; k < of.Count; k++)
                {
                    StandingLoopPart p = of[k], q = with[k];
                    if (p.Stands != q.Stands || p.InSpace != q.InSpace || !(sameOrbit?.Invoke(p.Orbit, q.Orbit) ?? p.Orbit == q.Orbit) || p.Beside != q.Beside || p.Tilt != q.Tilt || Math.Abs(p.AfterSeconds - q.AfterSeconds) > edge || Math.Abs(p.UntilSeconds - q.UntilSeconds) > edge
                        || Math.Abs((p.AfterSeconds - p.RecordedUT) - (q.AfterSeconds - q.RecordedUT)) > place || !IsSameAngle(p.TurnDegrees, q.TurnDegrees, degrees))
                        return false;
                }
            }
            return true;
        }

        // Where the ship is on it is one number of the place, so it is held to the angle.
        private static bool IsSameOrbit(OrbitSegment a, OrbitSegment b)
            => a.bodyName == b.bodyName && Math.Abs(a.semiMajorAxis - b.semiMajorAxis) <= NoiseOfOrbit * Math.Abs(a.semiMajorAxis)
                && Math.Abs(a.eccentricity - b.eccentricity) <= NoiseOfOrbit && IsSameAngle(a.inclination, b.inclination, NoiseDegrees)
                && IsSameAngle(a.longitudeOfAscendingNode, b.longitudeOfAscendingNode, NoiseDegrees)
                && IsSameAngle(a.argumentOfPeriapsis, b.argumentOfPeriapsis, NoiseDegrees)
                && IsSameMean(a, b) && Math.Abs(a.epoch - b.epoch) <= NoiseSeconds;

        // Of an ellipse it goes round: one place reads as nothing or as a whole lap.
        private static bool IsSameMean(OrbitSegment a, OrbitSegment b)
            => Math.Abs(a.eccentricity < 1.0 ? Math.IEEERemainder(a.meanAnomalyAtEpoch - b.meanAnomalyAtEpoch, 2.0 * Math.PI) : a.meanAnomalyAtEpoch - b.meanAnomalyAtEpoch)
                <= NoiseDegrees * Math.PI / 180.0;

        private static bool IsSameAngle(double a, double b, double degrees) => Math.Abs(Math.IEEERemainder(a - b, 360.0)) <= degrees;

        /// <summary>The same station in the same place of the launch, and the ship beside it as before.</summary>
        internal static bool IsSameBeside(StandingLoopBeside a, StandingLoopBeside b, double alongDegrees = SameAlongDegrees, double handOver = BesideSeconds,
            Func<int, int, bool> sameOrbit = null)
        {
            if (a.RecordingId != b.RecordingId || !(sameOrbit?.Invoke(a.Orbit, b.Orbit) ?? a.Orbit == b.Orbit) || a.From != b.From || a.ByShipsClock != b.ByShipsClock || !IsSame(a.ComesFromUT, b.ComesFromUT) || !IsSame(a.ComesUntilUT, b.ComesUntilUT, handOver)
                || !IsSame(a.LeavesFromUT, b.LeavesFromUT) || !IsSame(a.LeavesUntilUT, b.LeavesUntilUT) || !IsSameWay(a.Places, b.Places) || !IsSameAlong(a.Along, b.Along, alongDegrees)
                || Math.Abs((a.AheadSeconds ?? 0.0) - (b.AheadSeconds ?? 0.0)) > handOver || a.SlidesBack != b.SlidesBack || !IsSameAside(a.Aside, b.Aside, alongDegrees) || !IsSame(a.WayIn?.MeetingUT, b.WayIn?.MeetingUT) || !IsSame(a.SlidesFromUT, b.SlidesFromUT, handOver) || !IsSame(a.SlidesUntilUT, b.SlidesUntilUT, handOver)
                || a.Then.HasValue != b.Then.HasValue || (a.Then.HasValue && !IsSameOrbit(a.Then.Value, b.Then.Value)))
                return false;
            return true;
        }

        // The station it left is as far off then as a shake puts it.
        private static bool IsSameAside(StationAside? a, StationAside? b, double degrees)
            => a.HasValue == b.HasValue && (!a.HasValue || (IsSamePlace(a.Value.From, b.Value.From, degrees) && IsSamePlace(a.Value.To, b.Value.To, degrees)));

        private static bool IsSamePlace(Vector3d a, Vector3d b, double degrees) => (a - b).magnitude <= degrees * Math.PI / 180.0 * a.magnitude;

        private static bool IsSameWay(List<StandingLoopPlace> a, List<StandingLoopPlace> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                StandingLoopPlace p = a[i], q = b[i];
                if (Math.Abs(p.RecordedUT - q.RecordedUT) > BesideSeconds || Math.Abs(p.X - q.X) > BesideMeters || Math.Abs(p.Y - q.Y) > BesideMeters || Math.Abs(p.Z - q.Z) > BesideMeters)
                    return false;
            }
            return true;
        }

        // The way along a station's orbit is read off the orbit the station is on at the time of the share, so it moves with every shake
        // of the station: by as much as that may be off (StationDegrees), seen from where the ship is. Compared by place, since a shake
        // can also leave out other rows.
        private static bool IsSameAlong(List<StandingLoopPlace> a, List<StandingLoopPlace> b, double degrees)
            => (a.Count == 0) == (b.Count == 0) && AreOn(a, b, degrees) && AreOn(b, a, degrees);

        private static bool AreOn(List<StandingLoopPlace> places, List<StandingLoopPlace> way, double degrees)
        {
            int next = 0;
            foreach (StandingLoopPlace p in places)
            {
                while (next < way.Count - 1 && way[next].RecordedUT < p.RecordedUT)
                    next++;
                StandingLoopPlace to = way[next], from = next > 0 ? way[next - 1] : to;
                double t = to.RecordedUT > from.RecordedUT ? Math.Min(1.0, (p.RecordedUT - from.RecordedUT) / (to.RecordedUT - from.RecordedUT)) : 1.0;
                double x = from.X + (to.X - from.X) * t - p.X, y = from.Y + (to.Y - from.Y) * t - p.Y, z = from.Z + (to.Z - from.Z) * t - p.Z;
                double away = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
                if (!(Math.Sqrt(x * x + y * y + z * z) <= AlongMeters + away * degrees * Math.PI / 180.0))
                    return false;
            }
            return true;
        }

        private const double AlongMeters = 1.0;

        private const double BesideSeconds = 1e-3, BesideMeters = 1e-3;

        private static bool IsSame(double? a, double? b, double seconds = BesideSeconds)
            => a.HasValue == b.HasValue && (!a.HasValue || Math.Abs(a.Value - b.Value) <= seconds);
    }
}
