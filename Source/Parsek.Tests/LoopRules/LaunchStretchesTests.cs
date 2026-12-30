using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A launch told as stretches of its recordings (multiplayer R7-12): over the committed flights, each looped as a player
    /// loops it, a ship put where the stretches say, by the recording alone, stands where the own game draws it.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchStretchesTests : IDisposable
    {
        private const int Launches = 3, Dates = 50;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public LaunchStretchesTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            PlaybackRows.ShowTails(null);
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private sealed class Told
        {
            internal int Launches, Stretches, OwnOrbits, Waits, Jumps, Places, Unplaced, Beside, LeftOut;
            internal int Hurries;
            internal double LongestMs, WorstMetres, WorstFadingMetres, MostSeconds;
            internal string Worst, WorstFading;
            internal readonly List<string> Refused = new List<string>();
        }

        private Told Compare(LoopFlight f, string leftOut = null, double around = double.NaN)
        {
            var told = new Told();
            var probe = new ReplayProbe(f);
            var ghosts = new List<ProbeGhost>();
            ReaimPlaybackResolver aside = ReaimPlaybackResolver.Beside();
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, Launches))
            {
                DrawnLaunch drawn;
                string why;
                bool read;
                var watch = Stopwatch.StartNew();
                // As the exporter asks: beside the store the ghosts are drawn from.
                using (ReaimPlaybackResolver.Ask(aside))
                    read = LaunchStretchReader.TryRead(f.Mission, f.Unit, f.Units, PlaybackRows.All, world.Bodies, launch.Cycle, f.NowUT, out drawn, out why, f.Tree);
                told.LongestMs = Math.Max(told.LongestMs, watch.Elapsed.TotalMilliseconds);
                if (!read)
                {
                    told.Refused.Add(why.Split(':')[0]);
                    output.WriteLine(f.Name + " launch " + launch.Cycle + " refused " + why);
                    continue;
                }
                told.Launches++;
                told.Stretches += drawn.Ships.Sum(s => s.Stretches.Count);
                told.OwnOrbits += drawn.Ships.Sum(s => s.Stretches.Count(x => x.Orbit.HasValue));
                told.Waits += drawn.Ships.Sum(s => s.Stretches.Count(x => x.Stands));
                told.Jumps += drawn.Ships.Sum(s => s.Stretches.Skip(1).Where((x, k) =>
                    Math.Abs(x.RecordedUT - s.Stretches[k].RecordedAt(x.GameUT)) > 1.0).Count());
                // Dates spread over the launch, and over each recording: a climb is a thousandth of a trip to a moon.
                var dates = Enumerable.Range(0, Dates).Select(k => drawn.LaunchUT + (k + 0.5) * (drawn.EndUT - drawn.LaunchUT) / Dates).ToList();
                // The second it is seen beside its ship before it is on an orbit.
                if (!double.IsNaN(around))
                    dates.AddRange(DatesOf(f, launch.Cycle, around));
                foreach (LaunchShip ship in drawn.Ships)
                {
                    dates.AddRange(Enumerable.Range(0, 5).Select(k => ship.Stretches[0].GameUT
                        + (k + 0.37) * (ship.Stretches[ship.Stretches.Count - 1].UntilUT - ship.Stretches[0].GameUT) / 5));
                    dates.AddRange(ship.Hurries.SelectMany(h => Enumerable.Range(0, 8).Select(k => h.FromUT + (k + 0.37) * (h.UntilUT - h.FromUT) / 8)));
                    told.Hurries += ship.Hurries.Count;
                    told.MostSeconds = Math.Max(told.MostSeconds, ship.Hurries.Select(h => Math.Abs(h.Seconds)).DefaultIfEmpty().Max());
                }
                foreach (double ut in dates)
                    for (int i = 0; i < f.Committed.Count; i++)
                    {
                        ghosts.Clear();
                        if (f.Unit.MemberIndices.Contains(i))
                            probe.Member(i, ut, ghosts);
                        else if (f.Unit.MemberIndices.Contains(f.Committed[i].LoopSyncParentIdx))
                            probe.DroppedStage(i, ut, ghosts);
                        LaunchStretch at = default(LaunchStretch);
                        LaunchShip ship = drawn.Ships.Find(s => s.RecordingId == f.Committed[i].RecordingId);
                        double clock = ut + StationHurry.At(ship?.Hurries, ut);
                        bool said = ship != null && ship.TryAt(clock, out at);
                        string what = f.Name + " launch " + launch.Cycle + " " + f.Committed[i].RecordingId + " at " + ut.ToString("R");
                        if (said != ghosts.Count > 0)
                        {
                            if (!said && f.Committed[i].RecordingId == leftOut)
                            {
                                told.LeftOut++;
                                continue;
                            }
                            // The very date a stretch begins or ends at.
                            if (ship != null && ship.Stretches.Exists(x => Math.Abs(x.GameUT - clock) < 1e-3 || Math.Abs(x.UntilUT - clock) < 1e-3))
                                continue;
                            told.WorstMetres = double.PositiveInfinity;
                            told.Worst = what + (said ? " is not drawn" : " is drawn at " + ghosts[0].ReplayUT.ToString("R"));
                            continue;
                        }
                        if (!said)
                            continue;
                        // LaunchListTests has these: they are told beside the station.
                        if (at.AtStation != null)
                        {
                            told.Beside++;
                            Assert.True(ghosts[0].Beside == (at.RecordedAt(clock) > at.AtStation.ComesFromUT || double.IsNaN(at.AtStation.ComesFromUT) ? at.AtStation.StationPid : 0u), what + " is drawn beside " + ghosts[0].Beside);
                            continue;
                        }
                        Vector3d place;
                        if (!ghosts[0].Placed || !TryReplay(probe, i, at, clock, ut, out place))
                        {
                            told.Unplaced++;
                            continue;
                        }
                        told.Places++;
                        double off = (place - ghosts[0].Pos).magnitude;
                        if (OffsetFades(f.Committed[i], ghosts[0].ReplayUT))
                        {
                            // Told on its orbit, the ship stands there here; a rival's game draws it by the positioner, with the offset (LaunchListTests).
                            off = Math.Max(0.0, off - (at.Orbit.HasValue ? OffsetAtTheLastSample(f, probe, i, at.Orbit.Value) : 0.0));
                            if (off >= told.WorstFadingMetres)
                            {
                                told.WorstFadingMetres = off;
                                Vector3d its = ghosts[0].Pos - world.BodyPos(ghosts[0].Body, ut), replayed = place - world.BodyPos(ghosts[0].Body, ut);
                                told.WorstFading = FormattableString.Invariant($"{what} recorded {ghosts[0].ReplayUT:F3} said {at.RecordedAt(clock):F3} last sample {f.Committed[i].Points[f.Committed[i].Points.Count - 1].ut:F3}")
                                    + FormattableString.Invariant($" turn {at.TurnDegrees:F4} own {its.x:F1} {its.y:F1} {its.z:F1} replay {replayed.x:F1} {replayed.y:F1} {replayed.z:F1} round {ghosts[0].Body}{(at.Orbit.HasValue ? " own orbit" : "")}");
                            }
                            continue;
                        }
                        if (!(off <= told.WorstMetres))
                        {
                            told.WorstMetres = off;
                            told.Worst = what + " recorded " + ghosts[0].ReplayUT.ToString("R") + " said " + at.RecordedAt(clock).ToString("R")
                                + " turn " + at.TurnDegrees.ToString("R") + " round " + ghosts[0].Body + (at.Orbit.HasValue ? " own orbit" : "") + (at.InSpace ? " hangs" : at.Stands ? " stands" : "");
                        }
                    }
            }
            output.WriteLine(f.Name + " " + LaunchTable.Kind(f.Unit) + " launches=" + told.Launches + " stretches=" + told.Stretches + " ownOrbits=" + told.OwnOrbits
                + " waits=" + told.Waits + " jumps=" + told.Jumps + " places=" + told.Places + " unplaced=" + told.Unplaced + " beside=" + told.Beside + " hurries=" + told.Hurries + " most=" + told.MostSeconds.ToString("F2") + " worst=" + told.WorstMetres.ToString("F3")
                + " fading=" + told.WorstFadingMetres.ToString("F1") + " ms=" + told.LongestMs.ToString("F1") + " " + told.Worst);
            return told;
        }

        // The dates a launch shows the first two seconds after a recorded instant at.
        private static IEnumerable<double> DatesOf(LoopFlight f, long launch, double recordedUT)
        {
            double live = LandingCompanionTests.LiveAt(f, launch, recordedUT);
            return Enumerable.Range(0, 8).Select(k => live + 0.13 + 0.25 * k);
        }

        // Up to 10 s past its last sample a ghost is drawn beside its predicted fall by an offset that fades out. The offset is
        // read over the ground as it stands at the date asked, not at the sample's, and a plain replay keeps the one it asked
        // for first: two replays of one date differ there, a loop or not.
        private static bool OffsetFades(Recording rec, double ut)
            => rec.OrbitSegments.Any(o => ParsekFlightGhostPositioner.ShouldApplyPredictedOrbitTailContinuity(rec, o, ut));

        // How far beside its orbit the last sample is: what the offset begins with.
        private double OffsetAtTheLastSample(LoopFlight f, ReplayProbe probe, int i, OrbitSegment orbit)
        {
            double last = f.Committed[i].Points[f.Committed[i].Points.Count - 1].ut;
            ProbeGhost was;
            Assert.True(probe.Recorded(i, last, out was) && was.Body == orbit.bodyName, "the last sample of " + f.Committed[i].RecordingId + " is not placed");
            return (was.Pos - world.BodyPos(was.Body, last) - world.OrbitPos(orbit, last)).magnitude;
        }

        // What a friend's PC does: the recording as it was, at the recorded date, turned into a station's orbit where the launch is, and one
        // turn about the axis.
        private bool TryReplay(ReplayProbe probe, int i, in LaunchStretch at, double clock, double ut, out Vector3d place)
        {
            place = Vector3d.zero;
            double recorded = at.RecordedAt(clock);
            string body;
            Vector3d there;
            if (at.Orbit.HasValue)
            {
                body = at.Orbit.Value.bodyName;
                there = world.OrbitPos(at.Orbit.Value, recorded);
            }
            else
            {
                ProbeGhost was;
                if (!probe.Recorded(i, recorded, out was))
                    return false;
                body = was.Body;
                there = was.Pos - world.BodyPos(body, recorded);
                there = at.Tilt?.Rotate(there) ?? there;
            }
            double turn = at.TurnAt(clock, world.Bodies.RotationPeriod(body)) * Math.PI / 180.0;
            place = world.BodyPos(body, ut) + new Vector3d(there.x * Math.Cos(turn) - there.y * Math.Sin(turn), there.x * Math.Sin(turn) + there.y * Math.Cos(turn), there.z);
            return true;
        }

        // Every loop the reader does not say yet, by the reason it gives for each of the launches. The others are all said.
        private static readonly Dictionary<string, string> Refused = new[]
        {
            (LaunchStretchReader.BetweenBodies, "interbody-route"),
            ("station-on-the-ground", "rover-relay-c"),
        }.SelectMany(r => r.Item2.Split(' ').Select(n => (Name: n.StartsWith("cs-") ? n : n + "-recorded", Why: r.Item1))).ToDictionary(r => r.Name, r => r.Why);

        // The recordings with a stretch the positioner itself refuses to place, looped or not.
        private static readonly Dictionary<string, int> NeverPlaced = new Dictionary<string, int> { { "refly-a-recorded", 48 } };

        public static IEnumerable<object[]> Every()
            => Directory.GetDirectories(FixtureCorpus.HarnessSavesRoot()).Select(Path.GetFileName)
                .Where(n => n.EndsWith("-recorded") || n.StartsWith("cs-career-mun")).OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => new object[] { n });

        [Fact]
        public void HowManyLoopsAreSaid()
        {
            var names = Every().Select(n => (string)n[0]).ToList();
            Assert.Empty(Refused.Keys.Except(names));
            Assert.Equal("76 loops, 74 said; station-on-the-ground 1, waits-between-two-bodies 1",
                names.Count + " loops, " + names.Count(n => !Refused.ContainsKey(n)) + " said; "
                + string.Join(", ", Refused.Values.GroupBy(w => w).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + " " + g.Count())));
        }

        /// <summary>The first launches of every committed flight looped: each is said, and the ship stands where the own game
        /// draws it to a metre at every date asked, or it is refused for the reason in the table.</summary>
        [Theory]
        [MemberData(nameof(Every))]
        public void AShipReplayedByTheStretchesStandsWhereTheOwnGameDrawsIt(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            Assert.Null(f.Refusal);
            Told told = Compare(f);
            if (Refused.TryGetValue(fixture, out string why))
            {
                Assert.Equal(Enumerable.Repeat(why, Launches), told.Refused);
                return;
            }
            Assert.Empty(told.Refused);
            Assert.Equal(Launches, told.Launches);
            Assert.True(told.Places + told.Beside >= Launches * Dates / 2, "only " + told.Places + " places compared");
            NeverPlaced.TryGetValue(fixture, out int neverPlaced);
            Assert.Equal(neverPlaced, told.Unplaced);
            // While that one waits on its parking orbit it goes round as far beside it as its last sample was; it is told on it.
            // The depot of the other one is told beside the ship that flies to it, whose samples are seconds apart: the own game draws it up to 5 m off.
            Assert.True(told.WorstMetres < (fixture == "minmus-station-recorded" ? 8.0 : fixture == "depot-route-recorded" ? 5.0 : 1.0), told.WorstMetres + " m: " + told.Worst);
            Assert.True(told.WorstFadingMetres < 500.0, told.WorstFadingMetres + " m while an offset fades out: " + told.WorstFading);
        }

        // catches: what a ship lets go on a coast aimed at a moon told on its recorded path, thousands of kilometres from the ship; the
        // whole flight no longer said because of it.
        [Theory]
        [InlineData("after-the-moon", false)]
        [InlineData("after-the-moon", true)]
        [InlineData("before-the-moon", false)]
        [InlineData("before-the-moon", true)]
        [InlineData("from-a-ship-on-no-orbit", false)]
        public void WhatIsLetGoOnTheWayPastAMoon_IsToldBesideItsShip_OrNotUntilItIsOnItsOwnOrbit(string where, bool route)
        {
            ForgedFlight forged = PastAMoonLandingTests.LettingGo(world, where, out double parts);
            forged.PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, forged.Name).Loop();
            f.Mission.LoopRules107FromUT = f.Mission.LoopAnchorUT;
            f.Mission.IsRouteOwned = route;
            f.Build();
            Assert.Null(f.Refusal);
            Assert.NotNull(f.Unit.ReaimPlan.Value.MoonAim);

            Told told = Compare(f, leftOut: "bit", around: parts);
            Assert.Empty(told.Refused);
            Assert.Equal(Launches, told.Launches);
            Assert.True(told.WorstMetres < 1.0, told.WorstMetres + " m: " + told.Worst);
            Assert.Equal(where == "from-a-ship-on-no-orbit", told.LeftOut > 0);
            // A route's ship is aimed at the moon from the same burn as a loop's (#4031), so what it lets go is beside it as well.
            Assert.Equal(where != "from-a-ship-on-no-orbit", told.Beside > 0);
        }

        // No committed loop that is said changes a wait today, so the waits are changed here by hand: the first launch flies two
        // laps more on the longest orbit, the second one lap less, the third as recorded.
        [Fact]
        public void LapsAddedAndCut_AreSaid()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-mun-orbit", false);
            OrbitSegment orbit = f.Unit.MemberIndices.SelectMany(i => f.Committed[i].OrbitSegments).Where(o => o.eccentricity < 0.9 && !o.isPredicted)
                .OrderByDescending(o => (o.endUT - o.startUT) / Lap(o)).First();
            double lap = Lap(orbit), at = orbit.startUT + 0.25 * lap;
            Assert.True(orbit.endUT > at + 1.5 * lap, "only " + (orbit.endUT - orbit.startUT) / lap + " laps");
            var timings = (IDictionary<long, LaunchTimingEntry>)typeof(MissionRelaunchSchedule)
                .GetField("ladderTimings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(f.Unit.RelaunchSchedule);
            double span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, Launches).ToList();
            timings[launches[0].Cycle] = new LaunchTimingEntry
            {
                Inserts = new[] { new LoopInsert { AtUT = at, Seconds = 2.0 * lap, LapSeconds = lap } }, EffectiveSpanSeconds = span + 2.0 * lap,
            };
            timings[launches[1].Cycle] = new LaunchTimingEntry
            {
                Cuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = at, LengthSeconds = lap } }, EffectiveSpanSeconds = span - lap,
            };
            Told told = Compare(f);
            Assert.Empty(told.Refused);
            Assert.True(told.Jumps > 0, "no wait was changed");
            Assert.True(told.WorstMetres < 1.0, told.WorstMetres + " m: " + told.Worst);
        }

        // catches: a relay left on a high orbit told as standing still while the ship waits lap after lap on a low one: the clock is at the
        // same date of the recording at the start, the middle and the end of these laps.
        [Theory]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(9)]
        public void WhileTheShipFliesMoreLaps_AProbeLeftOnAHighOrbit_IsSaidWhereItIs(int laps)
        {
            ForgedFlight forged = FlightForge.Forge(world, ForgedFlights.FromUT, false, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Orbit("Kerbin", 90e3, 4).LeavesAProbe(), Stop.Orbit("Mun", 30e3, 2));
            Recording probe = forged.Committed.First(ForgeWriter.IsProbe);
            OrbitSegment high = forged.Committed.Where(r => r != probe).SelectMany(r => r.OrbitSegments).First(o => o.bodyName == "Kerbin");
            high.semiMajorAxis = 6e6;
            high.startUT = probe.EndUT;
            high.endUT = probe.ExplicitEndUT = forged.EndUT;
            probe.OrbitSegments.Add(high);
            probe.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic, startUT = high.startUT, endUT = high.endUT,
                checkpoints = new List<OrbitSegment> { high }, frames = new List<TrajectoryPoint>(),
            });
            LoopFlight f = ForgedFlights.Play(world, forged, false);
            probe = f.Committed.First(ForgeWriter.IsProbe);
            Assert.Contains(f.Committed.IndexOf(probe), f.Unit.MemberIndices);
            OrbitSegment low = f.Unit.MemberIndices.Select(i => f.Committed[i]).Where(r => r != probe).SelectMany(r => r.OrbitSegments)
                .Where(o => o.bodyName == "Kerbin" && o.eccentricity < 0.2 && !o.isPredicted && o.startUT > probe.StartUT)
                .OrderByDescending(o => (o.endUT - o.startUT) / Lap(o)).First();
            double lap = Lap(low), span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            var timings = (IDictionary<long, LaunchTimingEntry>)typeof(MissionRelaunchSchedule)
                .GetField("ladderTimings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(f.Unit.RelaunchSchedule);
            timings[LaunchTable.First(f.Unit, 1).Single().Cycle] = new LaunchTimingEntry
            {
                Inserts = new[] { new LoopInsert { AtUT = low.startUT + 0.25 * lap, Seconds = laps * lap, LapSeconds = lap } }, EffectiveSpanSeconds = span + laps * lap,
            };
            Told told = Compare(f);
            Assert.Empty(told.Refused);
            Assert.True(told.Jumps > 0, "no wait was changed");
            Assert.True(told.WorstMetres < 1.0, told.WorstMetres + " m: " + told.Worst);
        }

        // The last digits an orbit has after a turn hang on the angle: told by them, the same launch was one with an orbit of its own
        // at one share and one on the recorded orbit at the next.
        [Theory]
        [InlineData(0.097200000000000009, 270.00071172741349)]
        [InlineData(0.01, 12.0)]
        [InlineData(28.5, 359.99999999999994)]
        [InlineData(179.9, 0.0)]
        public void ARecordedOrbitTurnedAboutThePole_IsKnownAtEveryAngle(double inclination, double argPe)
        {
            var orbit = new OrbitSegment
            {
                bodyName = "Kerbin", startUT = 100.0, endUT = 500.0, epoch = 100.0, semiMajorAxis = 682000.0, inclination = inclination,
                longitudeOfAscendingNode = 134.15874597259, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = 0.28872161752510278,
            };
            var rec = new Recording { RecordingId = "turned", ExplicitStartUT = 100.0, ExplicitEndUT = 500.0 };
            rec.OrbitSegments.Add(orbit);
            int otherDigits = 0;
            for (double angle = 0.5; angle < 360.0; angle += 0.5)
            {
                OrbitSegment turned = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), angle).Turn(orbit);
                otherDigits += turned.inclination != orbit.inclination || turned.argumentOfPeriapsis != orbit.argumentOfPeriapsis ? 1 : 0;
                Assert.True(LaunchStretchReader.TryRecordedTurned(rec, turned, 300.0, out OrbitSegment recorded, out double degrees), angle + " degrees");
                Assert.Equal(orbit.inclination, recorded.inclination);
                Assert.Equal(orbit.argumentOfPeriapsis, recorded.argumentOfPeriapsis);
                Assert.Equal(0.0, Math.IEEERemainder(degrees - angle, 360.0), 8);
            }
            Assert.True(otherDigits > 0, "no turn changed a digit");
            // Another plane, however near, is no turn about the pole.
            OrbitSegment tilted = TrajectoryMath.AxisTurn.About(new Vector3d(1.0, 0.0, 0.0), 1e-3).Turn(orbit);
            Assert.False(LaunchStretchReader.TryRecordedTurned(rec, tilted, 300.0, out _, out _));
        }

        private double Lap(OrbitSegment o) => 2.0 * Math.PI * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3) / world[o.bodyName].gravParameter);
    }
}
