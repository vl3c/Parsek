using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        private sealed class Drawn
        {
            internal int Places, Unplaced, OnMap, Copies;
            internal double Worst, WorstFading, WorstOnMap, LongestMs, AllMs;
            internal string Where = "";
        }

        /// <summary>The flight as a friend's game holds it, its trajectory through the shared file.</summary>
        private RivalFlight Friends(Recording rec, string save, string temp)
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
            var flown = new RivalFlight(header);
            string reason;
            Assert.True(RivalFlightLoader.TryLoadPayload(flown, paths, world.BridgeBodyOf, part => true, out reason), rec.RecordingId + ": " + reason);
            return flown;
        }

        private Drawn FlyBeside(string fixture, Action<StandingLoop> change = null)
        {
            Fly(fixture);
            Share(flight.NowUT);
            StandingLoop loop = ThroughAFile(out _);
            change?.Invoke(loop);
            string save = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture), temp = Path.Combine(Path.GetTempPath(), "parsek-drawn-" + Guid.NewGuid().ToString("N"));
            var ships = new Dictionary<string, RivalLoopShip>();
            Directory.CreateDirectory(temp);
            try
            {
                foreach (string id in loop.RecordingIds().Distinct())
                {
                    var ship = new RivalLoopShip(Friends(flight.Tree.Recordings[id], save, temp));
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

            var drawn = new Drawn();
            var probe = new ReplayProbe(world, PlannedLoops.Units, flight.Committed);
            GhostPlaybackLogic.LoopUnit unit = probe.Unit;
            var positioner = new ParsekFlightGhostPositioner(
                StateVectorOrbitUpdateCharacterizationTests.Alive((ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight))),
                new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.None));
            var copies = new Dictionary<string, (RivalLaunch Of, RivalFlight Flight)>();
            var own = new List<ProbeGhost>();
            for (int n = 0; n < DrawnLaunches; n++)
            {
                double from = loop.IsListed ? loop.Launches[n].UT : loop.FirstUT + n * loop.EverySeconds;
                double until = from + (loop.IsListed ? loop.LoopWays[loop.Launches[n].Way].Seconds : loop.EverySeconds);
                var dates = Enumerable.Range(0, DrawnDates).Select(k => from + (k + 0.5) * (until - from) / DrawnDates).ToList();
                foreach (RivalLoopShip ship in ships.Values)
                {
                    RivalLaunch launch = ship.At(from);
                    dates.AddRange(Enumerable.Range(0, 5).Select(k => launch.StartUT + (k + 0.37) * (launch.EndUT - launch.StartUT) / 5));
                }
                foreach (double ut in dates.OrderBy(d => d))
                    for (int i = 0; i < flight.Committed.Count; i++)
                    {
                        Recording rec = flight.Committed[i];
                        own.Clear();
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
                        if (ships.TryGetValue(rec.RecordingId, out RivalLoopShip ship))
                        {
                            RivalLaunch launch = ship.At(ut);
                            (RivalLaunch Of, RivalFlight Flight) had;
                            bool has = copies.TryGetValue(rec.RecordingId, out had);
                            if (!has || !had.Of.IsSame(launch))
                            {
                                var watch = Stopwatch.StartNew();
                                had = (launch, ship.AsFlown.MovedCopy(launch.Move, world.BridgeBodyOf, had.Flight));
                                double ms = watch.Elapsed.TotalMilliseconds;
                                if (has)
                                {
                                    drawn.Copies++;
                                    drawn.AllMs += ms;
                                    drawn.LongestMs = Math.Max(drawn.LongestMs, ms);
                                }
                                copies[rec.RecordingId] = had;
                                positioner.ClearOrbitPlaybackCaches();
                            }
                            copy = had.Flight;
                        }
                        bool there = copy != null && ut >= copy.StartUT && ut <= copy.EndUT && !copy.IsNotDrawnAt(ut);
                        string what = fixture + " launch " + n + " " + rec.RecordingId + " at " + ut.ToString("R") + " (" + (ut - from).ToString("F1") + " in)";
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
                        double off = placed ? (at.xzy + world.BodyPos(own[0].Body, ut) - own[0].Pos).magnitude : double.PositiveInfinity;
                        drawn.Places++;
                        if (OffsetFades(rec, own[0].ReplayUT))
                        {
                            drawn.WorstFading = Math.Max(drawn.WorstFading, off);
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
                        drawn.WorstOnMap = Math.Max(drawn.WorstOnMap,
                            (world.BodyPos(place.BodyName, ut) + world.OrbitPos(place.Segment, ut) - own[0].Pos).magnitude);
                    }
            }
            output.WriteLine(FormattableString.Invariant($"{fixture} ships={ships.Count} places={drawn.Places} unplaced={drawn.Unplaced} worst={drawn.Worst:F4} fading={drawn.WorstFading:F1} onMap={drawn.OnMap} worstOnMap={drawn.WorstOnMap:F4} copies={drawn.Copies} meanMs={drawn.AllMs / Math.Max(1, drawn.Copies):F3} longestMs={drawn.LongestMs:F2} samples={ships.Values.Max(s => s.AsFlown.Points.Count)} {drawn.Where}"));
            return drawn;
        }

        // As LaunchStretchesTests: 10 s after the last sample the own ghost is drawn beside its fall by an offset that fades out.
        private static bool OffsetFades(Recording rec, double ut)
            => rec.OrbitSegments.Any(o => ParsekFlightGhostPositioner.ShouldApplyPredictedOrbitTailContinuity(rec, o, ut));

        /// <summary>The 19 loops that are said: through the standing and the shared files, three launches, at 50 dates of each and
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
        public void AFriendSeesEachShip_WhereItsOwnerDoes(string fixture)
        {
            Drawn drawn = FlyBeside(fixture);
            Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
            Assert.True(drawn.Worst < 1.0, drawn.Worst + " m: " + drawn.Where);
            Assert.True(drawn.WorstFading < 500.0, drawn.WorstFading + " m while an offset fades out");
            Assert.True(drawn.WorstOnMap < 1.0, drawn.WorstOnMap + " m on the map");
        }

        /// <summary>The comparison sees a turn the wrong way round, and none.</summary>
        [Theory]
        [InlineData(-1.0)]
        [InlineData(0.0)]
        public void AWrongTurn_IsSeen(double times)
        {
            Drawn drawn = FlyBeside("mun-orbit-recorded", loop => loop.Launches.ForEach(l => l.TurnDegrees *= times));
            Assert.True(drawn.Worst > 100000.0, drawn.Worst + " m");
            Assert.True(drawn.WorstOnMap > 100000.0, drawn.WorstOnMap + " m on the map");
        }
    }
}
