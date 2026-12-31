using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The calculated side of harness/tools/compare_ghost_samples.py. With <c>PARSEK_GHOST_COMPARE_SAVE</c> set
    /// <see cref="TheSamplesOfARun_GetTheirExpectations"/> writes <see cref="GhostExpectations"/> for a sample file:
    /// <code>
    /// PARSEK_GHOST_COMPARE_SAVE     the folder of the save the run was staged from, only read
    /// PARSEK_GHOST_COMPARE_SAMPLES  parsek-ghost-samples.jsonl of the run
    /// PARSEK_GHOST_COMPARE_TREE     the start of the mission's tree id
    /// PARSEK_GHOST_COMPARE_OUT      the file to write
    /// PARSEK_GHOST_COMPARE_DRY      a number of launches: first writes the sample file itself, as the calculated flight
    ///                               would give it, to try the tool with no game
    /// PARSEK_GHOST_COMPARE_ROUTE    1: that flight is made a supply route instead of a loop
    /// </code>
    /// The tests below hold the expectations to flights whose samples are made from the calculated flight.
    /// </summary>
    [Collection("Sequential")]
    public class GhostExpectationsTests : IDisposable
    {
        private const string MunLanding = "mun-landing-recorded", Docks = "bdock-origin-redock-recorded", EvaFlight = "duna-park-recorded", Supply = "minmus-station-recorded";
        private static readonly string[] Routes = { Supply, "rover-relay-c-recorded", "depot-route-ground-stop-derived" };

        public GhostExpectationsTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        private static string Var(string name) => Environment.GetEnvironmentVariable("PARSEK_GHOST_COMPARE_" + name);

        [Fact]
        public void TheSamplesOfARun_GetTheirExpectations()
        {
            string save = Var("SAVE");
            if (string.IsNullOrEmpty(save))
                return;
            using (var to = new StreamWriter(Var("OUT")))
                if (Var("DRY") is string dry && dry.Length > 0)
                    using (var samples = new StreamWriter(Var("SAMPLES")))
                        samples.Write(Dry(save, Var("TREE"), int.Parse(dry), Var("ROUTE") == "1", to));
                else
                    GhostExpectations.Write(save, Var("SAMPLES"), Var("TREE"), to);
        }

        // The samples the calculated flight of a save would give, and what is expected of them, from one load: the next one names the
        // halves of a recording it cuts in two anew.
        private static string Dry(string save, string treePrefix, int launches, bool route, TextWriter expected)
        {
            var samples = new StringWriter();
            using (LoopWorld world = LoopWorld.Stock())
            {
                Dictionary<string, Mission> missions = CareerLoopSweepTests.Load(save, world, out double now, treePrefix);
                string tree = RecordingStore.CommittedTrees.Single(t => t.Id.StartsWith(treePrefix, StringComparison.Ordinal)).Id;
                LoopFlight looped = route ? Route(world, tree, now) : CareerLoopSweepTests.Looped(world, tree, missions, now);
                Assert.Null(looped.Refusal);
                LoopCheck.WithUnitysTurns(world, () => new DryGhostSamples(world, looped, samples).Replay().Loop(launches));
                GhostExpectations.WriteFromStore(world, Rows(samples), tree, expected);
            }
            return samples.ToString();
        }

        // catches: the halves of a recording that the pass of a load cuts in two (this save has three such cuts) known by one id in
        // the samples and by another in what is expected of them, and halves whose parts nothing is said of.
        [Fact]
        public void TheDrySamples_OfASaveTheLoadCutsAnew_AreTheRecordingsTheExpectationsName()
        {
            string save = Path.Combine(FixtureCorpus.HarnessSavesRoot(), MunLanding);
            var said = new StringWriter();
            List<Dictionary<string, object>> samples = Rows(new StringWriter(new System.Text.StringBuilder(Dry(save, "0da2", 1, false, said)))), expected = Rows(said);
            HashSet<string> onFile = new HashSet<string>(RecordingIdsOf(save));
            List<string> drawn = samples.Where(r => Text(r, "k") == "g").Select(r => Text(r, "id")).Distinct().ToList();
            Assert.Contains(drawn, id => !onFile.Contains(id));
            HashSet<string> named = new HashSet<string>(expected.Where(r => Text(r, "k") == "x").Select(r => Text(r, "id")));
            Assert.All(drawn, id => Assert.Contains(id, named));
            Assert.All(RecordingStore.CommittedRecordings.Where(r => drawn.Contains(r.RecordingId)), r => Assert.NotNull(GhostExpectations.PartsLeft(r, r.StartUT)));
            Assert.Equal(drawn.Count, RecordingStore.CommittedRecordings.Count(r => drawn.Contains(r.RecordingId)));
        }

        private static IEnumerable<string> RecordingIdsOf(string save)
            => FixtureCorpus.ScenarioNode(save).GetNodes("RECORDING_TREE").SelectMany(t => t.GetNodes("RECORDING")).Select(r => r.GetValue("recordingId"));

        // As the lane makes it: created and started at the save's own time.
        private static LoopFlight Route(LoopWorld world, string tree, double now)
        {
            LoopFlight f = LoopFlight.FromStore(world, "dry", tree);
            f.NowUT = now;
            return f.AsRoute();
        }

        private static (List<Dictionary<string, object>> Samples, List<Dictionary<string, object>> Said) Both(string fixture, Action<List<Dictionary<string, object>>> change = null)
        {
            var samples = new StringWriter();
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = LoopFlight.Fixture(world, fixture);
                f = Routes.Contains(fixture) ? f.AsRoute() : f.Loop(m => m.LoopRules107FromUT = m.LoopAnchorUT);
                Assert.Null(f.Refusal);
                LoopCheck.WithUnitysTurns(world, () => new DryGhostSamples(world, f, samples).Replay().Loop(1));
                List<Dictionary<string, object>> rows = Rows(samples);
                change?.Invoke(rows);
                var said = new StringWriter();
                GhostExpectations.WriteFromStore(world, rows, f.Tree.Id, said);
                return (rows, Rows(said));
            }
        }

        private static List<Dictionary<string, object>> Rows(StringWriter text)
            => text.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => (Dictionary<string, object>)PartParityJsonReader.Parse(l)).ToList();

        private static string Text(Dictionary<string, object> r, string key) => r.TryGetValue(key, out object v) ? v as string : null;
        private static double Number(Dictionary<string, object> r, string key) => r.TryGetValue(key, out object v) && v is double d ? d : double.NaN;

        private static double Apart(Dictionary<string, object> a, string pa, Dictionary<string, object> b, string pb, double radius)
        {
            Vector3d P(Dictionary<string, object> r, string p)
            {
                double la = Number(r, p + "lat") * Math.PI / 180.0, lo = Number(r, p + "lon") * Math.PI / 180.0, h = radius + Number(r, p + "alt");
                return new Vector3d(h * Math.Cos(la) * Math.Cos(lo), h * Math.Cos(la) * Math.Sin(lo), h * Math.Sin(la));
            }
            return (P(a, pa) - P(b, pb)).magnitude;
        }

        // catches: an exporter that builds another loop from the mission node of the samples than the one that was flown, one that
        // turns a place to the wrong ground, and a raw reading of the recording that the product's own replay does not agree with.
        [Theory]
        [InlineData(MunLanding, 0.0)]
        [InlineData(EvaFlight, 0.0)]
        [InlineData(Docks, 1.0)]
        [InlineData(Supply, 1.0)]
        [InlineData("rover-relay-c-recorded", 1.0)]
        [InlineData("depot-route-ground-stop-derived", 1.0)]
        public void TheExpectations_AreTheFlightTheSamplesCameFrom(string fixture, double stations)
        {
            (List<Dictionary<string, object>> samples, List<Dictionary<string, object>> said) = Both(fixture);
            List<Dictionary<string, object>> flights = said.Where(r => Text(r, "k") == "flight").ToList();
            Assert.Equal(new[] { "replay", Routes.Contains(fixture) ? "route" : "loop" }, flights.Select(f => Text(f, "mode")));
            Assert.All(flights, f => Assert.Null(Text(f, "refusal")));
            Assert.Contains(said, r => Text(r, "kind") == "finding");
            Dictionary<string, double> radius = samples.Where(r => Text(r, "k") == "body").ToDictionary(r => Text(r, "name"), r => Number(r, "radius"));
            var expected = said.Where(r => Text(r, "k") == "x").ToLookup(r => (Number(r, "n"), Text(r, "id"), Number(r, "c")));
            int read = 0, onRecording = 0, onJoint = 0;
            foreach (Dictionary<string, object> g in samples.Where(r => Text(r, "k") == "g"))
            {
                bool loops = Number(g, "c") >= 0.0;
                Dictionary<string, object> x = expected[(Number(g, "n"), Text(g, "id"), loops ? Number(g, "c") : double.NaN)].SingleOrDefault();
                // On a joint itself the last bit of a time decides which of two pieces is drawn, or whether a ghost is there yet.
                if (x == null || Number(x, "j") < 0.002)
                {
                    onJoint++;
                    continue;
                }
                Assert.InRange(Number(x, "rut") - Number(g, "rut"), -1e-4, 1e-4);
                Assert.Equal(Text(g, "body"), Text(x, "body"));
                double r = radius[Text(x, "body")];
                // The file rounds a place to a billionth of a degree.
                Assert.InRange(Apart(g, "", x, "", r), 0.0, (loops ? 0.1 : 5.0 + Number(x, "rtol")) + 1e-10 * (r + Number(x, "alt")));
                // The straight line between two points, or the way the game's rule bends it: nothing is left open between them.
                if (!loops && Text(x, "rsrc") == "points" && double.IsNaN(Number(x, "ease")))
                {
                    double line = Apart(g, "", x, "r", r), arc = Text(x, "abody") == null ? double.PositiveInfinity : Apart(g, "", x, "a", r);
                    Assert.InRange(Math.Min(line, arc), 0.0, 5.0);
                    Assert.InRange(Number(x, "bend"), 0.0, Number(x, "rtol") + 1.0);
                }
                read++;
                if (!loops && Text(x, "rsrc") != "product")
                    onRecording++;
            }
            Assert.True(read > 200 && onJoint * 4 < read, "ghosts read: " + read + ", on a joint: " + onJoint);
            Assert.True(onRecording > 50, "held to the recorded points and orbits: " + onRecording);
            Assert.Equal(stations > 0.0, said.Any(r => Number(r, "beside") > 0.0));
        }

        // catches: a run that only replays the flight whose expectations do not say which recordings are one ship. The comparison then
        // takes each recording for a ship of its own, and calls the one that hands over to the next missing.
        [Theory]
        [InlineData(MunLanding, 1)]
        [InlineData(Docks, 2)]
        public void AReplayAlone_NamesTheShipsOfTheFlight_AsALoopDoes(string fixture, int recordings)
        {
            List<Dictionary<string, object>> Ships(List<Dictionary<string, object>> said) => said.Where(r => Text(r, "kind") == "ship").OrderBy(r => Text(r, "ship"), StringComparer.Ordinal).ToList();
            List<Dictionary<string, object>> looped = Ships(Both(fixture).Said);
            LoopFlight.ResetProduct();
            List<Dictionary<string, object>> alone = Both(fixture, rows =>
            {
                int loop = rows.FindLastIndex(r => Text(r, "k") == "meta");
                rows.RemoveRange(loop, rows.Count - loop);
            }).Said;
            Assert.Equal("replay", Text(Assert.Single(alone, r => Text(r, "k") == "flight"), "mode"));
            string Of(Dictionary<string, object> r) => Text(r, "shipName") + " " + r["droppedStage"] + " " + r["kerbal"] + " " + Number(r, "recordedFrom") + " " + Number(r, "recordedTo") + " "
                + ((System.Collections.IEnumerable)r["recordings"]).Cast<object>().Count();
            Assert.Equal(looped.Select(Of).OrderBy(s => s, StringComparer.Ordinal), Ships(alone).Select(Of).OrderBy(s => s, StringComparer.Ordinal));
            Assert.Contains(looped, r => ((System.Collections.IEnumerable)r["recordings"]).Cast<object>().Count() >= recordings);
        }

        // catches: a place expected on the bare orbit, the way of the ship's centre of mass, where the game draws the ghost at the place
        // of its root part (OrbitPointJoin): metres off on every coast of a ship that is longer on one side of its root.
        [Theory]
        [InlineData(MunLanding)]
        [InlineData(EvaFlight)]
        public void OnAnOrbit_TheExpectedPlace_IsJoinedToThePointsBesideIt(string fixture)
        {
            (List<Dictionary<string, object>> samples, List<Dictionary<string, object>> said) = Both(fixture);
            Dictionary<string, double> radius = samples.Where(r => Text(r, "k") == "body").ToDictionary(r => Text(r, "name"), r => Number(r, "radius"));
            var drawn = samples.Where(r => Text(r, "k") == "g" && !(Number(r, "c") >= 0.0)).ToLookup(r => (Number(r, "n"), Text(r, "id")));
            double farthest = 0.0;
            int read = 0;
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight.Fixture(world, fixture);
                world.SpinBodies();
                foreach (Dictionary<string, object> x in said.Where(r => Text(r, "k") == "x" && !(Number(r, "c") >= 0.0) && Text(r, "rsrc") == "orbit" && Number(r, "j") > 0.01))
                {
                    double ut = Number(x, "rut");
                    Recording rec = RecordingStore.CommittedRecordings.First(r => r.RecordingId == Text(x, "id"));
                    OrbitSegment? on = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, ut);
                    Dictionary<string, object> g = drawn[(Number(x, "n"), Text(x, "id"))].SingleOrDefault();
                    if (!on.HasValue || on.Value.isPredicted || g == null || on.Value.bodyName != Text(x, "rbody"))
                        continue;
                    Vector3d bare = GhostExpectations.Ground(world, on.Value.bodyName, world.OrbitPos(on.Value, ut), ut);
                    var stored = new Dictionary<string, object> { ["lat"] = bare.x, ["lon"] = bare.y, ["alt"] = bare.z };
                    double r0 = radius[on.Value.bodyName];
                    // The game's own drawing and the recording read by hand, each with the join. After 80 years of the save's clock the turn of a planet is exact to 1e-7 degrees.
                    double off = Apart(g, "", x, "r", r0);
                    Assert.True(off <= 0.1 + 2e-9 * (r0 + Number(x, "ralt")), string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0:F3} m apart at {1:F6} (drawn {2:F6}), {3:F0} m from {4}: lat {5:E2} lon {6:E2} alt {7:F3}", off, ut, Number(g, "rut"),
                        r0 + Number(x, "ralt"), on.Value.bodyName, Number(g, "lat") - Number(x, "rlat"), Number(g, "lon") - Number(x, "rlon"), Number(g, "alt") - Number(x, "ralt")));
                    // What the join may move, by how far out the ship is: 1700 m round the Sun, about the ship's own reach near a planet.
                    double moved = Apart(stored, "", x, "r", r0);
                    Assert.InRange(moved, 0.0, OrbitPointJoin.ShipReachMeters + 1.01 * OrbitPointJoin.MaxAngleRad * (r0 + Number(x, "ralt")));
                    farthest = Math.Max(farthest, moved);
                    read++;
                }
            }
            Assert.True(read > 20, "read on an orbit: " + read);
            Assert.True(farthest > 0.5, "the join moved nothing: " + farthest);
        }

        // The longest coast of the fixture, made a recording that starts where the coast does and holds nothing for its first
        // seconds; the orbit it was on, and what is expected of it at those times.
        private static void LeadIn(double missing, Action<Recording, double> change, double[] after, Action<LoopWorld, OrbitSegment, List<Dictionary<string, object>>> then)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = LoopFlight.Fixture(world, MunLanding);
                world.SpinBodies();
                (Recording rec, int at) = RecordingStore.CommittedRecordings.Where(r => r.TreeId == f.Tree.Id && !r.IsDebris && r.TrackSections != null)
                    .SelectMany(r => Enumerable.Range(0, r.TrackSections.Count).Select(i => (r, i)))
                    .Where(c => c.r.TrackSections[c.i] is TrackSection s && s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.environment == SegmentEnvironment.ExoBallistic
                        && s.checkpoints != null && s.checkpoints.Count > 0 && !s.checkpoints[0].isPredicted && Math.Abs(s.checkpoints[0].startUT - s.startUT) < 1e-3)
                    .OrderByDescending(c => c.r.TrackSections[c.i].checkpoints[0].endUT - c.r.TrackSections[c.i].startUT).First();
                TrackSection coast = rec.TrackSections[at];
                OrbitSegment on = coast.checkpoints[0];
                double from = coast.startUT, begins = from + missing;
                Assert.True(on.endUT > begins + 30.0, "the longest coast is too short: " + (on.endUT - from));
                OrbitSegment Later(OrbitSegment o)
                {
                    o.startUT = Math.Max(o.startUT, begins);
                    return o;
                }
                coast.startUT = begins;
                coast.checkpoints = coast.checkpoints.Select(Later).ToList();
                rec.TrackSections = new[] { coast }.Concat(rec.TrackSections.Skip(at + 1)).ToList();
                rec.OrbitSegments = rec.OrbitSegments.Where(o => o.endUT > begins).Select(Later).ToList();
                rec.Points = rec.Points.Where(p => p.ut >= begins).ToList();
                rec.ExplicitStartUT = from;
                change?.Invoke(rec, from);
                Assert.Equal(from, rec.StartUT);

                var rows = new List<Dictionary<string, object>>
                {
                    new Dictionary<string, object> { ["k"] = "meta" }, new Dictionary<string, object> { ["k"] = "tree", ["id"] = f.Tree.Id },
                };
                rows.AddRange(after.Select((t, n) => new Dictionary<string, object> { ["k"] = "f", ["n"] = (double)n, ["ut"] = from + t, ["all"] = 1.0 }));
                var said = new StringWriter();
                GhostExpectations.WriteFromStore(world, rows, f.Tree.Id, said);
                then(world, on, Rows(said).Where(r => Text(r, "k") == "x" && Text(r, "id") == rec.RecordingId).ToList());
            }
        }

        // catches: the seconds after an undock in orbit that a recording holds nothing of, asked of the product itself: a ship that
        // stands still there, or is drawn anywhere else, would only be noted.
        [Fact]
        public void BeforeItsFirstCoast_AShipIsExpected_OnTheOrbitItsRecordingBeginsWith()
        {
            LeadIn(16.1, null, new[] { 0.0, 0.5, 8.0, 16.0 }, (world, on, said) =>
            {
                Assert.Equal(4, said.Count);
                double r0 = world[on.bodyName].Radius;
                foreach (Dictionary<string, object> x in said)
                {
                    Assert.Equal("orbit", Text(x, "rsrc"));
                    Assert.Equal(on.bodyName, Text(x, "rbody"));
                    Assert.Equal(Number(x, "lat"), Number(x, "rlat"));
                    Vector3d bare = GhostExpectations.Ground(world, on.bodyName, world.OrbitPos(on, Number(x, "rut")), Number(x, "rut"));
                    var stored = new Dictionary<string, object> { ["lat"] = bare.x, ["lon"] = bare.y, ["alt"] = bare.z };
                    Assert.InRange(Apart(stored, "", x, "r", r0), 0.0, OrbitPointJoin.ShipReachMeters + 1.01 * OrbitPointJoin.MaxAngleRad * (r0 + Number(x, "ralt")));
                }
                double flown = Apart(said[0], "r", said[3], "r", r0);
                Assert.True(flown > 1000.0, "it hardly moved: " + flown);
            });
        }

        // catches: a ship expected on an orbit its recording does not say it was on.
        [Theory]
        [InlineData("missing for over 30 s")]
        [InlineData("debris")]
        [InlineData("in the air")]
        [InlineData("on the ground")]
        [InlineData("a point before its first section")]
        public void EveryOtherShip_BeforeItsFirstSection_IsNotReadOnAnOrbit(string what)
        {
            double missing = what == "missing for over 30 s" ? 30.5 : 16.1;
            LeadIn(missing, (rec, from) =>
            {
                TrackSection first = rec.TrackSections[0];
                if (what == "debris")
                    rec.IsDebris = true;
                else if (what == "in the air")
                    first.environment = SegmentEnvironment.Atmospheric;
                else if (what == "on the ground")
                    first.environment = SegmentEnvironment.SurfaceStationary;
                else if (what == "a point before its first section")
                    rec.Points.Insert(0, new TrajectoryPoint { ut = from + 2.0, bodyName = first.checkpoints[0].bodyName, altitude = 100000.0 });
                rec.TrackSections[0] = first;
            }, new[] { 8.0 }, (world, on, said) =>
            {
                Assert.NotEqual("orbit", Text(Assert.Single(said), "rsrc"));
            });
        }

        // catches: the moment between a section of points and the coast after it, read on the straight line between two points seconds
        // apart. A ship of a career mission was 6 m above that line, on its orbit, and the comparison called it a fault.
        [Theory]
        [InlineData(4.0, true)]
        [InlineData(12.0, false)]
        public void BetweenPointsAndACoast_AShipIsExpected_OnTheOrbitSinceItWasRead(double read, bool onIt)
        {
            LeadIn(16.1, (rec, from) =>
            {
                TrackSection coast = rec.TrackSections[0];
                OrbitSegment on = coast.checkpoints[0];
                var point = new TrajectoryPoint { ut = from, bodyName = on.bodyName, altitude = 100000.0 };
                rec.TrackSections.Insert(0, new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoPropulsive, startUT = from, endUT = from + 4.0, frames = new List<TrajectoryPoint> { point },
                });
                rec.Points.Insert(0, point);
                on.epoch = from + read;
                coast.checkpoints[0] = on;
            }, new[] { 8.0 }, (world, on, said) =>
            {
                Assert.Equal(onIt, Text(Assert.Single(said), "rsrc") == "orbit");
            });
        }

        private static Recording Flight(string id, double from, double to, TerminalState ends, uint ship = 7) => new Recording
        {
            RecordingId = id, VesselName = id, VesselPersistentId = ship, TerminalStateValue = ends, ExplicitStartUT = from, ExplicitEndUT = to,
        };

        // catches: a ship that vanishes between two of its flights and is not asked for, and one asked for that crashed, that nothing takes
        // on, or that was flown again.
        [Fact]
        public void AShipWaits_BetweenTwoOfItsRecordings()
        {
            string Of(params Recording[] all) => string.Join(" ", GhostExpectations.WaitsOf(all).Select(w => w.Rec.RecordingId + ">" + w.Next.RecordingId));
            Recording later = Flight("later", 500, 600, TerminalState.Destroyed);
            foreach (TerminalState ends in new[] { TerminalState.Landed, TerminalState.Splashed, TerminalState.Orbiting })
                Assert.Equal("first>later", Of(later, Flight("first", 100, 200, ends)));
            Assert.Equal("", Of(Flight("first", 100, 200, TerminalState.Destroyed), later));
            Assert.Equal("", Of(Flight("first", 100, 200, TerminalState.Landed)));
            Assert.Equal("", Of(Flight("first", 100, 200, TerminalState.Landed, ship: 8), later));
            Assert.Equal("", Of(Flight("first", 100, 499.5, TerminalState.Landed), later));
            Assert.Equal("first>second second>later", Of(Flight("first", 100, 200, TerminalState.Landed), Flight("second", 300, 400, TerminalState.Landed), later));
            Assert.Equal("", Of(Flight("first", 100, 200, TerminalState.Landed), Flight("again", 150, 300, TerminalState.Destroyed), later));
            Recording taken = Flight("first", 100, 200, TerminalState.Landed, ship: 8);
            taken.TerminalSpawnSupersededByRecordingId = "later";
            Assert.Equal("first>later", Of(taken, later));
        }

        // catches: a dropped stage that is drawn on its orbit until it is destroyed on a later day, called drawn when nothing of it may be.
        [Fact]
        public void AShipNothingTakesOn_WaitsUntilItLeavesTheWorld()
        {
            foreach (GameActionType row in new[] { GameActionType.VesselRecovered, GameActionType.VesselTerminated, GameActionType.VesselDestroyed })
                foreach (bool stage in new[] { false, true })
                {
                    LoopFlight.ResetProduct();
                    Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Orbiting, row, 5000.0);
                    rec.IsDebris = stage;
                    Recording stays = Flight("stays", 100, 200, TerminalState.Orbiting, ship: 8);
                    Assert.Equal((rec, 5000.0), Assert.Single(GhostExpectations.LeavingOf(new[] { stays, rec })));
                }
            LoopFlight.ResetProduct();
            Assert.Empty(GhostExpectations.LeavingOf(new[] { ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.SubOrbital, GameActionType.VesselTerminated, 5000.0) }));
        }

        // catches: a ship that burned just before its recording ended (career mission 35), expected on its way from before the burn.
        [Fact]
        public void AShipThatBurnedAtItsEnd_WaitsOnTheOrbitAfterTheBurn()
        {
            Recording rec = RecordedEndOrbitTests.FlybyPiece(segmentEnd: 3402000.0);
            (rec.TerminalOrbitBody, rec.EndpointBodyName, rec.TerminalOrbitSemiMajorAxis, rec.TerminalOrbitEccentricity, rec.TerminalOrbitEpoch) = ("Mun", "Mun", -400000.0, 1.8, 3401000.0);
            Assert.Equal(-400000.0, GhostExpectations.EndOrbitOf(rec, RecordedEndOrbitTests.MunOnly).Value.semiMajorAxis);
            RecordedEndOrbitTests.AddEndFrames(rec, SegmentEnvironment.ExoPropulsive);
            OrbitSegment after = GhostExpectations.EndOrbitOf(rec, RecordedEndOrbitTests.MunOnly).Value;
            Assert.NotEqual(-400000.0, after.semiMajorAxis);
            Assert.Equal("Mun", after.bodyName);
        }

        // catches: a rover that another mission's rover docks with later, called wrongly drawn while it waits, and not missed when it is gone.
        [Fact]
        public void AShipWaits_ForARecordingOfAnotherMission()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight.Fixture(world, "rover-relay-recorded");
                List<Recording> all = RecordingStore.CommittedRecordings.ToList();
                (Recording rec, Recording next) = GhostExpectations.WaitsOf(all).Single(w => w.Rec.RecordingId.StartsWith("073a1e", StringComparison.Ordinal));
                Assert.StartsWith("e17577", next.RecordingId);
                Assert.NotEqual(rec.TreeId, next.TreeId);
                Assert.DoesNotContain(GhostExpectations.WaitsOf(all.Where(r => r.TreeId == rec.TreeId)), w => w.Rec == rec);
                // An older save has the docking and no mark.
                rec.TerminalSpawnSupersededByRecordingId = null;
                Assert.Equal(next, GhostExpectations.WaitsOf(all, RecordingStore.CommittedTrees.SelectMany(t => t.BranchPoints)).Single(w => w.Rec == rec).Next);
            }
        }

        // catches: a place read in between along the ground, 34 m above the straight line the ship is drawn on low over a small moon.
        [Fact]
        public void BetweenTwoPoints_TheRecordedPlace_IsOnTheStraightLine()
        {
            var a = new TrajectoryPoint { latitude = 0.0, longitude = 179.0, altitude = 1000.0 };
            var b = new TrajectoryPoint { latitude = 0.0, longitude = -179.0, altitude = 1000.0 };
            Vector3d middle = GhostExpectations.Straight(a, b, 0.5, 137000.0);
            Assert.Equal(180.0, Math.Abs(middle.y), 9);
            Assert.Equal(138000.0 * Math.Cos(Math.PI / 180.0) - 137000.0, middle.z, 6);
            Vector3d end = GhostExpectations.Straight(a, b, 1.0, 137000.0);
            Assert.Equal(-179.0, end.y, 9);
            Assert.Equal(1000.0, end.z, 6);
        }

        // Every stretch of a fixture the game bends by a metre or more, and how far the bend is from the straight line.
        private static IEnumerable<(TrackSection Section, List<TrajectoryPoint> Points, int I, CelestialBody Body, CoastArcBody Round, CoastArcKick Kick, double Bend)> BentPairs(LoopWorld world, string fixture)
        {
            LoopFlight.Fixture(world, fixture);
            world.SpinBodies();
            foreach (TrackSection section in RecordingStore.CommittedRecordings.ToList().SelectMany(r => r.TrackSections ?? new List<TrackSection>()))
            {
                CoastArcScope scope = CoastArcScope.ForSection(section);
                for (int i = 0; scope.HasCurve && i < scope.Samples.Count - 1; i++)
                {
                    TrajectoryPoint a = scope.Samples[i], b = scope.Samples[i + 1];
                    CelestialBody body = world[a.bodyName];
                    Vector3d World(TrajectoryPoint p) => GhostExpectations.Fixed(p, body.Radius).xzy;
                    var round = new CoastArcBody(Vector3d.zero, body.gravParameter, body.angularVelocity);
                    if (CoastArc.IsCurvedPair(scope, i, a, b, World(a), World(b), round, World, out CoastArcKick kick, out _)
                        && CoastArc.TryEvaluate(World(a), World(b), b.ut - a.ut, 0.5f, round, kick, out Vector3d middle)
                        && (middle - (World(a) + World(b)) * 0.5).magnitude is double bend && bend >= 1.0)
                        yield return (section, scope.Samples, i, body, round, kick, bend);
                }
            }
        }

        // catches: a bend of the game's own rule taken for proven when it goes to the wrong side, half as far as the ship flew, or
        // leaves out the turning of the body under a coast. The speeds recorded at the two points know nothing of the rule.
        [Theory]
        [InlineData(MunLanding, 135, 4)]
        [InlineData(EvaFlight, 90, 15)]
        [InlineData(Supply, 20, 4)]
        public void TheRecordedSpeeds_BearOutTheBendOfTheGame_AndNoWrongOne(string fixture, int atLeast, int notMore)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                int borne = 0, not = 0;
                foreach (var pair in BentPairs(world, fixture))
                {
                    bool burns = pair.Section.environment == SegmentEnvironment.ExoPropulsive;
                    Vector3d from = GhostExpectations.Fixed(pair.Points[pair.I], pair.Body.Radius), to = GhostExpectations.Fixed(pair.Points[pair.I + 1], pair.Body.Radius);
                    double seconds = pair.Points[pair.I + 1].ut - pair.Points[pair.I].ut;
                    // Far out nearly all of a bend is the turning of the body: without it the rule gives no way of its own, but the line.
                    Vector3d Way(CoastArcBody round, float t)
                        => CoastArc.TryEvaluate(from.xzy, to.xzy, seconds, t, round, pair.Kick, out Vector3d on) ? on.xzy : from + (to - from) * t;
                    ArcSpeeds? Held(Func<float, Vector3d> way) => ArcSpeeds.Of(pair.Points, pair.I, burns, pair.Body, way);
                    Vector3d Bend(float t, double share)
                    {
                        Vector3d line = from + (to - from) * t;
                        return line + (Way(pair.Round, t) - line) * share;
                    }
                    string where = fixture + " at " + pair.Points[pair.I].ut + ", bend " + pair.Bend + ": ";
                    // A section of two points has no stretch beside its own that tells how the speeds were turned.
                    if (!(Held(t => Way(pair.Round, t)) is ArcSpeeds right) || !right.Agree)
                    {
                        not++;
                        continue;
                    }
                    borne++;
                    Assert.InRange(right.Open, 0.0, 10.0);
                    foreach (double share in new[] { -1.0, 0.0, 0.5, 1.5 })
                    {
                        ArcSpeeds wrong = Held(t => Bend(t, share)).Value;
                        Assert.False(wrong.Agree, where + share + " of it is off by " + wrong.Off + " of " + wrong.Allowed);
                        Assert.Equal(right.Allowed, wrong.Allowed, 9);
                    }
                    if (burns)
                        continue;
                    ArcSpeeds still = Held(t => Way(new CoastArcBody(Vector3d.zero, pair.Body.gravParameter, Vector3d.zero), t)).Value;
                    Assert.False(still.Agree, where + "with no turning it is off by " + still.Off + " of " + still.Allowed);
                }
                Assert.True(borne >= atLeast && not <= notMore, fixture + ": borne out " + borne + ", not " + not);
            }
        }

        // catches: a point with no recorded speed read as one that stands still.
        [Fact]
        public void APointWithNoSpeed_BearsNothingOut()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                var pair = BentPairs(world, MunLanding).First();
                Vector3d from = GhostExpectations.Fixed(pair.Points[pair.I], pair.Body.Radius), to = GhostExpectations.Fixed(pair.Points[pair.I + 1], pair.Body.Radius);
                foreach (int end in new[] { 0, 1 })
                {
                    var points = new List<TrajectoryPoint>(pair.Points);
                    TrajectoryPoint p = points[pair.I + end];
                    p.velocity = UnityEngine.Vector3.zero;
                    points[pair.I + end] = p;
                    Assert.Null(ArcSpeeds.Of(points, pair.I, false, pair.Body, t => from + (to - from) * t));
                }
                Assert.NotNull(ArcSpeeds.Of(pair.Points, pair.I, false, pair.Body, t => from + (to - from) * t));
            }
        }

        private static void RouteNode(List<Dictionary<string, object>> rows, Action<ConfigNode> change)
        {
            Dictionary<string, object> line = rows.Last(r => Text(r, "k") == "tree");
            ConfigNode node = ConfigNode.Parse(Text(line, "route")).nodes[0];
            change(node);
            line["route"] = node.ToString();
        }

        // catches: a ship asked for that the route kept at home, which would make a fault of a run the game rightly did not fly.
        [Fact]
        public void ALaunchTheRouteKeptAtHome_IsNotExpected()
        {
            string launch = null;
            List<Dictionary<string, object>> said = Both(Supply, rows =>
            {
                double first = rows.Where(r => Text(r, "k") == "g" && Number(r, "c") == 0.0).Min(r => Number(r, "ut"));
                launch = first.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                RouteNode(rows, n =>
                {
                    ConfigNode held = n.AddNode("HELD_LAUNCH");
                    held.AddValue("launchUT", launch);
                    held.AddValue("notSent", true.ToString());
                });
            }).Said;
            Assert.NotNull(launch);
            Assert.Contains(said, r => Text(r, "k") == "x" && double.IsNaN(Number(r, "c")));
            Assert.DoesNotContain(said, r => Text(r, "k") == "x" && Number(r, "c") == 0.0);
        }

        // catches: the frames of a route that is switched off read as a replay of its recording.
        [Fact]
        public void ARouteThatIsSwitchedOff_IsNoFlight()
        {
            List<Dictionary<string, object>> said = Both(Supply, rows => RouteNode(rows, n => n.SetValue("status", "Paused", true))).Said;
            Assert.Equal(new[] { "replay" }, said.Where(r => Text(r, "k") == "flight").Select(r => Text(r, "mode")));
        }

        // catches: in a run that rewatches several missions, one of them asked for in the rewatch of another.
        [Fact]
        public void TheRewatchOfAnotherMission_SaysNothingOfThisOne()
        {
            List<Dictionary<string, object>> said = Both(MunLanding, rows =>
            {
                Dictionary<string, object> other = null;
                foreach (Dictionary<string, object> r in rows)
                    if (Text(r, "k") == "g" && Number(r, "c") < 0.0)
                        (other = r)["tree"] = "another";
                rows.First(r => Text(r, "k") == "f" && Number(r, "rewatch") == 1.0)["watch"] = Text(other, "id");
                foreach (Dictionary<string, object> r in rows.Where(r => Text(r, "k") == "g" && Number(r, "c") >= 0.0))
                    r["id"] = Text(r, "id") + "#ship1";
            }).Said;
            Assert.Equal(new[] { "loop" }, said.Where(r => Text(r, "k") == "flight").Select(r => Text(r, "mode")));
        }
    }
}
