using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A looped landing with another ship at the target (OrbitArrivalTurn.Companions.cs): made-up flights with a second
    /// ship let go on the way, held to the recording at every launch. The second ship flies the very path of the first
    /// from its release on, so wherever the two are recorded at one place they must be drawn at one place, whatever the
    /// window turns; and whichever of them lands must land on its recorded ground.
    /// </summary>
    [Collection("Sequential")]
    public class LandingCompanionTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        internal const uint MatePid = 2710599000u;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public LandingCompanionTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the second ship

        internal static List<Recording> ShipRows(ForgedFlight f)
            => f.Tree.Recordings.Values.Where(r => !r.IsDebris).OrderBy(r => r.StartUT).ToList();

        // A flight of the catalogue, or "park at X": three laps round X and down.
        private ForgedFlight Make(string name)
        {
            const string park = "park at ";
            if (!name.StartsWith(park, StringComparison.Ordinal))
                return ForgedFlights.Make(world, name);
            string body = name.Substring(park.Length);
            return Forge(name, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit(body, body == "Eve" ? 150e3 : 50e3, 3), Stop.Ground(body));
        }

        private ForgedFlight Forge(string name, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = name;
            return f;
        }

        // The part of a row from ut on, as a recording started there has it.
        internal static Recording From(Recording row, double ut, string id)
        {
            Recording r = Recording.DeepClone(row);
            r.RecordingId = id;
            r.ExplicitStartUT = Math.Max(ut, row.StartUT);
            r.OrbitSegments = r.OrbitSegments.Where(s => s.endUT > ut).Select(s => { s.startUT = Math.Max(s.startUT, ut); return s; }).ToList();
            r.Points = r.Points.Where(p => p.ut >= ut).ToList();
            r.TrackSections = r.TrackSections.Where(s => s.endUT > ut).Select(s =>
            {
                s.startUT = Math.Max(s.startUT, ut);
                s.frames = s.frames?.Where(p => p.ut >= ut).ToList();
                s.bodyFixedFrames = s.bodyFixedFrames?.Where(p => p.ut >= ut).ToList();
                s.checkpoints = s.checkpoints?.Where(c => c.endUT > ut).Select(c => { c.startUT = Math.Max(c.startUT, ut); return c; }).ToList();
                return s;
            }).ToList();
            return r;
        }

        // The part of a row up to ut.
        internal static void Until(Recording r, double ut)
        {
            r.ExplicitEndUT = ut;
            r.OrbitSegments = r.OrbitSegments.Where(s => s.startUT < ut).Select(s => { s.endUT = Math.Min(s.endUT, ut); return s; }).ToList();
            r.Points = r.Points.Where(p => p.ut <= ut).ToList();
            r.TrackSections = r.TrackSections.Where(s => s.startUT < ut).Select(s =>
            {
                s.endUT = Math.Min(s.endUT, ut);
                s.frames = s.frames?.Where(p => p.ut <= ut).ToList();
                s.bodyFixedFrames = s.bodyFixedFrames?.Where(p => p.ut <= ut).ToList();
                s.checkpoints = s.checkpoints?.Where(c => c.startUT < ut).Select(c => { c.endUT = Math.Min(c.endUT, ut); return c; }).ToList();
                return s;
            }).ToList();
        }

        /// <summary>A second ship that leaves the first at <paramref name="ut"/> and flies the same path.</summary>
        internal static List<Recording> LetGo(ForgedFlight f, double ut)
        {
            List<Recording> rows = ShipRows(f);
            var mates = new List<Recording>();
            foreach (Recording row in rows.Where(r => r.EndUT > ut + 1.0))
            {
                Recording m = From(row, ut, "mate-" + mates.Count.ToString(IC));
                m.VesselName = "Mate";
                m.VesselPersistentId = MatePid;
                m.RecordedVesselGuid = "mate-launch";
                m.ChainId = "mate-chain";
                m.ChainIndex = mates.Count;
                m.ParentBranchPointId = m.ChildBranchPointId = null;
                mates.Add(m);
            }
            var undock = new BranchPoint { Id = "bp-mate", UT = ut, Type = BranchPointType.Undock, SplitCause = "UNDOCK" };
            undock.ParentRecordingIds.Add(rows.Last(r => r.StartUT <= ut).RecordingId);
            undock.ChildRecordingIds.Add(mates[0].RecordingId);
            f.Tree.BranchPoints.Add(undock);
            mates[0].ParentBranchPointId = undock.Id;
            foreach (Recording m in mates)
            {
                f.Tree.AddOrReplaceRecording(m);
                f.Committed.Add(m);
            }
            return mates;
        }

        internal static void Drop(ForgedFlight f, Recording r)
        {
            f.Tree.Recordings.Remove(r.RecordingId);
            f.Committed.RemoveAll(c => c.RecordingId == r.RecordingId);
        }

        // Stays on the orbit it is on at that time until the end of the flight, and nothing after it.
        internal static void StayInOrbit(ForgedFlight f, List<Recording> line, double inOrbitUT)
        {
            double end = f.EndUT;
            double ut = line.SelectMany(r => r.OrbitSegments).Last(s => s.startUT <= inOrbitUT && inOrbitUT <= s.endUT).endUT;
            foreach (Recording r in line.Where(r => r.StartUT >= ut).ToList())
                Drop(f, r);
            Recording last = line.Last(r => r.StartUT < ut);
            Until(last, ut);
            OrbitSegment on = last.OrbitSegments[last.OrbitSegments.Count - 1];
            Assert.True(on.eccentricity < 1.0 && Math.Abs(on.endUT - ut) < 1.0, "no orbit at " + ut.ToString("R", IC));
            on.endUT = end;
            last.OrbitSegments[last.OrbitSegments.Count - 1] = on;
            TrackSection s = last.TrackSections[last.TrackSections.Count - 1];
            s.endUT = end;
            s.checkpoints[s.checkpoints.Count - 1] = on;
            last.TrackSections[last.TrackSections.Count - 1] = s;
            last.ExplicitEndUT = end;
            last.TerminalStateValue = TerminalState.Orbiting;
            last.TerminalPosition = null;
            last.EndpointBodyName = last.TerminalOrbitBody = on.bodyName;
            last.TerminalOrbitInclination = on.inclination;
            last.TerminalOrbitEccentricity = on.eccentricity;
            last.TerminalOrbitSemiMajorAxis = on.semiMajorAxis;
            last.TerminalOrbitLAN = on.longitudeOfAscendingNode;
            last.TerminalOrbitArgumentOfPeriapsis = on.argumentOfPeriapsis;
            last.TerminalOrbitMeanAnomalyAtEpoch = on.meanAnomalyAtEpoch;
            last.TerminalOrbitEpoch = on.epoch;
        }

        private LoopFlight Looped(ForgedFlight f)
        {
            f.PutInStore();
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains("other ships") || s.Contains("parking orbit")))
                output.WriteLine(s);
            foreach (Recording r in l.Committed)
                output.WriteLine(string.Format(IC, "{0} {1:F0}..{2:F0} [{3}] [{4}] {5}", r.RecordingId, r.StartUT, r.EndUT,
                    string.Join(" ", r.OrbitSegments.Select(s => s.bodyName)), string.Join(" ", r.TrackSections.Select(s => s.environment)), r.TerminalStateValue));
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // ------------------------------------------------------------------ the two ships, launch by launch

        /// <summary>At every recorded instant given that both ships are drawn at: how far apart they are drawn, at most.
        /// They are recorded at one place.</summary>
        internal static double Apart(LoopFlight l, IEnumerable<double> uts, int launches)
        {
            var probe = new ReplayProbe(l);
            List<double> at = uts.ToList();
            double worst = 0.0;
            for (long k = 0; k < launches; k++)
                foreach (double ut in at)
                {
                    double live = LiveAt(l, k, ut);
                    ProbeGhost ship = Drawn(l, probe, live, false), mate = Drawn(l, probe, live, true);
                    Assert.True(ship.Placed && mate.Placed, string.Format(IC, "launch {0} at {1:F0}: {2} / {3}", k, ut, ship.Reason, mate.Reason));
                    worst = Math.Max(worst, (ship.Pos - mate.Pos).magnitude);
                }
            return worst;
        }

        internal static double LiveAt(LoopFlight l, long launch, double ut)
        {
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(l.Unit, l.Unit.LaunchUTForCycle(launch) + 1.0, ut, out double live),
                "launch " + launch.ToString(IC) + " never shows " + ut.ToString("R", IC));
            return live;
        }

        internal static ProbeGhost Drawn(LoopFlight l, ReplayProbe probe, double live, bool mate)
        {
            var shown = new List<ProbeGhost>();
            foreach (int i in l.Unit.MemberIndices)
                if (l.Committed[i].RecordingId.StartsWith("mate-", StringComparison.Ordinal) == mate && !l.Committed[i].IsDebris)
                    probe.Member(i, live, shown);
            Assert.True(shown.Count > 0, (mate ? "the second ship" : "the ship") + " is not drawn at " + live.ToString("R", IC));
            return shown.OrderByDescending(g => l.Committed[g.Member].StartUT).First();
        }

        /// <summary>How far off its recorded ground each ship that stands at the end is drawn there, at most.</summary>
        internal static double OffTheGround(LoopFlight l, int launches, out int landed)
        {
            var probe = new ReplayProbe(l);
            double worst = 0.0;
            landed = 0;
            foreach (int i in l.Unit.MemberIndices.Where(i => l.Committed[i].TerminalStateValue == TerminalState.Landed))
            {
                landed++;
                TrajectoryPoint p = l.Committed[i].Points.Last();
                for (long k = 0; k < launches; k++)
                {
                    double live = LiveAt(l, k, p.ut - 1e-3);
                    var shown = new List<ProbeGhost>();
                    probe.Member(i, live, shown);
                    ProbeGhost g = Assert.Single(shown);
                    Assert.True(g.Placed, g.Reason);
                    worst = Math.Max(worst, (g.Pos - l.World.SurfacePos(p.bodyName, p.latitude, p.longitude, p.altitude, live)).magnitude);
                }
            }
            return worst;
        }

        internal static IEnumerable<double> Over(double from, double to, int count = 7)
            => Enumerable.Range(0, count).Select(i => from + 1.0 + (to - from - 2.0) * i / (count - 1.0));

        private static FlightForge.Piece LastCoast(ForgedFlight f, string body)
            => f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body);

        private void Holds(LoopFlight l, int landings, IEnumerable<double> together, params LoopRule[] mayBreak)
        {
            Assert.True(l.Unit.IsReaim);
            Assert.True(l.Unit.ReaimPlan.Value.LandingTurnEligible, l.Unit.ReaimPlan.Value.LandingTurnDecline);
            double apart = Apart(l, together, 4), ground = OffTheGround(l, 4, out int landed);
            output.WriteLine(string.Format(IC, "apart {0:F2} m, off the ground {1:F2} m", apart, ground));
            AuditResult audit = RuleAudit.Run(l, 4);
            List<RuleBreak> broken = Situations.Judge(l, audit);
            Assert.True(broken.All(b => mayBreak.Contains(b.Rule)), string.Join("\n", broken) + "\n" + audit.Table());
            Assert.Equal(landings, landed);
            Assert.True(apart < 1.0, apart.ToString("R", IC));
            Assert.True(ground < 1.0, ground.ToString("R", IC));
            Assert.Equal(0.0, audit.LongestWait(WaitWhere.Edge) > 0.0 && audit.Launches.SelectMany(x => x.Waits).Any(w => w.Where == WaitWhere.Edge && !w.Leaving) ? 1.0 : 0.0);
        }

        /// <summary>A probe let go on the parking orbit, before and after the laps the loop leaves out, or on the way in
        /// of a direct landing: it stays in orbit, the ship lands.</summary>
        [Theory]
        [InlineData("kerbin-duna-landing", 0.02)]
        [InlineData("kerbin-duna-landing", 0.9)]
        [InlineData("kerbin-duna-tilted-orbit-landing", 0.02)]
        [InlineData("kerbin-duna-tilted-orbit-landing", 0.9)]
        [InlineData("park at Dres", 0.02)]
        [InlineData("park at Moho", 0.02)]
        [InlineData("park at Eve", 0.02)]
        [InlineData("park at Eeloo", 0.9)]
        public void AProbeLetGoInOrbit_FliesWithTheShip_AndTheShipLands(string name, double at)
        {
            ForgedFlight f = Make(name);
            string target = f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast).Body;
            FlightForge.Piece park = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == target).Skip(1).First();
            double release = park.StartUT + at * (park.EndUT - park.StartUT);
            List<Recording> mates = LetGo(f, release);
            StayInOrbit(f, mates, park.EndUT - 60.0);
            LoopFlight l = Looped(f);
            Holds(l, 1, Shown(l, Over(release, park.EndUT - 60.0)), LapsLeftIn(target));
        }

        // With or without a second ship, a loop leaves no lap out of a three-lap parking orbit at Dres (plan step 5.4).
        private static LoopRule[] LapsLeftIn(string body) => body == "Dres" ? new[] { LoopRule.Wait } : new LoopRule[0];

        // The recorded instants the loop shows, not those in the laps it leaves out.
        internal static IEnumerable<double> Shown(LoopFlight l, IEnumerable<double> uts)
            => uts.Where(ut => l.Unit.LoiterCuts == null || !l.Unit.LoiterCuts.Any(c => ut >= c.StartUT - 1.0 && ut <= c.EndUT + 1.0));

        /// <summary>A lander that leaves the ship in orbit: the ship stays, the lander lands.</summary>
        [Theory]
        [InlineData("kerbin-duna-landing", 0.02)]
        [InlineData("kerbin-duna-landing", 0.9)]
        [InlineData("kerbin-duna-tilted-orbit-landing", 0.9)]
        [InlineData("park at Dres", 0.02)]
        [InlineData("park at Moho", 0.9)]
        [InlineData("park at Eve", 0.9)]
        public void ALanderThatLeavesTheShipInOrbit_Lands(string name, double at)
        {
            ForgedFlight f = Make(name);
            string target = f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast).Body;
            FlightForge.Piece park = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == target).Skip(1).First();
            double release = park.StartUT + at * (park.EndUT - park.StartUT);
            List<Recording> ship = ShipRows(f);
            LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            LoopFlight l = Looped(f);
            Holds(l, 1, Shown(l, Over(release, park.EndUT - 60.0)));
        }

        // A probe let go on the way down that names the ship by its first recording, on a landing that passes no moon.
        // catches: the landing of a supply route turned too, and the ship of a loop under way at the update moved to the turned path.
        [Fact]
        public void AProbeThatNamesAnEarlierRecording_TurnsTheLandingOfALoop_FromItsNextLaunchOn()
        {
            ForgedFlight f = Make("kerbin-duna-direct-landing");
            List<Recording> ship = ShipRows(f);
            Assert.True(ship.Count > 1, "the ship is stored in one recording");
            for (int i = 0; i < ship.Count; i++)
            {
                ship[i].ChainId = "ship-chain";
                ship[i].ChainIndex = i;
            }
            double down = f.Pieces.Last().StartUT + 5.0;
            Assert.True(ship[0].EndUT < down, "the first recording holds the landing too");
            Recording probe = LetGo(f, down)[0];
            TrackSection rest = probe.TrackSections[0], against = rest;
            against.referenceFrame = ReferenceFrame.Relative;
            against.anchorRecordingId = ship[0].RecordingId;
            against.endUT = rest.startUT = down + 0.5;
            against.bodyFixedFrames = null;
            against.checkpoints = null;
            against.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = down, bodyName = "Duna", latitude = 1.0, rotation = UnityEngine.Quaternion.identity },
                new TrajectoryPoint { ut = down + 0.5, bodyName = "Duna", latitude = 2.0, rotation = UnityEngine.Quaternion.identity },
            };
            probe.TrackSections[0] = rest;
            probe.TrackSections.Insert(0, against);

            LoopFlight l = Looped(f);
            Mission m = l.Mission;
            m.LoopRules107FromUT = m.LoopAnchorUT;
            l.Build();
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.True(plan.LandsWithItsProbes);
            Assert.Null(plan.PassedMoons);

            m.IsRouteOwned = true;
            l.Build();
            Assert.False(l.Unit.ReaimPlan.Value.LandingTurnEligible);
            Assert.Contains(OrbitArrivalTurn.CompanionRelativeAnchor, l.Unit.ReaimPlan.Value.LandingTurnDecline);
            m.IsRouteOwned = false;

            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            l.Build();
            GhostPlaybackLogic.LoopUnit old = l.Unit.EarlierRun.Unit;
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));
            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            m.LoopRules107FromUT = loadUT;
            l.Build();
            Assert.Equal(endUT, l.Unit.EarlierRun.UntilUT, 2);
            Assert.False(l.Unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit.At(loadUT), loadUT), 1);
            Assert.True(l.Unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);
        }

        /// <summary>Two ships that split on the way in and both land, straight from it.</summary>
        [Theory]
        [InlineData("kerbin-duna-direct-landing", "Duna", false)]
        [InlineData("kerbin-eve-direct-landing", "Eve", false)]
        [InlineData("kerbin-moho-direct-landing", "Moho", true)]
        public void TwoShipsThatSplitOnTheWayIn_BothLand(string name, string body, bool mayStepAtTheEdge)
        {
            ForgedFlight f = Make(name);
            FlightForge.Piece way = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body);
            double release = way.StartUT + 0.3 * (way.EndUT - way.StartUT);
            LetGo(f, release);
            LoopFlight l = Looped(f);
            Holds(l, 2, Over(release, f.Pieces.Last().StartUT, 12), mayStepAtTheEdge ? new[] { LoopRule.EdgeJump } : new LoopRule[0]);
        }

        /// <summary>Someone who steps out on the ground stands beside the ship: the planet carries both.</summary>
        [Theory]
        [InlineData("kerbin-duna-direct-landing")]
        [InlineData("kerbin-duna-landing")]
        public void SomeoneOnTheGround_StandsBesideTheShip(string name)
        {
            ForgedFlight f = Make(name);
            double down = f.Pieces.Last().StartUT + 5.0;
            // A recording starts on a sample, and the ghost is not shown before its first one. It stands where the ship stands.
            Recording mate = LetGo(f, down)[0];
            TrajectoryPoint stands = f.Committed.Where(r => r != mate).SelectMany(r => r.Points).Where(p => p.ut <= down).OrderBy(p => p.ut).Last();
            stands.ut = down;
            mate.Points.Insert(0, stands);
            mate.TrackSections[0].frames.Insert(0, stands);
            LoopFlight l = Looped(f);
            Holds(l, 2, Over(down, down + 15.0, 3));
        }

        /// <summary>A ship that lands and lifts off again: the clock's wait stands the planet right for the whole stay, and
        /// the orbit it goes up to turns with the rest.</summary>
        [Theory]
        [InlineData("Duna", 0.0)]
        [InlineData("Duna", 3.0)]
        [InlineData("Dres", 3.0)]
        [InlineData("Moho", 0.0)]
        public void AShipThatLiftsOffAgain_LandsAndLiftsOffWhereItDid(string body, double parkLaps)
        {
            var stops = new List<Stop> { Stop.Ground("Kerbin", -0.0972, -74.5577) };
            if (parkLaps > 0.0) stops.Add(Stop.Orbit(body, 80e3, parkLaps));
            stops.Add(Stop.Ground(body, waitSeconds: 3600.0));
            stops.Add(Stop.Orbit(body, 80e3, 2));
            LoopFlight l = Looped(Forge("up again from " + body, stops.ToArray()));
            Assert.True(l.Unit.ReaimPlan.Value.LandingTurnEligible, l.Unit.ReaimPlan.Value.LandingTurnDecline);
            AuditResult audit = RuleAudit.Run(l, 4);
            List<RuleBreak> broken = Situations.Judge(l, audit);
            output.WriteLine(audit.Table());
            Assert.True(broken.All(b => body == "Moho" && b.Rule == LoopRule.EdgeJump || LapsLeftIn(body).Contains(b.Rule)), string.Join("\n", broken) + "\n" + audit.Table());
            Assert.Equal(4, audit.Of(LoopEventKind.Landing).Count());
            Assert.True(audit.Worst(LoopEventKind.Landing) < 1.0, audit.Worst(LoopEventKind.Landing).ToString("R", IC));
            Assert.Equal(8, audit.Of(LoopEventKind.Liftoff).Count());
            Assert.True(audit.Worst(LoopEventKind.Liftoff) < 1.0, audit.Worst(LoopEventKind.Liftoff).ToString("R", IC));
        }

        /// <summary>A lander that leaves its ship in orbit, lands, lifts off and meets the ship again: at every launch it
        /// lands and lifts off where it did, and the two are as far apart as they were recorded, so they still meet.
        /// With <paramref name="docks"/> the two fly on as one from there.</summary>
        [Theory]
        [InlineData("Duna", 0.02, false)]
        [InlineData("Duna", 0.9, false)]
        [InlineData("Duna", 0.9, true)]
        [InlineData("Duna", 0.02, true)]
        [InlineData("Dres", 0.9, true)]
        [InlineData("Moho", 0.02, true)]
        [InlineData("Eve", 0.9, true)]
        public void ALanderThatComesBackUpToItsShip_MeetsItAgain(string body, double at, bool docks)
        {
            double height = body == "Eve" ? 150e3 : 80e3;
            ForgedFlight f = Forge("there and back up at " + body, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit(body, height, 3),
                Stop.Ground(body, waitSeconds: 3600.0), Stop.Orbit(body, height, 3));
            FlightForge.Piece park = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body).Skip(1).First();
            double release = park.StartUT + at * (park.EndUT - park.StartUT), end = f.EndUT, meet = end - 1200.0;
            List<Recording> ship = ShipRows(f);
            List<Recording> lander = LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            if (docks)
                Dock(f, ship.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId)), lander, meet);
            LoopFlight l = Looped(f);
            Assert.True(l.Unit.ReaimPlan.Value.LandingTurnEligible, l.Unit.ReaimPlan.Value.LandingTurnDecline);
            Assert.True(Apart(l, Shown(l, Over(release, park.EndUT - 60.0)), 4) < 1.0);
            double off = OffTheRecordedDistance(l, Over(meet - 3000.0, meet - 1.0), 4);
            Assert.True(off < 1.0, off.ToString("R", IC));
            AuditResult audit = RuleAudit.Run(l, 4);
            List<RuleBreak> broken = Situations.Judge(l, audit);
            Assert.True(broken.All(b => body == "Moho" && b.Rule == LoopRule.EdgeJump), string.Join("\n", broken) + "\n" + audit.Table());
            Assert.True(OffTheGround(l, 4, out int landed) < 1.0 && landed == 0);
            Assert.True(StandingOff(l, 4) < 1.0);
        }

        /// <summary>The last minutes before a dock are recorded against the ship, which is on its orbit: the recording holds
        /// how far the lander is from it, and the lander's own path over the ground beside that. At every launch the lander is
        /// drawn as far from the turned ship as it was recorded, on the way to the dock and in it.</summary>
        [Theory]
        [InlineData("Duna")]
        [InlineData("Dres")]
        [InlineData("Moho")]
        [InlineData("Eve")]
        public void ALanderRecordedAgainstItsShip_ClosesInOnTheTurnedShip(string body)
        {
            double height = body == "Eve" ? 150e3 : 80e3;
            ForgedFlight f = Forge("dock at " + body, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit(body, height, 3),
                Stop.Ground(body, waitSeconds: 3600.0), Stop.Orbit(body, height, 3));
            FlightForge.Piece park = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body).Skip(1).First();
            double release = park.StartUT + 0.9 * (park.EndUT - park.StartUT), meet = f.EndUT - 1200.0;
            List<Recording> ship = ShipRows(f), lander = LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            Recording waiting = ship.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId));
            Dock(f, waiting, lander, meet);
            CloseIn(world, lander.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId)), waiting, meet - 300.0, meet);
            LoopFlight l = Looped(f);
            Assert.True(l.Unit.ReaimPlan.Value.LandingTurnEligible, l.Unit.ReaimPlan.Value.LandingTurnDecline);

            var probe = new ReplayProbe(l);
            foreach (double ut in Over(meet - 300.0, meet))
                for (long k = 0; k < 4; k++)
                {
                    double live = LiveAt(l, k, ut);
                    Assert.NotEqual(0.0, l.Unit.ArrivalTurnSource.TurnDegrees(k));
                    double apart = (Drawn(l, probe, live, false).Pos - Drawn(l, probe, live, true).Pos).magnitude;
                    double recorded = Ahead(ut, meet);
                    Assert.True(Math.Abs(apart - recorded) < 1.0, string.Format(IC, "launch {0} at {1:F0}: {2:F1} m, recorded {3:F1} m", k, ut, apart, recorded));
                }
        }

        // The lander closes in from 300 m to 10 m.
        internal static double Ahead(double ut, double meet) => 10.0 + 290.0 * (meet - ut) / 300.0;

        // The row's last part, from "from" on, as the recorder writes it beside a ship on its orbit.
        internal static void CloseIn(LoopWorld world, Recording row, Recording anchor, double from, double to)
        {
            Until(row, from);
            row.ExplicitEndUT = to;
            OrbitSegment on = anchor.OrbitSegments.Last();
            var s = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative, source = TrackSectionSource.Active,
                startUT = from, endUT = to, anchorRecordingId = anchor.RecordingId, frames = new List<TrajectoryPoint>(),
                bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(), sampleRateHz = 1f,
            };
            for (int i = 0; i <= 300; i++)
            {
                double ut = from + (to - from) * i / 300.0;
                Vector3d ship = world.OrbitPos(on, ut), at = ship + world.OrbitVel(on, ut).normalized * Ahead(ut, to);
                double r = at.magnitude, alt = r - world.Row(on.bodyName).Radius, lat = Math.Asin(at.z / r) * 180.0 / Math.PI;
                Vector3d zero = world.SurfaceOffset(on.bodyName, 0.0, 0.0, 0.0, ut);
                double lon = (Math.Atan2(at.y, at.x) - Math.Atan2(zero.y, zero.x)) * 180.0 / Math.PI;
                var p = new TrajectoryPoint
                {
                    ut = ut, bodyName = on.bodyName, latitude = lat, longitude = lon, altitude = alt, rotation = Still,
                    recordedGroundClearance = double.NaN,
                };
                s.bodyFixedFrames.Add(p);
                Vector3d off = TrajectoryMath.ComputeRelativeLocalOffset(at.xzy, ship.xzy, Still);
                p.latitude = off.x; p.longitude = off.y; p.altitude = off.z;
                s.frames.Add(p);
            }
            row.TrackSections.Add(s);
            row.Points.AddRange(s.frames);
        }

        private static readonly UnityEngine.Quaternion Still = new UnityEngine.Quaternion(0f, 0f, 0f, 1f);

        // The lander's rows end at ut, where the ship's row goes on as the two of them.
        internal static void Dock(ForgedFlight f, Recording ship, List<Recording> lander, double ut)
        {
            Recording both = From(ship, ut, "both");
            both.ChainId = null;
            both.ChildBranchPointId = null;
            Until(ship, ut);
            ship.TerminalStateValue = TerminalState.Docked;
            foreach (Recording r in lander.Where(r => r.StartUT >= ut).ToList())
                Drop(f, r);
            Recording last = lander.Last(r => r.StartUT < ut);
            Until(last, ut);
            last.TerminalStateValue = TerminalState.Docked;
            var dock = new BranchPoint { Id = "bp-dock", UT = ut, Type = BranchPointType.Dock };
            dock.ParentRecordingIds.Add(ship.RecordingId);
            dock.ParentRecordingIds.Add(last.RecordingId);
            dock.ChildRecordingIds.Add(both.RecordingId);
            f.Tree.BranchPoints.Add(dock);
            ship.ChildBranchPointId = last.ChildBranchPointId = both.ParentBranchPointId = dock.Id;
            f.Tree.AddOrReplaceRecording(both);
            f.Committed.Add(both);
        }

        // By how much the drawn distance of the two ships differs from the recorded one, at most.
        private double OffTheRecordedDistance(LoopFlight l, IEnumerable<double> uts, int launches)
        {
            var probe = new ReplayProbe(l);
            Vector3d Then(bool mate, double ut)
            {
                foreach (int i in l.Unit.MemberIndices)
                    if (l.Committed[i].RecordingId.StartsWith("mate-", StringComparison.Ordinal) == mate && !l.Committed[i].IsDebris
                        && l.Committed[i].StartUT <= ut && ut <= l.Committed[i].EndUT && probe.Recorded(i, ut, out ProbeGhost g))
                        return g.Pos;
                throw new InvalidOperationException("nothing recorded at " + ut.ToString("R", IC));
            }
            double worst = 0.0;
            foreach (double ut in uts)
                for (long k = 0; k < launches; k++)
                {
                    double live = LiveAt(l, k, ut);
                    double drawn = (Drawn(l, probe, live, false).Pos - Drawn(l, probe, live, true).Pos).magnitude;
                    worst = Math.Max(worst, Math.Abs(drawn - (Then(false, ut) - Then(true, ut)).magnitude));
                }
            return worst;
        }

        // How far off its recorded ground the lander is drawn while it stands there, at most.
        private double StandingOff(LoopFlight l, int launches)
        {
            var probe = new ReplayProbe(l);
            double worst = double.NaN;
            foreach (int i in l.Unit.MemberIndices)
                foreach (TrackSection s in l.Committed[i].TrackSections.Where(s => s.environment == SegmentEnvironment.SurfaceStationary
                             && s.startUT > l.Unit.ReaimPlan.Value.RecordedArrivalUT && s.frames != null && s.frames.Count > 1))
                    for (long k = 0; k < launches; k++)
                    {
                        TrajectoryPoint p = s.frames[s.frames.Count / 2];
                        var shown = new List<ProbeGhost>();
                        double live = LiveAt(l, k, p.ut);
                        probe.Member(i, live, shown);
                        double off = (Assert.Single(shown).Pos - l.World.SurfacePos(p.bodyName, p.latitude, p.longitude, p.altitude, live)).magnitude;
                        worst = double.IsNaN(worst) ? off : Math.Max(worst, off);
                    }
            return worst;
        }
    }
}
