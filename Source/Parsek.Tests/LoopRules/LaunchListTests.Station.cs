using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A friend's loop that docks with his station (multiplayer R7-12, step 3): his ship from the written and read-back standing,
    // beside the ship his own game draws, and at the dock beside his station as the viewer's game draws that one.
    public partial class LaunchListTests
    {
        /// <summary>What the viewer's game has of the friend's other flights; null where nothing of a station is there.</summary>
        private RivalFlight.FlightOf stationsSeen;
        // The stations that the viewer's game shows, by the flight that left each.
        private readonly Dictionary<string, RivalFlight> stationSeen = new Dictionary<string, RivalFlight>();
        private bool isFarAway;
        // What the last comparison had at the dock.
        private int dockDates;
        private double worstAtDock;

        // The friend's station, left by the flight that is named in his row.
        private RivalFlight StationOf(string fixture, string recordingId, double degreesOn)
        {
            string temp = Path.Combine(Path.GetTempPath(), "parsek-station-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                // It may be of another mission.
                Recording rec = PlaybackRows.All.First(r => r.RecordingId == recordingId);
                return Friends(rec, forgedSave ?? Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture), temp, header =>
                {
                    string dropped;
                    Assert.True(RivalLeftover.TryAdd(ref header, new StandingLeftover { RecordingId = recordingId, FromUT = rec.EndUT, TypeName = "Station" },
                        world.BridgeBodyOf, out dropped), dropped);
                    header.TerminalOrbitMeanAnomalyAtEpoch += degreesOn * Math.PI / 180.0;
                    return header;
                });
            }
            finally
            {
                Directory.Delete(temp, true);
            }
        }

        // The side of the station that a ship is on is that of the station the viewer sees: the own one is turned alike here.
        private void TurnTheStation(ReplayProbe probe, StandingLoop loop, double ut)
        {
            if (!loop.IsListed || !loop.LoopWays.Exists(w => w.Ships.Exists(s => s.Besides.Count > 0)))
                return;
            if (!TryFindTheStation(loop, ut, out uint pid, out string leftBy))
                return;
            Vector3 speed = (Vector3)world.StationVel(pid, ut).xzy.normalized, up = (Vector3)(world.StationPos(pid, ut) - world.BodyPos(world.StationBody(pid), ut)).xzy.normalized;
            // One that is far from where the row has it is not taken, and one whose file does not say how it is turned flies nose first.
            Quaternion turned = isFarAway || leftBy == null || !stationSeen.TryGetValue(leftBy, out RivalFlight seen) ? default(Quaternion) : seen.OrbitSegments[seen.OrbitSegments.Count - 1].orbitalFrameRotation;
            probe.StationAttitude = turned.x == 0f && turned.y == 0f && turned.z == 0f && turned.w == 0f ? TrajectoryMath.PureLookRotation(speed, Vector3.up)
                : TrajectoryMath.PureMultiply(TrajectoryMath.PureLookRotation(speed, up), turned);
        }

        // The one the ship is beside at this date; on the way, the one it flies to.
        private bool TryFindTheStation(StandingLoop loop, double ut, out uint pid, out string leftBy)
        {
            pid = 0u;
            leftBy = null;
            StandingLoopLaunch launch = loop.Launches.LastOrDefault(l => l.UT <= ut);
            foreach (StandingLoopWayShip ship in launch == null ? new List<StandingLoopWayShip>() : loop.LoopWays[launch.Way].Ships)
                foreach (StandingLoopPart part in ship.Parts.Where(p => p.Beside > 0 && ClockUT(launch, ship, ut) >= launch.UT + p.AfterSeconds && ClockUT(launch, ship, ut) <= launch.UT + p.UntilSeconds))
                {
                    string id = ship.Besides[part.Beside - 1].RecordingId;
                    Recording left = id == null ? null : PlaybackRows.All.FirstOrDefault(r => r.RecordingId == id);
                    if (left != null && world.TryFindStation(left.VesselPersistentId, left.RecordedVesselGuid, out pid))
                    {
                        leftBy = id;
                        return true;
                    }
                }
            LoopStationApproachPlan plan = UnitOf(loop.Number).StationApproach;
            leftBy = loop.LoopWays.SelectMany(w => w.Ships).SelectMany(s => s.Besides).Select(b => b.RecordingId).FirstOrDefault(id => id != null
                && PlaybackRows.All.Any(r => r.RecordingId == id && r.VesselPersistentId == plan?.StationPid));
            return plan != null && world.TryFindStation(plan.StationPid, plan.StationGuid, out pid);
        }

        private static double ClockUT(StandingLoopLaunch launch, StandingLoopWayShip ship, double ut) => ut + StationHurry.At(launch.HurriesOf(ship.RecordingId), ut);

        // The station a flight left is drawn moved off its orbit onto the last samples of that flight (OrbitPointJoin), up to
        // 76 m in these fixtures, and the ship that docks with it goes along. Its owner docks with the vessel, on the orbit.
        // A ship on its way from one station to the next goes along with both: the first shift is that of the one it comes from.
        private (Vector3d From, Vector3d To) ShiftsOfTheStations(RivalLoopShip ship, ParsekFlightGhostPositioner positioner, double ut)
        {
            RivalMove move = ship.At(ut).Move;
            if (stationSeen.Count == 0 || move.Flies == null)
                return (Vector3d.zero, Vector3d.zero);
            double clock = ClockUT(move.Told, move.Flies, ut);
            StandingLoopPart part = move.Flies.Parts.LastOrDefault(p => p.Beside > 0 && clock >= move.Told.UT + p.AfterSeconds && clock <= move.Told.UT + p.UntilSeconds);
            if (part.Beside == 0)
                return (Vector3d.zero, Vector3d.zero);
            StandingLoopBeside to = move.Flies.Besides[part.Beside - 1];
            return (to.From > 0 ? ShiftOf(move.Flies.Besides[to.From - 1].RecordingId) : Vector3d.zero, ShiftOf(to.RecordingId));

            Vector3d ShiftOf(string id) => id != null && stationSeen.ContainsKey(id) ? StationSeen(positioner, id, ut, true) - StationSeen(positioner, id, ut, false) : Vector3d.zero;
        }

        // How far off a ship is that may have taken any share of the shift: it takes it all at the dock and is eased into it before,
        // from its own path or from the station it comes from.
        private static double BesideTheShifts(Vector3d off, (Vector3d From, Vector3d To) shifts)
            => Math.Min(BesideTheShift(off, shifts.To), BesideTheShift(off - shifts.From, shifts.To - shifts.From));

        private static double BesideTheShift(Vector3d off, Vector3d shift)
        {
            double share = shift.sqrMagnitude > 0.0 ? Math.Max(0.0, Math.Min(1.0, Vector3d.Dot(off, shift) / shift.sqrMagnitude)) : 0.0;
            return (off - shift * share).magnitude;
        }

        // The scenes draw it joined; a test host has no live bodies to do that with. The positioner keeps a join by its index, so each way has its own.
        private Vector3d StationSeen(ParsekFlightGhostPositioner positioner, string recordingId, double ut, bool joined)
        {
            var before = OrbitPointJoin.BodiesForTesting;
            OrbitPointJoin.BodiesForTesting = joined ? world.BridgeBodyOf : (Func<string, UnrecordedCoastBridge.BridgeBody?>)null;
            Assert.True(positioner.TryResolvePlaybackWorldPosition(joined ? 1000 : 0, stationSeen[recordingId], new GhostPlaybackState(), ut, out Vector3d station));
            OrbitPointJoin.BodiesForTesting = before;
            return station;
        }

        // How far the ship is from the station the viewer sees, and how far it was recorded from it, where it is
        // drawn from the station alone.
        private void LookAtTheDock(Drawn drawn, RivalLoopShip ship, RivalFlight copy, ParsekFlightGhostPositioner positioner, Vector3d at, double ut)
        {
            RivalMove move = ship.At(ut).Move;
            if (stationSeen.Count == 0 || move.Flies == null)
                return;
            foreach (StandingLoopPart part in move.Flies.Parts)
            {
                double from = move.Told.UT + part.AfterSeconds, clock = ClockUT(move.Told, move.Flies, ut);
                if (part.Beside == 0 || clock < from || clock > from + part.Seconds)
                    continue;
                StandingLoopBeside beside = move.Flies.Besides[part.Beside - 1];
                double recorded = part.RecordedUT + (part.Stands ? 0.0 : clock - from);
                // Led in along the orbit it comes to the first of its places.
                if (beside.Places.Count == 0 || (beside.Along.Count > 0 && recorded < beside.Places[0].RecordedUT) || beside.RecordingId == null || part.Orbit >= 0 || recorded < (beside.ComesUntilUT ?? double.NegativeInfinity) || recorded > (beside.LeavesFromUT ?? double.PositiveInfinity))
                    continue;
                int next = beside.Places.FindIndex(p => p.RecordedUT > recorded);
                StandingLoopPlace b = beside.Places[next < 0 ? beside.Places.Count - 1 : next], a = beside.Places[next < 0 ? beside.Places.Count - 1 : Math.Max(0, next - 1)];
                double t = b.RecordedUT > a.RecordedUT ? Math.Max(0.0, (recorded - a.RecordedUT) / (b.RecordedUT - a.RecordedUT)) : 0.0;
                double apart = new Vector3d(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t).magnitude;
                // It leaves a station it hurries away from as its own game draws it: further along by the ship's own clock.
                if (beside.ByShipsClock && Math.Abs(clock - ut) > 1e-5)
                    continue;
                Vector3d station = StationSeen(positioner, beside.RecordingId, ut, true);
                dockDates++;
                worstAtDock = Math.Max(worstAtDock, Math.Abs((at - station).magnitude - apart));
            }
        }

        private static IEnumerable<double> DockedDates(StandingLoop loop, int n)
            => loop.LoopWays[loop.Launches[n].Way].Ships.SelectMany(s => s.Parts.Where(p => p.Beside > 0 && p.Orbit < 0)
                .SelectMany(p => Enumerable.Range(0, 5).Select(k => loop.Launches[n].WhenAt(s, p.UntilSeconds - (k + 0.37) * Math.Min(p.Seconds, 10.0) / 5))));

        // A copy is a path over the ground and on orbits: no scene finds a vessel of the local game in it.
        private static void HasNothingToLookUp(RivalFlight copy)
        {
            foreach (TrackSection section in copy.TrackSections)
                Assert.True(section.referenceFrame != ReferenceFrame.Relative && section.anchorVesselId == 0u && section.anchorRecordingId == null, "anchored at " + section.startUT);
            Assert.Equal(0u, copy.LoopAnchorVesselId);
        }

        /// <summary>How the viewer's game has the station: where its flight left it, some way further on, or on the other side.</summary>
        private void SeeTheStation(string fixture, StandingLoop loop, double degreesOn)
        {
            foreach (string id in loop.LoopWays.SelectMany(w => w.Ships).SelectMany(s => s.Besides).Select(b => b.RecordingId).Where(r => r != null).Distinct())
                stationSeen[id] = StationOf(fixture, id, degreesOn);
            Assert.NotEmpty(stationSeen);
            isFarAway = degreesOn > 1.0;
            stationsSeen = (player, rec) => stationSeen.TryGetValue(rec, out RivalFlight seen) ? seen : null;
        }

        // A ship on the way beside the station it flies to has that place from the samples of the other, seconds apart: the own
        // game draws the depot of this one up to 5 m beside its path, and a friend on it. The two landers leave a station low
        // over Duna with samples 2 s apart.
        // A ship that waits on a parking orbit goes round as far beside it as its last sample was, 7.8 m here; it is told on it.
        // One comes over to a station that is 10 km from its own path.
        private static double Within(string fixture) => Math.Max(WithinSamples, WithinOrbits(fixture));
        // Its owner's ship is on the straight line between two samples of a coast, a rival's on the orbit.
        private static double WithinSamples => ForgeWriter.SamplesInCoasts ? 2.5 : 0.0;
        private static double WithinOrbits(string fixture) => fixture == "depot-route-recorded" ? 5.0 : fixture == "station-trio-recorded" ? 3.0 : fixture == "minmus-station-recorded" ? 8.0
            // Beside a coast hundreds of km from the station, before it is led in.
            : fixture.StartsWith("duna-station-", StringComparison.Ordinal) || fixture == "duna-two-stations-recorded" || fixture == "ike-station-recorded" || fixture == "duna-depot-undocked" ? 1.5
            : fixture == "kerbin-ground-duna-station-base" || fixture == "kerbin-ground-station-duna-station-base" ? 2.0 : 1.0;
        // The map moves a ship that hurries in steps of a quarter of a second, as its owner's does.
        // One that begins to circle beside its station is on its orbit there.
        private double WithinOnMap(string fixture) => Math.Max(fixture == "minmus-station-recorded" ? 8.0 : rows.Any(r => r.Launches.Any(l => l.Hurries.Count > 0)) ? 300.0 : Math.Max(WithinSamples, 1.0),
            1.0 + rows.SelectMany(r => r.Launches).SelectMany(l => l.Asides.Values).Select(a => a.Offset.magnitude).DefaultIfEmpty(0.0).Max());

        /// <summary>The station where the row has it, for a viewer whose game shows no such station.</summary>
        [Theory]
        [InlineData("bdock-recorded")]
        [InlineData("bdock-second-dock-recorded")]
        [InlineData("bdock-relative-recorded")]
        [InlineData("depot-route-recorded")]
        [InlineData("minmus-station-recorded")]
        [InlineData("station-direct-recorded")]
        [InlineData("station-phasing-recorded")]
        [InlineData("bdock-origin-redock-recorded")]
        [InlineData("bdock-redock-transfer-recorded")]
        [InlineData("bdock-station-flown-recorded")]
        [InlineData("station-stay-recorded")]
        [InlineData("station-trio-recorded")]
        [InlineData("duna-station-ike-recorded")]
        [InlineData("duna-station-landing-recorded")]
        [InlineData("duna-two-stations-recorded")]
        [InlineData("ike-station-recorded")]
        public void AFriendSeesEachShipAtHisStation_WhereItsOwnerDoes(string fixture)
        {
            Drawn drawn = FlyBeside(fixture);
            WriteWhatIsSaid();
            Assert.True(drawn.Worst <= Within(fixture) && drawn.WorstOnMap <= WithinOnMap(fixture) && drawn.WorstFading < 500.0, drawn.Worst + " m: " + drawn.Where);
            Assert.True(drawn.WorstHull <= HullWithin, drawn.WorstHull + " m between the hulls: " + drawn.WhereHull);
            Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
            Assert.Contains(rows[0].LoopWays.SelectMany(w => w.Ships).SelectMany(s => s.Besides), b => b.RecordingId != null && b.Places.Count + b.Along.Count > 0);
        }

        /// <summary>The station as the viewer's game draws it: the ship docks with that one, to a tenth of a metre.</summary>
        [Theory]
        [InlineData("bdock-recorded")]
        [InlineData("bdock-second-dock-recorded")]
        [InlineData("bdock-relative-recorded")]
        [InlineData("depot-route-recorded")]
        [InlineData("minmus-station-recorded")]
        [InlineData("station-direct-recorded")]
        [InlineData("station-phasing-recorded")]
        [InlineData("bdock-origin-redock-recorded")]
        [InlineData("bdock-redock-transfer-recorded")]
        [InlineData("bdock-station-flown-recorded")]
        [InlineData("station-stay-recorded")]
        [InlineData("station-trio-recorded")]
        [InlineData("duna-station-ike-recorded")]
        [InlineData("duna-station-landing-recorded")]
        [InlineData("duna-two-stations-recorded")]
        [InlineData("ike-station-recorded")]
        public void TheShipDocks_WithTheStationTheViewerSees(string fixture)
        {
            Drawn drawn = FlyBeside(fixture, loop => SeeTheStation(fixture, loop, 0.0));
            output.WriteLine("dock dates=" + dockDates + " worst=" + worstAtDock);
            Assert.True(dockDates >= 5 * DrawnLaunches, "only " + dockDates + " dates at the dock");
            Assert.True(worstAtDock < 0.1, worstAtDock + " m at the dock");
            // The station of this one was flown itself, and a lap of what its flight left is not quite as long as that of the vessel.
            Assert.True(drawn.Worst <= (fixture == "bdock-station-flown-recorded" ? 40.0 : 15.0), drawn.Worst + " m: " + drawn.Where);
        }

        /// <summary>A station that stands a little elsewhere in the viewer's game takes the ship along; one that is far away is
        /// not the one the launch was timed to, and the ship stays where its owner has it.</summary>
        [Theory]
        // Farther on than a flight's last samples can pull it back (OrbitPointJoin.PastEndMaxMeters).
        [InlineData(0.1, true)]
        [InlineData(180.0, false)]
        public void AStationThatMoved_TakesTheShipAlong_WhileItIsNear(double degreesOn, bool goesAlong)
        {
            Drawn drawn = FlyBeside("bdock-recorded", loop => SeeTheStation("bdock-recorded", loop, degreesOn));
            output.WriteLine("dock dates=" + dockDates + " worst=" + worstAtDock);
            Assert.True(dockDates >= 5 * DrawnLaunches, "only " + dockDates + " dates at the dock");
            Assert.Equal(goesAlong, worstAtDock < 0.1);
            Assert.Equal(goesAlong, drawn.Worst > 100.0);
        }

        /// <summary>The station the ship starts at stands elsewhere on its orbit than the recording left it: its owner's game plans the
        /// launches anew, and they are told as they are flown now. At 60 degrees one of them stays docked for 31 minutes.</summary>
        [Theory]
        [InlineData(false, 0.6)]
        [InlineData(false, 60.0)]
        [InlineData(true, 0.6)]
        [InlineData(true, 20.0)]
        public void AStartStationThatMoved_SendsTheShipOnFromWhereItIsNow(bool route, double degreesOn)
        {
            asRoute = route;
            Drawn drawn = FlyBeside("station-direct-recorded", null, () => world.DriftStation(2710512000u, degreesOn));
            Assert.Equal(LaunchList.MostAhead, rows.Single().Launches.Count);
            Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
            Assert.True(drawn.Worst <= 1.0 && drawn.WorstOnMap <= WithinOnMap("station-direct-recorded"), drawn.Worst + " m: " + drawn.Where);
            // The route circles beside the station it leaves, up to 60 m off its orbit.
            Assert.Equal(route, rows.Single().Launches.Any(l => l.Asides.Count > 0));
        }

        /// <summary>The way in along a station's orbit is read off that orbit, which is never quite the same again once the station was loaded.
        /// The loop stays the one that was told, or its row would be written anew after every visit.</summary>
        [Theory]
        [InlineData("ike-station-recorded", 1e-9, 0.0, 0.0)]
        [InlineData("ike-station-recorded", 0.0, 1e-7, 0.0)]
        [InlineData("ike-station-recorded", 0.0, 0.0, 1e-4)]
        [InlineData("duna-two-stations-recorded", 1e-9, 0.0, 0.0)]
        [InlineData("duna-two-stations-recorded", 0.0, 1e-7, 0.0)]
        [InlineData("duna-two-stations-recorded", 0.0, 0.0, 1e-4)]
        // Stations close to the equator, with ships that fly an aimed coast to them: also one that is a little further on.
        [InlineData("bdock-recorded", 1e-9, 0.0, 0.0)]
        [InlineData("bdock-recorded", 0.0, 0.0, 1e-4)]
        [InlineData("bdock-recorded", 0.0, 0.0, 0.0, 0.01)]
        [InlineData("station-direct-recorded", 0.0, 1e-7, 0.0)]
        [InlineData("station-direct-recorded", 0.0, 0.0, 1e-4)]
        [InlineData("station-direct-recorded", 0.0, 0.0, 0.0, 0.002)]
        [InlineData("station-direct-recorded", 0.0, 0.0, 0.0, -0.002)]
        public void AStationThatShookALittle_LeavesTheLoopTheSame(string fixture, double share, double eccentricity, double inclination, double degreesOn = 0.0)
        {
            Fly(fixture);
            Share(flight.NowUT);
            Assert.Contains(rows.Single().LoopWays.SelectMany(w => w.Ships), s => s.Besides.Count > 0);
            double later = rows[0].Launches[Math.Min(2, rows[0].Launches.Count - 1)].UT + 10.0;
            for (int visit = 1; visit <= 3; visit++)
            {
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    world.ShakeStation(pid, share, eccentricity, inclination);
                    if (visit == 1)
                        world.DriftStation(pid, degreesOn);
                }
                flight.NowUT = later + visit;
                Plan();
                source = Source();
                Share(flight.NowUT);
                Assert.Single(rows);
            }
        }

        /// <summary>The same while the loop is not planned anew, as it is not for so little.</summary>
        // catches: a station a few metres off its orbit read as one that was pushed, with two more rows of the loop for each visit.
        [Theory]
        [InlineData("bdock-recorded", 1e-8, 0.0)]
        [InlineData("bdock-recorded", 0.0, 0.0005)]
        [InlineData("bdock-recorded", 0.0, 0.002)]
        [InlineData("bdock-recorded", 0.0, -0.002)]
        [InlineData("station-direct-recorded", 0.0, 0.0005)]
        public void AStationThatShookALittle_LeavesTheLoopTheSame_WithNoNewPlan(string fixture, double share, double degreesOn)
        {
            Fly(fixture);
            Share(flight.NowUT);
            double later = rows[0].Launches[Math.Min(2, rows[0].Launches.Count - 1)].UT + 10.0;
            for (int visit = 1; visit <= 3; visit++)
            {
                flight.NowUT = later + visit;
                Plan();
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    world.ShakeStation(pid, share, 0.0, 0.0);
                    world.DriftStation(pid, visit % 2 == 1 ? degreesOn : -degreesOn);
                }
                source = Source();
                Share(flight.NowUT);
                Assert.Single(rows);
            }
        }

        /// <summary>A ship leaves a base on its own path while the base stands where the recording left it. From one that was moved
        /// its owner sees it leave elsewhere, and no launch is told. A ship that lands at a base lands where it was recorded.</summary>
        [Theory]
        [InlineData("mun-base-mun-station", 2.0, true)]
        [InlineData("mun-base-mun-station", 20.0, false)]
        [InlineData("mun-base-mun-station", 400.0, false)]
        [InlineData("mun-station-mun-base", 20.0, true)]
        public void AShipThatLeavesABaseThatWasMoved_IsNotTold(string route, double metersNorth, bool isTold)
            => InASave(route, () =>
            {
                Action move = () => world.MoveBase(world.StationPids.Single(world.StationOnSurface), metersNorth);
                if (isTold)
                {
                    Drawn drawn = FlyBeside(route, null, move);
                    Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                    // The friend does not see how little the base has moved.
                    Assert.True(drawn.Worst <= 1.0 + metersNorth, drawn.Worst + " m: " + drawn.Where);
                    return;
                }
                Fly(route);
                move();
                At(Set(), flight.NowUT);
                source = Source();
                Share(flight.NowUT);
                Assert.True(rows.All(r => r.Launches.Count == 0), "told");
                Assert.Contains(log, l => l.Contains(LaunchStretchReader.Base));
            });

        /// <summary>The ship was recorded 100 m from the base, on the side of it that looks north while the base is not turned. It is on
        /// its own path only while the base stands 100 m from it with that side towards it.</summary>
        [Theory]
        [InlineData(-100.0, 0.0, true)]
        [InlineData(100.0, 0.0, false)]
        [InlineData(-100.0, 180.0, false)]
        [InlineData(100.0, 180.0, true)]
        [InlineData(-100.0, 90.0, false)]
        public void AShipBesideABaseThatWasTurned_IsToldWhereTheBaseHasIt(double metersNorth, double degreesTurned, bool isTold)
            => InASave("mun-base-mun-station", () =>
            {
                uint itsBase = 0u;
                FlyRoute("mun-base-mun-station", 0.0, () =>
                {
                    itsBase = world.StationPids.Single(world.StationOnSurface);
                    Vector3d north = world.NorthOfBase(itsBase, 100.0);
                    int moved = 0;
                    foreach (TrackSection section in flight.Tree.Recordings.Values.SelectMany(r => r.TrackSections).Where(s => s.referenceFrame == ReferenceFrame.Relative
                        && flight.Tree.Recordings.TryGetValue(s.anchorRecordingId ?? "", out Recording beside) && beside.VesselPersistentId == itsBase))
                        for (int i = 0; i < section.frames.Count; i++, moved++)
                        {
                            // In such a section these are metres along the axes of what the ship is beside.
                            TrajectoryPoint p = section.frames[i];
                            p.latitude = north.x;
                            p.longitude = north.y;
                            p.altitude = north.z;
                            section.frames[i] = p;
                        }
                    Assert.True(moved > 0, "not beside its base");
                });
                world.MoveBase(itsBase, metersNorth);
                world.TurnBase(itsBase, degreesTurned);
                At(Set(), flight.NowUT);
                source = Source();
                Share(flight.NowUT);
                Assert.True(isTold == rows.Any(r => r.Launches.Count > 0), string.Join("\n", log.Where(l => l.Contains("reason="))));
                Assert.Equal(!isTold, log.Any(l => l.Contains(LaunchStretchReader.Base)));
            });

        /// <summary>A lap beside a station is told up to 1,300 km over Kerbin, and no launch that a friend's game would draw only in
        /// part. How long the ship is docked is no matter (<see cref="RivalFlight.KeepNear"/>).</summary>
        [Theory]
        [InlineData(100e3, 1.0, true)]
        [InlineData(1250e3, 1.0, true)]
        [InlineData(1350e3, 1.0, false)]
        [InlineData(100e3, 2.5, false)]
        public void AFlightBesideAStationThatTakesTooManySamples_IsNotTold(double altitude, double laps, bool isTold)
        {
            double wide = 600e3 + altitude, mu = world.Bodies.GravParameter("Kerbin");
            var side = new LaunchSide { StationOrbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = wide }, ComesFromUT = 90000.0 };
            var stretches = new List<LaunchStretch>
            {
                new LaunchStretch { Seconds = 1e9 },
                // The way there, on its own path but for the last 30 s.
                new LaunchStretch { AtStation = side, RecordedUT = 10000.0, Seconds = 80030.0 },
                new LaunchStretch { AtStation = side, Stands = true, Seconds = 1e9 },
                new LaunchStretch { AtStation = side, RecordedUT = 90100.0, Seconds = laps * 2.0 * Math.PI * Math.Sqrt(wide * wide * wide / mu) },
            };
            Assert.Equal(isTold, LaunchStretchReader.BesideSamples(stretches, world.Bodies.GravParameter) <= 0.9 * LoopStationAnchor.MostBesideSamples);
        }

        [Fact]
        public void AShipIsTakenOver_FromAsFarAsInTheOwnGame() => Assert.Equal(StationLeaveBlend.MaxGapMeters, RivalFlight.NearMeters);

        /// <summary>The viewer's own game may hold a vessel with the station's very id, and here it does: wherever that one goes, a
        /// friend's ship is written the same.</summary>
        [Fact]
        public void AVesselOfTheLocalGameWithTheSameId_IsNeverAsked()
        {
            Fly("bdock-recorded");
            Share(flight.NowUT);
            StandingLoop loop = ThroughAFile(out _)[0];
            uint pid = UnitOf(0).StationApproach.StationPid;
            StandingLoopWayShip docks = loop.LoopWays[0].Ships.First(s => s.Besides.Exists(b => b.Places.Count > 0));
            string temp = Path.Combine(Path.GetTempPath(), "parsek-same-id-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            RivalFlight flown;
            try
            {
                flown = Friends(flight.Tree.Recordings[docks.RecordingId], Path.Combine(FixtureCorpus.HarnessSavesRoot(), "bdock-recorded"), temp);
            }
            finally
            {
                Directory.Delete(temp, true);
            }
            var ship = new RivalLoopShip(flown, 0);
            ship.AddListed(loop);
            RivalMove move = ship.At(loop.Launches[0].UT).Move;
            List<TrajectoryPoint> before = flown.MovedCopy(move, world.BridgeBodyOf, null).Points.ToList();
            Assert.Contains(pid, world.StationPids);
            world.RemoveStation(pid);
            Assert.Equal(before, flown.MovedCopy(move, world.BridgeBodyOf, null).Points);
            Assert.NotEmpty(before);
        }

        private void WriteWhatIsSaid()
        {
            foreach (StandingLoopWayShip ship in rows.SelectMany(r => r.LoopWays).SelectMany(w => w.Ships).Where(s => s.Besides.Count > 0))
                output.WriteLine(ship.RecordingId + " beside " + string.Join("; ", ship.Besides.Select(b => (b.RecordingId ?? "-") + " places=" + b.Places.Count
                    + " far=" + b.Places.Select(p => new Vector3d(p.X, p.Y, p.Z).magnitude).DefaultIfEmpty(0.0).Max().ToString("F1") + " comes=" + b.ComesFromUT + ".." + b.ComesUntilUT
                    + " leaves=" + b.LeavesFromUT + ".." + b.LeavesUntilUT + " then=" + b.Then.HasValue))
                    + " parts=" + string.Join(", ", ship.Parts.Select(p => p.AfterSeconds.ToString("F1") + "+" + p.Seconds.ToString("F1") + (p.Stands ? "s" : "") + (p.Orbit >= 0 ? "o" + p.Orbit : "") + (p.Beside > 0 ? "b" + p.Beside : ""))));
            output.WriteLine("chars=" + StandingCodec.LoopsText(rows).Length + " ways=" + rows.Sum(r => r.LoopWays.Count));
        }
    }
}
