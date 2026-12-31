using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // The other end (multiplayer R7-12): the launches as they are read back, flown by a friend's game from the shared files
    // of the flight, beside the ship the own game draws at the same dates.
    public partial class LaunchListTests
    {
        private const int DrawnLaunches = 3, DrawnDates = 50;
        // Compares the places in the middle of each hang too.
        private bool whereItHangs;

        private sealed class Drawn
        {
            internal int Places, Unplaced, OnMap, Copies, Hangs, Hulls;
            internal string WhereOnMap, WhereHull;
            internal double Worst, WorstInPassing, WorstSlip, WorstFading, WorstHanging, WorstOnMap, WorstHull, LongestMs, AllMs;
            internal string Where = "";
        }

        private RivalFlight FriendsOf(string recordingId)
        {
            string temp = Path.Combine(Path.GetTempPath(), "parsek-friends-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                return Friends(flight.Tree.Recordings[recordingId], forgedSave ?? Path.Combine(FixtureCorpus.HarnessSavesRoot(), flight.Name), temp);
            }
            finally
            {
                Directory.Delete(temp, true);
            }
        }

        /// <summary>The flight as a friend's game holds it, its trajectory through the shared file.</summary>
        private RivalFlight Friends(Recording rec, string save, string temp, Func<RivalFlightHeader, RivalFlightHeader> left = null)
        {
            string own = Path.Combine(save, "Parsek", "Recordings", rec.RecordingId);
            PublicTrajectoryJob job = PublicPayloadFixtures.Trajectory(rec.RecordingId, SidecarContentHash.ComputeFile(own + ".prec"), rec.ParentAnchorRecordingId != null);
            PublicPayloadFixtures.Run(job, save);
            Assert.True(job.Reason == null, rec.RecordingId + ": " + job.Reason);
            bool fromVessel = !File.Exists(own + "_ghost.craft");
            string look = own + (fromVessel ? "_vessel.craft" : "_ghost.craft");
            var paths = new RivalPayloadPaths { TrajectoryPath = Path.Combine(temp, "a.prec"), GhostPath = Path.Combine(temp, "a.craft") };
            File.WriteAllBytes(paths.TrajectoryPath, job.Bytes);
            File.WriteAllBytes(paths.GhostPath, PublicPayloadFixtures.Ghost(new PublicPayloadFixtures.Flight
                { Save = save, Id = rec.RecordingId, FromVessel = fromVessel, Path = look, Hash = SidecarContentHash.ComputeFile(look) }).Bytes);
            RivalFlightHeader header = PublicPayloadRoundTripTests.HeaderOf(rec);
            header.TerminalStateValue = rec.TerminalStateValue;
            header.TerminalPosition = rec.TerminalPosition;
            header.SurfacePos = rec.SurfacePos;
            var flown = new RivalFlight(left != null ? left(header) : header);
            string reason;
            Assert.True(RivalFlightLoader.TryLoadPayload(flown, paths, world.BridgeBodyOf, part => true, out reason), rec.RecordingId + ": " + reason);
            return flown;
        }

        private Drawn FlyBeside(string fixture, Action<StandingLoop> change = null, Action stationsMove = null)
        {
            Fly(fixture);
            if (stationsMove != null)
            {
                stationsMove();
                At(Set(), flight.NowUT);
                source = Source();
            }
            Share(flight.NowUT);
            // One of the few launches there are between planets is under way when a third is wanted. Not here: finding its windows is the dearest of
            // all, and every other flight between planets shows a third.
            if (fixture != "minmus-station-bop-station" && rows[0].IsListed && rows.Any(r => r.Launches.Count < DrawnLaunches))
                Share(rows.Max(r => r.Launches[0].UT) + 5.0);
            List<StandingLoop> loops = ThroughAFile(out _);
            var drawn = new Drawn();
            var flown = new Dictionary<string, RivalFlight>();
            foreach (StandingLoop loop in loops)
            {
                change?.Invoke(loop);
                FlyBeside(fixture, loop, flown, drawn);
            }
            output.WriteLine(FormattableString.Invariant($"{fixture} loops={loops.Count} ships={flown.Count} places={drawn.Places} unplaced={drawn.Unplaced} worst={drawn.Worst:F4} fading={drawn.WorstFading:F1} onMap={drawn.OnMap} worstOnMap={drawn.WorstOnMap:F4} hangs={drawn.Hangs} worstHanging={drawn.WorstHanging:F2} copies={drawn.Copies} meanMs={drawn.AllMs / Math.Max(1, drawn.Copies):F3} longestMs={drawn.LongestMs:F2} samples={flown.Values.Max(s => s.Points.Count)} hulls={drawn.Hulls} worstHull={drawn.WorstHull:F3} ({drawn.WhereHull}) {drawn.Where}"));
            return drawn;
        }

        private void FlyBeside(string fixture, StandingLoop loop, Dictionary<string, RivalFlight> flown, Drawn drawn)
        {
            string save = forgedSave ?? Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture), temp = Path.Combine(Path.GetTempPath(), "parsek-drawn-" + Guid.NewGuid().ToString("N"));
            var ships = new Dictionary<string, RivalLoopShip>();
            Directory.CreateDirectory(temp);
            try
            {
                foreach (string id in loop.RecordingIds().Distinct())
                {
                    if (!flown.ContainsKey(id))
                        flown[id] = Friends(flight.Tree.Recordings[id], save, temp);
                    var ship = new RivalLoopShip(flown[id], loop.Number);
                    if (loop.IsListed)
                        ship.AddListed(loop);
                    else
                    {
                        StandingLoopShip row = loop.Ships.Single(s => s.RecordingId == id);
                        ship.Add(loop, row, RivalLeftover.DrawnOnUntilUT(ship.AsFlown.Header, row.DrawnUntilUT, world.BridgeBodyOf));
                    }
                    ships[id] = ship;
                }
            }
            finally
            {
                Directory.Delete(temp, true);
            }

            // The probe draws them on past their recordings itself.
            List<Recording> all = PlaybackRows.WithoutTails.ToList();
            GhostPlaybackLogic.LoopUnit unit = UnitOf(loop.Number);
            var probe = new ReplayProbe(world, PlannedLoops.Units, all, unit);
            // The path a ship left on is drawn until its next dock, where a station was moved since.
            GhostPlaybackLogic.EarlierLoopRun onItsWay = null;
            void AsDrawnAt(double ut)
            {
                GhostPlaybackLogic.EarlierLoopRun run = UnitOf(loop.Number).EarlierRunAt(ut);
                if (ReferenceEquals(run, onItsWay))
                    return;
                onItsWay = run;
                unit = UnitOf(loop.Number).At(ut);
                probe = new ReplayProbe(world, PlannedLoops.Units.TimedAt(ut), all, unit);
            }
            var positioner = new ParsekFlightGhostPositioner(
                StateVectorOrbitUpdateCharacterizationTests.Alive((ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight))),
                new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.None));
            var copies = new Dictionary<string, (RivalLaunch Of, RivalFlight Flight)>();
            var own = new List<ProbeGhost>();
            int launches = loop.IsListed ? Math.Min(DrawnLaunches, loop.Launches.Count) : DrawnLaunches;
            for (int n = 0; n < launches; n++)
            {
                double from = loop.IsListed ? loop.Launches[n].UT : loop.FirstUT + n * loop.EverySeconds;
                double until = loop.IsListed ? loop.LoopWays[loop.Launches[n].Way].OverUT(loop.Launches[n]) : from + loop.EverySeconds;
                var dates = Enumerable.Range(0, DrawnDates).Select(k => from + (k + 0.5) * (until - from) / DrawnDates).ToList();
                foreach (RivalLoopShip ship in ships.Values)
                {
                    RivalLaunch launch = ship.At(from);
                    dates.AddRange(Enumerable.Range(0, 5).Select(k => launch.StartUT + (k + 0.37) * (launch.EndUT - launch.StartUT) / 5));
                }
                if (loop.IsListed)
                    dates.AddRange(loop.Launches[n].Hurries.Values.SelectMany(h => h).SelectMany(h => Enumerable.Range(0, 10).Select(k => h.FromUT + (k + 0.37) * (h.UntilUT - h.FromUT) / 10)));
                // A ship may hang in space for less than the dates above are apart.
                if (whereItHangs)
                    dates.AddRange(loop.LoopWays[loop.Launches[n].Way].Ships.SelectMany(s => s.Parts.Where(p => p.InSpace)
                        .Select(p => loop.Launches[n].WhenAt(s, p.AfterSeconds + p.Seconds / 2.0))));
                // The second a stage is beside the ship that let it go, before it is on an orbit.
                if (letsGo != null)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, from + 1.0, letsGoUT, out double lets));
                    dates.AddRange(Enumerable.Range(0, 8).Select(k => lets + 0.13 + 0.25 * k));
                }
                if (stationSeen.Count > 0)
                    dates.AddRange(DockedDates(loop, n));
                dates.AddRange(alsoAt.Where(d => d > from && d < until));
                // Before that date an earlier row has its launches.
                foreach (double ut in dates.Where(d => !(d < loop.FromUT)).OrderBy(d => d))
                    for (int i = 0; i < all.Count; i++)
                    {
                        Recording rec = all[i];
                        string id = ShipRowId.Recorded(rec.RecordingId);
                        own.Clear();
                        AsDrawnAt(ut);
                        TurnTheStation(probe, loop, ut);
                        if (unit.MemberIndices.Contains(i))
                        {
                            probe.Member(i, ut, own);
                            // Another ship of the flight that flies on after the mission is over, which the probe leaves out.
                            double start = unit.MemberStartUT(i, rec.StartUT), end = unit.MemberEndUT(i, rec.EndUT), recorded;
                            long cycle;
                            GhostPlaybackLogic.UnitMemberRenderDecision decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, start, end, out recorded, out cycle, out _);
                            if (own.Count == 0 && GhostPlaybackLogic.TryExtendRenderIntoFall(unit, i, ut, start, end, cycle, ref decision, ref recorded))
                                own.Add(probe.Place(i, ut, recorded, cycle, GhostPlaybackLogic.PrimaryCopyCycle, 0.0, null, default(StartStationPhase)));
                        }
                        else if (unit.MemberIndices.Contains(rec.LoopSyncParentIdx))
                            probe.DroppedStage(i, ut, own);
                        RivalFlight copy = null;
                        if (own.Count + (unit.MemberIndices.Contains(i) || unit.MemberIndices.Contains(rec.LoopSyncParentIdx) ? 1 : 0) > 0
                            && ships.TryGetValue(id, out RivalLoopShip ship))
                        {
                            RivalLaunch launch = ship.At(ut);
                            (RivalLaunch Of, RivalFlight Flight) had;
                            bool has = copies.TryGetValue(id, out had);
                            if (!has || !had.Of.IsSame(launch))
                            {
                                var watch = Stopwatch.StartNew();
                                had = (launch, ship.AsFlown.MovedCopy(launch.Move, world.BridgeBodyOf, had.Flight, loop.Number, stationsSeen));
                                double ms = watch.Elapsed.TotalMilliseconds;
                                if (has)
                                {
                                    drawn.Copies++;
                                    drawn.AllMs += ms;
                                    drawn.LongestMs = Math.Max(drawn.LongestMs, ms);
                                }
                                copies[id] = had;
                                HasNothingToLookUp(had.Flight);
                                positioner.ClearOrbitPlaybackCaches();
                            }
                            copy = had.Flight;
                            // As the scene once a frame (RivalPlaces.Tick), at a clock that stands.
                            if (copy.KeepNear(ut, 0.0))
                                HasNothingToLookUp(copy);
                        }
                        bool there = copy != null && ut >= copy.StartUT && ut <= copy.EndUT && !copy.IsNotDrawnAt(ut);
                        string what = fixture + " launch " + n + " " + rec.RecordingId + " at " + ut.ToString("R") + " (" + (ut - from).ToString("F1") + " in)";
                        // The own game takes a ship away at the dock; its recording runs on for less than a tenth of a second.
                        if (there && own.Count == 0 && copy.EndUT - ut < 0.1)
                            continue;
                        if (there != own.Count > 0)
                        {
                            // A stretch that the own positioner refuses to place is not there for a friend.
                            if (!there && !own[0].Placed)
                            {
                                drawn.Unplaced++;
                                continue;
                            }
                            drawn.Worst = double.PositiveInfinity;
                            drawn.Where = what + (there ? " is not drawn" : " is drawn at " + own[0].ReplayUT.ToString("R"));
                            continue;
                        }
                        if (!there)
                            continue;
                        if (!own[0].Placed)
                        {
                            drawn.Unplaced++;
                            continue;
                        }
                        Vector3d at;
                        world.StandAt(ut, own[0].Body);
                        bool placed = positioner.TryResolvePlaybackWorldPosition(i, copy, new GhostPlaybackState(), ut, out at);
                        (Vector3d From, Vector3d To) shifts = ShiftsOfTheStations(ships[id], positioner, ut);
                        double off = placed ? BesideTheShifts(at.xzy + world.BodyPos(own[0].Body, ut) - own[0].Pos, (shifts.From.xzy, shifts.To.xzy)) : double.PositiveInfinity;
                        drawn.Places++;
                        if (withoutStations)
                            off = Math.Max(0.0, off - OwnSlip(probe, i, rec, own[0].ReplayUT, ut, own[0].Body, drawn) - WhileItSlides(unit, i, own[0], ut));
                        LookAtTheDock(drawn, ships[id], copy, positioner, at, ut);
                        LookAtTheHull(drawn, rec, probe.Trajectory(i, ut), own[0].ReplayUT, copy, ut, what);
                        if (OffsetFades(rec, own[0].ReplayUT))
                        {
                            drawn.WorstFading = Math.Max(drawn.WorstFading, off);
                            continue;
                        }
                        if (loop.IsListed && Hangs(ships[id], ut))
                        {
                            drawn.Hangs++;
                            drawn.WorstHanging = Math.Max(drawn.WorstHanging, off);
                            continue;
                        }
                        if (inPassing.Contains(ut))
                        {
                            drawn.WorstInPassing = Math.Max(drawn.WorstInPassing, off);
                            continue;
                        }
                        if (!(off <= drawn.Worst))
                        {
                            drawn.Worst = off;
                            drawn.Where = what + " recorded " + own[0].ReplayUT.ToString("R") + " round " + own[0].Body;
                        }
                        int sample = -1;
                        RivalMapPlace place = RivalMapPresence.Decide(copy, ut, true, ref sample);
                        if (place.PlaceKind != RivalMapKind.Orbit)
                            continue;
                        drawn.OnMap++;
                        double offOnMap = (world.BodyPos(place.BodyName, ut) + world.OrbitPos(place.Segment, ut) - own[0].Pos).magnitude;
                        if (offOnMap > drawn.WorstOnMap)
                        {
                            drawn.WorstOnMap = offOnMap;
                            drawn.WhereOnMap = what + " recorded " + own[0].ReplayUT.ToString("R") + " round " + own[0].Body;
                        }
                    }
            }
        }

        /// <summary>Further dates to compare at.</summary>
        private readonly List<double> alsoAt = new List<double>();
        /// <summary>Those of them that are over in a tenth of a second.</summary>
        private readonly HashSet<double> inPassing = new HashSet<double>();

        private static bool Hangs(RivalLoopShip ship, double ut)
        {
            RivalMove move = ship.At(ut).Move;
            double clock = ClockUT(move.Told, move.Flies, ut);
            return move.Flies.Parts.Exists(p => p.InSpace && clock >= move.Told.UT + p.AfterSeconds && clock <= move.Told.UT + p.UntilSeconds);
        }

        // As LaunchStretchesTests: 10 s after the last sample the own ghost is drawn beside its fall by an offset that fades out.
        private static bool OffsetFades(Recording rec, double ut)
            => rec.OrbitSegments.Any(o => ParsekFlightGhostPositioner.ShouldApplyPredictedOrbitTailContinuity(rec, o, ut));

        /// <summary>The loops round one planet that are said: through the standing and the shared files, three launches, at 50 dates of each and
        /// at five of each ship, a friend sees the ship where its owner does.</summary>
        [Theory]
        [InlineData("cs-career-mun1")]
        [InlineData("cs-career-mun2")]
        [InlineData("cs-career-mun3")]
        [InlineData("gilly-orbit-recorded")]
        [InlineData("ike-orbit-recorded")]
        [InlineData("jool-return-recorded")]
        [InlineData("kerbin-splashdown-recorded")]
        [InlineData("laythe-tylo-recorded")]
        [InlineData("minmus-dock-ship-recorded")]
        [InlineData("minmus-mun-recorded")]
        [InlineData("minmus-orbit-recorded")]
        [InlineData("mun-landing-recorded")]
        [InlineData("mun-minmus-recorded")]
        [InlineData("mun-orbit-recorded")]
        [InlineData("refly-a-recorded")]
        [InlineData("sun-orbit-dres-recorded")]
        [InlineData("tylo-bop-recorded")]
        [InlineData("vall-transfer-recorded")]
        [InlineData("vall-tylo-recorded")]
        // One ship at a time since the loop rules of 1.0.7; launched again before they were over until then.
        [InlineData("air-circuit-recorded")]
        [InlineData("bop-orbit-recorded")]
        [InlineData("cs-career-mun4")]
        [InlineData("cs-career-mun4-vessel-repair")]
        [InlineData("laythe-orbit-recorded")]
        [InlineData("miner-launch-recorded")]
        [InlineData("pol-orbit-recorded")]
        [InlineData("refly-split-crewed-recorded")]
        [InlineData("rover-relay-recorded")]
        [InlineData("rover-route-recorded")]
        [InlineData("tylo-orbit-recorded")]
        public void AFriendSeesEachShip_WhereItsOwnerDoes(string fixture) => Seen(fixture, DrawnLaunches);

        /// <summary>The same between planets, by the launches there are: the first is under way when a third is wanted.</summary>
        [Theory]
        [MemberData(nameof(EveryLoopBetweenPlanets))]
        public void AFriendSeesEachShipBetweenPlanets_WhereItsOwnerDoes(string fixture) => Seen(fixture, DrawnLaunches);

        // Where the flight past Ike lets a stage go (PastAMoonLandingTests.LettingGo), and when it was recorded to.
        private string letsGo;
        private double letsGoUT;

        private void FlyLettingGo(string name)
        {
            ForgedFlight forged = PastAMoonLandingTests.LettingGo(world, letsGo, out letsGoUT);
            forged.PutInStore();
            ForgedSave.WriteSidecars(ForgedSave.Prefix + name, forged, Path.Combine(forgedSave, "Parsek", "Recordings"));
            flight = LoopFlight.FromStore(world, name);
            Loop(new string[0]);
            flight.Mission.LoopRules107FromUT = flight.Mission.LoopAnchorUT;
            Plan();
            source = Source();
        }

        /// <summary>What a ship lets go on its way past a moon is no ship of the loop, and beside its ship only by the coast that ship is
        /// aimed on.</summary>
        // catches: such a stage drawn in the friend's game on the path it was recorded on, thousands of kilometres from its ship.
        [Theory]
        [InlineData("after-the-moon", "bit")]
        [InlineData("before-the-moon", "stage")]
        public void AFriendSeesWhatIsLetGoPastAMoon_WhereItsOwnerDoes(string where, string stage)
            => InASave("kerbin-past-ike-duna-landing", () =>
            {
                asRoute = false;
                letsGo = where;
                Drawn drawn = FlyBeside("kerbin-past-ike-duna-landing");
                Assert.NotNull(flight.Unit.ReaimPlan.Value.MoonAim);
                Assert.Contains(stage, rows.SelectMany(r => r.RecordingIds()));
                Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                Assert.True(drawn.Worst < 1.0, drawn.Worst + " m: " + drawn.Where);
            });

        private void Seen(string fixture, int launches)
        {
            Drawn drawn = FlyBeside(fixture);
            Assert.True(drawn.Places >= launches * DrawnDates / 2, "only " + drawn.Places + " places compared");
            Assert.True(drawn.Worst < 1.0, drawn.Worst + " m: " + drawn.Where);
            Assert.True(drawn.WorstHull <= HullWithin, drawn.WorstHull + " m between the hulls: " + drawn.WhereHull);
            Assert.True(drawn.WorstFading < 500.0, drawn.WorstFading + " m while an offset fades out");
            Assert.True(drawn.WorstOnMap < 1.0, drawn.WorstOnMap + " m on the map: " + drawn.WhereOnMap);
            // On the chord between two samples, at the edge of a planet's space.
            Assert.True(drawn.WorstHanging < 1000.0, drawn.WorstHanging + " m where it hangs in space");
        }

        /// <summary>The comparison sees a turn the wrong way round, and none.</summary>
        [Theory]
        [InlineData(-1.0)]
        [InlineData(0.0)]
        public void AWrongTurn_IsSeen(double times)
        {
            Drawn drawn = FlyBeside("mun-orbit-recorded", loop => loop.Launches.ForEach(l => l.TurnDegrees *= times));
            Assert.True(drawn.Worst > 100000.0, drawn.Worst + " m");
            Assert.True(drawn.WorstOnMap > 100000.0, drawn.WorstOnMap + " m on the map: " + drawn.WhereOnMap);
        }

        /// <summary>It sees an arc of another launch, one that is a thousandth too wide, a turn that is a degree off, and a ship
        /// that hangs a degree beside its place.</summary>
        [Theory]
        [InlineData("other-arcs")]
        [InlineData("wider")]
        [InlineData("turn")]
        [InlineData("hangs")]
        public void AWrongArcOrTurnBetweenPlanets_IsSeen(string wrong)
        {
            whereItHangs = wrong == "hangs";
            Drawn drawn = FlyBeside("duna-one-recorded", loop =>
            {
                StandingLoopLaunch first = loop.Launches[0];
                if (wrong == "other-arcs")
                {
                    first.Orbits.Clear();
                    first.Orbits.AddRange(loop.Launches[1].Orbits);
                }
                for (int i = 0; wrong == "wider" && i < first.Orbits.Count; i++)
                {
                    OrbitSegment orbit = first.Orbits[i];
                    orbit.semiMajorAxis *= 1.001;
                    first.Orbits[i] = orbit;
                }
                if (wrong == "turn")
                    first.TurnDegrees += 1.0;
                foreach (List<StandingLoopPart> parts in loop.LoopWays.SelectMany(w => w.Ships).Select(s => s.Parts))
                    for (int i = 0; wrong == "hangs" && i < parts.Count; i++)
                    {
                        StandingLoopPart part = parts[i];
                        part.TurnDegrees += part.InSpace ? 1.0 : 0.0;
                        parts[i] = part;
                    }
            });
            Assert.True((wrong == "hangs" ? drawn.WorstHanging : drawn.Worst) > 10000.0, drawn.Worst + " m, hanging " + drawn.WorstHanging);
        }

        /// <summary>
        /// What is read ahead is worked out beside the game: its store holds no window more, its clocks none, it writes the same
        /// lines when it comes to fly them, and it draws every ship at the same places to the last bit.
        /// </summary>
        [Theory]
        [InlineData("duna-direct-recorded")]
        [InlineData("duna-one-recorded")]
        [InlineData("minmus-ground-duna-recorded")]
        [InlineData("jool-bop-recorded")]
        public void ReadingAhead_LeavesTheOwnGameAsItWas(string fixture)
        {
            List<string> alone = OwnGame(fixture, false, out string kept), read = OwnGame(fixture, true, out string keptToo);
            Assert.Equal(kept, keptToo);
            Assert.True(alone.Count > DrawnLaunches * DrawnDates, "only " + alone.Count + " lines");
            Assert.Equal(alone, read);
        }

        // The places and the log lines of the own game over some launches of each ship, and what it kept before them.
        private List<string> OwnGame(string fixture, bool reads, out string kept)
        {
            Reset();
            rows.Clear();
            log.Clear();
            Fly(fixture);
            // The store counts on from one flight to the next.
            int solved = Parsek.Reaim.ReaimPlaybackResolver.Shared.MoonTurnSolves;
            if (reads)
            {
                Share(flight.NowUT);
                Assert.NotEmpty(rows);
            }
            kept = Kept(solved);
            var said = new List<string>();
            List<Recording> all = PlaybackRows.All.ToList();
            log.Clear();
            GhostPlaybackLogic.FlightShips ships = null;
            PlannedLoops.Units.Ships?.TryGet(UnitOf(0).OwnerIndex, out ships);
            for (int s = 0; s < (ships?.Count ?? 1); s++)
            {
                GhostPlaybackLogic.LoopUnit unit = UnitOf(s);
                var probe = new ReplayProbe(world, PlannedLoops.Units, all, unit);
                var ghosts = new List<ProbeGhost>();
                foreach (LaunchTable.Launch launch in LaunchTable.First(unit, DrawnLaunches))
                    for (int k = 0; k < DrawnDates; k++)
                    {
                        double ut = unit.Launches.LaunchUT(launch.Cycle) + (k + 0.5) * (unit.Launches.EndUT(launch.Cycle) - unit.Launches.LaunchUT(launch.Cycle)) / DrawnDates;
                        ghosts.Clear();
                        foreach (int i in unit.MemberIndices)
                            probe.Member(i, ut, ghosts);
                        foreach (ProbeGhost ghost in ghosts)
                            said.Add(FormattableString.Invariant($"{ghost.Member} {ut:R} {ghost.ReplayUT:R} {ghost.Pos.x:R} {ghost.Pos.y:R} {ghost.Pos.z:R}"));
                    }
            }
            said.AddRange(log.Where(l => l.Contains("[Reaim")));
            return said;
        }

        // How many windows the store of the game holds and has worked out, and the clocks of its units.
        private static string Kept(int solvedBefore)
        {
            Parsek.Reaim.ReaimPlaybackResolver store = Parsek.Reaim.ReaimPlaybackResolver.Shared;
            string kept = store.CachedWindowCount + " " + (store.MoonTurnSolves - solvedBefore);
            foreach (GhostPlaybackLogic.LoopUnit unit in PlannedLoops.Units.UnitsByOwner.Values.OrderBy(u => u.OwnerIndex))
            {
                kept += " | " + CountIn(unit.MoonLaunch?.Turns, "byWindow");
                foreach (string clocks in new[] { "moonTurnClocks", "climbClocks", "arrivalTurnClocks" })
                    kept += " " + CountIn(typeof(GhostPlaybackLogic.LoopUnit).GetField(clocks, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(unit), "byCycle");
            }
            return kept;
        }

        private static int CountIn(object of, string field)
            => of == null ? -1 : ((System.Collections.ICollection)of.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(of)).Count;
    }
}
