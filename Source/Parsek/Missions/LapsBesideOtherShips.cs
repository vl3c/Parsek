using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// Which laps of one ship's waiting orbit may be left out or added when the mission draws other ships at
    /// the same time (route-and-loop-rules.md section 11, two ships of one mission that part and meet again).
    /// All of them play on one clock, so a lap changed for one is changed for all: it may only go where every
    /// other ship does nothing that would be skipped or shown twice. That is while it is not there yet or any
    /// more, stands on the ground for good, or goes round one orbit. One that is met again later has to be back
    /// in its place after those laps too, so its laps have to be as long. A lander on the ground that lifts off
    /// again allows none: the ground turns, and it would rise under another part of its mother ship's orbit.
    /// Pure.
    /// </summary>
    internal sealed class LapsBesideOtherShips
    {
        /// <summary>A ship drawn by the mission that is not the one whose laps are read.</summary>
        internal sealed class Ship
        {
            public string Name;
            public readonly List<Free> FreeTimes = new List<Free>();
        }

        /// <summary>A stretch in which laps may change as far as one other ship is concerned.</summary>
        internal struct Free
        {
            public double StartUT;
            public double EndUT;
            /// <summary>Its own lap when it has to be back in place after the changed ones, else NaN.</summary>
            public double LapSeconds;
            public double TopSpeed;
        }

        // How far a ship that is met again may be from its place after the laps, and how far apart two
        // recorded pieces of one orbit may lie.
        internal const double MaxGapMeters = 100.0;
        private const double SeamSeconds = 1.0;

        private readonly List<Ship> ships = new List<Ship>();

        internal IReadOnlyList<Ship> Ships => ships;

        /// <summary>Reads what the ships other than <paramref name="own"/> (its rows) do.
        /// <paramref name="branchPoints"/>: the flight's, to follow a ship past a dock or a split.</summary>
        internal static LapsBesideOtherShips Read(
            IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, HashSet<int> own,
            IReadOnlyList<BranchPoint> branchPoints, Func<string, double> gravParameter)
        {
            var found = new LapsBesideOtherShips();
            var vessels = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var vesselOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var order = new List<List<int>>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> kv in windows)
            {
                Recording rec = kv.Key >= 0 && kv.Key < committed.Count ? committed[kv.Key] : null;
                // A dropped stage rides on the ship it fell from and flies nowhere of its own.
                if (rec == null || rec.IsDebris || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                string key = MissionStayCuts.KeyOf(rec);
                if (!vessels.TryGetValue(key, out List<int> rows))
                {
                    vessels[key] = rows = new List<int>();
                    order.Add(rows);
                }
                rows.Add(kv.Key);
                vesselOf[rec.RecordingId] = rows;
            }
            foreach (List<int> rows in order)
            {
                rows.Sort((a, b) => windows[a].StartUT.CompareTo(windows[b].StartUT));
                if (own.Contains(rows[0]))
                    continue;
                ReadLaterLife(rows, committed, windows, vesselOf, branchPoints, out double lastMeetingUT, out double lastFlightUT);
                var ship = new Ship { Name = committed[rows[0]].RecordingId };
                ship.FreeTimes.Add(new Free
                {
                    StartUT = double.NegativeInfinity, EndUT = windows[rows[0]].StartUT, LapSeconds = double.NaN
                });
                AddOrbits(ship, rows, committed, windows, lastMeetingUT, gravParameter);
                AddStands(ship, rows, committed, windows, lastFlightUT);
                double endUT = double.NegativeInfinity;
                foreach (int row in rows)
                    endUT = Math.Max(endUT, windows[row].EndUT);
                ship.FreeTimes.Add(new Free { StartUT = endUT, EndUT = double.PositiveInfinity, LapSeconds = double.NaN });
                found.ships.Add(ship);
            }
            return found;
        }

        /// <summary>
        /// The parts of <paramref name="runs"/> in which a lap may change, each a run of its own; a run no other
        /// ship cares about comes back as it is. <paramref name="orbits"/>: the orbits the runs were read from,
        /// by start; a part begins on one of them. <paramref name="mostExtraLaps"/>: the most a launch may
        /// add, which a ship met again has to go through and still be in its place.
        /// </summary>
        internal List<ReaimLoiterCompressor.LoiterRun> FreeParts(
            List<ReaimLoiterCompressor.LoiterRun> runs, IReadOnlyList<OrbitSegment> orbits, List<string> notes = null,
            long mostExtraLaps = MissionPeriodicity.MaxExtraLoiterRevs)
        {
            if (ships.Count == 0 || runs == null)
                return runs;
            var free = new List<ReaimLoiterCompressor.LoiterRun>(runs.Count);
            foreach (ReaimLoiterCompressor.LoiterRun run in runs)
            {
                var parts = new List<ReaimLoiterCompressor.LoiterRun> { run };
                string because = null;
                foreach (Ship ship in ships)
                {
                    var left = new List<ReaimLoiterCompressor.LoiterRun>();
                    foreach (ReaimLoiterCompressor.LoiterRun part in parts)
                        foreach (Free time in ship.FreeTimes)
                            if (TryShare(part, time, orbits, mostExtraLaps, out ReaimLoiterCompressor.LoiterRun shared))
                                left.Add(shared);
                    if (left.Count != parts.Count || Seconds(left) != Seconds(parts))
                        because = because == null ? ship.Name : because + "," + ship.Name;
                    parts = left;
                }
                parts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
                free.AddRange(parts);
                if (because != null && notes != null)
                    notes.Add(Describe(run, parts, because));
            }
            return free;
        }

        /// <summary>
        /// The parts of [<paramref name="fromUT"/>, <paramref name="untilUT"/>] at whose instants the clock may
        /// wait while the ship flies up to <paramref name="mostExtraLaps"/> laps of <paramref name="lapSeconds"/>, by start: every other ship
        /// goes on with whatever it does meanwhile. NaN for a wait of any length, as on a circling orbit: a
        /// ship met again is then never back in time. Pure.
        /// </summary>
        internal List<(double StartUT, double EndUT)> WhereToWait(double fromUT, double untilUT, double lapSeconds, long mostExtraLaps)
        {
            var parts = new List<(double StartUT, double EndUT)> { (fromUT, untilUT) };
            foreach (Ship ship in ships)
            {
                var left = new List<(double StartUT, double EndUT)>();
                foreach ((double StartUT, double EndUT) part in parts)
                    foreach (Free time in ship.FreeTimes)
                    {
                        // Inside the free time by a second: at its ends a ship comes, goes or burns.
                        double start = Math.Max(part.StartUT, time.StartUT + SeamSeconds);
                        double end = Math.Min(part.EndUT, time.EndUT - SeamSeconds);
                        if (end > start && (double.IsNaN(time.LapSeconds)
                                || LapsInPlace(lapSeconds, time.LapSeconds, time.TopSpeed) >= mostExtraLaps))
                            left.Add((start, end));
                    }
                parts = left;
            }
            parts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            return parts;
        }

        /// <summary>The instant of <see cref="WhereToWait"/> nearest to <paramref name="ut"/>, NaN without
        /// one. Pure.</summary>
        internal double WaitNear(double ut, double fromUT, double untilUT, double lapSeconds, long mostExtraLaps)
        {
            double best = double.NaN;
            foreach ((double StartUT, double EndUT) part in WhereToWait(fromUT, untilUT, lapSeconds, mostExtraLaps))
            {
                double near = Math.Max(part.StartUT, Math.Min(ut, part.EndUT));
                if (double.IsNaN(best) || Math.Abs(near - ut) < Math.Abs(best - ut))
                    best = near;
            }
            return best;
        }

        private static double Seconds(List<ReaimLoiterCompressor.LoiterRun> parts)
        {
            double sum = 0.0;
            foreach (ReaimLoiterCompressor.LoiterRun part in parts)
                sum += part.EndUT - part.StartUT;
            return sum;
        }

        private static bool TryShare(
            in ReaimLoiterCompressor.LoiterRun run, in Free time, IReadOnlyList<OrbitSegment> orbits,
            long mostExtraLaps, out ReaimLoiterCompressor.LoiterRun shared)
        {
            shared = run;
            if (time.StartUT > run.StartUT)
                shared.StartUT = OnAnOrbit(time.StartUT, orbits);
            shared.EndUT = Math.Min(run.EndUT, time.EndUT);
            if (!double.IsNaN(time.LapSeconds))
            {
                double laps = LapsInPlace(run.PeriodSeconds, time.LapSeconds, time.TopSpeed);
                // A launch may also add laps, and how many is not known here.
                if (laps < mostExtraLaps)
                    return false;
                // One lap is always flown, so this is the longest stretch that leaves out no more than those.
                shared.EndUT = Math.Min(shared.EndUT, shared.StartUT + (laps + 1.0) * run.PeriodSeconds);
            }
            shared.WholeRevs = shared.StartUT == run.StartUT && shared.EndUT == run.EndUT
                ? run.WholeRevs
                : (long)Math.Floor((shared.EndUT - shared.StartUT) / run.PeriodSeconds + 1e-6);
            return shared.WholeRevs >= 1;
        }

        /// <summary>How many laps of <paramref name="lap"/> seconds a ship with its own lap of
        /// <paramref name="otherLap"/> may skip and still be where it was, within
        /// <see cref="MaxGapMeters"/>. Pure.</summary>
        internal static double LapsInPlace(double lap, double otherLap, double topSpeed)
        {
            double whole = Math.Round(lap / otherLap);
            // Not a number either: a wait of any length.
            if (!(whole >= 1.0))
                return 0.0;
            double metersPerLap = Math.Abs(lap - whole * otherLap) * topSpeed;
            return metersPerLap > 0.0 ? Math.Floor(MaxGapMeters / metersPerLap) : double.PositiveInfinity;
        }

        private static double OnAnOrbit(double ut, IReadOnlyList<OrbitSegment> orbits)
        {
            for (int i = 0; i < orbits.Count; i++)
                if (orbits[i].endUT > ut)
                    return Math.Max(ut, orbits[i].startUT);
            return ut;
        }

        // The stretches a ship goes round one closed orbit, however often its recording was cut there.
        private static void AddOrbits(
            Ship ship, List<int> rows, IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, double lastMeetingUT,
            Func<string, double> gravParameter)
        {
            var orbits = new List<OrbitSegment>();
            foreach (int row in rows)
                for (int i = 0; i < (committed[row].OrbitSegments?.Count ?? 0); i++)
                {
                    OrbitSegment piece = committed[row].OrbitSegments[i];
                    piece.startUT = Math.Max(piece.startUT, windows[row].StartUT);
                    piece.endUT = Math.Min(piece.endUT, windows[row].EndUT);
                    if (piece.endUT > piece.startUT)
                        orbits.Add(piece);
                }
            orbits.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            for (int i = 0; i < orbits.Count;)
            {
                OrbitSegment first = orbits[i];
                int last = i;
                double mu = gravParameter(first.bodyName);
                double lap = ReaimLoiterCompressor.OrbitalPeriod(first.semiMajorAxis, mu);
                while (last + 1 < orbits.Count && IsSameOrbit(orbits[last], orbits[last + 1], mu)
                       && OnlyCoasts(rows, committed, orbits[last].endUT, orbits[last + 1].startUT))
                    last++;
                i = last + 1;
                if (double.IsNaN(lap) || !(first.eccentricity < 1.0))
                    continue;
                double top = Math.Sqrt(mu * (1.0 + first.eccentricity) / (first.semiMajorAxis * (1.0 - first.eccentricity)));
                bool metAgain = lastMeetingUT >= orbits[last].endUT - SeamSeconds;
                ship.FreeTimes.Add(new Free
                {
                    StartUT = first.startUT, EndUT = orbits[last].endUT,
                    LapSeconds = metAgain ? lap : double.NaN, TopSpeed = top
                });
            }
        }

        // True when the second piece goes on where the first leads.
        private static bool IsSameOrbit(in OrbitSegment a, in OrbitSegment b, double mu)
        {
            if (a.bodyName != b.bodyName
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(a, mu, out TwoBodyOrbit before)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(b, mu, out TwoBodyOrbit after))
                return false;
            before.GetStateAtUT(b.startUT, out Vector3d leads, out Vector3d leadsAt);
            after.GetStateAtUT(b.startUT, out Vector3d goesOn, out Vector3d goesOnAt);
            return (leads - goesOn).magnitude <= MaxGapMeters
                && (leadsAt - goesOnAt).magnitude <= ReaimLoiterCompressor.DefaultSameOrbitRelThreshold * leadsAt.magnitude;
        }

        // A lander back from the ground flies the orbit it left again: what it did between the two is not a coast.
        private static bool OnlyCoasts(List<int> rows, IReadOnlyList<Recording> committed, double fromUT, double untilUT)
        {
            if (untilUT - fromUT <= SeamSeconds)
                return true;
            foreach (int row in rows)
                for (int s = 0; s < (committed[row].TrackSections?.Count ?? 0); s++)
                {
                    TrackSection part = committed[row].TrackSections[s];
                    if (part.environment != SegmentEnvironment.ExoBallistic
                        && Math.Min(part.endUT, untilUT) - Math.Max(part.startUT, fromUT) > SeamSeconds)
                        return false;
                }
            return true;
        }

        // The time a ship stands on the ground after its last flight.
        private static void AddStands(
            Ship ship, List<int> rows, IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, double lastFlightUT)
        {
            foreach (int row in rows)
            {
                Recording rec = committed[row];
                double readUntil = windows[row].StartUT;
                for (int s = 0; s < (rec.TrackSections?.Count ?? 0); s++)
                {
                    TrackSection stand = rec.TrackSections[s];
                    readUntil = Math.Max(readUntil, stand.endUT);
                    if (stand.environment == SegmentEnvironment.SurfaceStationary)
                        AddStand(ship, Math.Max(stand.startUT, windows[row].StartUT), Math.Min(stand.endUT, windows[row].EndUT), lastFlightUT);
                }
                // A ship left standing far away keeps one place from there on, and no sections.
                if (!rec.SurfacePos.HasValue)
                    continue;
                if (rec.Points != null && rec.Points.Count > 0)
                    readUntil = Math.Max(readUntil, rec.Points[rec.Points.Count - 1].ut);
                if (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
                    readUntil = Math.Max(readUntil, rec.OrbitSegments[rec.OrbitSegments.Count - 1].endUT);
                AddStand(ship, readUntil, windows[row].EndUT, lastFlightUT);
            }
        }

        private static void AddStand(Ship ship, double from, double until, double lastFlightUT)
        {
            if (!(until > from) || from < lastFlightUT - SeamSeconds)
                return;
            int before = ship.FreeTimes.Count - 1;
            Free time = ship.FreeTimes[before];
            if (before > 0 && time.TopSpeed == 0.0 && from - time.EndUT <= SeamSeconds)
            {
                time.EndUT = Math.Max(time.EndUT, until);
                ship.FreeTimes[before] = time;
            }
            else
                ship.FreeTimes.Add(new Free { StartUT = from, EndUT = until, LapSeconds = double.NaN });
        }

        // When the ship, or what it becomes by a dock or a split, last meets another drawn ship and last flies.
        private static void ReadLaterLife(
            List<int> rows, IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            Dictionary<string, List<int>> vesselOf, IReadOnlyList<BranchPoint> branchPoints,
            out double lastMeetingUT, out double lastFlightUT)
        {
            lastMeetingUT = lastFlightUT = double.NegativeInfinity;
            var seen = new HashSet<int>(rows);
            var next = new Queue<int>(rows);
            while (next.Count > 0)
            {
                int row = next.Dequeue();
                Recording rec = committed[row];
                for (int s = 0; s < (rec.TrackSections?.Count ?? 0); s++)
                {
                    TrackSection part = rec.TrackSections[s];
                    if (part.environment != SegmentEnvironment.SurfaceStationary && part.environment != SegmentEnvironment.SurfaceMobile
                        && part.startUT < windows[row].EndUT)
                        lastFlightUT = Math.Max(lastFlightUT, Math.Min(part.endUT, windows[row].EndUT));
                }
                for (int i = 0; i < (branchPoints?.Count ?? 0); i++)
                {
                    BranchPoint bp = branchPoints[i];
                    if (bp?.ParentRecordingIds == null || !bp.ParentRecordingIds.Contains(rec.RecordingId)
                        || bp.UT > windows[row].EndUT + SeamSeconds)
                        continue;
                    if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board)
                        lastMeetingUT = Math.Max(lastMeetingUT, bp.UT);
                    for (int c = 0; c < (bp.ChildRecordingIds?.Count ?? 0); c++)
                        if (bp.ChildRecordingIds[c] != null && vesselOf.TryGetValue(bp.ChildRecordingIds[c], out List<int> child))
                            foreach (int later in child)
                                if (windows[later].StartUT >= bp.UT - SeamSeconds && seen.Add(later))
                                    next.Enqueue(later);
                }
            }
        }

        /// <summary>The ships and their free times, for the log.</summary>
        public override string ToString()
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var words = new List<string>();
            foreach (Ship ship in ships)
            {
                var times = new List<string>();
                foreach (Free time in ship.FreeTimes)
                    times.Add(time.StartUT.ToString("F0", ic) + ".." + time.EndUT.ToString("F0", ic)
                        + (double.IsNaN(time.LapSeconds) ? "" : " lap=" + time.LapSeconds.ToString("F0", ic)));
                words.Add(ship.Name + " free [" + string.Join("; ", times) + "]");
            }
            return string.Join(", ", words);
        }

        private static string Describe(
            in ReaimLoiterCompressor.LoiterRun run, List<ReaimLoiterCompressor.LoiterRun> parts, string because)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var where = new List<string>();
            foreach (ReaimLoiterCompressor.LoiterRun part in parts)
                where.Add(part.StartUT.ToString("F0", ic) + ".." + part.EndUT.ToString("F0", ic) + " laps=" + part.WholeRevs.ToString(ic));
            return $"laps round {run.BodyName} {run.StartUT.ToString("F0", ic)}..{run.EndUT.ToString("F0", ic)} " +
                $"laps={run.WholeRevs.ToString(ic)} may change only in [{string.Join("; ", where)}] beside {because}";
        }
    }
}
