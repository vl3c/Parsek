using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A looped or route ship that undocks from a station on a slightly stretched or tilted orbit flies away from the real
    /// station on a coast aimed from it, and is back on its own path at the end of that coast
    /// (<see cref="StationLeaveCoast"/>; todo LOOP-LEAVES-A-STRETCHED-STATION-ACROSS).
    /// </summary>
    [Collection("Sequential")]
    public class LeaveAStretchedStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LeaveAStretchedStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop[] Flight(string name)
        {
            switch (name)
            {
                case "stretched to Duna": return new[] { Stop.Station("K", "Kerbin", 200e3, 0.0, 0.02), Stop.Station("D", "Duna", 100e3, 0.0, 0.0) };
                case "up to a stretched one, to Duna": return new[] { Pad(), Stop.Station("K", "Kerbin", 200e3, 0.0, 0.01), Stop.Station("D", "Duna", 100e3, 0.0, 0.0) };
                case "up to a tilted one, to Duna": return new[] { Pad(), Stop.Station("K", "Kerbin", 200e3, 1.0, 0.0), Stop.Station("D", "Duna", 100e3, 0.0, 0.0) };
                case "ends at a stretched one at Duna": return new[] { Stop.Station("K", "Kerbin", 200e3, 0.0, 0.0), Stop.Station("D", "Duna", 100e3, 0.0, 0.02) };
                case "stretched at Duna, to Ike": return new[] { Pad(), Stop.Station("D", "Duna", 60e3, 0.0, 0.01), Stop.Ground("Ike") };
                case "tilted, to a second one": return new[] { Pad(), Stop.Station("A", "Kerbin", 150e3, 1.0, 0.0), Stop.Station("B", "Kerbin", 400e3, 0.0, 0.0) };
                case "ends at a stretched one": return new[] { Pad(), Stop.Station("A", "Kerbin", 150e3, 0.0, 0.02) };
                case "stretched, to the Mun": return new[] { Pad(), Stop.Station("A", "Kerbin", 150e3, 0.0, 0.01), Stop.Ground("Mun") };
                case "stretched, down to the ground": return new[] { Pad(), Stop.Station("A", "Kerbin", 150e3, 0.0, 0.01), Stop.Ground("Kerbin", 0.0, 30.0) };
                case "tilted, and home": return new[] { Pad(), Stop.Station("M", "Mun", 50e3), Stop.Station("K", "Kerbin", 80e3, 25.0), Stop.Ground("Kerbin") };
                case "stretched, to a more stretched one and home": return new[] { Pad(), Stop.Station("A", "Kerbin", 200e3, 0.0, 0.02), Stop.Station("B", "Kerbin", 350e3, 0.0, 0.03), Pad() };
            }
            throw new ArgumentException(name);
        }

        private LoopFlight Fly(string name, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Flight(name));
            made.Name = "leaves a station";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a ship that slides 1 to 39 km over to its own path in the ten seconds after the undock, or steps over to it
        // later (53 to 60 km, or up to 100 km where the burns are looked for at four places alone); a dock or a landing given up for the coast; and a jump where the coast joins the path, also
        // where the ship waits on it.
        [Theory]
        [InlineData("stretched to Duna", false)]
        [InlineData("stretched to Duna", true)]
        [InlineData("up to a stretched one, to Duna", false)]
        [InlineData("up to a tilted one, to Duna", false)]
        [InlineData("ends at a stretched one at Duna", false)]
        [InlineData("stretched at Duna, to Ike", false)]
        [InlineData("tilted, to a second one", false)]
        [InlineData("ends at a stretched one", false)]
        [InlineData("stretched, to the Mun", false)]
        [InlineData("stretched, down to the ground", false)]
        [InlineData("stretched, to a more stretched one and home", false)]
        public void AfterTheUndock_TheShipIsStillAtTheStation_AndArrivesAsBefore(string name, bool route)
        {
            LoopFlight f = Fly(name, route);
            RuleAudit.Film film = RuleAudit.Play(f, name.EndsWith("home", StringComparison.Ordinal) ? 8 : 4);
            AuditResult audit = film.Result;
            output.WriteLine(audit.Table());
            foreach (LoopEventKind met in new[] { LoopEventKind.Dock, LoopEventKind.Undock, LoopEventKind.Landing })
                Assert.InRange(audit.Of(met).Select(r => r.MissMeters).DefaultIfEmpty(0.0).Max(), 0.0, 5.0);
            Assert.True(audit.WorstJump < 5.0, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            int looked = 0;
            foreach (AuditRow undock in audit.Of(LoopEventKind.Undock))
                if (f.World.TryFindStation(undock.Event.StationPid, undock.Event.StationGuid, out uint pid)
                    && film.Where(undock.Launch, undock.LiveUT + 12.0, out ProbeGhost ship))
                {
                    looked++;
                    double away = (ship.Pos - f.World.StationPos(pid, undock.LiveUT + 12.0)).magnitude;
                    // The coast starts 10 s after the undock and may begin with up to 100 m/s.
                    Assert.True(away < 250.0, string.Format(IC, "launch {0} is {1:F0} m from {2} 12 s after the undock", undock.Launch, away, undock.Event.Name));
                }
            Assert.True(looked >= 4, "no undock looked at");
            Assert.All(Costs(), c => Assert.InRange(c, 0.0, default(SpeedLimits).Aiming));
        }

        // catches: the coast made anew after a push of the station left out of the log, because the one before the push was written
        // within the same minute (lane FFL-189).
        [Fact]
        public void AnotherWayOffTheStation_IsWrittenAtOnce()
        {
            string Key(string outcome) => BesideStationPaths.LeaveLogKey("rec", 196981.7, outcome);
            Assert.NotEqual(Key("the station stands where it was recorded"), Key("joins its own path at ut=134000.0 after 1 coast(s), 12.0m/s"));
            Assert.Equal(Key("joins its own path at ut=134000.0 after 1 coast(s), 12.0m/s"), Key("joins its own path at ut=134100.5 after 2 coast(s), 9.0m/s"));
        }

        // What the log says each coast cost.
        private List<double> Costs()
        {
            List<string> said = log.Where(l => l.Contains("[" + LoopStationAnchor.Tag + "]") && l.Contains("coast from the station: rec=") && l.Contains(" coast(s), ")).ToList();
            Assert.NotEmpty(said);
            return said.Select(l => double.Parse(System.Text.RegularExpressions.Regex.Match(l, @" coast\(s\), ([0-9.]+)m/s").Groups[1].Value, IC)).ToList();
        }

        // catches: an icon, a marker or a line of the map left on the ship's own path while the ship of the flight scene is on
        // the coast from the station, or the other way round.
        [Theory]
        [InlineData("stretched to Duna", false)]
        [InlineData("stretched to Duna", true)]
        [InlineData("up to a stretched one, to Duna", false)]
        [InlineData("tilted, to a second one", false)]
        [InlineData("ends at a stretched one", false)]
        [InlineData("stretched, to the Mun", false)]
        [InlineData("tilted, and home", false)]
        public void OnTheMap_TheShipIsWhereTheFlightSceneHasIt(string name, bool route)
        {
            LoopFlight f = Fly(name, route);
            MarkerMatrixTests.TheMarkerStandsWithTheShip(world, f);
            MarkerMatrixTests.NoOrbitTheShipHasLeft(world, f);
        }

        // catches: a line of the map that starts on the recorded coast, or a list the readers of one frame cannot compare.
        [Fact]
        public void TheOrbitsOnTheMap_StartAtTheStation_AndAreTheOwnOnesFromTheJoinOn()
        {
            LoopFlight f = Fly("stretched to Duna", false);
            AuditResult audit = RuleAudit.Run(f, 1);
            AuditRow undock = audit.Of(LoopEventKind.Undock).First();
            double live = undock.LiveUT + 1.0;
            int member = f.Unit.MemberIndices.First(i => GhostPlaybackLogic.PathChangeOf(f.Units, i, live) != null);
            Recording rec = f.Committed[member];
            var leave = Assert.IsType<StationLeaveCoast>(GhostPlaybackLogic.PathChangeOf(f.Units, member, live));
            Assert.Same(leave, GhostPlaybackLogic.PathChangeOf(f.Units, member, live + 200.0));

            List<OrbitSegment> drawn = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                member, rec.RecordingId, rec.OrbitSegments, live, f.Units, out long window);
            Assert.NotSame(rec.OrbitSegments, drawn);
            Assert.True(window >= 0);
            Assert.Same(drawn, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                member, rec.RecordingId, rec.OrbitSegments, live + 200.0, f.Units, out _));
            Assert.NotEqual(
                GhostMapPresence.ResolveReaimWindowDigest(member, rec.RecordingId, rec.OrbitSegments, f.Units, window),
                GhostMapPresence.ResolveReaimWindowDigest(member, rec.RecordingId, rec.OrbitSegments, f.Units, window, live));

            OrbitSegment first = drawn.First(s => s.endUT > leave.EndUT);
            Assert.True(f.World.TryFindStation(undock.Event.StationPid, undock.Event.StationGuid, out uint pid));
            double at = first.startUT, then = at + leave.OffsetSeconds;
            double off = (world.BodyPos("Kerbin", then) + world.OrbitPos(first, at) - f.World.StationPos(pid, then)).magnitude;
            Assert.True(off < 100.0, string.Format(IC, "the line starts {0:F0} m from the station", off));
        }

        // catches: a ship on its way that steps over when its station is flown away and the loop is built anew.
        [Fact]
        public void AShipOnTheCoast_StaysOnIt_WhenItsStationIsPushed()
        {
            LoopFlight f = Fly("stretched to Duna", false);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2)[1];
            double now = launch.UT + 400.0;
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            Vector3d was = Place(f, now);
            Assert.True((was - world.StationPos(pid, now)).magnitude < 5000.0, "it is not on its way from the station");
            world.PushStationsAlong(30.0, pid);
            world.ClockUT = now;
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.InRange((Place(f, now) - was).magnitude, 0.0, 5.0);
        }

        // catches: a ship that burns for home 40 s after the undock and is moved the 6 to 60 km over to its own path in that time, at up to
        // 2.2 km/s, because its recording is cut at the burn; one that is still aside as it lands; and one that steps over when its
        // station is pushed, or its loop built anew, in a later recording.
        [Fact]
        public void AShipThatBurnsForHomeSoonAfterTheUndock_SlidesOnInItsNextRecordings()
        {
            LoopFlight f = Fly("tilted, and home", false);
            RuleAudit.Film film = RuleAudit.Play(f, 4);
            Assert.InRange(film.Result.WorstJump, 0.0, 2.0);
            Assert.InRange(film.Result.Of(LoopEventKind.Landing).Max(r => r.MissMeters), 0.0, 5.0);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            var said = log.Where(l => l.Contains("no coast joins its own path, slides over to it until ut=")).Distinct().ToList();
            Assert.True(said.Count >= 4, string.Join("\n", said));
            // The furthest one has 60 km to go and 14 minutes to 20 km above the ground.
            Assert.All(said, l => Assert.InRange(double.Parse(System.Text.RegularExpressions.Regex.Match(l, @"([0-9.]+)m/s at most").Groups[1].Value, IC), 29.0, 110.0));

            double undock = film.Result.Of(LoopEventKind.Undock).Last(u => u.Event.StationPid == pid && u.Launch == 1).LiveUT;
            Vector3d Aside(double ut) => Place(f, ut) - OwnPlace(f, ut);
            double most = Aside(undock + 11.0).magnitude;
            Assert.InRange(most, 5000.0, 70000.0);
            for (double after = 21.0; after < 1000.0; after += 10.0)
                Assert.InRange((Aside(undock + after) - Aside(undock + after - 10.0)).magnitude, 0.0, 10.0 * 160.0);
            Assert.InRange(Aside(undock + 1000.0).magnitude, 0.0, 1.0);

            foreach (double after in new[] { 30.0, 55.0, 200.0, 450.0 })
            {
                double now = undock + after;
                Vector3d was = Place(f, now);
                world.PushStationsAlong(3.0, pid);
                world.ClockUT = now;
                f.BuildAgain(now);
                Assert.True(f.Refusal == null, f.Refusal);
                Assert.InRange((Place(f, now) - was).magnitude, 0.0, 5.0);
            }
        }

        // catches: a ship that lets a lander go while it is still on its way over, and is drawn up to 32 km from it: the undock ends the
        // recording of the two together, so nothing inside that recording says that they part.
        [Theory]
        [InlineData(30.0)]
        [InlineData(200.0)]
        public void AShipThatLetsALanderGoOnItsWayOver_IsOnItsOwnPathByThen(double after)
        {
            const uint landerPid = 77001;
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, new[] { Pad(), Stop.Station("K", "Kerbin", 80e3, 4.0), Stop.Ground("Kerbin") });
            made.Name = "lets a lander go";
            double undock = made.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock).Max(b => b.UT), partUT = undock + after;
            Recording both = made.Committed.Single(r => !r.IsDebris && r.VesselName == "Forged ship" && r.StartUT > undock - 1.0 && r.StartUT < partUT && r.EndUT > partUT);
            LetGo(made, both, partUT, landerPid);

            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            int looked = 0;
            foreach (LaunchTable.Launch l in LaunchTable.First(built, 8))
            {
                double lo = l.UT + 1.0, hi = l.EndUT;
                while (hi - lo > 0.005)
                {
                    double mid = 0.5 * (lo + hi);
                    bool before = GhostPlaybackLogic.TryComputeUnitLoopUT(built, mid, out double at, out _) && at < partUT;
                    lo = before ? mid : lo;
                    hi = before ? hi : mid;
                }
                f.SetUnit(built.At(hi + 0.2));
                List<ProbeGhost> there = new ReplayProbe(f).Flight(hi + 0.2).Where(g => g.Placed).ToList();
                ProbeGhost Of(uint pid) => there.Single(g => PlaybackRows.All[g.Member].VesselPersistentId == pid);
                Assert.InRange((Of(both.VesselPersistentId).Pos - Of(landerPid).Pos).magnitude, 0.0, 5.0);
                looked++;
            }
            Assert.Equal(8, looked);
            // 30 s are too few for a slide, so there it is back on its path within ten, as before.
            Assert.Equal(after > 60.0, log.Any(l => l.Contains("slides over to it until ut=")));
        }

        // The ship of `both` lets a lander go at partUT: one undock that ends the recording of the two and starts one of each, which
        // fly the recorded path.
        private static void LetGo(ForgedFlight made, Recording both, double partUT, uint landerPid)
        {
            string Id(int n) => ForgeIds.Id(made.Tree.Id, n);
            var lander = new List<Recording>();
            foreach (Recording row in made.Committed.Where(r => r.VesselPersistentId == both.VesselPersistentId && r.EndUT > partUT + 1.0).OrderBy(r => r.StartUT))
            {
                Recording m = LandingCompanionTests.From(row, partUT, Id(7000 + lander.Count));
                m.VesselName = "Lander";
                m.VesselPersistentId = landerPid;
                m.RecordedVesselGuid = Id(7100);
                m.ChainId = Id(7101);
                m.ChainIndex = lander.Count;
                m.ParentBranchPointId = m.ChildBranchPointId = null;
                lander.Add(m);
            }
            Recording ship = LandingCompanionTests.From(both, partUT, Id(7200));
            var parts = new BranchPoint { Id = "bp-lander", UT = partUT, Type = BranchPointType.Undock, SplitCause = "UNDOCK" };
            foreach (BranchPoint b in made.Tree.BranchPoints.Where(b => b.UT > partUT && b.ParentRecordingIds.Remove(both.RecordingId)))
                b.ParentRecordingIds.Add(ship.RecordingId);
            ship.ChildBranchPointId = both.ChildBranchPointId;
            LandingCompanionTests.Until(both, partUT);
            both.TerminalStateValue = null;
            both.TerminalPosition = null;
            parts.ParentRecordingIds.Add(both.RecordingId);
            parts.ChildRecordingIds.Add(ship.RecordingId);
            parts.ChildRecordingIds.Add(lander[0].RecordingId);
            both.ChildBranchPointId = ship.ParentBranchPointId = lander[0].ParentBranchPointId = parts.Id;
            made.Tree.BranchPoints.Add(parts);
            foreach (Recording r in lander.Prepend(ship))
            {
                made.Tree.AddOrReplaceRecording(r);
                made.Committed.Add(r);
            }
            made.Tree.RebuildBackgroundMap();
        }

        // Where the ship would be without its way over.
        private static Vector3d OwnPlace(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            Vector3d at = new ReplayProbe(f) { OnItsOwnPath = true }.Flight(ut).Single(g => g.Placed).Pos;
            f.SetUnit(built);
            return at;
        }

        // catches: a route's ship that begins to circle two seconds after it undocked, still drawn beside the real station, and
        // steps a kilometer or two over to its own orbit; and one that stands elsewhere on that way once the route is built anew.
        [Fact]
        public void AShipThatCirclesFromBesideItsStation_MovesOverDuringTheWait()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-two-near-stations", true);
            Assert.True(f.Refusal == null, f.Refusal);
            RuleAudit.Film film = RuleAudit.Play(f, 4);
            Assert.Contains(log, l => l.Contains("it starts to circle beside the station at ut=102115.1, 1028m from its own path"));
            Assert.InRange(film.Result.WorstJump, 0.0, Situations.JumpMeters);
            double undock = film.Result.Of(LoopEventKind.Undock).Single(u => u.Launch == 2).LiveUT;
            Vector3d Beside(double ut) => Place(f, ut) - world.StationPos(2710512000u, ut);
            // It circles in laps that end in time for the next station, up to 20 m/s faster than this one goes round.
            for (double after = 0.1; after < 10.0; after += 0.1)
                Assert.InRange((Beside(undock + after) - Beside(undock + after - 0.1)).magnitude, 0.0, 2.0);
            double now = undock + 600.0;
            Vector3d was = Place(f, now);
            world.ClockUT = now;
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.InRange((Place(f, now) - was).magnitude, 0.0, 1.0);
        }

        // catches: a ship 300 m away from a station that stands turned otherwise than when it was recorded, which swings round
        // it on the way to its wait and steps back as that begins (300 to 420 m), or steps by the turn of the planet (50 to 80 m)
        // when the route is built anew during the wait, or swings round a station that is turned during it.
        [Theory]
        [InlineData(0f, 0f, 0f, 1f)]
        [InlineData(0f, 0.7071068f, 0f, 0.7071068f)]
        [InlineData(0.5f, -0.5f, 0.5f, 0.5f)]
        public void AShipFarFromATurnedStation_CirclesFromWhereItStands(float x, float y, float z, float w)
        {
            world.StationAttitude = new UnityEngine.Quaternion(x, y, z, w);
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-two-near-stations", true);
            foreach (Recording rec in f.Committed.Where(r => r.TrackSections.Count > 0 && Math.Abs(r.StartUT - 102113.06) < 0.1))
                foreach (TrackSection s in rec.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Relative && s.startUT < 102200.0))
                    for (int i = 0; i < s.frames.Count; i++)
                    {
                        TrajectoryPoint p = s.frames[i];
                        p.longitude += 300.0;
                        s.frames[i] = p;
                    }
            RuleAudit.Film film = RuleAudit.Play(f, 2);
            double wait = film.Result.Of(LoopEventKind.Undock).Single(u => u.Launch == 0).LiveUT + 2.0;
            Vector3d Beside(double ut) => Place(f, ut) - world.StationPos(2710512000u, ut);
            Assert.Contains(log, l => l.Contains("it starts to circle beside the station"));
            for (double at = wait - 1.5; at < wait + 5.0; at += 0.05)
                Assert.InRange((Beside(at) - Beside(at - 0.05)).magnitude, 0.0, 1.0); // up to 20 m/s, as above
            Assert.InRange(Beside(wait - 0.05).magnitude, 250.0, 350.0);
            foreach (double into in new[] { 600.0, 1500.0 })
            {
                double now = wait + into;
                Vector3d was = Place(f, now);
                world.ClockUT = now;
                f.BuildAgain(now);
                Assert.InRange((Place(f, now) - was).magnitude, 0.0, 1.0);
                world.StationAttitude = new UnityEngine.Quaternion(w, z, -y, -x); // turned half round while the ship is on its way
            }
        }

        private static Vector3d Place(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            Vector3d at = new ReplayProbe(f).Flight(ut).Single(g => g.Placed).Pos;
            f.SetUnit(built);
            return at;
        }

        // ------------------------------------------------------------------ the solver alone

        private const double Mu = 3.5316e12;
        private const double Radius = 600e3;

        // The coast of the ship that leaves, from ten seconds after the undock on.
        private static OrbitSegment OwnPath(double coastSeconds)
        {
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(800e3, 30, 0), new Vector3d(1, Math.Sqrt(Mu / 800e3), 0), Mu, 1000.0, out TwoBodyOrbit ship));
            return BallisticExtrapolator.CreateSegmentStoredFrame(ship, "Kerbin", 1010.0, 1010.0 + coastSeconds);
        }

        private static StationLeaveCoast Solve(double stretch, double coastSeconds, bool endsThere, out string reason, bool maySlide = false)
        {
            const double undock = 1000.0, away = 1010.0;
            double speed = Math.Sqrt(Mu / 800e3);
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(800e3, 0, 0), new Vector3d(0, speed, 0), Mu, undock, out TwoBodyOrbit then));
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(800e3 * (1.0 - stretch), 0, 0),
                new Vector3d(0, speed * (1.0 + stretch), 0), Mu, undock, out TwoBodyOrbit now));
            var rec = new Recording { RecordingId = "leaver", VesselName = "Leaver" };
            rec.OrbitSegments.Add(OwnPath(coastSeconds));
            rec.ExplicitStartUT = undock;
            rec.ExplicitEndUT = away + coastSeconds;
            return StationLeaveCoast.TrySolve(new StationLeaveCoast.LeaveAsk
            {
                Ship = rec, Orbits = rec.OrbitSegments,
                Body = new BodyRotation { BodyName = "Kerbin", Radius = Radius, GravParameter = Mu, Rotates = true, RotationPeriod = 21549.425 },
                LowestRadius = Radius + 70e3, StartUT = undock, EndUT = away, UntilUT = away + coastSeconds, EndsThere = endsThere,
                Now = now, Then = then, MaySlide = maySlide,
            }, out reason);
        }

        [Fact]
        public void AStationWhereItWasRecorded_ChangesNothing()
        {
            Assert.Null(Solve(0.0, 1500.0, false, out string reason));
            Assert.Equal("the station stands where it was recorded", reason);
        }

        // catches: a coast of a minute aimed over 8 km, which no small burn does.
        [Fact]
        public void ACoastThatWouldCostMoreThanTheRuleAllows_IsNotAimed()
        {
            Assert.Null(Solve(0.01, 60.0, false, out string reason));
            Assert.Equal("no coast joins the ship's own path", reason);
        }

        [Fact]
        public void ACoastLongEnough_StartsAtTheStation_AndEndsOnTheOwnPath()
        {
            StationLeaveCoast leave = Solve(0.005, 1500.0, false, out string reason);
            Assert.True(leave != null, reason);
            Assert.False(leave.FliesFree);
            Assert.InRange(leave.CostMetersPerSecond, 0.1, default(SpeedLimits).Aiming);
            Assert.InRange(leave.GapMeters, 3900.0, 4500.0);
            Assert.InRange(leave.JoinUT, 1010.0 + StationApproachCoast.ShortestCoastSeconds, 2510.0);
        }

        // catches: a wait recorded on two orbits, 5.5 laps and then 7 laps a little higher, that is drawn turned on the
        // second one: no coast from the station, or one that starts where only the second orbit would have been.
        [Theory]
        [InlineData(0.0, 7.0)]
        [InlineData(0.5, 7.0)]
        [InlineData(5.0, 7.0)]
        [InlineData(40.0, 7.0)]
        [InlineData(0.0, 2.0)]
        [InlineData(5.0, 2.0)]
        [InlineData(40.0, 0.5)]
        public void AWaitOnTwoOrbits_DrawnOnTheSecond_IsStillLeftFromTheStation(double turned, double higher)
        {
            const double undock = 1000.0, away = 1010.0, a = 800e3, e = 0.02;
            double top = Math.Sqrt(Mu * (1 - e) / (a * (1 + e))), low = Math.Sqrt(Mu * (1 + e) / (a * (1 - e)));
            var side = new Vector3d(0, Math.Cos(0.5), Math.Sin(0.5));
            var x = new Vector3d(1, 0, 0);
            Assert.True(TwoBodyOrbit.TryCreate(x * (a * (1 + e)), side * top, Mu, undock, out TwoBodyOrbit first));
            double puff = undock + 5.5 * first.Period;
            first.GetStateAtUT(puff, out Vector3d at, out Vector3d speed);
            Assert.True(TwoBodyOrbit.TryCreate(at, speed * (1.0 + higher * Mu / (2.0 * a * a * low * low)), Mu, puff, out TwoBodyOrbit second));
            double end = puff + 7.0 * second.Period;
            var rec = new Recording { RecordingId = "leaver", VesselName = "Leaver", ExplicitStartUT = undock, ExplicitEndUT = end };
            rec.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(first, "Kerbin", away, puff));
            rec.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(second, "Kerbin", puff, end));
            List<OrbitSegment> drawn = TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments.Select(s =>
            {
                s.longitudeOfAscendingNode += turned;
                return s;
            }).ToList());
            Assert.Equal(rec.OrbitSegments[1].semiMajorAxis, Assert.Single(drawn).semiMajorAxis);

            Assert.True(TwoBodyOrbit.TryCreate(x * (a * (1 + e) - 4000.0), side * top, Mu, undock, out TwoBodyOrbit now));
            StationLeaveCoast leave = StationLeaveCoast.TrySolve(new StationLeaveCoast.LeaveAsk
            {
                Ship = rec, Orbits = drawn,
                Body = new BodyRotation { BodyName = "Kerbin", Radius = Radius, GravParameter = Mu, Rotates = true, RotationPeriod = 21549.425 },
                LowestRadius = Radius + 70e3, StartUT = undock, EndUT = away, UntilUT = end, Now = now, Then = first,
            }, out string reason);
            Assert.True(leave != null, reason);

            OrbitSegment aimed = leave.OrbitsOf(drawn)[0];
            Assert.Equal(away, aimed.startUT, 6);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(aimed, Mu, out TwoBodyOrbit coast));
            Vector3d wanted = TrajectoryMath.AxisTurn.About(new Vector3d(0, 0, 1), turned).Rotate(now.GetPositionAtUT(away));
            Assert.InRange((coast.GetPositionAtUT(away) - wanted).magnitude, 0.0, 1.0);
        }

        // catches: a ship that no coast brings back to its own path and that jumps there a few seconds after the undock.
        [Fact]
        public void WhereNoCoastJoins_TheShipSlidesBackToItsOwnPath()
        {
            StationLeaveCoast leave = Solve(0.08, 1500.0, false, out string reason, maySlide: true);
            Assert.True(leave != null, reason);
            Assert.Contains("slides over to it until ut=", leave.Describe());
            Assert.Equal(Math.Min(2510.0, 1010.0 + StationApproachCoast.SlideSecondsFor(leave.GapMeters)), leave.JoinUT, 3); // no later than the coast ends
            var own = new List<OrbitSegment> { OwnPath(1500.0) };
            List<OrbitSegment> drawn = leave.OrbitsOf(own);
            Vector3d PlaceOn(List<OrbitSegment> path, double ut)
            {
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(path.First(s => ut >= s.startUT && ut <= s.endUT), Mu, out TwoBodyOrbit o));
                return o.GetPositionAtUT(ut);
            }
            Assert.InRange((PlaceOn(drawn, 1010.0) - PlaceOn(own, 1010.0)).magnitude, leave.GapMeters - 1.0, leave.GapMeters + 1.0);
            double most = 0.1 * leave.GapMeters, was = leave.GapMeters;
            for (double ut = 1020.0; ut < leave.JoinUT; ut += 10.0)
            {
                double left = (PlaceOn(drawn, ut) - PlaceOn(own, ut)).magnitude;
                Assert.InRange(was - left, -most, most); // the station goes on along its own orbit meanwhile
                was = left;
            }
            Assert.True((PlaceOn(drawn, leave.JoinUT - 0.01) - PlaceOn(own, leave.JoinUT - 0.01)).magnitude < 1.0);
            // Too little time before something else happens: it stays as it was.
            Assert.Null(Solve(0.08, 20.0, false, out reason, maySlide: true));
            Assert.Contains("does not slide over to it", reason);
        }

        // catches: a ship pulled back onto a path that nothing follows.
        [Fact]
        public void AFlightThatEndsOnThatCoast_FliesOnFromTheStation()
        {
            StationLeaveCoast leave = Solve(0.01, 60.0, true, out string reason);
            Assert.True(leave != null, reason);
            Assert.True(leave.FliesFree);
            Assert.Equal(0.0, leave.CostMetersPerSecond);
        }
    }
}
