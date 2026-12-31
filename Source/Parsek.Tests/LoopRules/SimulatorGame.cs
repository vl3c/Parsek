using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// What the game itself does with one numbered example of the supply route simulator, written for the page's "Today's game"
    /// (<c>tools/route-simulator/src/game.json</c>): the example's own flight is forged, looped or made a route, and its launches
    /// are played by <see cref="RuleAudit"/>. Nothing here knows a timing rule. The stations stand at the page's heights and
    /// level, as the page has them; a base stands where the flight comes down when the page's place needs another way in.
    /// </summary>
    internal static partial class SimulatorGame
    {
        /// <summary>How many launches the page has, how many of them with the way they fly, how many the test plays again, and of how
        /// many it reads only the start: each launch of a flight past other planets takes a search of its own.</summary>
        internal const int Listed = 12, Drawn = 5, Checked = 3, Timed = 6;

        internal sealed class Example
        {
            internal string Name, Flight;
            /// <summary>The planets it is flown among; stock's when nothing is said.</summary>
            internal Func<LoopWorld> World = () => LoopWorld.Stock();
            /// <summary>Of the page's stations, metres, in order; NaN: as forged.</summary>
            internal double[] Heights = new double[0];
            internal Func<Stop[]> Stops;

            internal string Key(bool route) => Name + (route ? " | route" : " | loop");
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop St(string body, double km) => Stop.Station(body, body, km * 1e3);
        private static Stop Base(string body) => Stop.AtBase(body + " Base", body);
        private static Example Among(Func<LoopWorld> world, string name, params Func<Stop>[] stops)
            => new Example { Name = name, World = world, Stops = () => stops.Select(s => s()).ToArray() };
        private static Example Outer(string name, params Func<Stop>[] stops) => Among(() => OuterPlanetsTable.World(), name, stops);
        private static Example Larger(string name, params Func<Stop>[] stops) => Among(() => RescaledTable.World(RescaledTable.TwoAndAHalf), name + ", 2.5x", stops);
        private static Example Jnsq(string name, params Func<Stop>[] stops) => Among(() => JnsqTable.World(), name + ", JNSQ", stops);

        private static readonly Example[] OtherSystems =
        {
            Outer("KSC to Sarnus station", Pad, () => St("Sarnus", 2000)),
            Outer("KSC straight to Tekto base, without an orbit", Pad, () => Base("Tekto")),
            Outer("KSC, Slate station, Eeloo base", Pad, () => St("Slate", 25), () => Base("Eeloo")),
            Outer("Jool station to Eeloo base", () => St("Jool", 3000), () => Base("Eeloo")),
            Outer("KSC to Tal station", Pad, () => St("Tal", 8)),
            // Polta base to Priax base has none: the forge finds no way from one to the other ("too slow to leave Polta").
            Outer("KSC straight to Thatmo base, without an orbit", Pad, () => Base("Thatmo")),
            Outer("Neidon station to Thatmo station", () => St("Neidon", 310), () => St("Thatmo", 45)),
            Outer("KSC, Nissee station and back", Pad, () => St("Nissee", 10), () => Stop.Ground("Kerbin")),
            Outer("Karen station to Plock base", () => St("Karen", 15), () => Base("Plock")),
            Outer("KSC to Plock station", Pad, () => St("Plock", 20)),
            Outer("Urlum station to Neidon station", () => St("Urlum", 380), () => St("Neidon", 310)),
            Outer("Hale station to Ovok station", () => St("Hale", 5), () => St("Ovok", 8)),
            Larger("KSC to Mun base", Pad, () => Base("Mun")),
            Larger("KSC, Minmus station, Minmus base", Pad, () => St("Minmus", 30), () => Base("Minmus")),
            Larger("KSC to Duna base", Pad, () => Base("Duna")),
            Larger("Kerbin station to Duna station", () => St("Kerbin", 200), () => St("Duna", 80)),
            Larger("KSC to Gilly base", Pad, () => Base("Gilly")),
            Jnsq("KSC to Mun base", Pad, () => Base("Mun")),
            Jnsq("KSC, Minmus station, Minmus base", Pad, () => St("Minmus", 20), () => Base("Minmus")),
            Jnsq("KSC to Duna base", Pad, () => Base("Duna")),
            Jnsq("KSC to Gilly base", Pad, () => Base("Gilly")),
            Jnsq("KSC to Edna station", Pad, () => St("Edna", 20)),
            Jnsq("KSC to Huygen base", Pad, () => Base("Huygen")),
        };

        internal static IEnumerable<Example> Examples()
            => SimulatorExamplesTests.FlownExamples().Select(e => new Example
            {
                Name = e.Name, Flight = e.Flight, Heights = e.Heights, Stops = ForgedFlights.Get(e.Flight).Stops,
            }).Concat(OtherSystems);

        /// <summary>One example as a loop or as a route: two JSON texts, what happens and the ways it flies. The first has
        /// <c>from</c>, when the recorded flight ends and the replay is switched on; <c>stops</c>, <see cref="StopsOf"/>;
        /// <c>parts</c>, the parts that <c>flown</c> (the recorded flight) and every launch are made of, <see cref="Phase"/>;
        /// <c>ships</c>, how many are under way at once; <c>starts</c>, when the clock of each of the first <see cref="Listed"/> launches starts
        /// (for the test, which plays only the first ones again); and <c>launches</c>, each [leaves, delivers, [part, start, part, start, ...
        /// end], what goes wrong]. The times of a launch count from when it leaves.</summary>
        internal static (string Launches, string Ways) Write(Example e, bool route, int launches, bool ways)
            => Write(e, route, launches, ways ? Listed : Timed, ways ? Drawn : 0);

        /// <summary>The same for so many <paramref name="launches"/>, starts and launches with the way they fly.</summary>
        private static (string Launches, string Ways) Write(Example e, bool route, int launches, int starts, int drawn)
        {
            LoopFlight.ResetProduct();
            using (LoopWorld world = e.World())
            {
                ForgedFlight f = Forge(world, e);
                LoopFlight l = ForgedFlights.Play(world, f, route);
                var parts = new List<string>();
                double leaves = LeavesUT(f), from = l.NowUT;
                string flown = Parts(Phases(world, f, leaves, ut => (ut, ut), new AuditWait[0]), leaves, parts), stops = string.Join(",", StopsOf(world, f));
                string Text(string rest) => "{\"from\":" + N(from) + ",\"stops\":[" + stops + "],\"flown\":" + flown
                    + ",\"parts\":{" + string.Join(",", parts.Select((p, i) => "\"" + Letters(i) + "\":" + p)) + "}," + rest + "}";
                if (l.Refusal != null)
                    return (Text("\"refused\":\"" + l.Refusal.Replace("\"", "'").Trim() + "\""), "[]");
                var told = new List<string>();
                var drawnWays = new List<string>();
                foreach (Flown t in Launches(l, launches, drawn > 0))
                {
                    List<Phase> phases = Phases(world, f, t.Leaves, t.When, t.Launch.Waits);
                    told.Add("[" + N(t.Leaves) + "," + N(t.Delivers - t.Leaves) + "," + Parts(phases, t.Leaves, parts) + ",[" + string.Join(",", Misses(world, t, phases)) + "]]");
                    if (drawnWays.Count < drawn)
                        drawnWays.Add("[" + string.Join(",", phases.Select(p => Way(world, t, p))) + "]");
                }
                return (Text("\"ships\":" + l.Ships + ",\"starts\":[" + string.Join(",", Starts(l, starts, drawn > 0).Select(N)) + "],\"launches\":[" + string.Join(",", told) + "]"), "[" + string.Join(",", drawnWays) + "]");
            }
        }

        /// <summary>When the launches of a made-up flight start, as the log of the game counts it (with the minute on the ground
        /// before a liftoff), and when they deliver, found as the page's are.</summary>
        internal static List<(double Starts, double Delivers)> Times(string flight, bool route, int launches)
        {
            LoopFlight.ResetProduct();
            using (LoopWorld world = LoopWorld.Stock())
                return Launches(ForgedFlights.Play(world, flight, route), launches, true).Select(t => (t.Launch.LaunchUT, t.Delivers)).ToList();
        }

        // A flight that ends on Kerbin's ground docks at a depot there (owner, 2026-12-25).
        private static bool EndsAtTheDepot(Stop[] stops)
            => stops[stops.Length - 1].Kind == StopKind.Ground && stops[stops.Length - 1].Body == "Kerbin";

        internal static ForgedFlight Forge(LoopWorld world, Example e)
        {
            // Not every way home comes down at the Space Center: then the depot stands elsewhere on Kerbin. And not every one can be
            // flown to a level station: then it stands in the plane the ship comes in on.
            bool depot = EndsAtTheDepot(e.Stops());
            // The times a trip is flown at (Stop.On) are those of the tilted stations: level ones may need others.
            foreach ((bool home, bool level, bool timed) in new[]
                { (true, true, true), (true, true, false), (true, false, true), (false, true, true), (false, true, false), (false, false, true) }.Skip(depot ? 0 : 3))
            {
                Stop[] stops = e.Stops();
                if (!timed && stops.All(s => s.Times == null))
                    continue;
                foreach (Stop s in stops.Where(_ => !timed))
                    s.Times = null;
                if (depot) stops[stops.Length - 1] = home ? Stop.AtBase("KSC depot", "Kerbin", -0.0972, -74.5577) : Stop.AtBase("KSC depot", "Kerbin");
                List<Stop> stations = stops.Where(s => s.Kind == StopKind.Station && s.Body != null).ToList();
                for (int k = 0; k < stations.Count; k++)
                {
                    if (level && stations[k].Body != "Sun") stations[k].IncDeg = 0.0;
                    if (k < e.Heights.Length && !double.IsNaN(e.Heights[k])) stations[k].Altitude = e.Heights[k];
                }
                ForgedFlight f;
                try
                {
                    f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
                }
                catch (InvalidOperationException) when (home || level)
                {
                    continue;
                }
                f.Name = e.Flight ?? e.Name;
                ForgedFlights.Entry entry = e.Flight != null ? ForgedFlights.Get(e.Flight) : null;
                if (entry != null && entry.LanderStop > 0) MotherShip.Part(f, stops, entry.LanderStop, entry.ReleaseShare);
                return f;
            }
            return null;
        }

        // The undock when it starts at a station or a base, else the liftoff.
        private static double LeavesUT(ForgedFlight f)
            => f.Itinerary.First(e => e.Kind == (f.Itinerary[0].Kind == ForgedEventKind.Dock ? ForgedEventKind.Undock : ForgedEventKind.Liftoff)
                || e.Kind == ForgedEventKind.Undock).UT;

        // Where the ship stops, in order: [body, 1, latitude, longitude, degrees at UT 0, seconds a turn] on the ground, [body, 0,
        // km up, degrees at UT 0, seconds a lap] in orbit. The degrees are those of the sky, seen from the north.
        private static IEnumerable<string> StopsOf(LoopWorld world, ForgedFlight f)
        {
            double Deg(Vector3d at, double ut, double turn) => ((Math.Atan2(at.y, at.x) * 180.0 / Math.PI - 360.0 * (ut / turn % 1.0)) % 360.0 + 360.0) % 360.0;
            string Ground(string body, double lat, double lon)
                => Json(body, 1, lat, lon, Deg(world.SurfaceOffset(body, lat, lon, 0.0, 0.0), 0.0, 1.0), world[body].rotationPeriod);

            ForgedEvent? landed = null;
            for (int k = 0; k < f.Itinerary.Count; k++)
            {
                ForgedEvent e = f.Itinerary[k];
                if (e.Kind == ForgedEventKind.Dock)
                {
                    ForgedStation s = f.Stations.First(x => x.Pid == e.StationPid);
                    landed = null;
                    if (s.OnGround)
                        yield return Ground(s.Body, s.Lat, s.Lon);
                    else
                    {
                        Vector3d at = s.At(e.UT);
                        yield return Json(s.Body, 0, (at.magnitude - world.Row(s.Body).Radius) / 1e3, Deg(at, e.UT, s.Conic.Period), s.Conic.Period);
                    }
                }
                else if (e.Kind == ForgedEventKind.Landing)
                    landed = e;
                else if (e.Kind == ForgedEventKind.Liftoff || e.Kind == ForgedEventKind.End)
                {
                    // The launch place, or a landing with no dock after it.
                    if (e.Kind == ForgedEventKind.Liftoff && k == 0)
                        landed = e;
                    if (landed.HasValue)
                        yield return Ground(landed.Value.Body, landed.Value.Lat, landed.Value.Lon);
                    landed = null;
                }
            }
        }

        // ------------------------------------------------------------------ the launches

        private sealed class Flown
        {
            internal RuleAudit.Film Film;
            /// <summary>Of a flight whose mother ship waits in orbit: the lander, which is the ship while it is let go.</summary>
            internal RuleAudit.Film Lander;
            internal AuditLaunch Launch;
            internal double Leaves, Delivers;

            /// <summary>Where the ship is that the parts of the flight are about.</summary>
            internal bool Where(double live, out ProbeGhost ghost)
                => Lander != null && Lander.Where(Launch.Cycle, live, out ghost) || Film.Where(Launch.Cycle, live, out ghost);

            internal (double First, double Last)? When(double recorded)
            {
                if (Film.When(Launch.Cycle, recorded, out double first, out double last))
                    return (first, last);
                // Docked beside the real station it has no recording of its own: then the undock is when the audit saw it leave.
                AuditRow row = Film.Result.Rows.Find(r => r.Launch == Launch.Cycle && r.Event.Kind == LoopEventKind.Undock
                    && Math.Abs(r.Event.UT - recorded) < 1.0 && !double.IsNaN(r.LiveUT));
                return row != null ? (row.LiveUT, row.LiveUT) : ((double, double)?)null;
            }
        }

        // The ships leave in turn, so the first launches are those of the first ships. A check asks no more of them than two to spare:
        // a flight with 20 ships would be searched 20 times for three launches. The file is written from all ships, so a check that
        // asked too few reds.
        private static IEnumerable<int> Asked(LoopFlight l, int count, bool everyShip)
            => Enumerable.Range(0, everyShip ? l.Ships : Math.Min(l.Ships, count + 2));

        // When the clock of each of the first launches starts, of all ships together.
        private static IEnumerable<double> Starts(LoopFlight l, int count, bool everyShip)
            => Asked(l, count, everyShip).SelectMany(s => LaunchTable.First((s == 0 ? l : l.FurtherShip(s)).Unit, count / l.Ships + 1, double.NegativeInfinity))
                .Select(x => x.UT).OrderBy(x => x).Take(count);

        // Of all ships of the flight together, in the order they leave.
        private static List<Flown> Launches(LoopFlight l, int count, bool everyShip)
        {
            var all = new List<Flown>();
            string lander = l.Committed.Where(r => r.VesselPersistentId == MotherShip.LanderPid).OrderBy(r => r.StartUT).FirstOrDefault()?.RecordingId;
            foreach (int ship in Asked(l, count, everyShip))
            {
                LoopFlight of = ship == 0 ? l : l.FurtherShip(ship);
                RuleAudit.Film film = RuleAudit.Play(of, count / l.Ships + 1), alone = null;
                if (lander != null)
                {
                    of.AuditedShip = lander;
                    alone = RuleAudit.Play(of, count / l.Ships + 1);
                    of.AuditedShip = null;
                }
                foreach (AuditLaunch launch in film.Result.Launches.Where(x => x.Reason == null))
                {
                    List<AuditRow> rows = film.Result.Rows.Where(r => r.Launch == launch.Cycle && !double.IsNaN(r.LiveUT)).ToList();
                    AuditRow leaves = rows.FirstOrDefault(r => r.Event.Kind == LoopEventKind.Liftoff || r.Event.Kind == LoopEventKind.Undock);
                    AuditRow there = rows.LastOrDefault(r => r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Landing
                        && rows.TrueForAll(x => x.Event.UT <= r.Event.UT || x.Event.Kind == LoopEventKind.End));
                    all.Add(new Flown
                    {
                        Film = film, Lander = alone, Launch = launch, Leaves = leaves?.LiveUT ?? launch.LaunchUT, Delivers = there?.LiveUT ?? launch.EndUT,
                    });
                }
            }
            return all.OrderBy(t => t.Leaves).Take(count).ToList();
        }

        // What a viewer would see go wrong: [what, metres] of a dock or a place on the ground it is not at, ["into" or "out", degrees,
        // radii of the space] of the edge of a body's space, ["flash", metres] where the ship is drawn elsewhere for a frame at such an
        // edge, ["hidden", seconds] where it is not drawn. After the first word always the body and when.
        private static IEnumerable<string> Misses(LoopWorld world, Flown t, List<Phase> phases)
        {
            string Told(string what, string body, double at, string sizes) => "[\"" + what + "\",\"" + body + "\"," + N(at - t.Leaves) + "," + sizes + "]";
            foreach (AuditRow r in t.Film.Result.Rows.Where(r => r.Launch == t.Launch.Cycle && !double.IsNaN(r.LiveUT)))
            {
                bool edge = r.Event.Kind == LoopEventKind.Edge;
                if (edge && r.Reason == null && (r.CornerDeg > 5.0 || r.SphereFraction > 0.05 || r.MissMeters > 1000.0))
                    yield return Told(r.Event.Entering ? "into" : "out", r.Event.Body, r.LiveUT, N(r.CornerDeg) + "," + G(r.SphereFraction, 2));
                else if (!edge && r.Reason == null && r.MissMeters > 1000.0)
                    yield return Told(r.Event.Kind.ToString().ToLowerInvariant(), r.Event.Body, r.LiveUT, G(r.MissMeters, 3));
                double flash = edge ? Flash(world, t, r) : 0.0;
                if (flash > 5000.0)
                    yield return Told("flash", r.Event.Body, r.LiveUT, G(flash, 2));
            }
            foreach ((Phase of, double from, double to) in Hidden(t, phases))
                yield return Told("hidden", of.Body, from, N(to - from));
        }

        // How far from its way the ship is drawn within a physics frame of an edge, in metres.
        private static double Flash(LoopWorld world, Flown t, AuditRow edge)
        {
            const double Beside = 0.2;
            Vector3d? Place(double live) => t.Where(live, out ProbeGhost g) ? g.Pos - world.BodyPos(edge.Event.Body, live) : (Vector3d?)null;
            Vector3d? before = Place(edge.LiveUT - Beside), after = Place(edge.LiveUT + Beside);
            return before == null || after == null ? 0.0 : new[] { 0.005, 0.01, 0.015 }.Select(d => Place(edge.LiveUT + d)).Where(p => p != null)
                .Select(p => Math.Min((p.Value - before.Value).magnitude, (p.Value - after.Value).magnitude)).DefaultIfEmpty(0.0).Max();
        }

        // Where the ship is not drawn for two seconds and more, within one part.
        private static IEnumerable<(Phase Of, double From, double To)> Hidden(Flown t, List<Phase> phases)
        {
            const int Looks = 24;
            bool Drawn(double live) => t.Where(live, out _);
            foreach (Phase p in phases)
            {
                double lasts = p.To - p.From, near = 0.3, from = double.NaN, was = p.From;
                List<double> looks = Enumerable.Range(1, Looks - 1).Select(k => p.From + lasts * k / Looks)
                    .Concat(new[] { near, 1.0, 10.0, 100.0 }.SelectMany(d => new[] { p.From + d, p.To - d }))
                    .Concat(t.Launch.Unplaced.Select(u => t.When(0.5 * (u.From + u.To))?.First ?? double.NaN))
                    .Where(u => u >= p.From + near - 1e-6 && u <= p.To - near + 1e-6).OrderBy(u => u).ToList();
                foreach (double u in looks)
                {
                    bool drawn = Drawn(u);
                    if (drawn == double.IsNaN(from))
                    {
                        was = u;
                        continue;
                    }
                    double lo = was, hi = u;
                    while (hi - lo > 0.1 && u > looks[0])
                    {
                        double mid = 0.5 * (lo + hi);
                        if (Drawn(mid) == drawn) hi = mid; else lo = mid;
                    }
                    if (drawn && hi - from >= 2.0)
                        yield return (p, from, hi);
                    from = drawn ? double.NaN : u > looks[0] ? hi : p.From;
                    was = u;
                }
                if (!double.IsNaN(from) && p.To - from >= 2.0)
                    yield return (p, from, p.To);
            }
        }

        // ------------------------------------------------------------------ what happens in a launch

        /// <summary>One stretch of a launch round one body. <see cref="Kind"/>: g stands on the ground, u climbs, d comes down, c
        /// goes round an orbit, t flies from one thing to another, o leaves the body's space, i comes into it, p passes, l is docked;
        /// w and the place it waits at.</summary>
        private sealed class Phase
        {
            internal string Kind, Body;
            internal double From, To;
            /// <summary>Of an orbit: the time of one lap, else 0.</summary>
            internal double Lap;
            /// <summary>Of the engine at its start, m/s, as recorded.</summary>
            internal double Burn;

            internal string Json => "[\"" + Kind + "\",\"" + Body + "\"" + (Lap > 0.0 || Burn > 0.0 ? "," + N(Lap) : "") + (Burn > 0.0 ? "," + N(Burn) : "") + "]";
        }

        // a, b, ... z, ba, bb, ...: a name and not a number, so that the test compares it as a word.
        private static string Letters(int i) => (i < 26 ? "" : Letters(i / 26)) + (char)('a' + i % 26);

        // [part, start, part, start, ... end], where a part is its name in the list; a new one goes to the end of it.
        private static string Parts(List<Phase> phases, double leaves, List<string> parts)
        {
            var text = new List<string>();
            foreach (Phase p in phases)
            {
                if (!parts.Contains(p.Json)) parts.Add(p.Json);
                text.Add("\"" + Letters(parts.IndexOf(p.Json)) + "\"");
                text.Add(N(p.From - leaves));
            }
            return "[" + string.Join(",", text) + (phases.Count > 0 ? "," + N(phases[phases.Count - 1].To - leaves) : "") + "]";
        }

        // when: the first and the last time that a recorded time is shown, null when it is left out.
        private static List<Phase> Phases(LoopWorld world, ForgedFlight f, double leaves, Func<double, (double First, double Last)?> when, IEnumerable<AuditWait> waits)
        {
            var phases = new List<Phase>();
            double now = leaves;
            for (int k = 0; k < f.Pieces.Count; k++)
            {
                FlightForge.Piece p = f.Pieces[k];
                (double First, double Last)? shown = when(p.EndUT - 0.1);
                if (shown == null)
                    continue;
                // The clock may go back to fly a lap again: a stretch ends when the ship leaves it for good.
                double until = p.Kind == FlightForge.PieceKind.Docked ? shown.Value.First : shown.Value.Last;
                if (until <= now + 0.5)
                    continue;
                phases.Add(new Phase
                {
                    Kind = KindOf(world, f, k), Body = p.Body, From = now, To = until, Burn = p.BurnAtStart,
                    Lap = KindOf(world, f, k) == "c" && p.Conic.Sma > 0.0 ? p.Conic.Period : 0.0,
                });
                now = until;
            }
            foreach (AuditWait w in waits.Where(w => w.Seconds > 5.0))
            {
                string kind = w.Where == WaitWhere.Ground ? "w ground" : w.Where == WaitWhere.Edge ? w.Leaving ? "w leaving" : "w edge"
                    : w.Where == WaitWhere.FlyingOn ? "w on" : w.Where == WaitWhere.Orbit || w.Where == WaitWhere.Elsewhere ? "w orbit" : null;
                if (kind == null)
                    continue;
                int at = phases.FindIndex(p => w.LiveUT < p.To - 0.5 && w.LiveUT >= p.From - 0.5);
                if (at < 0)
                    continue;
                Phase of = phases[at];
                double end = Math.Min(w.LiveUT + w.Seconds, of.To);
                var cut = new List<Phase>
                {
                    new Phase { Kind = of.Kind, Body = of.Body, From = of.From, To = w.LiveUT, Lap = of.Lap, Burn = of.Burn },
                    new Phase { Kind = kind, Body = w.EdgeBody ?? of.Body, From = w.LiveUT, To = end },
                    new Phase { Kind = of.Kind, Body = of.Body, From = end, To = of.To, Lap = of.Lap },
                };
                phases.RemoveAt(at);
                phases.InsertRange(at, cut.Where(c => c.To - c.From > 0.5));
            }
            // One orbit in several pieces is one stretch.
            for (int k = phases.Count - 1; k > 0; k--)
                if (phases[k].Kind == phases[k - 1].Kind && phases[k].Body == phases[k - 1].Body && phases[k].Kind != "t" && !(phases[k].Burn > 0.0 && phases[k].Kind == "c"))
                {
                    phases[k - 1].To = phases[k].To;
                    phases.RemoveAt(k);
                }
            return phases;
        }

        private static string KindOf(LoopWorld world, ForgedFlight f, int k)
        {
            FlightForge.Piece p = f.Pieces[k];
            switch (p.Kind)
            {
                case FlightForge.PieceKind.Ground:
                case FlightForge.PieceKind.Drive: return "g";
                case FlightForge.PieceKind.Climb: return "u";
                case FlightForge.PieceKind.Air:
                case FlightForge.PieceKind.Descent: return "d";
                case FlightForge.PieceKind.Docked: return "l";
                case FlightForge.PieceKind.Approach: return "c";
            }
            string before = k > 0 ? f.Pieces[k - 1].Body : p.Body, after = k + 1 < f.Pieces.Count ? f.Pieces[k + 1].Body : p.Body;
            bool from = before != p.Body, to = after != p.Body;
            if (from && world.ParentOf(p.Body) == before)
                return to && world.ParentOf(p.Body) == after ? "p" : "i";
            if (to && world.ParentOf(p.Body) == after)
                return "o";
            return from || to || p.Conic.Ecc > 0.03 && p.EndUT - p.StartUT < 0.95 * p.Conic.Period ? "t" : "c";
        }

        // ------------------------------------------------------------------ the way it flies

        private struct At
        {
            internal double Share, R, Rad;
        }

        // The ship's place from the body, seen from the north: [thousandths of the stretch, km, thousandths of a radian], and
        // smooth through them (Curve): no more than half a percent of the distance from where the ship is. The angle runs on over the laps.
        // A height of -1 ends the curve: the ship is not drawn from there to the next point.
        private static string Way(LoopWorld world, Flown t, Phase p)
        {
            var pieces = new List<string>();
            double from = p.From;
            foreach ((_, double gone, double back) in Hidden(t, new List<Phase> { p }).Concat(new[] { (p, p.To, p.To) }))
            {
                if (gone - from > 0.6)
                    pieces.Add(Way(world, t, p, from, gone));
                from = back;
            }
            return "[" + string.Join(",", pieces.Where(x => x.Length > 0)) + "]";
        }

        private static string Way(LoopWorld world, Flown t, Phase p, double pieceFrom, double pieceTo)
        {
            const int MostPoints = 60;
            const double Off = 0.015;
            double lasts = p.To - p.From, start = (pieceFrom - p.From) / lasts, stop = (pieceTo - p.From) / lasts;
            bool Look(double share, out double r, out double rad)
            {
                r = rad = 0.0;
                double live = p.From + share * lasts;
                if (!t.Where(live, out ProbeGhost g))
                    return false;
                Vector3d at = g.Pos - world.BodyPos(p.Body, live);
                r = Math.Sqrt(at.x * at.x + at.y * at.y);
                rad = Math.Atan2(at.y, at.x);
                return true;
            }
            double Near(double rad, double to) => rad + 2.0 * Math.PI * Math.Round((to - rad) / (2.0 * Math.PI));

            // Hidden for a moment at a seam: looked at beside it. The first tenth of a second is still the end of the stretch before, and
            // the last instant already the start of the one after it.
            double[] atStart = { 0.3, 1.0, 5.0, 0.0 }, atEnd = { -0.05, -0.2, -1.0, -5.0, 0.0 }, onTheWay = { 0.0, 0.2, -0.2, 1.0, -1.0, 5.0, -5.0 };
            At? Seen(double share, double nearRad)
            {
                foreach (double beside in share <= start ? atStart : share >= stop ? atEnd : onTheWay)
                {
                    double s = share + beside / lasts;
                    if (s >= start && s <= stop && Look(s, out double r, out double rad))
                        return new At { Share = share, R = r, Rad = Near(rad, nearRad) };
                }
                return null;
            }

            // The least of three looks, so that a jump at the edge of a body's space is not taken for a turn.
            double Rate(double share)
            {
                double d = Math.Min(2.0 / lasts, 0.05), away = share < 0.5 * (start + stop) ? d : -d, least = double.PositiveInfinity;
                for (int k = 0; k < 3; k++)
                {
                    double a = Math.Max(0.0, Math.Min(share + k * away + (share > start ? 0.0 : Math.Min(0.3 / lasts, 0.05)), 1.0 - d));
                    if (Look(a, out _, out double r0) && Look(a + d, out _, out double r1) && Math.Abs(Near(r1, r0) - r0) / d < Math.Abs(least))
                        least = (Near(r1, r0) - r0) / d;
                }
                return double.IsInfinity(least) ? 0.0 : least;
            }

            At? first = Seen(start, 0.0);
            if (first == null)
                return "";
            var points = new List<At> { first.Value };
            void To(double b, double rateB, int depth)
            {
                At a = points[points.Count - 1];
                double rateA = Rate(a.Share);
                At? end = Seen(b, a.Rad + 0.5 * (rateA + rateB) * (b - a.Share));
                double m = 0.5 * (a.Share + b);
                double mean = end.HasValue ? 0.5 * (a.Rad + end.Value.Rad) : 0.0;
                At? mid = Seen(m, mean);
                bool straight = end.HasValue && mid.HasValue && Math.Abs(rateA - rateB) * (b - a.Share) < 1.0
                    && Math.Abs(mid.Value.R - 0.5 * (a.R + end.Value.R)) < Off * Math.Max(a.R, end.Value.R) && Math.Abs(mid.Value.Rad - mean) < 2.0 * Off;
                if (straight || depth > 9 || points.Count >= MostPoints || (b - a.Share) * lasts < 2.0)
                {
                    if (end.HasValue) points.Add(end.Value);
                    return;
                }
                To(m, Rate(m), depth + 1);
                To(b, rateB, depth + 1);
            }
            To(stop, Rate(stop), 0);
            points = points.GroupBy(x => S(x.Share)).Select(g => g.First()).ToList();

            // More points where the page's curve through these runs beside the way.
            const double Most = 0.005;
            const int Between = 5, MostOfAll = 200;
            for (bool more = true; more && points.Count < MostOfAll;)
            {
                more = false;
                double[] w = points.SelectMany(x => new[] { 1000.0 * x.Share, x.R / 1e3, 1000.0 * x.Rad }).ToArray();
                var next = new List<At>();
                for (int n = 0; n < points.Count; n++)
                {
                    next.Add(points[n]);
                    At? worst = null;
                    double most = Most;
                    for (int k = 1; n + 1 < points.Count && k < Between; k++)
                    {
                        double share = points[n].Share + (points[n + 1].Share - points[n].Share) * k / Between;
                        if (S(share) == S(points[n].Share) || S(share) == S(points[n + 1].Share) || !Curve(w, 1000.0 * share, out double r, out double rad)
                            || !(Seen(share, rad) is At at))
                            continue;
                        double off = Math.Sqrt(Math.Max(0.0, r * r + at.R * at.R - 2.0 * r * at.R * Math.Cos(rad - at.Rad))) / Math.Max(at.R, 1.0);
                        if (off > most)
                            (worst, most) = (at, off);
                    }
                    if (worst == null)
                        continue;
                    next.Add(worst.Value);
                    more = true;
                }
                points = next;
            }
            return string.Join(",", points.SelectMany(x => new[] { S(x.Share), G(x.R / 1e3, 4), N(1000.0 * x.Rad) }))
                + (stop < 1.0 - 1e-9 ? "," + S(stop) + ",-1,0" : "");
        }

        // ------------------------------------------------------------------ numbers

        private static string N(double x) => x.ToString("0", CultureInfo.InvariantCulture) == "-0" ? "0" : x.ToString("0", CultureInfo.InvariantCulture);

        // The share of a stretch, in thousandths of it.
        private static string S(double share) => (1000.0 * share).ToString("0.##", CultureInfo.InvariantCulture);

        // So many digits, short.
        private static string G(double x, int digits)
        {
            if (!(Math.Abs(x) > 0.0)) return "0";
            double unit = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Abs(x))) + 1 - digits);
            return ((decimal)(Math.Round(x / unit) * unit)).ToString("0.######", CultureInfo.InvariantCulture);
        }

        // The last number is the time of a turn, and the page counts thousands of turns with it.
        private static string Json(string body, params double[] numbers)
            => "[\"" + body + "\"," + string.Join(",", numbers.Select((x, i) => x.ToString(i == numbers.Length - 1 ? "0.########" : "0.###", CultureInfo.InvariantCulture))) + "]";
    }
}
