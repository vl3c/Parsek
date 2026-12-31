using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// From a loop the player flies to the launches another game reads (multiplayer R7-12): the committed trips to moons and
    /// round the Sun, looped, through the exporter, the rows and the file, read back as the own game draws them.
    /// </summary>
    [Collection("Sequential")]
    public partial class LaunchListTests : IDisposable
    {
        /// <summary>Each launch is worked out alike, so two of a loop show what twelve would.</summary>
        private const int FewBetweenPlanets = 2;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LaunchListTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            LaunchList.MsForTesting = () => 0.0;
            LaunchList.BetweenPlanetsForTesting = FewBetweenPlanets;
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            Reset();
        }

        private static void Reset()
        {
            LaunchList.MsForTesting = null;
            LaunchList.BetweenPlanetsForTesting = null;
            LoopTails.Show(null);
            LoopTails.Forget();
            PlaybackRows.Clear();
            PlannedLoops.Clear();
            MissionStore.ResetForTesting();
            LoopFlight.ResetProduct();
        }

        private LoopFlight flight;
        private RaceExportSource source;

        /// <summary>Loops a committed flight as the player's own mission, in a scene that plays it.</summary>
        private void Fly(string fixture)
        {
            if (letsGo != null)
            {
                FlyLettingGo(fixture);
                return;
            }
            if (asRoute)
            {
                FlyRoute(fixture);
                return;
            }
            if (IsMadeUp(fixture))
            {
                FlyMadeUpLoop(fixture);
                return;
            }
            flight = LoopFlight.Fixture(world, fixture);
            Loop(new string[0]);
        }

        private void Loop(IEnumerable<string> leftOut)
        {
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            Mission mission = MissionStore.Missions.First(m => m.TreeId == flight.Tree.Id);
            mission.LoopPlayback = true;
            mission.LoopTimeUnit = LoopTimeUnit.Auto;
            mission.ExcludedIntervalKeys.UnionWith(leftOut);
            mission.LoopAnchorUT = mission.LoopTrueWindowsFromUT = flight.NowUT;
            flight.Mission = mission;
            Plan();
            source = Source();
        }

        private void Plan()
        {
            flight.Build();
            Assert.Null(flight.Refusal);
            At(flight.EveryUnit, flight.NowUT);
        }

        /// <summary>A frame of the scene at that date, as the hosts have it: a loop whose first launch is to come is not among
        /// the ones that fly, so its ships are not drawn on past their recordings yet.</summary>
        private void At(GhostPlaybackLogic.LoopUnitSet units, double nowUT)
        {
            PlannedLoops.Note(units, world.Bodies, nowUT, new[] { flight.Mission });
            LoopTails.Show(units.LiveAt(nowUT, new List<int>()));
        }

        private GhostPlaybackLogic.LoopUnitSet Set()
        {
            // The ships on their way go over from where the last units drew them by now.
            world.BuildUT = world.ClockUT > 0.0 ? world.ClockUT : double.NaN;
            try
            {
                GhostPlaybackLogic.LoopUnitSet all = MissionLoopUnitBuilder.Build(new List<Mission> { flight.Mission }, flight.Trees, flight.Committed, 30.0, world.Bodies, flight.Mode);
                // As every scene: there may be more ships than before.
                PlaybackRows.Publish(all.Ships?.Rows);
                return all;
            }
            finally
            {
                world.BuildUT = double.NaN;
            }
        }

        private RaceExportSource Source()
        {
            var made = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false)
            {
                DrawnOn = LoopTails.Kept,
            };
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            return made;
        }

        private List<StandingLoop> rows = new List<StandingLoop>();

        /// <summary>Looks once a second until nothing is left to read, and shares.</summary>
        private void Share(double nowUT)
        {
            // As in the game: what a station's attitude over the ground was read at.
            world.ClockUT = nowUT;
            At(PlannedLoops.Units, nowUT);
            source.LoopsToken(rows);
            for (int looks = 0; source.Loops().NotRead.Count > 0; looks++)
            {
                Assert.True(looks < 100, "it never ends");
                source.LoopsToken(rows);
            }
            rows = LoopRows.Next(rows, source.Loops(), flight.Tree.Recordings.Keys.ToDictionary(id => id, id => flight.Tree.Id), new string[0]);
            Assert.True(rows.Count > 0 || log.Exists(l => l.Contains("loop not shared")), flight.Name + " shares nothing");
            foreach (string line in log.Where(l => l.Contains("launch left out") || l.Contains("loop not shared")).Distinct())
                output.WriteLine(flight.Name + " " + line);
        }

        private List<StandingLoop> ThroughAFile(out int bytes)
        {
            string id = flight.Tree.Id;
            ConfigNode node = StandingBuilder.Node();
            node.GetNode("STANDING").GetNode("TREES").GetNodes("TREE")[0].SetValue("id", id);
            ConfigNode recs = node.GetNode("STANDING").GetNode("RECORDINGS");
            foreach (ConfigNode rec in recs.GetNodes("RECORDING"))
                rec.SetValue("tree", id);
            foreach (string rec in flight.Tree.Recordings.Keys)
                StandingBuilder.AddRec(recs, rec).SetValue("tree", id);
            Standing s, back;
            string reason;
            Assert.True(StandingCodec.TryRead(StandingBuilder.Bytes(node), out s, out reason), reason);
            int without = StandingCodec.Write(s, 1).Length;
            s.Loops.AddRange(rows);
            byte[] file = StandingCodec.Write(s, 1);
            bytes = file.Length - without;
            Assert.True(StandingCodec.TryRead(file, out back, out reason), reason);
            Assert.Empty(back.LoopsPassedOver);
            Assert.Equal(rows.Count, back.Loops.Count);
            return back.Loops;
        }

        /// <summary>What a ship of the loop is flown by (<see cref="StandingLoop.Number"/>).</summary>
        private static GhostPlaybackLogic.LoopUnit UnitOf(int number)
        {
            GhostPlaybackLogic.LoopUnitSet units = PlannedLoops.Units;
            GhostPlaybackLogic.LoopUnit first = units.UnitsByOwner[units.UnitsByOwner.Keys.Min()];
            return units.Ships != null && units.Ships.TryGet(first.OwnerIndex, out GhostPlaybackLogic.FlightShips ships) ? ships[number] : first;
        }

        [Theory]
        [InlineData("cs-career-mun1", 1)]
        [InlineData("cs-career-mun2", 1)]
        [InlineData("cs-career-mun3", 1)]
        [InlineData("gilly-orbit-recorded", 1)]
        [InlineData("ike-orbit-recorded", 1)]
        [InlineData("jool-return-recorded", 1)]
        [InlineData("laythe-tylo-recorded", 1)]
        [InlineData("minmus-dock-ship-recorded", 1)]
        [InlineData("minmus-mun-recorded", 1)]
        [InlineData("minmus-orbit-recorded", 1)]
        [InlineData("mun-landing-recorded", 1)]
        [InlineData("mun-minmus-recorded", 1)]
        [InlineData("mun-orbit-recorded", 1)]
        [InlineData("sun-orbit-dres-recorded", 2)]
        [InlineData("tylo-bop-recorded", 1)]
        [InlineData("vall-transfer-recorded", 1)]
        [InlineData("vall-tylo-recorded", 1)]
        public void EveryLaunch_IsReadBack_AsTheOwnGameDrawsIt(string fixture, int ways)
            => ReadBack(fixture, LaunchList.MostAhead, ways);

        private void ReadBack(string fixture, int launches, int ways)
        {
            Fly(fixture);
            var watch = Stopwatch.StartNew();
            Share(flight.NowUT);
            double ms = watch.Elapsed.TotalMilliseconds;
            int bytes;
            List<StandingLoop> loops = ThroughAFile(out bytes);
            output.WriteLine(fixture + " loops=" + loops.Count + " bytes=" + bytes);
            GhostPlaybackLogic.FlightShips several = null;
            PlannedLoops.Units.Ships?.TryGet(UnitOf(0).OwnerIndex, out several);
            Assert.Equal(Enumerable.Range(0, several?.Count ?? 1), loops.Select(l => l.Number).OrderBy(n => n));
            foreach (StandingLoop loop in loops)
                ReadBack(fixture, loop, launches, ways, bytes / loops.Count, ms);
        }

        private void ReadBack(string fixture, StandingLoop loop, int launches, int ways, int bytes, double ms)
        {
            // Between planets the later ones wait where finding one took long, or cannot be said.
            Assert.InRange(loop.Launches.Count, UnitOf(loop.Number).FliesAimedOrbits ? 1 : launches, launches);
            Assert.InRange(loop.LoopWays.Count, 1, ways);
            GhostPlaybackLogic.LoopUnit unit = UnitOf(loop.Number);
            // As the scenes draw them once the loop flies.
            LoopTails.Show(PlannedLoops.Units);
            foreach (StandingLoopLaunch launch in loop.Launches)
            {
                long number;
                DrawnLaunch drawn;
                string why;
                Assert.True(unit.Launches.TryGetActive(launch.UT + 1e-3, out number));
                Assert.True(LaunchStretchReader.TryRead(flight.Mission, unit, PlannedLoops.Units, PlaybackRows.All, world.Bodies, number, flight.NowUT, out drawn, out why, flight.Tree), why);
                Assert.Equal(drawn.LaunchUT, launch.UT, 6);
                StandingLoopWay way = loop.LoopWays[launch.Way];
                Assert.Equal(drawn.Ships.Select(s => s.RecordingId).OrderBy(id => id, StringComparer.Ordinal), way.Ships.Select(s => s.RecordingId));
                foreach (StandingLoopWayShip ship in way.Ships)
                {
                    List<LaunchStretch> own = drawn.Ships.Single(s => s.RecordingId == ship.RecordingId).Stretches;
                    List<StationHurry> hurries = drawn.Ships.Single(s => s.RecordingId == ship.RecordingId).Hurries, told = launch.HurriesOf(ship.RecordingId) ?? new List<StationHurry>();
                    Assert.Equal(hurries?.Count ?? 0, told.Count);
                    for (int i = 0; i < told.Count; i++)
                    {
                        Assert.InRange(told[i].Seconds - hurries[i].Seconds, -1e-6, 1e-6);
                        Assert.InRange(told[i].FromUT - hurries[i].FromUT, -1e-3, 1e-3);
                        Assert.InRange(told[i].UntilUT - hurries[i].UntilUT, -1e-3, 1e-3);
                    }
                    Assert.Equal(own.Count, ship.Parts.Count);
                    for (int i = 0; i < own.Count; i++)
                    {
                        StandingLoopPart part = ship.Parts[i];
                        Assert.InRange(launch.UT + part.AfterSeconds - own[i].GameUT, -1e-3, 1e-3);
                        Assert.InRange(launch.UT + part.UntilSeconds - own[i].UntilUT, -1e-3, 1e-3);
                        // The recorded date at one game date: what the place hangs on.
                        Assert.InRange(part.RecordedUT + (own[i].GameUT - launch.UT - part.AfterSeconds) - own[i].RecordedUT, -1e-4, 1e-4);
                        Assert.InRange(Math.IEEERemainder(launch.TurnDegrees + part.TurnDegrees - own[i].TurnDegrees, 360.0), -1e-6, 1e-6);
                        Assert.Equal((own[i].Stands, own[i].InSpace, drawn.TiltNumberOf(own[i])), (part.Stands, part.InSpace, part.Tilt));
                        Assert.Equal(own[i].Orbit.HasValue, part.Orbit >= 0);
                        if (!own[i].Orbit.HasValue)
                            continue;
                        OrbitSegment o = own[i].Orbit.Value, w = launch.Orbits[part.Orbit];
                        Assert.Equal((o.bodyName, o.semiMajorAxis, o.eccentricity, o.inclination, o.longitudeOfAscendingNode, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch),
                            (w.bodyName, w.semiMajorAxis, w.eccentricity, w.inclination, w.longitudeOfAscendingNode, w.argumentOfPeriapsis, w.meanAnomalyAtEpoch, w.epoch));
                    }
                }
            }
            output.WriteLine(log.Last(l => l.Contains("loop launches read") && l.EndsWith(" ship=" + loop.Number) == loop.Number > 0));
            Assert.Single(log, l => l.Contains("[INFO][RaceExport] loop shared: tree=" + flight.Tree.Id + " by its launches ships=")
                && (loop.Number > 0 ? l.EndsWith(" number=" + loop.Number) : !l.Contains(" number=")));
            if (loop.Launches.Count < launches)
                return;
            // What is written once for all launches: the same row with one launch, less that launch.
            var one = LoopLaunches.CopyWithout(loop, l => l != loop.Launches[0]);
            var two = LoopLaunches.CopyWithout(loop, l => l != loop.Launches[0] && l != loop.Launches[launches > 2 && loop.LoopWays.Count > 1 ? 2 : 1]);
            Func<StandingLoop, int> size = l => StandingCodec.LoopsText(new List<StandingLoop> { l }).Length;
            int once = 2 * size(one) - size(two);
            output.WriteLine(FormattableString.Invariant($"{fixture} bytes={bytes} once={once} each={(bytes - once) / launches} ships={loop.LoopWays[0].Ships.Count} parts={loop.LoopWays[0].Ships.Sum(s => s.Parts.Count)} orbits={loop.Launches[0].Orbits.Count} ms={ms:F0}"));
        }

        public static readonly string[] BetweenPlanets =
        {
            "dres-orbit", "duna-aerocapture", "duna-direct", "duna-direct-landing", "duna-ike", "duna-long-park-landing", "duna-one", "duna-park",
            "duna-slow-trip", "eeloo-orbit", "eve-gilly", "jool-laythe-bop",
            "jool-bop", "jool-laythe", "jool-orbit", "jool-pol", "jool-tour", "jool-tylo", "jool-vall", "kerbin-return", "minmus-duna", "minmus-ground-duna", "minmus-kpark-duna", "moho-orbit",
            "mun-duna",
            // Tours: every launch is searched for.
            "eve-orbit", "jool-fast-trip",
        };

        public static IEnumerable<object[]> EveryLoopBetweenPlanets() => BetweenPlanets.Select(n => new object[] { n + "-recorded" });

        /// <summary>Each launch has an arc of its own, so no two show the ships alike.</summary>
        [Theory]
        [MemberData(nameof(EveryLoopBetweenPlanets))]
        public void EveryLaunchBetweenPlanets_IsReadBack_AsTheOwnGameDrawsIt(string fixture)
            => ReadBack(fixture, FewBetweenPlanets, FewBetweenPlanets);

        // catches: a loop to another planet that is told no further than its next window, and one that is searched for at every look.
        [Fact]
        public void ALoopBetweenPlanets_TellsTwelve_AndMoreOnlyWhenFourAreLeft()
        {
            LaunchList.BetweenPlanetsForTesting = null;
            Fly("duna-direct-recorded");
            Share(flight.NowUT);
            List<double> at = rows.Single().Launches.Select(l => l.UT).ToList();
            Assert.InRange(at.Count(ut => ut > flight.NowUT), 11, 12);
            int read = Reads();
            string token = source.LoopsToken(rows);
            foreach (double ut in at.Take(at.Count - 5))
            {
                PlannedLoops.Note(PlannedLoops.Units, world.Bodies, ut + 5);
                Assert.Equal(token, source.LoopsToken(rows));
            }
            Assert.Equal(read, Reads());
            Share(at[at.Count - 5] + 5);
            Assert.Equal(12, rows.Single().Launches.Count(l => l.UT > at[at.Count - 5] + 5));
            Assert.Equal(at, rows[0].Launches.Take(at.Count).Select(l => l.UT));
            Assert.Equal(read + 1, Reads());
        }

        // How many launches were read, each of which takes as long as the test says.
        private int asked;

        private void Take(Func<int, double> ms)
        {
            asked = 0;
            LaunchList.BetweenPlanetsForTesting = null;
            LaunchList.MsForTesting = () => ms(asked++);
        }

        private int Ahead(StandingLoop row) => LoopLaunches.Ahead(row, flight.NowUT);

        // catches: a friend on a slow PC who tells two launches where others tell twelve, a stop at every look there, and a loop
        // that is told late or again and again.
        [Fact]
        public void SlowLaunches_AreToldTwoFirst_AndThenAllTwelve_OneInFiveLooks()
        {
            Take(n => 200.0);
            Fly("duna-direct-recorded");
            // Until it is told nothing more is read.
            for (int looks = 0; looks < 30; looks++)
                source.LoopsToken(null);
            Assert.Equal(2, asked);
            Share(flight.NowUT);
            Assert.Equal((2, 2), (rows.Single().Launches.Count, asked));
            string first = StandingCodec.LoopsText(rows), token = source.LoopsToken(rows);
            var readAt = new List<int>();
            for (int look = 0, before = asked; source.Loops().NotRead.Count > 0; look++, before = asked)
            {
                Assert.True(look < 100, "it never ends");
                string now = source.LoopsToken(rows);
                if (asked > before)
                    readAt.Add(look);
                if (source.Loops().NotRead.Count > 0)
                    Assert.Equal(token, now);
            }
            Assert.All(readAt.Zip(readAt.Skip(1), (a, b) => b - a), gap => Assert.Equal(LaunchList.LooksForALongOne, gap));
            Assert.NotEqual(token, source.LoopsToken(rows));
            Assert.Equal(first, StandingCodec.LoopsText(rows));
            List<double> two = rows.Single().Launches.Select(l => l.UT).ToList();
            int read = asked;
            Share(flight.NowUT);
            Assert.InRange(Ahead(rows.Single()), 11, 12);
            Assert.Equal(two, rows.Single().Launches.Take(2).Select(l => l.UT));
            token = source.LoopsToken(rows);
            for (int looks = 0; looks < 30; looks++)
                Assert.Equal(token, source.LoopsToken(rows));
            Assert.Equal(read, asked);
        }

        // catches: a visit to the Space Center that tells nothing because it ends before every ship has its twelve.
        [Fact]
        public void SlowShips_GetTheirTwelve_OneAfterTheOther_AlsoInTheNextScene()
        {
            Take(n => 200.0);
            Fly("jool-tour-recorded");
            Share(flight.NowUT);
            Assert.Equal(new[] { 2, 2, 2 }, rows.Select(r => r.Launches.Count));
            Share(flight.NowUT);
            Assert.Equal(1, rows.Count(r => Ahead(r) >= 11));
            source = Source();
            Share(flight.NowUT);
            Assert.Equal(2, rows.Count(r => Ahead(r) >= 11));
            Share(flight.NowUT);
            Assert.Equal(3, rows.Count(r => Ahead(r) >= 11));
        }

        // catches: a list cut short by the first launch, which takes long once in every run of KSP, or by one slow launch here and there.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void OneSlowLaunch_CutsNoListShort(int kind)
        {
            Take(n => kind == 0 ? (n == 0 ? 400.0 : 140.0) : (n % 2 == 0 ? 200.0 : 140.0));
            Fly("duna-direct-recorded");
            Share(flight.NowUT);
            Assert.InRange(Ahead(rows.Single()), 11, 12);
        }

        // catches: a game that stops for half a second again and again.
        [Fact]
        public void LaunchesThatAreHardToFind_AreReadTwoAtATime()
        {
            Take(n => 600.0);
            Fly("duna-direct-recorded");
            Share(flight.NowUT);
            Assert.Equal(2, rows.Single().Launches.Count);
            double next = rows[0].Launches.First(l => l.UT > flight.NowUT).UT;
            int read = Reads();
            Share(next - 5);
            Assert.Equal((2, read), (rows.Single().Launches.Count, Reads()));
            Share(next + 5);
            Assert.Equal((4, read + 1), (rows.Single().Launches.Count, Reads()));
        }

        // catches: twelve arcs of every ship worked out anew at every visit of the Space Center, a changed loop shared with two
        // launches ahead only, and a known one that is not filled up.
        [Fact]
        public void InTheNextScene_TwoLaunchesTellThatTheLoopIsTheSharedOne()
        {
            LaunchList.BetweenPlanetsForTesting = null;
            Fly("duna-direct-recorded");
            Share(flight.NowUT);
            string text = StandingCodec.LoopsText(rows), token = source.LoopsToken(rows);
            List<double> at = rows.Single().Launches.Select(l => l.UT).ToList();
            source = Source();
            Share(flight.NowUT);
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            Assert.Equal(token, source.LoopsToken(rows));
            Assert.Contains(" ahead=2 ", log.Last(l => l.Contains("loop launches read")));
            double later = at[at.Count - 5] + 5;
            Share(later);
            Assert.Equal(12, rows.Single().Launches.Count(l => l.UT > later));

            source = Source();
            foreach (StandingLoopLaunch launch in rows[0].Launches)
                launch.UT += 5000.0;
            Share(later);
            Assert.Equal(12, rows.Single(r => !r.UntilUT.HasValue).Launches.Count(l => l.UT > later));

            // The last of the two that are read tells it.
            source = Source();
            rows.Single(r => !r.UntilUT.HasValue).Launches.Where(l => l.UT > later).ElementAt(1).UT += 5000.0;
            Share(later);
            Assert.Equal(12, rows.Single(r => !r.UntilUT.HasValue).Launches.Count(l => l.UT > later));
        }

        private int Reads() => log.Count(l => l.Contains("loop launches read"));

        [Fact]
        public void TheToken_ChangesWhenLaunchesRunLow_AndWhenTheLoopChanges_AndNotOtherwise()
        {
            Fly("mun-orbit-recorded");
            Share(flight.NowUT);
            List<double> at = rows[0].Launches.Select(l => l.UT).ToList();
            string token = source.LoopsToken(rows), text = StandingCodec.LoopsText(rows);
            for (int i = 0; i < 7; i++)
            {
                Share(at[i] + 5);
                Assert.Equal(token, source.LoopsToken(rows));
                Assert.Equal(text, StandingCodec.LoopsText(rows));
            }
            // Four are left.
            PlannedLoops.Note(PlannedLoops.Units, world.Bodies, at[7] + 5);
            for (int looks = 0; looks < 100 && source.LoopsToken(rows) == token; looks++) { }
            string more = source.LoopsToken(rows);
            Assert.NotEqual(token, more);
            Share(at[7] + 5);
            Assert.Equal(20, rows.Single().Launches.Count);
            Assert.Equal(at, rows[0].Launches.Take(12).Select(l => l.UT));
            // What was wanted is there now: no second share.
            Assert.Equal(more, source.LoopsToken(rows));

            // Another scene, and the next time KSP runs: the same plan made again, from another launch on.
            flight.NowUT = at[7] + 5;
            Plan();
            text = StandingCodec.LoopsText(rows);
            Assert.Equal(more, source.LoopsToken(rows));
            Share(at[7] + 6);
            Assert.Equal(more, source.LoopsToken(rows));
            source = Source();
            Share(at[7] + 7);
            Assert.Equal(text, StandingCodec.LoopsText(rows));

            // Twice as seldom.
            flight.Mission.LoopTimeUnit = LoopTimeUnit.Hour;
            flight.Mission.LoopIntervalSeconds = 40000.0;
            Plan();
            Share(at[7] + 8);
            Assert.Equal(2, rows.Count);
            Assert.Equal(at[7] + 8, rows[0].UntilUT);
            Assert.Equal(8, rows[0].Launches.Count);
        }

        /// <summary>A flight with a ship that stays in orbit after its recording has ended, while the mission goes on.</summary>
        private void FlyWithAShipThatStays(string name)
        {
            if (name == "minmus-dock-ship-recorded")
            {
                Fly(name);
                return;
            }
            ForgedFlight forged = ForgedFlights.Make(world, name);
            forged.PutInStore();
            OrbitSegment on = forged.Committed.SelectMany(r => r.OrbitSegments).OrderBy(o => o.startUT).First(o => o.eccentricity < 0.2);
            ProbeLetGo.Add(world, forged, 0.5 * (on.startUT + on.endUT), 10.0, (p, v, mu) => v * 1.0001, 60.0).Recording.TerminalStateValue = TerminalState.Orbiting;
            HashSet<string> leftOut = forged.AsLoopMission().ExcludedIntervalKeys;
            flight = LoopFlight.FromStore(world, name).Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut));
            Loop(leftOut);
        }

        /// <summary>The scenes draw such a ship on from the loop's first launch on; what is told of the loop is the same before it,
        /// after it, in another scene and in another run of the game.</summary>
        [Theory]
        [InlineData("kerbin-mun-orbit")]
        [InlineData("kerbin-mun-and-back")]
        [InlineData("minmus-dock-ship-recorded")]
        public void AShipThatStaysInOrbit_IsToldAlike_BeforeAndAfterTheFirstLaunch(string name)
        {
            FlyWithAShipThatStays(name);
            double begins = flight.NowUT;
            Share(begins);
            string text = StandingCodec.LoopsText(rows);
            Assert.True(rows.Count == 1, string.Join("\n", log));
            StandingLoop row = rows[0];
            Assert.True(row.Launches[0].UT > begins, "it flies already");
            Assert.Equal(12, row.Launches.Count);
            Assert.True(row.LoopWays[0].Ships.Exists(s => s.Parts.Exists(p => p.RecordedUT + p.Seconds > flight.Tree.Recordings[s.RecordingId].EndUT + 0.5)), text);
            foreach (double after in new[] { -1.0, 1.0, 5000.0, row.LoopWays[0].OverUT(row.Launches[0]) - row.Launches[0].UT - 1.0 })
            {
                Share(row.Launches[0].UT + after);
                Assert.Equal(text, StandingCodec.LoopsText(rows));
            }
            flight.NowUT = row.Launches[1].UT + 10.0;
            Plan();
            source = Source();
            Share(flight.NowUT);
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            // The first look of all, with the loop under way.
            rows = new List<StandingLoop>();
            source = Source();
            Share(flight.NowUT);
            StandingLoop later = Assert.Single(rows);
            Assert.Equal(row.Launches.Skip(1).Select(l => l.UT), later.Launches.Take(11).Select(l => l.UT));
            Assert.NotNull(LoopLaunches.GoOn(row, later, flight.NowUT));
            ThroughAFile(out _);
        }

        /// <summary>Two modules that may not name each other count alike.</summary>
        [Fact]
        public void TheListAndTheRow_CountAlike()
            => Assert.Equal((LoopLaunches.MostAhead, LoopLaunches.MostPast, StandingCodec.MaxLoopParts, StandingCodec.MaxLoopOrbits, StandingCodec.MaxLoopHiddenParts, StandingCodec.MaxLoopTilts),
                (LaunchList.MostAhead, LaunchList.MostPast, LaunchStretchReader.MostStretches, LaunchStretchReader.MostOrbits, LaunchStretchReader.MostHiddenParts, LaunchStretchReader.MostTilts));

        /// <summary>A look is a frame of play: it reads for a few milliseconds and leaves the rest to the next.</summary>
        [Fact]
        public void UntilAllIsRead_NothingIsSaidOfTheLoop()
        {
            Fly("minmus-dock-ship-recorded");
            string first = source.LoopsToken(null);
            Assert.DoesNotContain(flight.Tree.Id, first);
            Assert.Equal(new[] { flight.Tree.Id }, source.Loops().NotRead);
            Assert.Empty(source.Loops().Planned);
            Assert.DoesNotContain(log, l => l.Contains("loop shared") || l.Contains("loop not shared"));
            Share(flight.NowUT);
            Assert.Single(source.Loops().Planned);
        }

        /// <summary>The launches of a tour are searched for anew each time KSP runs, for seconds. Until they are found the others go
        /// on seeing what they were told.</summary>
        [Theory]
        [InlineData("eve-orbit-recorded")]
        [InlineData("jool-fast-trip-recorded")]
        public void WhileALaunchIsSearchedFor_WhatWasSharedOfTheLoopStays(string fixture)
        {
            Fly(fixture);
            Share(flight.NowUT);
            string text = StandingCodec.LoopsText(rows);
            List<List<double>> told = rows.Select(r => r.Launches.Select(l => l.UT).ToList()).ToList();
            LoopFlight.ForgetSearches();
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            flight.NowUT = told[0][0] + 10.0;
            Plan();
            source = Source();
            string token = source.LoopsToken(rows);
            Assert.True(UnitOf(0).Launches.IsBeingWorkedOut(flight.NowUT), "found at once: this shows nothing");
            Assert.Contains(flight.Tree.Id, source.Loops().NotRead);
            Assert.Empty(source.Loops().Planned);
            Assert.Equal(token, source.LoopsToken(rows));
            Assert.Equal(text, StandingCodec.LoopsText(LoopRows.Next(rows, source.Loops(), flight.Tree.Recordings.Keys.ToDictionary(id => id, id => flight.Tree.Id), new string[0])));
            Assert.DoesNotContain(log, l => l.Contains("loop not shared"));

            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            Share(flight.NowUT);
            Assert.Equal(told.Count, rows.Count);
            Assert.All(rows, r => Assert.Null(r.UntilUT));
            for (int i = 0; i < told.Count; i++)
                Assert.Equal(told[i], rows[i].Launches.Take(told[i].Count).Select(l => l.UT));
        }

        /// <summary>An arc takes long to work out for a frame of a flight.</summary>
        [Theory]
        [InlineData("duna-direct-recorded", 0)]
        [InlineData("cs-career-mun1", 1)]
        public void InAFlight_NoArcBetweenPlanetsIsWorkedOut(string fixture, int read)
        {
            Fly(fixture);
            source.InFlight = true;
            for (int looks = 0; looks < 20; looks++)
                source.LoopsToken(rows);
            Assert.Equal(read, source.Loops().Planned.Count);
            Assert.Equal(1 - read, source.Loops().NotRead.Count);
            source.InFlight = false;
            Share(flight.NowUT);
            string token = source.LoopsToken(rows);
            Assert.Single(rows);
            // A row that is there stays while the next launches wait for the end of the flight.
            source = Source();
            source.InFlight = true;
            PlannedLoops.Note(Set(), world.Bodies, flight.NowUT);
            for (int looks = 0; looks < 20; looks++)
                Assert.Equal(token, source.LoopsToken(rows));
            Assert.Equal(StandingCodec.LoopsText(rows), StandingCodec.LoopsText(LoopRows.Next(rows, source.Loops(),
                flight.Tree.Recordings.Keys.ToDictionary(id => id, id => flight.Tree.Id), new string[0])));
        }

        [Theory]
        [InlineData("rover-relay-c-recorded", "station-on-the-ground")]
        public void ALoopThatCannotBeSaid_IsLeftOut(string fixture, string why)
        {
            Fly(fixture);
            log.Clear();
            Share(flight.NowUT);
            Assert.Empty(rows);
            Assert.Single(log, l => l.Contains("[INFO][RaceExport] loop not shared: tree=" + flight.Tree.Id + " reason=" + why));
        }
    }
}
