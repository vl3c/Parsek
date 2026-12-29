using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Every flight of every rival that this PC can draw, beside the own recordings and never among
    /// them (design 15.5). It is built whole from what the PC keeps of the rivals and never changed: a
    /// new share makes a new store. An own save can hold the same recording ids as a rival's (a save was
    /// copied), so a flight is only ever named by player and recording together.
    /// </summary>
    internal sealed class RivalStore
    {
        /// <summary>The standing's row names a mission the standing does not list.</summary>
        internal const string KeptOutNoTree = "no-tree";
        /// <summary>The mission's file is not on this PC yet.</summary>
        internal const string KeptOutTreeOnItsWay = "tree-on-its-way";
        /// <summary>The trajectory or the ghost is not on this PC yet.</summary>
        internal const string KeptOutFilesOnTheirWay = "files-on-their-way";
        internal const string KeptOutTooMuch = "too-much";
        /// <summary>Followed by why the mission's file could not be read from the disk.</summary>
        internal const string KeptOutTreePrefix = "tree:";

        /// <summary>
        /// The most bytes of one rival's mission files that are read at a scene load. A real mission's file
        /// has some kilobytes per flight; a made-up standing could name ten thousand files of 16 MiB.
        /// </summary>
        internal const int MaxTreeBytesPerRival = 2 * StandingCodec.MaxBytes;

        /// <summary>
        /// The most leftovers of one rival. Each is a vessel of stock's on the map with no file opened for it,
        /// so nothing else would stop a made-up standing.
        /// </summary>
        internal const int MaxLeftoversPerRival = 300;
        internal const string NotLeftTooMany = "too-many";

        private readonly List<RivalFlight> flights = new List<RivalFlight>();
        private readonly Dictionary<RivalFlight, RivalPayloadPaths> paths = new Dictionary<RivalFlight, RivalPayloadPaths>();
        private readonly Dictionary<string, StandingLook> looks = new Dictionary<string, StandingLook>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> keptOut = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> notLeft = new SortedDictionary<string, int>(StringComparer.Ordinal);
        /// <summary>
        /// The most ships of one rival that fly again and again: each is a vessel of stock's on the map in every
        /// scene, whatever the date.
        /// </summary>
        internal const int MaxLoopShipsPerRival = 300;
        /// <summary>
        /// The most parts and orbits of one rival's listed loops that are looked at in a scene load. The largest committed loop has some
        /// hundreds; a made-up standing has room for hundreds of thousands.
        /// </summary>
        internal const int MaxLoopWorkPerRival = 50000;
        internal const string NotLoopedNoFlight = "no-flight";
        /// <summary>A launch flies an orbit this install cannot: round a body it lacks, or past what stock computes with.</summary>
        internal const string NotLoopedOrbit = "orbit";
        internal const string NotLoopedUnplayable = "unplayable";

        private readonly List<RivalLoopShip> loopShips = new List<RivalLoopShip>();
        private readonly SortedDictionary<string, int> notLooped = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private readonly List<RivalFlag> flags = new List<RivalFlag>();
        private readonly SortedDictionary<string, int> notPlanted = new SortedDictionary<string, int>(StringComparer.Ordinal);

        private RivalStore()
        {
        }

        /// <summary>For the in-game cells: one rival's flights made there, their payloads attached already.</summary>
        internal static RivalStore ForTesting(string playerId, StandingLook look, IEnumerable<RivalFlight> made,
            IEnumerable<RivalFlag> planted = null, IEnumerable<RivalLoopShip> loops = null)
        {
            var store = new RivalStore();
            if (loops != null)
                store.loopShips.AddRange(loops);
            store.looks[playerId] = look;
            store.flights.AddRange(made);
            if (planted != null)
                store.flags.AddRange(planted);
            return store;
        }

        /// <summary>
        /// By player id, then start, then recording id: the same on every load, so an index means the same
        /// flight for as long as the store lives. One that this install cannot play is among them, with
        /// its reason.
        /// </summary>
        internal IReadOnlyList<RivalFlight> Flights => flights;

        /// <summary>The ships the rivals fly again and again, each with the flight it is one more of.</summary>
        internal IReadOnlyList<RivalLoopShip> LoopShips => loopShips;

        /// <summary>The flags the rivals planted, whether or not the flight they were planted on is here.</summary>
        internal IReadOnlyList<RivalFlag> Flags => flags;

        /// <summary>The name and look of every rival with a standing in effect, by player id.</summary>
        internal IReadOnlyDictionary<string, StandingLook> Looks => looks;

        /// <summary>The files <see cref="RivalFlightLoader.TryLoadPayload"/> asks for.</summary>
        internal RivalPayloadPaths PathsOf(RivalFlight flight)
        {
            return paths[flight];
        }

        /// <summary>
        /// Reads the mission files of the standings in effect and lists the folders of the flights' files;
        /// no trajectory and no ghost is opened. A flight whose files are not all here is left out
        /// until the next build.
        /// </summary>
        /// <param name="verdicts">One per rival (<see cref="RivalCache.ReadVerdicts"/>).</param>
        /// <param name="folder">The save's race directory, which the verdicts were read from.</param>
        /// <param name="bodies">The install's bodies (<see cref="CoastBridgePlayback.LiveBodies"/>).</param>
        /// <param name="calendar">The race's, for the dates on the plaques.</param>
        internal static RivalStore Build(IReadOnlyList<RivalStandingVerdict> verdicts, IRaceFolder folder,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, GameCalendar calendar)
        {
            Stopwatch clock = Stopwatch.StartNew();
            var store = new RivalStore();
            foreach (RivalStandingVerdict verdict in verdicts)
                if (verdict.Shared != null)
                    store.Add(verdict, folder, bodies, calendar);
            store.flights.Sort(Order);
            foreach (RivalStandingVerdict verdict in verdicts)
                if (verdict.Shared != null)
                    store.AddLoops(verdict.PlayerId, verdict.Shared, bodies);

            int unplayable = 0, leftovers = 0;
            foreach (RivalFlight flight in store.flights)
            {
                if (!flight.Playable)
                    unplayable++;
                if (flight.Header.LeftoverUntilUT.HasValue)
                    leftovers++;
            }
            var line = string.Format(CultureInfo.InvariantCulture, "built rivals={0} flights={1} unplayable={2} ms={3:F1} leftovers={4} flags={5}",
                verdicts.Count, store.flights.Count, unplayable, clock.Elapsed.TotalMilliseconds, leftovers, store.flags.Count);
            foreach (KeyValuePair<string, int> reason in store.notLeft)
                line += string.Format(CultureInfo.InvariantCulture, " notLeft[{0}]={1}", reason.Key, reason.Value);
            foreach (KeyValuePair<string, int> reason in store.notPlanted)
                line += string.Format(CultureInfo.InvariantCulture, " notPlanted[{0}]={1}", reason.Key, reason.Value);
            if (store.loopShips.Count > 0)
                line += string.Format(CultureInfo.InvariantCulture, " loopShips={0}", store.loopShips.Count);
            foreach (KeyValuePair<string, int> reason in store.notLooped)
                line += string.Format(CultureInfo.InvariantCulture, " notLooped[{0}]={1}", reason.Key, reason.Value);
            foreach (KeyValuePair<string, int> reason in store.keptOut)
                line += string.Format(CultureInfo.InvariantCulture, " keptOut[{0}]={1}", reason.Key, reason.Value);
            ParsekLog.Info(RivalFlightLoader.StoreLogTag, line);
            return store;
        }

        private void Add(RivalStandingVerdict verdict, IRaceFolder folder, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            GameCalendar calendar)
        {
            Standing standing = verdict.Shared;
            looks[verdict.PlayerId] = standing.Look;
            flags.AddRange(RivalFlag.Read(verdict.PlayerId, standing.Look.DisplayName, standing.Flags, bodies, calendar,
                reason => Count(notPlanted, reason, 1)));
            RivalPayloadFiles here = RivalPayloadFiles.List(folder, verdict.CacheDir);
            var waiting = new Dictionary<string, Dictionary<string, StandingRecording>>(StringComparer.Ordinal);
            foreach (StandingRecording row in standing.Recordings)
            {
                if (!waiting.TryGetValue(row.TreeId, out Dictionary<string, StandingRecording> rows))
                    waiting[row.TreeId] = rows = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
                rows[row.Id] = row;
            }
            var leftovers = new Dictionary<string, StandingLeftover>(StringComparer.Ordinal);
            foreach (StandingLeftover leftover in standing.Leftovers)
                leftovers[leftover.RecordingId] = leftover;
            int bytesLeft = MaxTreeBytesPerRival;
            int leftoversLeft = MaxLeftoversPerRival;
            foreach (StandingTree tree in standing.Trees)
            {
                if (!waiting.TryGetValue(tree.Id, out Dictionary<string, StandingRecording> rows))
                    continue;
                waiting.Remove(tree.Id);
                if (!here.HasTree(tree))
                {
                    KeepOut(KeptOutTreeOnItsWay, rows.Count);
                    continue;
                }
                string file = RacePaths.RivalTrees(verdict.CacheDir) + "/" + RivalPayloadFiles.NameOf(tree);
                if (!folder.TryRead(file, Math.Min(bytesLeft, StandingCodec.MaxBytes), out byte[] bytes, out string reason))
                {
                    KeepOut(reason == RaceReadReasons.TooLarge ? KeptOutTooMuch : KeptOutTreePrefix + reason, rows.Count);
                    continue;
                }
                bytesLeft -= bytes.Length;
                RivalFlightLoader.TryReadHeaders(bytes, standing, tree, bodies, out List<RivalFlightHeader> headers, out _);
                RivalPauses.Find(headers);
                foreach (RivalFlightHeader read in headers)
                {
                    RivalFlightHeader header = read;
                    if (leftovers.TryGetValue(header.RecordingId, out StandingLeftover leftover))
                    {
                        string dropped = NotLeftTooMany;
                        if (leftoversLeft > 0 && RivalLeftover.TryAdd(ref header, leftover, bodies, out dropped, headers))
                            leftoversLeft--;
                        else
                            Count(notLeft, dropped, 1);
                    }
                    Add(header, rows[header.RecordingId], verdict.CacheDir, here, folder);
                }
            }
            foreach (Dictionary<string, StandingRecording> rows in waiting.Values)
                KeepOut(KeptOutNoTree, rows.Count);
        }

        // A mission's loops are rows of their own dates, so a recording has one ship however often its loop was changed,
        // or as many as fly the loop at the same time.
        private void AddLoops(string playerId, Standing standing, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            foreach (string reason in standing.LoopsPassedOver)
                Count(notLooped, reason, 1);
            if (standing.Loops.Count == 0)
                return;
            var flown = new Dictionary<string, RivalFlight>(StringComparer.Ordinal);
            foreach (RivalFlight flight in flights)
                if (flight.Header.PlayerId == playerId)
                    flown[flight.Header.RecordingId] = flight;
            var ships = new Dictionary<string, RivalLoopShip>(StringComparer.Ordinal);
            int workLeft = MaxLoopWorkPerRival;
            // At the limit a loop that has ended gives way to one that flies.
            foreach (StandingLoop loop in standing.Loops.OrderByDescending(l => l.UntilUT ?? double.PositiveInfinity))
            {
                if (loop.IsListed)
                {
                    string whyNot = WhyNotFlown(loop, bodies, ref workLeft);
                    if (whyNot != null)
                    {
                        Count(notLooped, whyNot, 1);
                        continue;
                    }
                    foreach (string id in loop.LoopWays.SelectMany(w => w.Ships).Select(s => s.RecordingId).Distinct())
                        ShipOf(id, loop.Number)?.AddListed(loop);
                    continue;
                }
                foreach (StandingLoopShip row in loop.Ships)
                {
                    RivalLoopShip ship = ShipOf(row.RecordingId);
                    ship?.Add(loop, row, row.DrawnUntilUT > row.EndUT
                        ? RivalLeftover.DrawnOnUntilUT(ship.AsFlown.Header, row.DrawnUntilUT, bodies) : row.DrawnUntilUT);
                }
            }

            RivalLoopShip ShipOf(string recordingId, int number = 0)
            {
                string key = StandingLoop.KeyOf(recordingId, number);
                if (ships.TryGetValue(key, out RivalLoopShip ship))
                    return ship;
                string without = !flown.TryGetValue(recordingId, out RivalFlight flight) ? NotLoopedNoFlight
                    : !flight.Playable ? NotLoopedUnplayable
                    : ships.Count == MaxLoopShipsPerRival ? NotLeftTooMany : null;
                if (without != null)
                {
                    Count(notLooped, without, 1);
                    return null;
                }
                ships[key] = ship = new RivalLoopShip(flight, number);
                loopShips.Add(ship);
                return ship;
            }
        }

        // The orbits of the recordings are looked at when their files are opened; these come with the standing. Null when all can
        // be flown, else why not. Each part is looked at once and each orbit once: the parts of an orbit ask it for a stretch of
        // time together, whose ends decide (StockOrbitLimits).
        private static string WhyNotFlown(StandingLoop loop, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, ref int workLeft)
        {
            var asked = new List<RivalUtWindow>[loop.LoopWays.Count];
            foreach (StandingLoopLaunch launch in loop.Launches)
            {
                List<RivalUtWindow> dates = asked[launch.Way];
                if (dates == null)
                {
                    workLeft -= loop.LoopWays[launch.Way].Ships.Sum(s => s.Parts.Count);
                    if (workLeft < 0)
                        return NotLeftTooMany;
                    asked[launch.Way] = dates = DatesOfOrbits(loop.LoopWays[launch.Way]);
                    if (!loop.LoopWays[launch.Way].Ships.All(s => CanSolveThen(s, bodies)))
                        return NotLoopedOrbit;
                }
                workLeft -= dates.Count;
                if (workLeft < 0)
                    return NotLeftTooMany;
                for (int i = 0; i < dates.Count; i++)
                {
                    // Named by no part.
                    if (dates[i].EndUT < dates[i].StartUT)
                        continue;
                    OrbitSegment orbit = launch.Orbits[i];
                    orbit.startUT = dates[i].StartUT;
                    orbit.endUT = dates[i].EndUT;
                    UnrecordedCoastBridge.BridgeBody? body = bodies(orbit.bodyName);
                    if (!body.HasValue || !StockOrbitLimits.CanSolve(orbit, body.Value.Rotation.GravParameter))
                        return NotLoopedOrbit;
                }
                // Where a station is, which the launch asks for at its own dates.
                foreach (StandingLoopWayShip ship in loop.LoopWays[launch.Way].Ships)
                {
                    workLeft -= ship.Besides.Count;
                    if (workLeft < 0)
                        return NotLeftTooMany;
                    foreach (StandingLoopBeside beside in ship.Besides)
                    {
                        OrbitSegment station = launch.Orbits[beside.Orbit];
                        station.startUT = launch.UT;
                        station.endUT = launch.UT + ship.Parts[ship.Parts.Count - 1].UntilSeconds;
                        UnrecordedCoastBridge.BridgeBody? round = bodies(station.bodyName);
                        if (!round.HasValue || !StockOrbitLimits.CanSolve(station, round.Value.Rotation.GravParameter)
                            || (beside.Then.HasValue && beside.Then.Value.bodyName != station.bodyName))
                            return NotLoopedOrbit;
                    }
                }
            }
            return null;
        }

        // Where the station was as the ship was recorded, which is asked at the recorded dates.
        private static bool CanSolveThen(StandingLoopWayShip ship, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            foreach (StandingLoopBeside beside in ship.Besides)
            {
                if (!beside.Then.HasValue)
                    continue;
                OrbitSegment then = beside.Then.Value;
                then.startUT = ship.Parts.Min(p => p.RecordedUT);
                then.endUT = ship.Parts.Max(p => p.RecordedUT + p.Seconds);
                UnrecordedCoastBridge.BridgeBody? body = bodies(then.bodyName);
                if (!body.HasValue || !StockOrbitLimits.CanSolve(then, body.Value.Rotation.GravParameter))
                    return false;
            }
            return true;
        }

        private static List<RivalUtWindow> DatesOfOrbits(StandingLoopWay way)
        {
            var dates = new List<RivalUtWindow>();
            foreach (StandingLoopWayShip ship in way.Ships)
                foreach (StandingLoopPart part in ship.Parts)
                {
                    while (dates.Count <= part.Orbit)
                        dates.Add(new RivalUtWindow { StartUT = double.PositiveInfinity, EndUT = double.NegativeInfinity });
                    if (part.Orbit >= 0)
                        dates[part.Orbit] = new RivalUtWindow
                        {
                            StartUT = Math.Min(dates[part.Orbit].StartUT, part.RecordedUT), EndUT = Math.Max(dates[part.Orbit].EndUT, part.RecordedUT + part.Seconds),
                        };
                }
            return dates;
        }

        private void Add(RivalFlightHeader header, StandingRecording row, string cacheDir, RivalPayloadFiles here, IRaceFolder folder)
        {
            // One that cannot be played needs no files.
            if (header.Playable && !(here.HasTrajectory(row) && here.HasGhost(row)))
            {
                KeepOut(KeptOutFilesOnTheirWay, 1);
                return;
            }
            var flight = new RivalFlight(header);
            string payload = RacePaths.RivalPayload(cacheDir) + "/";
            flights.Add(flight);
            paths[flight] = new RivalPayloadPaths
            {
                TrajectoryPath = folder.PathOf(payload + RivalPayloadFiles.TrajectoryOf(row)),
                GhostPath = row.Ghost != null ? folder.PathOf(payload + RivalPayloadFiles.GhostOf(row)) : null,
            };
        }

        private void KeepOut(string reason, int count)
        {
            Count(keptOut, reason, count);
        }

        private static void Count(SortedDictionary<string, int> counts, string reason, int count)
        {
            counts.TryGetValue(reason, out int before);
            counts[reason] = before + count;
        }

        private static int Order(RivalFlight a, RivalFlight b)
        {
            int order = string.CompareOrdinal(a.Header.PlayerId, b.Header.PlayerId);
            if (order == 0)
                order = a.Header.StartUT.CompareTo(b.Header.StartUT);
            return order != 0 ? order : string.CompareOrdinal(a.Header.RecordingId, b.Header.RecordingId);
        }
    }
}
