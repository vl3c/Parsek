using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.TestCommands;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// For every moment of a ghost sample file (docs/dev/design-autotest-autorun-hooks.md, "Ghost samples") where each ghost of
    /// the flight had to stand: calculated from the save with the product's own loop builder in the bodies the game itself had,
    /// and, beside it, where the raw recording has the ship at that recorded time. A frame of a rewatch or of a plain replay
    /// takes the recording alone. The rows of <see cref="LoopCheck"/> for the launches that were flown come first: they say
    /// which differences from the recording a rule allows. harness/tools/compare_ghost_samples.py holds the samples to this.
    /// </summary>
    internal sealed class GhostExpectations
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const int MostLaunches = 8;
        // Points further apart than this say nothing between them of a ship under way: an orbit does, or the product.
        private const double SparseSeconds = 60.0;
        // A ship whose recording holds nothing for at most its first so many seconds and then a coast was on that orbit already.
        private const double LongestLeadIn = 30.0;
        // One recording may end this long before the next one of its ship begins and the two still are one flight.
        private const double LongestSeam = 1.0;

        private sealed class Moment
        {
            internal long Frame;
            internal double UT;
            internal string Mission;
            internal RouteRuns Route;
            /// <summary>The body each ghost of the frame was read over. The game counts a place from another one than the recording
            /// near an edge of space and on an aimed arc.</summary>
            internal Dictionary<(string Row, long Cycle), string> Over;
            internal bool Replays => Mission == null && Route == null;
        }

        /// <summary>The runs of a route on one timing. Its node changes with every run that leaves or delivers, its launches do
        /// not: they are counted from where it was switched on.</summary>
        private sealed class RouteRuns
        {
            internal string Key, Node;
            internal double UT;
            internal readonly List<double> StayedHome = new List<double>();

            private static readonly string[] Timing = { "id", "loopAnchorUT", "dispatchInterval", "cadenceMultiplier", "shipsFromUT", "spanStartFloorUT", "endWindowId" };

            /// <summary>The runs a route node belongs to, or null while the route is switched off.</summary>
            internal static RouteRuns Of(string text, double ut, List<RouteRuns> known)
            {
                ConfigNode node = Parsed(text);
                if (node.GetValue("status") == RouteStatus.Paused.ToString())
                    return null;
                string key = string.Join("|", Timing.Select(t => node.GetValue(t)));
                RouteRuns runs = known.Find(r => r.Key == key);
                if (runs == null)
                    known.Add(runs = new RouteRuns { Key = key, Node = text, UT = ut });
                foreach (ConfigNode held in node.GetNodes("HELD_LAUNCH").Where(h => h.GetValue("notSent") == true.ToString()))
                    runs.StayedHome.Add(double.Parse(held.GetValue("launchUT"), IC));
                return runs;
            }
        }

        private readonly LoopWorld world;
        private readonly string tree;
        private readonly TextWriter to;
        private readonly Dictionary<string, Recording> recordings;

        private GhostExpectations(LoopWorld world, string tree, TextWriter to)
        {
            world.SpinBodies();
            world.JoinOrbits();
            this.world = world;
            this.tree = tree;
            this.to = to;
            recordings = RecordingStore.CommittedRecordings.Where(r => r.TreeId == tree).GroupBy(r => r.RecordingId).ToDictionary(g => g.Key, g => g.First());
            // The positioner looks its bridges up with the bodies of the game, which are not here: build them before the first answer.
            foreach (Recording r in recordings.Values)
                CoastBridgePlayback.Bridges(r, world.BridgeBodyOf);
        }

        /// <summary>Answers for one tree of a save, named by the start of its id.</summary>
        internal static void Write(string save, string samples, string treePrefix, TextWriter to)
        {
            List<Dictionary<string, object>> rows = File.ReadLines(samples).Where(l => l.EndsWith("}", StringComparison.Ordinal))
                .Select(l => (Dictionary<string, object>)PartParityJsonReader.Parse(l)).ToList();
            using (LoopWorld world = LoopWorld.From(Bodies(rows)))
            {
                CareerLoopSweepTests.Load(save, world, out _, treePrefix);
                // It says on which day a ship left the world. A save of an older build may have none.
                string ledger = Path.Combine(save, "Parsek", "GameState", "ledger.pgld");
                if (File.Exists(ledger) && !Ledger.LoadFromFile(ledger))
                    throw new InvalidDataException("the ledger of the save could not be read: " + ledger);
                RecordingTree tree = RecordingStore.CommittedTrees.Single(t => t.Id.StartsWith(treePrefix, StringComparison.Ordinal));
                WriteFromStore(world, rows, tree.Id, to);
            }
        }

        /// <summary>The same for a flight that is in the store already.</summary>
        internal static void WriteFromStore(LoopWorld world, List<Dictionary<string, object>> rows, string tree, TextWriter to)
        {
            var one = new GhostExpectations(world, tree, to);
            LoopCheck.WithUnitysTurns(world, () => one.Go(Moments(rows, tree)));
        }

        // ------------------------------------------------------------------ the sample file

        private static string Text(Dictionary<string, object> row, string key) => row.TryGetValue(key, out object v) ? v as string : null;
        private static double Number(Dictionary<string, object> row, string key) => row.TryGetValue(key, out object v) && v is double d ? d : double.NaN;

        /// <summary>The bodies as the game had them, in its own order (a vessel's orbit names its body by that number).</summary>
        internal static LoopWorldBody[] Bodies(List<Dictionary<string, object>> rows)
        {
            var bodies = new List<LoopWorldBody>();
            foreach (Dictionary<string, object> r in rows.Where(r => Text(r, "k") == "body"))
            {
                if (bodies.Exists(b => b.Name == Text(r, "name")))
                    continue;
                bodies.Add(new LoopWorldBody
                {
                    Name = Text(r, "name"), Parent = Text(r, "parent"), Radius = Number(r, "radius"), Mu = Number(r, "mu"), RotationPeriod = Number(r, "day"),
                    InitialRotationDeg = Number(r, "turn0"), TidallyLocked = Number(r, "locked") == 1.0, Soi = Number(r, "soi"), AtmosphereDepth = Number(r, "air"),
                    Sma = Number(r, "sma"), Ecc = Number(r, "ecc"), IncDeg = Number(r, "inc"), LanDeg = Number(r, "lan"), ArgPeDeg = Number(r, "argpe"),
                    MeanAnomalyAtEpoch = Number(r, "mna"), Epoch = Number(r, "epoch"), TurnsBelow = r.ContainsKey("turnsBelow") ? Number(r, "turnsBelow") : 0.0,
                });
            }
            return bodies.ToArray();
        }

        // The trees each scene of the file rewatched. A run can rewatch several missions, and one of them says nothing of another
        // that flew at the same time.
        private static List<HashSet<string>> RewatchedTrees(List<Dictionary<string, object>> rows)
        {
            var treeOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Dictionary<string, object> g in rows.Where(r => Text(r, "k") == "g"))
                treeOf[Text(g, "id")] = Text(g, "tree");
            var scenes = new List<HashSet<string>>();
            foreach (Dictionary<string, object> r in rows)
                if (Text(r, "k") == "meta")
                    scenes.Add(new HashSet<string>());
                else if (Text(r, "k") == "f" && Number(r, "rewatch") == 1.0 && Text(r, "watch") is string on && treeOf.TryGetValue(on, out string its))
                    scenes[scenes.Count - 1].Add(its);
            return scenes;
        }

        private static List<Moment> Moments(List<Dictionary<string, object>> rows, string tree)
        {
            var moments = new List<Moment>();
            var had = new Dictionary<(long, double), Moment>();
            string mission = null;
            RouteRuns route = null;
            var routes = new List<RouteRuns>();
            bool known = false, rewatch = false, off = false, others = false;
            List<HashSet<string>> rewatched = RewatchedTrees(rows);
            int scene = 0;
            Moment Add(Dictionary<string, object> r)
            {
                double ut = Number(r, "ut");
                if (!known || off && !rewatch || others && rewatch)
                    return null;
                if (!had.TryGetValue(((long)Number(r, "n"), ut), out Moment m))
                {
                    had[((long)Number(r, "n"), ut)] = m = new Moment { Frame = (long)Number(r, "n"), UT = ut, Mission = rewatch ? null : mission, Route = rewatch ? null : route };
                    moments.Add(m);
                }
                return m;
            }
            foreach (Dictionary<string, object> r in rows)
            {
                switch (Text(r, "k"))
                {
                    case "meta":
                        known = false;
                        HashSet<string> watched = rewatched[scene++];
                        others = watched.Count > 0 && !watched.Contains(tree);
                        break;
                    case "tree" when Text(r, "id") == tree:
                        (known, mission) = (true, Text(r, "mission"));
                        route = mission == null && Text(r, "route") is string node ? RouteRuns.Of(node, Number(r, "ut"), routes) : null;
                        // A route that is switched off shows nothing, and is no replay of the recording either.
                        off = mission == null && route == null && Text(r, "route") != null;
                        break;
                    case "f":
                        rewatch = Number(r, "rewatch") == 1.0;
                        if (Number(r, "all") == 1.0)
                            Add(r);
                        break;
                    case "g" when Text(r, "tree") == tree:
                        Moment of = Add(r);
                        if (of != null && Text(r, "body") != null)
                            (of.Over = of.Over ?? new Dictionary<(string, long), string>())[(Text(r, "id"), (long)Number(r, "c"))] = Text(r, "body");
                        break;
                }
            }
            return moments;
        }

        // ------------------------------------------------------------------ the answers

        private void Go(List<Moment> moments)
        {
            int flight = 0;
            bool shipsSaid = false;
            foreach (IGrouping<string, Moment> of in moments.GroupBy(m => m.Replays ? "" : (m.Mission ?? "") + "\n" + (m.Route?.Key ?? "")))
            {
                flight++;
                Moment first = of.First();
                if (first.Replays)
                {
                    to.WriteLine(new GhostSampleLog.Line("flight").Put("fl", flight).Put("mode", "replay").End());
                    foreach (Moment m in of)
                        Replayed(m, flight);
                    continue;
                }
                LoopFlight looped = Looped(first);
                to.WriteLine(new GhostSampleLog.Line("flight").Put("fl", flight).Put("mode", first.Mission != null ? "loop" : "route").Put("refusal", looped.Refusal).End());
                if (looped.Refusal != null)
                    continue;
                double last = of.Max(m => m.UT);
                bool stays = first.Route != null && first.Route.StayedHome.Count > 0;
                int launches = 1;
                while (launches < MostLaunches && LaunchTable.First(looped.Unit, launches + 1).Skip(launches).Any(l => l.UT < last))
                    launches++;
                // Counted here for the first ship alone, there over all that are under way at once.
                LoopCheck.Run(looped, launches * looped.Ships).WriteJson(to, flight);
                shipsSaid = true;
                List<(LoopFlight F, ReplayProbe Probe)> ships = Enumerable.Range(0, looped.Ships)
                    .Select(s => s == 0 ? looped : looped.FurtherShip(s)).Select(f => (f, new ReplayProbe(f) { FollowsPredictedEndings = true })).ToList();
                foreach (Moment m in of)
                {
                    Frame(m, flight);
                    foreach ((LoopFlight f, ReplayProbe probe) in ships)
                        if (!stays || !first.Route.StayedHome.Exists(ut => Math.Abs(ut - LaunchBefore(f, m.UT)) < 2.0))
                            Drawn(m, f, probe);
                }
            }
            // A flight that was only replayed has no loop to name its ships, and the comparison has to know which recordings are one ship.
            if (shipsSaid || flight == 0)
                return;
            var recorded = new LoopCheckReport();
            recorded.Ships.AddRange(LoopCheck.ShipsOf(RecordingStore.CommittedTrees.Single(t => t.Id == tree)));
            recorded.WriteShips(to, flight);
        }

        private static double LaunchBefore(LoopFlight f, double ut)
        {
            int n = 1;
            while (n < MostLaunches && LaunchTable.First(f.Unit, n + 1).Skip(n).Any(l => l.UT <= ut))
                n++;
            return LaunchTable.First(f.Unit, n).Where(l => l.UT <= ut).Select(l => l.UT).DefaultIfEmpty(double.NaN).Last();
        }

        private void Frame(Moment m, int flight) => to.WriteLine(new GhostSampleLog.Line("at").Put("n", m.Frame).Put("ut", m.UT, "F6").Put("fl", flight).End());

        // The loop as the game had it: from its own mission or route node, switched on when that says.
        private LoopFlight Looped(Moment m)
        {
            LoopFlight f = LoopFlight.FromStore(world, "samples", tree);
            LoopFlight.ForgetBuilds();
            if (m.Mission != null)
            {
                f.Mission = Mission.Load(Parsed(m.Mission));
                f.NowUT = f.Mission.LoopAnchorUT;
                return f.Build();
            }
            RouteStore.ResetForTesting();
            f.Route = RouteCodec.DeserializeFrom(Parsed(m.Route.Node));
            if (f.Route == null)
            {
                f.Refusal = "the route node of the samples does not load";
                return f;
            }
            RouteStore.AddRoute(f.Route);
            f.NowUT = m.Route.UT;
            f.Mission = RouteBackingMission.BuildMission(f.Route, f.NowUT);
            return f.Build();
        }

        private static ConfigNode Parsed(string text)
        {
            ConfigNode parsed = ConfigNode.Parse(text);
            return parsed.nodes.Count == 1 && parsed.values.Count == 0 ? parsed.nodes[0] : parsed;
        }

        /// <summary>Every ghost of the flight at a live time, its dropped stages among them.</summary>
        internal static List<ProbeGhost> Shown(LoopFlight f, ReplayProbe probe, double live)
        {
            List<ProbeGhost> ghosts = probe.Flight(live);
            var members = new HashSet<int>(f.Members);
            if (!GhostPlaybackLogic.UnitMemberOverlaps(f.Unit))
                for (int i = 0; i < f.Committed.Count; i++)
                    if (f.Committed[i].LoopSyncParentIdx >= 0 && !members.Contains(i) && members.Contains(f.Committed[i].LoopSyncParentIdx)
                        && f.Tree.Recordings.ContainsKey(f.Committed[i].RecordingId))
                        probe.DroppedStage(i, live, ghosts);
            return ghosts;
        }

        private void Drawn(Moment m, LoopFlight f, ReplayProbe probe)
        {
            foreach (ProbeGhost g in Shown(f, probe, m.UT))
            {
                Recording row = f.Committed[g.Member];
                GhostSampleLog.Line line = Line(m, row.RecordingId, g.Cycle, g.ReplayUT);
                if (g.Placed)
                {
                    string over = m.Over != null && m.Over.TryGetValue((row.RecordingId, g.Cycle), out string read) && world.Has(read) ? read : g.Body;
                    Put(line, "", over, Ground(world, over, g.Pos - world.BodyPos(over, m.UT), m.UT));
                    // The place is written over the body the game used; whether it may use that one is for the comparison to say.
                    if (over != g.Body)
                        line.Put("own", g.Body);
                    if (g.Beside != 0)
                        line.Put("beside", g.Beside).Put("gap", (g.Pos - world.StationPos(g.Beside, m.UT)).magnitude, "F2").Put("side", g.BySide, "F2").Put("over", g.ByOwnPath, "F2");
                }
                else
                    line.Put("no", g.Reason ?? "not placed");
                line.Put("held", g.Held ? 1 : 0).Put("next", g.NextCopy ? 1 : 0).Put("circ", !f.Committed[g.Member].IsDebris && probe.Circling(g.Member, m.UT, g.ReplayUT) ? 1 : 0);
                PutRecorded(line, ShipRowId.Recorded(row.RecordingId), g.ReplayUT);
                to.WriteLine(line.End());
            }
        }

        // A rewatch and a plain replay show the recording on its own clock.
        private void Replayed(Moment m, int flight)
        {
            Frame(m, flight);
            // The file holds microseconds.
            foreach (Recording rec in recordings.Values.Where(r => m.UT >= r.StartUT - 1e-5 && m.UT <= r.EndUT + 1e-5))
            {
                double ut = Math.Max(rec.StartUT, Math.Min(rec.EndUT, m.UT));
                GhostSampleLog.Line line = Line(m, rec.RecordingId, null, m.UT);
                if (Raw(rec, ut, out string body, out Vector3d at, out string from, out double loose))
                    Put(line, "", body, at);
                else
                    line.Put("no", from);
                PutRecorded(line, rec.RecordingId, ut);
                to.WriteLine(line.End());
            }
            foreach ((Recording rec, Recording next) in Waits)
                if (m.UT < next.StartUT - 1e-5 && Resting(m, rec, next, out GhostSampleLog.Line line, out string on, out Vector3d stands))
                {
                    line.Put("next", next.RecordingId);
                    // Without the mark the game may put the real ship there instead of a ghost, unless the two are one mission.
                    if (rec.TreeId != next.TreeId && rec.TerminalSpawnSupersededByRecordingId == null)
                        line.Put("real", 1);
                    Put(line, "", on, stands);
                    to.WriteLine(line.End());
                }
            // Not asked for either: the game keeps no ghost whose orbit runs into the ground or the air.
            foreach ((Recording rec, double until) in Leaving)
                if (m.UT < until - 1e-5 && Resting(m, rec, null, out GhostSampleLog.Line line, out string on, out Vector3d stands))
                {
                    line.Put("until", until, "F3").Put("real", 1);
                    Put(line, "", on, stands);
                    to.WriteLine(line.End());
                }
        }

        private bool Resting(Moment m, Recording rec, Recording next, out GhostSampleLog.Line line, out string on, out Vector3d stands)
        {
            (line, on, stands) = (null, null, Vector3d.zero);
            if (m.UT <= rec.EndUT + 1e-5 || !Rest(rec, next, m.UT, out on, out stands))
                return false;
            line = new GhostSampleLog.Line("rest").Put("n", m.Frame).Put("ut", m.UT, "F6").Put("id", rec.RecordingId).Put("ends", rec.TerminalStateValue.ToString());
            return true;
        }

        // A ship nothing takes on, a dropped stage too, is drawn where it was left until the day it is recovered, terminated or destroyed.
        private List<(Recording Rec, double Until)> Leaving
            => leaving ?? (leaving = LeavingOf(recordings.Values.Except(Waits.Select(w => w.Rec))));
        private List<(Recording Rec, double Until)> leaving;

        internal static List<(Recording Rec, double Until)> LeavingOf(IEnumerable<Recording> all)
            => all.Where(EndsStandingOrInOrbit).Select(r => (r, GhostPlaybackLogic.LeavesTheWorldLaterAtUT(r))).Where(l => !double.IsNaN(l.Item2)).ToList();

        // The game keeps no other ending in sight: a stage that fell on is gone, not held in the air where its recording ended.
        private static bool EndsStandingOrInOrbit(Recording r)
            => r.TerminalStateValue == TerminalState.Landed || r.TerminalStateValue == TerminalState.Splashed || r.TerminalStateValue == TerminalState.Orbiting;

        // Between two flights a ship is drawn where it was left (route-and-loop-rules.md, "The ship is always drawn"): the recordings that
        // end with the ship standing or in orbit, each with the one that takes the same ship on, which may be of another mission.
        private List<(Recording Rec, Recording Next)> Waits =>
            waits ?? (waits = WaitsOf(RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees.SelectMany(t => t.BranchPoints)).Where(w => recordings.ContainsKey(w.Rec.RecordingId)).ToList());
        private List<(Recording Rec, Recording Next)> waits;

        internal static List<(Recording Rec, Recording Next)> WaitsOf(IEnumerable<Recording> all, IEnumerable<BranchPoint> branches = null)
        {
            // A docking names the ship docked with, and the joined ship may fly on as the other one.
            List<BranchPoint> docks = (branches ?? new BranchPoint[0]).Where(b => b.Type == BranchPointType.Dock && b.TargetVesselPersistentId != 0).ToList();
            bool Joins(Recording ship, Recording joined) => docks.Exists(b => b.Id == joined.ParentBranchPointId && b.TargetVesselPersistentId == ship.VesselPersistentId
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(b.TargetVesselGuid, ship.RecordedVesselGuid));
            List<Recording> flown = all.Where(r => !r.IsDebris).ToList();
            var found = new List<(Recording, Recording)>();
            foreach (Recording rec in flown.Where(EndsStandingOrInOrbit))
            {
                List<Recording> same = flown.Where(r => r != rec && (VesselLaunchIdentity.RecordingsShareLaunch(rec, r) || r.RecordingId == rec.TerminalSpawnSupersededByRecordingId || Joins(rec, r))).ToList();
                // Two recordings of one ship at one time: one of them was flown again, and nothing here says which one counts.
                if (same.Exists(r => r.StartUT < rec.EndUT - LongestSeam && r.EndUT > rec.StartUT + LongestSeam))
                    continue;
                Recording next = same.Where(r => r.EndUT > rec.EndUT).OrderBy(r => r.StartUT).FirstOrDefault();
                if (next != null && next.StartUT > rec.EndUT + LongestSeam)
                    found.Add((rec, next));
            }
            return found;
        }

        // Where a ship is after the end of its recording: on the ground where that ended, or on the orbit stored at its end, which the end
        // spawn would use. That is not always the last segment, and over weeks the two drift metres apart. Which one it is comes from the
        // product; where the ship is on it does not.
        private bool Rest(Recording rec, Recording next, double ut, out string body, out Vector3d at)
        {
            if (rec.TerminalStateValue != TerminalState.Orbiting)
                return Raw(rec, rec.EndUT, out body, out at, out _, out _);
            (body, at) = (null, Vector3d.zero);
            if (!coasts.TryGetValue(rec.RecordingId, out OrbitSegment? on))
                coasts[rec.RecordingId] = on = EndOrbitOf(rec, world.BridgeBodyOf) is OrbitSegment chosen && world.Has(chosen.bodyName) ? chosen : (OrbitSegment?)null;
            if (on == null)
                return false;
            Vector3d there = world.OrbitPos(on.Value, ut);
            // As on an orbit inside a recording (Raw): the orbit is the way of the centre of mass, and the game draws the root part.
            if (OrbitPointJoin.TryBuild(on.Value, new OrbitJoinRequest { Rec = rec, PastEnd = true, Next = next }, world.BridgeBodyOf, out OrbitPointJoin join) && join.Active)
                there += OrbitPointJoin.ToFrame(join.OffsetAt(ut), there, world.OrbitVel(on.Value, ut));
            (body, at) = (on.Value.bodyName, Ground(world, on.Value.bodyName, there, ut));
            return true;
        }

        // The stored orbit can be one from before the last burn. The game flies on from the last frames of the coast after it
        // (ParsekPlaybackPolicy.TryResolveContinuationEndOrbit, which asks the spawn for it and needs the game's bodies). A recording that
        // ends in the burn itself has no such coast: the game keeps the stored orbit, and that ghost reads as a fault here, which it is.
        internal static OrbitSegment? EndOrbitOf(Recording rec, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            => ParsekPlaybackPolicy.IsStoredOrbitOlderThanItsEnd(rec) && RecordedEndOrbit.TryBuild(rec, out OrbitSegment flown, out _, out _, bodies) ? flown
                : ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(rec, false, out OrbitSegment stored, out _, out _, false, bodies) ? stored : (OrbitSegment?)null;

        private readonly Dictionary<string, OrbitSegment?> coasts = new Dictionary<string, OrbitSegment?>(StringComparer.Ordinal);

        private static GhostSampleLog.Line Line(Moment m, string id, long? cycle, double ut)
        {
            var line = new GhostSampleLog.Line("x").Put("n", m.Frame).Put("ut", m.UT, "F6").Put("id", id);
            if (cycle.HasValue)
                line.Put("c", cycle.Value);
            return line.Put("rut", ut, "F6");
        }

        private static void Put(GhostSampleLog.Line line, string prefix, string body, Vector3d at)
            => line.Put(prefix + "body", body).Put(prefix + "lat", at.x, "F9").Put(prefix + "lon", at.y, "F9").Put(prefix + "alt", at.z, "F3");

        private void PutRecorded(GhostSampleLog.Line line, string id, double ut)
        {
            if (!recordings.TryGetValue(id, out Recording rec))
                return;
            if (Raw(rec, ut, out string body, out Vector3d at, out string from, out double loose))
            {
                Put(line, "r", body, at);
                line.Put("rtol", loose, "F2");
                if (Eased(rec, ut, from) is double led)
                    line.Put("ease", led, "F2");
                if (from == "points")
                {
                    bool bends = Bent(rec, ut, out Vector3d arc, out double meters, out ArcSpeeds? speeds);
                    if (bends)
                        Put(line, "a", body, arc);
                    line.Put("bend", bends ? meters : 0.0, "F2");
                    if (speeds is ArcSpeeds held)
                        line.Put("bendoff", held.Off, "F3").Put("bendtol", held.Allowed, "F3").Put("bendopen", held.Open, "F2");
                }
            }
            if (PartsLeft(rec, ut) is int parts)
                line.Put("rparts", parts);
            // On a joint itself a microsecond decides which of two recorded pieces is read.
            line.Put("rsrc", from).Put("j", Joints(rec).Select(j => Math.Abs(j - ut)).DefaultIfEmpty(double.NaN).Min(), "F3");
        }

        // ------------------------------------------------------------------ the raw recording

        // Latitude, longitude and height over a body of a place relative to its centre: LoopWorld.SurfaceOffset the other way.
        internal static Vector3d Ground(LoopWorld world, string body, Vector3d offset, double ut)
        {
            double r = offset.magnitude;
            Vector3d zero = world.SurfaceOffset(body, 0.0, 0.0, 0.0, ut);
            double lon = (Math.Atan2(offset.y, offset.x) - Math.Atan2(zero.y, zero.x)) * 180.0 / Math.PI;
            return new Vector3d(Math.Asin(Math.Max(-1.0, Math.Min(1.0, offset.z / r))) * 180.0 / Math.PI, Wrapped(lon), r - world[body].Radius);
        }

        private static double Wrapped(double degrees) => degrees - 360.0 * Math.Floor((degrees + 180.0) / 360.0);

        /// <summary>Where a recording has its ship, from the recorded points and orbits themselves, so that a fault of the
        /// product's path code shows, but for its bend between two points (<see cref="Bent"/>). Only a stretch recorded beside another ship with no place over the ground of
        /// its own, and a gap, are asked of the product's positioner.</summary>
        internal bool Raw(Recording rec, double ut, out string body, out Vector3d at, out string from, out double loose)
        {
            (body, at, from, loose) = (null, Vector3d.zero, null, 0.0);
            int s = rec.TrackSections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            List<TrajectoryPoint> points = rec.Points;
            List<OrbitSegment> orbits = rec.OrbitSegments;
            if (s >= 0)
            {
                TrackSection sec = rec.TrackSections[s];
                points = sec.referenceFrame == ReferenceFrame.Relative ? sec.bodyFixedFrames : sec.referenceFrame == ReferenceFrame.Absolute ? sec.frames : null;
                orbits = sec.referenceFrame == ReferenceFrame.OrbitalCheckpoint && sec.checkpoints != null && sec.checkpoints.Count > 0 ? sec.checkpoints : orbits;
            }
            else if (LeadIn(rec, ut) is OrbitSegment began)
                (points, orbits) = (null, new List<OrbitSegment> { began });
            else if (OrbitInGap(rec, ut) is OrbitSegment held)
                (points, orbits) = (null, new List<OrbitSegment> { held });
            else if (rec.TrackSections != null && rec.TrackSections.Exists(x => x.referenceFrame == ReferenceFrame.Relative))
                points = null; // flat points of such a recording may be offsets
            if (Between(points, ut, out TrajectoryPoint a, out TrajectoryPoint b))
            {
                double k = b.ut > a.ut ? (ut - a.ut) / (b.ut - a.ut) : 0.0, seconds = b.ut - a.ut;
                body = a.bodyName;
                at = Straight(a, b, k, world[body].Radius);
                double r = world[body].Radius + at.z;
                // Half as far again as the bend of a steady pull, for one that changes: the pull of the body and that of the engines or
                // the air, which is how much the recorded speed changes from one point to the next; and the turning of the body, over which
                // a steady way is a bent one (far out over Duna that is all there is).
                double spin = world[body].angularVelocity.magnitude, speed = seconds > 0.0 ? (Fixed(b, world[body].Radius) - Fixed(a, world[body].Radius)).magnitude / seconds : 0.0;
                double pull = 2.0 * world[body].gravParameter / (r * r) + 1.5 * spin * (2.0 * speed + spin * r);
                loose = (pull * seconds + 1.5 * (b.velocity - a.velocity).magnitude) * seconds / 8.0;
                from = "points";
                return true;
            }
            foreach (OrbitSegment o in Enumerable.Reverse(orbits ?? new List<OrbitSegment>()))
            {
                if (ut < o.startUT - 1e-6 || ut > o.endUT + 1e-6 || !world.Has(o.bodyName))
                    continue;
                (body, from) = (o.bodyName, "orbit");
                Vector3d on = world.OrbitPos(o, ut);
                // An orbit is the way of the centre of mass and a point the place of the root part: the game draws the one moved onto the other.
                if (OrbitPointJoin.TryBuild(o, new OrbitJoinRequest { Rec = rec }, world.BridgeBodyOf, out OrbitPointJoin join) && join.Active)
                    on += OrbitPointJoin.ToFrame(join.OffsetAt(ut), on, world.OrbitVel(o, ut));
                at = Ground(world, body, on, ut);
                return true;
            }
            if (rec.SurfacePos.HasValue && (rec.Points == null || rec.Points.Count == 0))
            {
                SurfacePosition stood = rec.SurfacePos.Value;
                (body, at, from) = (stood.body, new Vector3d(stood.latitude, Wrapped(stood.longitude), stood.altitude), "ground");
                return true;
            }
            return Positioned(rec, ut, out body, out at, out from);
        }

        /// <summary>The orbit a recording begins with, from the recording's start on, at a time before its first section: of a ship
        /// that undocked in orbit and of which nothing was kept until its first coast. Null for every other recording and time.
        /// Read here from the recording alone, so that the product's rule for these seconds is held to it.</summary>
        internal static OrbitSegment? LeadIn(Recording rec, double ut)
        {
            if (rec.IsDebris || rec.TrackSections == null || rec.TrackSections.Count == 0)
                return null;
            TrackSection first = rec.TrackSections[0];
            double from = rec.StartUT;
            if (ut < from - 1e-6 || ut >= first.startUT || first.startUT - from > LongestLeadIn
                || first.referenceFrame != ReferenceFrame.OrbitalCheckpoint || first.checkpoints == null || first.checkpoints.Count == 0
                || first.environment == SegmentEnvironment.Atmospheric || first.environment == SegmentEnvironment.SurfaceMobile
                || first.environment == SegmentEnvironment.SurfaceStationary
                || rec.Points != null && rec.Points.Count > 0 && rec.Points[0].ut < first.startUT)
                return null;
            OrbitSegment on = first.checkpoints[0];
            on.startUT = from;
            return on;
        }

        /// <summary>The orbit of the coast after a gap between two sections, from the time it was read on: the ship was on it from then,
        /// and the straight line between the points round the gap is metres beside it. Null where the gap is not such a one, and for debris, which the game may
        /// take away in a gap.</summary>
        internal static OrbitSegment? OrbitInGap(Recording rec, double ut)
        {
            int next = rec.TrackSections == null || rec.IsDebris ? -1 : rec.TrackSections.FindIndex(x => x.startUT > ut);
            if (next < 1 || !(rec.TrackSections[next - 1].endUT <= ut) || rec.TrackSections[next].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                || rec.TrackSections[next].checkpoints == null || rec.TrackSections[next].checkpoints.Count == 0)
                return null;
            OrbitSegment on = rec.TrackSections[next].checkpoints[0];
            if (on.isPredicted || on.epoch > ut || Math.Abs(on.startUT - rec.TrackSections[next].startUT) > 1e-3)
                return null;
            on.startUT = on.epoch;
            return on;
        }

        // On the straight line between two points. Latitude and longitude read in between follow the ground instead, 34 m above that
        // line in the middle of 6.6 km at 25 km over Dres.
        internal static Vector3d Straight(TrajectoryPoint a, TrajectoryPoint b, double k, double radius)
        {
            Vector3d from = Fixed(a, radius);
            return Read(from + (Fixed(b, radius) - from) * k, radius);
        }

        // Turning with the body, z along its pole.
        internal static Vector3d Fixed(TrajectoryPoint p, double radius)
        {
            double la = p.latitude * Math.PI / 180.0, lo = p.longitude * Math.PI / 180.0, h = radius + p.altitude;
            return new Vector3d(h * Math.Cos(la) * Math.Cos(lo), h * Math.Cos(la) * Math.Sin(lo), h * Math.Sin(la));
        }

        private static Vector3d Read(Vector3d on, double radius)
        {
            double r = on.magnitude;
            return new Vector3d(Math.Asin(Math.Max(-1.0, Math.Min(1.0, on.z / r))) * 180.0 / Math.PI, Math.Atan2(on.y, on.x) * 180.0 / Math.PI, r - radius);
        }

        /// <summary>Where the game's rule for the two points round a time (<see cref="CoastArc"/>) bends the way between them to, and how
        /// far that is from the straight line; false where it draws the line. The rule is the product's own, so a fault in it is
        /// in this answer too. <paramref name="speeds"/> holds the whole bend to the speeds recorded at its two points.</summary>
        internal bool Bent(Recording rec, double ut, out Vector3d at, out double meters, out ArcSpeeds? speeds)
        {
            (at, meters, speeds) = (Vector3d.zero, 0.0, null);
            int s = rec.TrackSections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            if (s < 0)
                return false;
            CoastArcScope scope = CoastArcScope.ForSection(rec.TrackSections[s]);
            if (!scope.HasCurve || !Between(scope.Samples, ut, out TrajectoryPoint a, out TrajectoryPoint b) || !(b.ut > a.ut))
                return false;
            CelestialBody body = world[a.bodyName];
            // The rule has y along the pole.
            Vector3d World(TrajectoryPoint p) => Fixed(p, body.Radius).xzy;
            Vector3d from = World(a), to = World(b);
            var round = new CoastArcBody(Vector3d.zero, body.gravParameter, body.angularVelocity);
            double k = (ut - a.ut) / (b.ut - a.ut);
            if (!CoastArc.IsCurvedPair(scope, -1, a, b, from, to, round, World, out CoastArcKick kick, out _)
                || !CoastArc.TryEvaluate(from, to, b.ut - a.ut, (float)k, round, kick, out Vector3d on))
                return false;
            meters = (on - (from + (to - from) * k)).magnitude;
            at = Read(on.xzy, body.Radius);
            Vector3d Way(float share) => CoastArc.TryEvaluate(from, to, b.ut - a.ut, share, round, kick, out Vector3d way) ? way.xzy : new Vector3d(double.NaN, 0.0, 0.0);
            speeds = ArcSpeeds.Of(scope.Samples, scope.Samples.FindLastIndex(p => p.ut == a.ut), scope.Burns, body, Way);
            return true;
        }

        /// <summary>A predicted orbit after the last recorded point begins beside that point, and the game leads the ship from the one
        /// onto the other over some seconds: how much of the way between them is left at a time, or null when there is none.</summary>
        private double? Eased(Recording rec, double ut, string from)
        {
            if (from != "orbit" || rec.Points == null || rec.Points.Count == 0)
                return null;
            TrajectoryPoint last = rec.Points[rec.Points.Count - 1];
            OrbitSegment? on = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, ut);
            if (!on.HasValue || !on.Value.isPredicted || ut <= last.ut || on.Value.bodyName != last.bodyName)
                return null;
            double left = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(last.ut, ut,
                GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(last.ut, on.Value.startUT));
            int s = rec.TrackSections == null ? -1 : rec.TrackSections.FindLastIndex(x => x.startUT <= last.ut + 1e-6);
            if (s >= 0 && rec.TrackSections[s].referenceFrame == ReferenceFrame.Relative)
            {
                List<TrajectoryPoint> ground = rec.TrackSections[s].bodyFixedFrames;
                if (ground == null || ground.Count == 0)
                    return null;
                last = ground[ground.Count - 1];
            }
            Vector3d point = world.SurfaceOffset(last.bodyName, last.latitude, last.longitude, last.altitude, last.ut);
            return left > 1e-6 ? left * (point - world.OrbitPos(on.Value, last.ut)).magnitude : (double?)null;
        }

        /// <summary>How many parts of the ship a recording still has at a time: those it began with less what its own part events
        /// dropped or destroyed until then. Null when it names no parts.</summary>
        internal static int? PartsLeft(Recording rec, double ut)
        {
            // What the game builds the ghost from (GhostVisualBuilder.GetGhostSnapshot).
            ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
            ConfigNode[] nodes = snapshot?.GetNodes("PART");
            if (nodes == null || nodes.Length == 0)
                return null;
            uint[] pids = nodes.Select(n => uint.TryParse(n.GetValue("persistentId"), NumberStyles.Integer, IC, out uint pid) ? pid : 0u).ToArray();
            int[] parents = nodes.Select((n, i) => int.TryParse(n.GetValue("parent"), NumberStyles.Integer, IC, out int p) && p >= 0 && p < nodes.Length ? p : i).ToArray();
            int root = int.TryParse(snapshot.GetValue("root"), NumberStyles.Integer, IC, out int r) && r >= 0 && r < nodes.Length ? r : 0;
            var there = new HashSet<uint>(pids.Where(p => p != 0));
            void Drop(int part)
            {
                there.Remove(pids[part]);
                for (int i = 0; i < parents.Length; i++)
                    if (parents[i] == part && i != part)
                        Drop(i);
            }
            foreach (PartEvent e in (rec.PartEvents ?? new List<PartEvent>()).Where(e => e.ut <= ut))
            {
                int part = Array.IndexOf(pids, e.partPersistentId);
                if (e.eventType == PartEventType.Decoupled && part >= 0 && part != root)
                    Drop(part);
                else if (e.eventType == PartEventType.Destroyed || e.eventType == PartEventType.ParachuteDestroyed || e.eventType == PartEventType.InventoryPartRemoved)
                    there.Remove(e.partPersistentId);
                else if (e.eventType == PartEventType.InventoryPartPlaced)
                    there.Add(e.partPersistentId);
            }
            return there.Count;
        }

        /// <summary>The recorded times something of a recording starts or ends at.</summary>
        internal static IEnumerable<double> Joints(Recording rec) => (rec.TrackSections ?? new List<TrackSection>()).SelectMany(s => new[] { s.startUT, s.endUT })
            .Concat((rec.OrbitSegments ?? new List<OrbitSegment>()).SelectMany(s => new[] { s.startUT, s.endUT })).Append(rec.StartUT).Append(rec.EndUT);

        private static bool Between(List<TrajectoryPoint> points, double ut, out TrajectoryPoint a, out TrajectoryPoint b)
        {
            (a, b) = (default(TrajectoryPoint), default(TrajectoryPoint));
            if (points == null || points.Count < 2 || ut < points[0].ut || ut > points[points.Count - 1].ut)
                return false;
            int lo = 0, hi = points.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (points[mid].ut <= ut)
                    lo = mid;
                else
                    hi = mid;
            }
            (a, b) = (points[lo], points[hi]);
            return a.bodyName == b.bodyName && b.ut - a.ut <= SparseSeconds;
        }

        private ReplayProbe plain;
        private List<Recording> plainRows;

        private bool Positioned(Recording rec, double ut, out string body, out Vector3d at, out string from)
        {
            if (plain == null)
            {
                plainRows = RecordingStore.CommittedRecordings.ToList();
                plain = ReplayProbe.OfRecordings(world, plainRows);
            }
            bool placed = plain.Recorded(plainRows.IndexOf(rec), ut, out ProbeGhost g);
            body = g.Body;
            at = placed ? Ground(world, g.Body, g.Pos - world.BodyPos(g.Body, ut), ut) : Vector3d.zero;
            from = placed ? "product" : g.Reason ?? "not placed";
            return placed;
        }
    }
}
