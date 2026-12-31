using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Holds a looped flight to the ten checks of docs/dev/plans/plan-career-loop-check.md, section 2, for every ship and kerbal
    /// of it: <see cref="RuleAudit"/> follows each one alone for its events, and the drawing of all of them is read at many
    /// moments of each launch, on both sides of every joint. It names no fault it did not measure and passes nothing it did not:
    /// what has no place is said to be not measured, with the reason.
    /// </summary>
    internal sealed partial class LoopCheck
    {
        /// <summary>Moments of a launch spread evenly, besides those at the joints.</summary>
        private const int Grid = 120;
        /// <summary>How far from a joint its two sides are read.</summary>
        private const double Side = 0.05;
        /// <summary>A ship not drawn for less than this has blinked at a joint.</summary>
        internal const double BlinkSeconds = Situations.SameMomentSeconds;

        /// <summary>One ship or kerbal of the flight, followed alone.</summary>
        private sealed class Ship
        {
            internal CheckShip Said;
            internal RuleAudit.Film Film;
            internal List<(int Member, double From, double To)> Line;
            internal HashSet<int> Own;
            internal double From, To;
            /// <summary>Where its last recording stopped: what the orbit says after it was never flown.</summary>
            internal double FlownTo;
            /// <summary>The ship itself ended there: nothing of it may be drawn after it.</summary>
            internal bool Ends;
            /// <summary>The ship of the mission, joined over its docks, where no through-line is that.</summary>
            internal bool Joined;
            internal List<double> Joints;
        }

        private readonly LoopFlight all;
        private readonly int count;
        private readonly LoopCheckReport report;

        // The ship of several under way at once that is looked at now.
        private LoopFlight f;
        private ReplayProbe probe;
        private List<Ship> ships;
        private int ofFlight;

        private LoopCheck(LoopFlight flight, int launches)
        {
            all = flight;
            count = launches;
            report = new LoopCheckReport { Name = flight.Mission?.Name ?? flight.Name, Refusal = flight.Refusal };
        }

        internal static LoopCheckReport Run(LoopFlight flight, int launches = 3)
        {
            var check = new LoopCheck(flight, launches);
            string followed = flight.AuditedShip;
            try
            {
                if (flight.Refusal == null)
                    WithUnitysTurns(flight.World, check.Go);
            }
            finally
            {
                flight.AuditedShip = followed;
            }
            return check.report;
        }

        /// <summary>Unity's own turns cannot be asked for outside the game.</summary>
        internal static void WithUnitysTurns(LoopWorld world, Action act)
        {
            var (look, turn, stands) = (ParsekFlight.LookRotationOverrideForTesting, ParsekFlight.AngleAxisOverrideForTesting, GhostPlaybackLogic.MoonStandsOverGroundForTesting);
            try
            {
                ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
                ParsekFlight.AngleAxisOverrideForTesting = TrajectoryMath.PureAngleAxis;
                GhostPlaybackLogic.MoonStandsOverGroundForTesting = (moon, planet) => world.ParentOf(moon) == planet && GhostPlaybackLogic.IsStandingMoon(
                    world.Bodies.RotationPeriod(planet), world.Bodies.OrbitPeriod(moon), world.Bodies.RotationPeriod(moon));
                act();
            }
            finally
            {
                (ParsekFlight.LookRotationOverrideForTesting, ParsekFlight.AngleAxisOverrideForTesting, GhostPlaybackLogic.MoonStandsOverGroundForTesting) = (look, turn, stands);
            }
        }

        /// <summary>Every ghost of the first launch over a stretch of recorded time, to look at a fault closely.</summary>
        internal static void Trace(LoopFlight flight, string asked, System.IO.TextWriter text)
        {
            var (look, turn) = (ParsekFlight.LookRotationOverrideForTesting, ParsekFlight.AngleAxisOverrideForTesting);
            (ParsekFlight.LookRotationOverrideForTesting, ParsekFlight.AngleAxisOverrideForTesting) = (TrajectoryMath.PureLookRotation, TrajectoryMath.PureAngleAxis);
            string[] a = asked.Split(',');
            double from = double.Parse(a[0], IC), to = double.Parse(a[1], IC), step = double.Parse(a[2], IC);
            var probe = new ReplayProbe(flight);
            LaunchTable.Launch first = LaunchTable.First(flight.Unit, 1)[0];
            // The clock is that of the ship named by the start of its first recording, without one that of the ship of the mission.
            string clock = flight.AuditedShip;
            if (a.Length > 4)
                flight.AuditedShip = flight.Committed.Find(rec => rec.RecordingId.StartsWith(a[4], StringComparison.Ordinal)).RecordingId;
            RuleAudit.Film film = RuleAudit.Play(flight, 1);
            flight.AuditedShip = clock;
            for (double ut = from; ut <= to; ut += step)
            {
                double live = film.When(first.Cycle, ut, out double at, out _) ? at : double.NaN;
                text.WriteLine(string.Format(IC, "recorded {0:F2} live {1:F2}", ut, live));
                foreach (ProbeGhost g in double.IsNaN(live) ? new List<ProbeGhost>() : probe.Flight(live).Where(g => g.Cycle == first.Cycle).ToList())
                {
                    string body = a.Length > 3 ? a[3] : g.Body;
                    string way = !g.Placed ? "" : string.Format(IC, "{0:F0} m over {1}, recorded ", (g.Pos - flight.World.BodyPos(body, live)).magnitude - flight.World[body].Radius, body)
                        + (probe.Recorded(g.Member, g.ReplayUT, out ProbeGhost r) ? string.Format(IC, "{0:F0}", (r.Pos - flight.World.BodyPos(body, g.ReplayUT)).magnitude - flight.World[body].Radius) : r.Reason);
                    bool shown = probe.Map(g.Member, live, out ProbeGhost m);
                    text.WriteLine(string.Format(IC, "    {0} {1,-24} at {2:F2} in {3} {4}{5} beside {6} {7}, map {8}, bearing {9:F2}, {10}", flight.Committed[g.Member].RecordingId.Substring(0, 8),
                        flight.Committed[g.Member].EvaCrewName ?? flight.Committed[g.Member].VesselName, g.ReplayUT, g.Body, way, g.Reason, g.Beside, g.Approach,
                        !shown ? "hidden" : !m.Placed ? m.Reason : string.Format(IC, "{0:F1} m off", (m.Pos - g.Pos).magnitude),
                        Bearing(g.Pos - flight.World.BodyPos(body, live)), SectionAt(flight.Committed[g.Member], g.ReplayUT)) + FromTheGround(flight, g, m, live));
                }
            }
            (ParsekFlight.LookRotationOverrideForTesting, ParsekFlight.AngleAxisOverrideForTesting) = (look, turn);
        }

        private static double Bearing(Vector3d v) => Math.Atan2(v.z, v.x) * 180.0 / Math.PI;

        // How far each of the two views has a ship from the place on the ground where its recording ended.
        private static string FromTheGround(LoopFlight flight, in ProbeGhost g, in ProbeGhost m, double live)
        {
            if (!(flight.Committed[g.Member].SurfacePos is SurfacePosition stood))
                return "";
            Vector3d at = flight.World.SurfacePos(stood.body, stood.latitude, stood.longitude, stood.altitude, live);
            return string.Format(IC, ", from where it stood {0:F0} m, on the map {1:F0} m", (g.Pos - at).magnitude, (m.Pos - at).magnitude);
        }

        private static string SectionAt(Recording rec, double ut)
            => string.Join(" ", (rec.TrackSections ?? new List<TrackSection>()).Where(s => ut >= s.startUT && ut <= s.endUT).Select(s => string.Format(IC, "{0}/{1} {2:F2}..{3:F2}{4}",
                s.referenceFrame, s.environment, s.startUT, s.endUT, s.anchorRecordingId != null ? " beside " + s.anchorRecordingId.Substring(0, 8) : "")).DefaultIfEmpty("no section"));

        private void Go()
        {
            report.ClockKind = LaunchTable.Kind(all.Unit) + (GhostPlaybackLogic.UnitMemberOverlaps(all.Unit) ? " side by side" : "");
            var next = new List<(int Of, LaunchTable.Launch At)>();
            for (int s = 0; s < all.Ships; s++)
                next.AddRange(LaunchTable.First(s == 0 ? all.Unit : all.EveryShip[s], count).Select(l => (s, l)));
            next = next.OrderBy(l => l.At.UT).Take(count).ToList();
            foreach (int m in all.Members.OrderBy(all.StartOf))
            {
                Recording rec = all.Committed[m];
                report.Parts.Add(new CheckPart
                {
                    RecordingId = rec.RecordingId, VesselName = rec.EvaCrewName ?? rec.VesselName, EndsAs = rec.TerminalStateValue?.ToString() ?? "", RecordedFrom = rec.StartUT,
                    RecordedTo = rec.EndUT, PlayedFrom = all.StartOf(m), PlayedTo = all.EndOf(m), DrawnTo = all.UnitOf(m).TryGetDrawnTail(m, out double to, out _) ? to : double.NaN,
                    Predicted = rec.OrbitSegments != null && rec.OrbitSegments.Exists(o => o.isPredicted && o.endUT > rec.EndUT - 1.0),
                });
            }
            foreach (var one in next.GroupBy(l => l.Of))
            {
                ofFlight = one.Key;
                f = ofFlight == 0 ? all : all.FurtherShip(ofFlight);
                probe = new ReplayProbe(f);
                Follow(one.Count());
                foreach ((int _, LaunchTable.Launch at) in one)
                    Launch(next.FindIndex(l => l.Of == ofFlight && l.At.Cycle == at.Cycle) + 1, at);
            }
            Spacing();
        }

        private CheckFinding Say(string check, CheckVerdict verdict, int launch, Ship ship, string what, string why = "", double value = double.NaN,
            double limit = double.NaN, string unit = "", double recorded = double.NaN, double live = double.NaN)
        {
            var said = new CheckFinding
            {
                Check = check, Verdict = verdict, Launch = launch, Ship = ship?.Said.Head, ShipName = ship?.Said.Name, What = what, Why = why,
                Value = value, Limit = limit, Unit = unit, RecordedUT = recorded, LiveUT = live,
            };
            report.Findings.Add(said);
            return said;
        }

        // ------------------------------------------------------------------ the ships

        /// <summary>The ships, kerbals and dropped stages of a recorded flight, with no loop made of it.</summary>
        internal static List<CheckShip> ShipsOf(RecordingTree tree)
        {
            List<CheckShip> all = LinesOf(tree).Select(line => ShipOf(tree, line)).ToList();
            foreach (Recording rec in tree.Recordings.Values.Where(r => r.IsDebris).OrderBy(r => r.StartUT).ThenBy(r => r.RecordingId, StringComparer.Ordinal))
                if (!all.Exists(s => s.Head == rec.RecordingId))
                    all.Add(StageOf(rec));
            return all;
        }

        private static IEnumerable<MissionThroughLine> LinesOf(RecordingTree tree)
            => MissionThroughLineBuilder.Build(MissionStructureBuilder.Build(tree)).ByHeadId.Values.OrderBy(l => l.StartUT).ThenBy(l => l.HeadLegId, StringComparer.Ordinal);

        private static CheckShip ShipOf(RecordingTree tree, MissionThroughLine line)
        {
            Recording head = tree.Recordings[line.HeadLegId];
            return new CheckShip
            {
                Head = line.HeadLegId, Name = head.EvaCrewName ?? head.VesselName, Pid = head.VesselPersistentId, IsKerbal = head.EvaCrewName != null,
                EndsAs = tree.Recordings[line.TailLegId].TerminalStateValue?.ToString() ?? "", Recordings = line.MemberLegIds.ToList(), RecordedFrom = line.StartUT, RecordedTo = line.EndUT,
            };
        }

        private static CheckShip StageOf(Recording rec) => new CheckShip
        {
            Head = ShipRowId.Recorded(rec.RecordingId), Name = rec.VesselName, Pid = rec.VesselPersistentId, IsDroppedStage = true,
            EndsAs = rec.TerminalStateValue?.ToString() ?? "", RecordedFrom = rec.StartUT, RecordedTo = rec.EndUT,
            Recordings = new List<string> { rec.RecordingId },
        };

        private void Follow(int launches)
        {
            ships = new List<Ship>();
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int i in f.Members)
                byId[f.Committed[i].RecordingId] = i;
            foreach (MissionThroughLine line in LinesOf(f.Tree))
            {
                Recording tail = f.Tree.Recordings[line.TailLegId];
                CheckShip said = ShipOf(f.Tree, line);
                CheckShip known = report.Ships.Find(s => ShipRowId.Recorded(said.Head) == ShipRowId.Recorded(s.Head));
                if (known == null)
                    report.Ships.Add(known = said);
                if (!line.MemberLegIds.Exists(byId.ContainsKey))
                {
                    if (ReferenceEquals(known, said))
                        Say("A8", CheckVerdict.Fault, 0, new Ship { Said = said }, "none of its recordings is part of the loop");
                    continue;
                }
                f.AuditedShip = line.HeadLegId;
                HashSet<int> own = RuleAudit.OwnOf(f);
                var ship = new Ship { Said = known, Film = RuleAudit.Play(f, launches), Line = RuleAudit.ShipLine(f).ToList(), Own = own };
                List<(int Member, double From, double To)> its = ship.Line.Where(l => own.Contains(l.Member)).ToList();
                f.AuditedShip = null;
                if (its.Count == 0)
                    continue;
                ship.From = its.Min(l => l.From);
                ship.To = its.Max(l => l.To);
                ship.FlownTo = Math.Min(ship.To, PredictedEndingTakeover.ResolveRecordedEndUT(f.Committed[its.OrderBy(l => l.To).Last().Member]));
                TerminalState? t = tail.TerminalStateValue;
                ship.Ends = t == TerminalState.Destroyed || t == TerminalState.Recovered || t == TerminalState.Docked || t == TerminalState.Boarded;
                ships.Add(ship);
            }
            List<(int Member, double From, double To)> main = RuleAudit.ShipLine(f);
            if (main.Count > 0 && !ships.Exists(s => s.Line.Select(l => l.Member).SequenceEqual(main.Select(l => l.Member))))
                ships.Add(new Ship
                {
                    Said = new CheckShip { Head = f.Committed[main[0].Member].RecordingId, Name = "ship of the mission" }, Joined = true,
                    Film = RuleAudit.Play(f, launches), Line = main, Own = new HashSet<int>(main.Select(l => l.Member)), From = main[0].From, To = main[main.Count - 1].To,
                    FlownTo = Math.Min(main[main.Count - 1].To, PredictedEndingTakeover.ResolveRecordedEndUT(f.Committed[main[main.Count - 1].Member])),
                });
        }

        // The recorded instants something changes at: every border of a section, an orbit or a recording, those of the path this
        // launch draws in its place, and the lowest point of each orbit.
        private List<double> JointsOf(Ship ship, long cycle)
        {
            var uts = new SortedSet<double>();
            foreach ((int m, double from, double to) in ship.Line.Where(l => ship.Own.Contains(l.Member)))
            {
                void Add(double ut)
                {
                    if (ut >= from && ut <= to)
                        uts.Add(ut);
                }
                Add(from);
                Add(to);
                IPlaybackTrajectory drawn = ship.Film.When(cycle, 0.5 * (from + to), out double live, out _) ? probe.Trajectory(m, live) : null;
                foreach (TrackSection s in f.Committed[m].TrackSections ?? new List<TrackSection>())
                {
                    Add(s.startUT);
                    Add(s.endUT);
                }
                foreach (OrbitSegment s in (f.Committed[m].OrbitSegments ?? new List<OrbitSegment>()).Concat(drawn?.OrbitSegments ?? new List<OrbitSegment>()))
                {
                    Add(s.startUT);
                    Add(s.endUT);
                    double low = LowestUT(s);
                    if (low > s.startUT && low < s.endUT)
                        Add(low);
                }
            }
            // Joints of the drawn path stand a hair beside those of the recording.
            var joints = new List<double>();
            foreach (double ut in uts)
                if (joints.Count == 0 || ut - joints[joints.Count - 1] > 1e-3)
                    joints.Add(ut);
            return joints;
        }

        // The first time after its start that an orbit is at its lowest.
        private double LowestUT(OrbitSegment s)
        {
            if (!f.World.Has(s.bodyName) || !(Math.Abs(s.semiMajorAxis) > 0.0))
                return double.NaN;
            double n = Math.Sqrt(f.World[s.bodyName].gravParameter / Math.Pow(Math.Abs(s.semiMajorAxis), 3)), at = s.epoch - s.meanAnomalyAtEpoch / n;
            if (s.eccentricity < 1.0)
                at += Math.Ceiling((s.startUT - at) * n / (2.0 * Math.PI)) * 2.0 * Math.PI / n;
            return at;
        }

        // ------------------------------------------------------------------ a launch

        private double flightEnd;

        private void Launch(int launch, LaunchTable.Launch at)
        {
            var own = ships.Select(s => s.Film.Result.Launches.Find(l => l.Cycle == at.Cycle)).ToList();
            flightEnd = own.Where(l => l != null && l.Reason == null).Select(l => l.EndUT).DefaultIfEmpty(at.UT).Max();
            double begins = own.Where(l => l != null && l.Reason == null).Select(l => l.LaunchUT).DefaultIfEmpty(at.UT).Min();
            report.Launches.Add(new CheckLaunch { Launch = launch, ShipOfFlight = ofFlight, Cycle = at.Cycle, LaunchUT = begins, EndUT = flightEnd,
                Cuts = LaunchTable.Cuts(f.Unit, at.Cycle).Select(c => (c.StartUT, c.EndUT)).ToList() });
            for (int s = 0; s < ships.Count; s++)
            {
                Ship ship = ships[s];
                ship.Joints = JointsOf(ship, at.Cycle);
                List<AuditRow> rows = ship.Film.Result.Rows.Where(r => r.Launch == at.Cycle && r.Event.UT >= ship.From - 1e-3).ToList();
                Parts(launch, ship, own[s], rows, at.Cycle);
                Places(launch, ship, rows);
                Edges(launch, ship, rows);
                Jumps(launch, at.Cycle, ship, own[s]);
                Times(launch, ship, own[s], rows, at.Cycle);
                Tell(launch, at.Cycle, ship, rows);
            }
            Partings(launch, at.Cycle);
            Watch(launch, at.Cycle, begins);
            DroppedStages(launch, at);
        }

        // ------------------------------------------------------------------ A8 to A10: the drawing

        private sealed class Seen
        {
            internal double Live;
            internal readonly Dictionary<int, ProbeGhost> Drawn = new Dictionary<int, ProbeGhost>();
            internal readonly HashSet<int> OnTheMap = new HashSet<int>();
            /// <summary>The member that is drawn with no place, and why.</summary>
            internal readonly Dictionary<int, string> NoPlace = new Dictionary<int, string>();
        }

        private void Watch(int launch, long cycle, double begins)
        {
            var lives = new SortedSet<double>();
            for (int n = 0; n <= Grid; n++)
                lives.Add(begins + 0.02 + (flightEnd - begins - 0.04) * n / Grid);
            foreach (Ship ship in ships.Where(s => !s.Joined))
                for (int k = 0; k < ship.Joints.Count; k++)
                {
                    if (k > 0 && ship.Joints[k] - ship.Joints[k - 1] > 4.0 * Side
                        && ship.Film.When(cycle, 0.5 * (ship.Joints[k] + ship.Joints[k - 1]), out double mid, out _))
                        lives.Add(mid);
                    if (!ship.Film.When(cycle, ship.Joints[k], out double first, out double last))
                        continue;
                    foreach (double live in new[] { first - Side, first + Side, last - Side, last + Side })
                        lives.Add(live);
                }
            var seen = new List<Seen>();
            bool copies = GhostPlaybackLogic.UnitMemberOverlaps(f.Unit);
            Ship[] shipOf = new Ship[f.Committed.Count];
            foreach (Ship ship in ships.Where(s => !s.Joined))
                foreach (int m in ship.Own)
                    shipOf[m] = shipOf[m] ?? ship;
            var apart = new Worst();
            var low = new Worst();
            double before = double.NegativeInfinity;
            foreach (double live in lives)
            {
                if (live - before < 1e-3 || live < begins || live > flightEnd)
                    continue;
                before = live;
                var now = new Seen { Live = live };
                seen.Add(now);
                foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Cycle == cycle && shipOf[g.Member] != null))
                {
                    if (!g.Placed)
                    {
                        now.NoPlace[g.Member] = g.Reason;
                        continue;
                    }
                    now.Drawn[g.Member] = g;
                    MapBeside(launch, shipOf[g.Member], g, live, copies || g.NextCopy, now, apart);
                    AboveTheGround(launch, shipOf[g.Member], g, live, low);
                }
            }
            report.Moments += seen.Count;
            foreach (Ship ship in ships.Where(s => !s.Joined))
            {
                apart.Tell(this, "A9", launch, ship);
                low.Tell(this, "A10", launch, ship);
                AlwaysDrawn(launch, cycle, ship, seen);
                Measured(ship, cycle, seen);
            }
        }

        // The worst answer of each kind that a check of many moments gave about a ship.
        private sealed class Worst
        {
            private readonly Dictionary<(Ship, CheckVerdict, string), (CheckFinding Said, int Times)> said =
                new Dictionary<(Ship, CheckVerdict, string), (CheckFinding, int)>();

            internal void Add(Ship ship, CheckFinding f)
            {
                var key = (ship, f.Verdict, f.What + f.Why);
                said.TryGetValue(key, out (CheckFinding Said, int Times) had);
                said[key] = (had.Said == null || f.Value / f.Limit > had.Said.Value / had.Said.Limit ? f : had.Said, had.Times + 1);
            }

            internal void Tell(LoopCheck check, string name, int launch, Ship ship)
            {
                var its = said.Where(s => ReferenceEquals(s.Key.Item1, ship)).ToList();
                if (its.Count == 0)
                    check.Say(name, CheckVerdict.NotMeasured, launch, ship, "no moment looked at", "the ship had no place at any moment");
                foreach (var one in its)
                {
                    CheckFinding f = one.Value.Said;
                    check.Say(name, f.Verdict, launch, ship, f.What + (f.Verdict == CheckVerdict.Ok ? "" : ", moments: " + one.Value.Times), f.Why, f.Value, f.Limit, f.Unit,
                        f.RecordedUT, f.LiveUT);
                }
            }
        }

        private void MapBeside(int launch, Ship ship, in ProbeGhost g, double live, bool copy, Seen now, Worst worst)
        {
            ProbeGhost m;
            bool shown = true;
            if (copy)
                m = probe.Marker(g, live);
            else
                shown = probe.Map(g.Member, live, out m);
            var said = new CheckFinding { RecordedUT = g.ReplayUT, LiveUT = live, Unit = "m", Verdict = CheckVerdict.Ok, What = "flight view and map agree" };
            if (!shown || !m.Placed)
            {
                int member = g.Member;
                // At a joint the map can turn a frame earlier or later than the flight view.
                bool blink = !copy && new[] { -BlinkSeconds, BlinkSeconds }.Any(d => ships.Exists(s => s.Own.Contains(member)
                    && s.Own.Any(i => probe.Map(i, live + d, out ProbeGhost near) && near.Placed)));
                // From its dock to its undock the map shows the station alone (design-map-ts-render-architecture.md, "A docked looped
                // ship disappears on the map too"); the flight view keeps the ship at the port. An early ship keeps its lead on the map, so
                // there it is docked while the flight view still brings it in over its last metres (ResolveStationApproachMapUT).
                bool docked = !shown && (g.Held || g.Approach == StationApproachStretch.Final);
                said.Verdict = blink || docked ? CheckVerdict.Accepted : shown ? CheckVerdict.NotMeasured : CheckVerdict.Fault;
                said.What = shown ? "the map has no place for it" : "the map hides a ship the flight view draws";
                said.Why = docked ? "docked at the real station, which the map shows in its place" : blink ? ShortMoments : shown ? m.Reason : "";
                worst.Add(ship, said);
                return;
            }
            now.OnTheMap.Add(g.Member);
            double far = (g.Pos - f.World.BodyPos(g.Body, live)).magnitude;
            said.Value = (m.Pos - g.Pos).magnitude;
            said.Limit = Math.Max(MapMeters, MapShare * far);
            if (said.Value > said.Limit)
            {
                Recording rec = f.Committed[g.Member];
                said.Verdict = CheckVerdict.Fault;
                said.What = "the map puts it elsewhere than the flight view";
                if (g.Body != m.Body && said.Value <= Situations.EdgeStepSpheres * f.World[g.Body].sphereOfInfluence && MarkerMatrixTests.IsTheMomentAtAnEdge(rec, g.ReplayUT))
                {
                    said.Verdict = CheckVerdict.Accepted;
                    said.Why = "the step at an edge comes one recorded frame later on the map (MarkerMatrixTests)";
                }
                else if (g.Approach != StationApproachStretch.None && f.UnitOf(g.Member).StationApproachOf(g.Member)?.FramesAlongOrbit == true)
                    said.Why = "known: todo LOOP-MAP-MARKER-OFF-A-GUIDED-WAY-IN";
            }
            worst.Add(ship, said);
        }

        // How high the ground stands is not known without the game, only that no ground is higher than this.
        private const double HighestGround = 25000.0;
        private const double DeepestSea = 50.0;

        private void AboveTheGround(int launch, Ship ship, in ProbeGhost g, double live, Worst worst)
        {
            var said = new CheckFinding { RecordedUT = g.ReplayUT, LiveUT = live, Unit = "m under", Limit = DeepestSea, Verdict = CheckVerdict.Ok, What = "above the ground" };
            string own = g.Body;
            foreach (string body in f.World.Names.Where(b => b == own || b == f.World.ParentOf(own) || f.World.ParentOf(b) == own))
            {
                double height = (g.Pos - f.World.BodyPos(body, live)).magnitude - f.World[body].Radius;
                if (height > HighestGround)
                    continue;
                bool known = probe.Recorded(g.Member, g.ReplayUT, out ProbeGhost r);
                double flown = known ? (r.Pos - f.World.BodyPos(body, g.ReplayUT)).magnitude - f.World[body].Radius : double.NaN;
                bool asFlown = known && Math.Abs(flown - height) < 20.0 && body == own;
                if (height < -DeepestSea && !asFlown)
                {
                    said.Verdict = CheckVerdict.Fault;
                    said.What = "the path goes through " + body;
                    said.Value = -height;
                    break;
                }
                if (height < -DeepestSea)
                {
                    said.Verdict = CheckVerdict.Accepted;
                    said.What = "under the sea level of " + body;
                    said.Why = "as recorded";
                    said.Value = -height;
                }
                else if (!asFlown && !(f.World[body].atmosphere && height > f.World[body].atmosphereDepth))
                {
                    said.Verdict = CheckVerdict.NotMeasured;
                    said.What = "lower than the highest ground of " + body + " and not at its recorded height";
                    said.Why = "the height of the ground is not known without the game";
                    said.Value = -height;
                }
            }
            worst.Add(ship, said);
        }

        private bool DrawnAt(Ship ship, long cycle, double live)
        {
            var now = new List<ProbeGhost>();
            foreach (int m in ship.Own)
                probe.Member(m, live, now, cycle);
            return now.Exists(g => g.Cycle == cycle && g.Placed);
        }

        private void AlwaysDrawn(int launch, long cycle, Ship ship, List<Seen> seen)
        {
            bool Shows(Seen s) => ship.Own.Any(s.Drawn.ContainsKey);
            if (!ship.Film.When(cycle, ship.From, out double born, out _))
                born = seen.Where(Shows).Select(s => s.Live).DefaultIfEmpty(double.NaN).First();
            if (double.IsNaN(born))
            {
                (bool real, string rule) = StandsThereItself(ship, launchMiddle: 0.5 * (seen[0].Live + flightEnd), ut: ship.From);
                Say("A8", real ? CheckVerdict.Accepted : CheckVerdict.Fault, launch, ship, "never drawn", rule, recorded: ship.From);
                return;
            }
            double died = flightEnd;
            if (ship.Ends && !ship.Film.When(cycle, ship.To, out _, out died))
                died = seen.Where(Shows).Select(s => s.Live).DefaultIfEmpty(born).Last();
            bool fault = false;
            double last = born;
            for (int n = 0; n < seen.Count; n++)
            {
                double live = seen[n].Live;
                if (live < born || live > died)
                    continue;
                if (Shows(seen[n]))
                {
                    last = live;
                    continue;
                }
                int on = seen.FindIndex(n, s => Shows(s) || s.Live > died);
                double from = Border(ship, cycle, last, live, drawnFirst: true);
                double to = on < 0 || seen[on].Live > died ? died : Border(ship, cycle, seen[on - 1].Live, seen[on].Live, drawnFirst: false);
                GhostPlaybackLogic.TryComputeUnitLoopUT(f.UnitOf(ship.Own.First()), 0.5 * (from + to), out double ut, out long _);
                if (to - from > 2e-3 && ship.Ends && died - from < BlinkSeconds)
                    Say("A8", CheckVerdict.Accepted, launch, ship, "gone a moment before its end", ShortMoments, to - from, BlinkSeconds, "s", ut, from);
                else if (to - from > 2e-3)
                {
                    string none = seen.GetRange(n, (on < 0 ? seen.Count : on) - n).SelectMany(s => s.NoPlace).Where(p => ship.Own.Contains(p.Key)).Select(p => p.Value).FirstOrDefault();
                    (bool real, string rule) = StandsThereItself(ship, 0.5 * (from + to), ut);
                    bool blink = to - from <= BlinkSeconds;
                    Say("A8", real || blink ? CheckVerdict.Accepted : CheckVerdict.Fault, launch, ship, "not drawn" + (none != null ? ": " + none : ""),
                        real ? rule : blink ? ShortMoments : "", to - from, BlinkSeconds, "s", ut, from);
                    fault |= !real && !blink;
                }
                if (on < 0)
                    break;
                n = on - 1;
            }
            Seen late = !ship.Ends ? null : seen.Find(s => s.Live > died + 2.0 * Side && Shows(s));
            if (late != null)
                Say("A8", CheckVerdict.Fault, launch, ship, "drawn after it ended (" + ship.Said.EndsAs + ")", "", late.Live - died, 2.0 * Side, "s", ship.To, late.Live);
            else if (!fault)
                Say("A8", CheckVerdict.Ok, launch, ship, "drawn from its start to its end");
        }

        private double Border(Ship ship, long cycle, double lo, double hi, bool drawnFirst)
        {
            while (hi - lo > 1e-3)
            {
                double mid = 0.5 * (lo + hi);
                if (DrawnAt(ship, cycle, mid) == drawnFirst) lo = mid; else hi = mid;
            }
            return drawnFirst ? hi : lo;
        }

        // Left out because the real vessel is there: docked with it, or a piece that is that vessel.
        private (bool, string) StandsThereItself(Ship ship, double launchMiddle, double ut)
        {
            foreach (int m in ship.Own.OrderBy(m => Math.Abs(0.5 * (f.StartOf(m) + f.EndOf(m)) - ut)))
            {
                if (ut < f.StartOf(m) - 1.0 || ut > f.EndOf(m) + 1.0 && !f.UnitOf(m).TryGetDrawnTail(m, out _, out _))
                    continue;
                if (GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(f.UnitOf(m), m, launchMiddle, ut,
                        GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting, out LoopStationApproachPlan hiding))
                    return (true, "docked, only the real station is drawn (rules, ground-to-station; The ship is always drawn): " + hiding?.StationName);
                Recording rec = f.Committed[m];
                if (f.World.TryFindStation(rec.VesselPersistentId, rec.RecordedVesselGuid, out _) && IsAStop(rec))
                    return (true, "a station recorded in the flight is left out while the real one is there (The ship is always drawn)");
            }
            // Another mission's station past a recording of it: after the last one nothing is drawn of it, whether the real one is there
            // or not. Up to a later one it is left out only while the real one is there.
            List<int> before = ship.Own.Where(m => f.EndOf(m) < ut).OrderBy(f.EndOf).ToList();
            if (before.Count == 0)
                return (false, "");
            Recording left = f.Committed[before.Last()];
            if (!MissionLoopUnitBuilder.StationsOfOtherMissions(f.Trip(), f.Tree, f.Windows(), f.Committed).Exists(s =>
                    MissionPeriodicity.IsSameAnchorIdentity(s.Pid, s.Guid, left.VesselPersistentId, left.RecordedVesselGuid)))
                return (false, "");
            if (before.Count == ship.Own.Count)
                return (true, "another mission's station: nothing is drawn of it after its last recording (The ship is always drawn)");
            if (f.World.TryFindStation(left.VesselPersistentId, left.RecordedVesselGuid, out _))
                return (true, "another mission's station is left out between two recordings while the real one is there (The ship is always drawn)");
            return (false, "");
        }

        private bool IsAStop(Recording rec)
        {
            MissionTrip trip = f.Trip();
            return trip != null && (trip.Stops.Exists(s => s.StationPid == rec.VesselPersistentId) || trip.StartStationPid == rec.VesselPersistentId && rec.VesselPersistentId != 0);
        }

        private void Measured(Ship ship, long cycle, List<Seen> seen)
        {
            var uts = new List<(double UT, bool Good)>();
            foreach (Seen s in seen)
                foreach (int m in ship.Own)
                    if (s.Drawn.TryGetValue(m, out ProbeGhost g))
                        uts.Add((g.ReplayUT, s.OnTheMap.Contains(m)));
            // What was recorded, without what this launch leaves out of it.
            double seconds = 0.0;
            List<GhostPlaybackLogic.LoopCut> cuts = LaunchTable.Cuts(f.UnitOf(ship.Own.First()), cycle).ToList();
            foreach ((int _, double from, double to) in ship.Line.Where(l => ship.Own.Contains(l.Member) && l.From < ship.FlownTo))
            {
                double until = Math.Min(to, ship.FlownTo);
                seconds += until - from - cuts.Sum(c => Math.Max(0.0, Math.Min(until, c.EndUT) - Math.Max(from, c.StartUT)));
            }
            double got = 0.0;
            for (int k = 1; k < uts.Count; k++)
                if (uts[k].Good && uts[k - 1].Good && uts[k].UT > uts[k - 1].UT)
                    got += Math.Min(uts[k].UT, ship.FlownTo) - Math.Min(uts[k - 1].UT, ship.FlownTo);
            ship.Said.Seconds += Math.Max(0.0, seconds);
            ship.Said.MeasuredSeconds += Math.Min(got, Math.Max(0.0, seconds));
            List<double> good = uts.Where(u => u.Good).Select(u => u.UT).OrderBy(u => u).ToList();
            foreach ((int m, double from, double to) in ship.Line.Where(l => ship.Own.Contains(l.Member)))
                foreach ((double a, double b) in (f.Committed[m].TrackSections ?? new List<TrackSection>()).Select(s => (s.startUT, s.endUT))
                             .Concat((f.Committed[m].OrbitSegments ?? new List<OrbitSegment>()).Select(s => (s.startUT, s.endUT))))
                {
                    double lo = Math.Max(a, from), hi = Math.Min(Math.Min(b, to), ship.FlownTo);
                    if (hi - lo < 4.0 * Side)
                        continue;
                    ship.Said.Stretches++;
                    int n = good.BinarySearch(lo);
                    n = n < 0 ? ~n : n;
                    if (n < good.Count && good[n] <= hi)
                        ship.Said.MeasuredStretches++;
                }
        }

        // ------------------------------------------------------------------ dropped stages: drawn at all

        // What a recording can be drawn from.
        private static string Holds(Recording rec)
            => "sections " + string.Join(" ", (rec.TrackSections ?? new List<TrackSection>()).Select(s => s.referenceFrame + "/" + s.environment + "/" + (s.frames?.Count ?? 0)
                + "/" + (s.bodyFixedFrames?.Count ?? 0))) + ", orbits " + (rec.OrbitSegments?.Count ?? 0) + ", points " + (rec.Points?.Count ?? 0);

        private void DroppedStages(int launch, LaunchTable.Launch at)
        {
            for (int i = 0; i < f.Committed.Count; i++)
            {
                Recording rec = f.Committed[i];
                if (!rec.IsDebris || !f.Tree.Recordings.ContainsKey(rec.RecordingId))
                    continue;
                CheckShip said = report.Ships.Find(s => s.Head == ShipRowId.Recorded(rec.RecordingId));
                if (said == null)
                    report.Ships.Add(said = StageOf(rec));
                var stage = new Ship { Said = said };
                Ship from = ships.Find(s => s.Own.Contains(rec.LoopSyncParentIdx));
                if (GhostPlaybackLogic.UnitMemberOverlaps(f.Unit))
                {
                    Say("A8", CheckVerdict.NotMeasured, launch, stage, "dropped stage", "copies of the flight run side by side, and the probe does not play stages then");
                    continue;
                }
                if (from == null)
                {
                    Say("A8", CheckVerdict.Fault, launch, stage, "dropped stage: the recording it fell from is not part of the loop");
                    continue;
                }
                if (LaunchTable.Cuts(f.UnitOf(rec.LoopSyncParentIdx), at.Cycle).Any(c => rec.StartUT > c.StartUT && rec.EndUT < c.EndUT))
                {
                    Say("A8", CheckVerdict.Accepted, launch, stage, "dropped stage not drawn", "it falls off in a stretch this launch leaves out, see A2", recorded: rec.StartUT);
                    continue;
                }
                if (f.UnitOf(rec.LoopSyncParentIdx).Launches.LeavesOutDroppedStage(i, at.Cycle))
                {
                    Say("A8", CheckVerdict.Accepted, launch, stage, "dropped stage not drawn", "after its changed laps it would come down beside its place", recorded: rec.StartUT);
                    continue;
                }
                const int Looks = 9;
                int drawn = 0, looked = 0;
                string none = null;
                for (int k = 0; k < Looks; k++)
                {
                    double ut = rec.StartUT + (rec.EndUT - rec.StartUT) * (k + 0.5) / Looks;
                    double end = f.EndOf(rec.LoopSyncParentIdx), live;
                    // It can fall on after the recording it fell from: the unit's clock runs on as fast as before.
                    if (!from.Film.When(at.Cycle, ut, out _, out live))
                    {
                        if (!from.Film.When(at.Cycle, end - Side, out _, out live))
                            continue;
                        live += ut - end + Side;
                    }
                    looked++;
                    var now = new List<ProbeGhost>();
                    probe.DroppedStage(i, live, now);
                    if (now.Exists(g => g.Placed && g.Cycle == at.Cycle))
                        drawn++;
                    else
                        none = now.Select(g => g.Reason).FirstOrDefault() ?? none;
                }
                Say("A8", drawn > 0 ? CheckVerdict.Ok : looked == 0 ? CheckVerdict.NotMeasured : CheckVerdict.Fault, launch, stage,
                    drawn > 0 ? "dropped stage drawn" : "dropped stage never drawn" + (none != null ? ": " + none + ", " + Holds(rec) : ""), looked == 0 ? "the launch does not show the moment it falls off" : "",
                    drawn, 1, "of " + looked + " looks", rec.StartUT);
            }
        }
    }
}
