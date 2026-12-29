using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalCache"/> and <see cref="RivalStore"/> (multiplayer R3W-05): what a scene load
    /// knows of the rivals from this PC's own files, and which of their flights are there to be drawn.
    /// </summary>
    [Collection("Sequential")]
    public class RivalStoreBuildTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RaceFolderBuilder race = new RaceFolderBuilder();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder();
        private readonly RacePlayerBuilder ana, bo;

        public RivalStoreBuildTests()
        {
            Reset();
            ana = race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("late", 300, 400, "Orbiter")).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("same", 100, 150, "Hopper"), RaceFolderBuilder.Flight("a3", 110, 140)).Share("2026-12-22T19:00:00Z");
            bo = race.Player("Bo")
                .Fly(RaceFolderBuilder.Flight("same", 90, 120, "Bo's own")).Share("2026-12-22T18:40:00Z")
                .Fly(RaceFolderBuilder.Flight("b2", 130, 170)).Share("2026-12-22T18:50:00Z");
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
        }

        private List<RivalStandingVerdict> Verdicts()
        {
            return RivalCache.ReadVerdicts(folder);
        }

        private RivalStore Build()
        {
            return RivalStore.Build(Verdicts(), folder, RivalFlightFlattenTests.Body, GameCalendar.StockKerbin);
        }

        private static string[] Names(RivalStore store)
        {
            return store.Flights.Select(f => f.RecordingId).ToArray();
        }

        private string BuiltLine()
        {
            return logLines.Single(l => l.Contains("[RivalStore] built "));
        }

        // ------------------------------------------------------------------ the store

        [Fact]
        public void EveryFlightOfTwoRivals_InOneStableOrder_AndNoFlightFileIsOpened()
        {
            new RivalCacheBuilder(bo, ana).WriteTo(folder);

            RivalStore store = Build();

            // Ana's id is the lower one. Two saves copied from one hold the same recording ids.
            Assert.Equal(new[] { "same/" + ana.Id, "a3/" + ana.Id, "late/" + ana.Id, "same/" + bo.Id, "b2/" + bo.Id }, Names(store));
            Assert.All(store.Flights, f => Assert.True(f.Playable, f.UnplayableReason));
            Assert.Equal("Bo's own", store.Flights[3].Header.VesselName);
            Assert.NotEmpty(folder.Reads);
            Assert.DoesNotContain(folder.Reads, p => p.EndsWith(".prec") || p.EndsWith(".craft"));
            Assert.Contains("built rivals=2 flights=5 unplayable=0 ms=", BuiltLine());
            Assert.DoesNotContain("keptOut", BuiltLine());
            Assert.Empty(RecordingStore.CommittedRecordings);
        }

        [Fact]
        public void PathsOf_NameTheFlightsOwnFiles()
        {
            new RivalCacheBuilder(ana, bo).WriteTo(folder);

            RivalStore store = Build();

            foreach (RivalFlight flight in store.Flights)
            {
                RivalPayloadPaths paths = store.PathsOf(flight);
                Assert.StartsWith("rivals/" + flight.Header.PlayerId.Substring(0, 8) + "/payload/" + flight.Header.RecordingId + ".", paths.TrajectoryPath);
                Assert.Contains(paths.TrajectoryPath, folder.Files.Keys);
                Assert.Contains(paths.GhostPath, folder.Files.Keys);
                Assert.EndsWith(RaceFileNames.GhostSuffix, paths.GhostPath);
            }
        }

        /// <summary>See <see cref="RivalPauses"/>; the header alone has the ship's files opened.</summary>
        [Fact]
        public void APieceOfAFlightThatWentOnLater_KnowsWhen()
        {
            ana.Fly(RaceFolderBuilder.Flight("first", 500, 600).WithChainId("chain").WithChainIndex(0),
                RaceFolderBuilder.Flight("then", 900, 1000).WithChainId("chain").WithChainIndex(1)).Share("2026-12-22T20:00:00Z");
            new RivalCacheBuilder(ana).WriteTo(folder);

            RivalFlight[] pieces = Build().Flights.Where(f => f.Header.ChainId == "chain").ToArray();

            Assert.Equal(new[] { (600.0, 900.0), (1000.0, 1000.0) }, pieces.Select(f => (f.FlightEndUT, f.EndUT)));
        }

        /// <summary>A flight so long that several of its ships are under way has one place for each.</summary>
        [Fact]
        public void EachShipThatFliesALoopAtOnce_IsAShip()
        {
            ana.Says(s =>
            {
                for (int number = 0; number < 2; number++)
                {
                    var loop = new StandingLoop { TreeId = s.Recordings.Single(r => r.Id == "same").TreeId, FromUT = 1000, Number = number };
                    var way = new StandingLoopWay();
                    way.Ships.Add(new StandingLoopWayShip { RecordingId = "same" });
                    way.Ships[0].Parts.Add(new StandingLoopPart { RecordedUT = 100, Seconds = 50, Orbit = -1 });
                    loop.LoopWays.Add(way);
                    loop.Launches.Add(new StandingLoopLaunch { UT = 1000 + 20 * number });
                    s.Loops.Add(loop);
                }
            });
            new RivalCacheBuilder(ana, bo).WriteTo(folder);

            RivalStore store = Build();

            Assert.Equal(new[] { (0, 1000.0), (1, 1020.0) }, store.LoopShips.Select(s => (s.Number, s.At(0).StartUT)));
            Assert.Same(store.LoopShips[0].AsFlown, store.LoopShips[1].AsFlown);
        }

        /// <summary>One ship for a recording however often its loop was changed; a flight that is not here yet has none.</summary>
        [Fact]
        public void TheLoopsOfAStanding_AreShipsOfItsFlights()
        {
            ana.Says(s =>
            {
                foreach ((double from, double? until) in new[] { (1000.0, (double?)2000.0), (2000.0, null) })
                    s.Loops.Add(Loop(s, "same", from, until, "a3", "same"));
                s.Loops.Add(Loop(s, "late", 1000, null, "same"));
            });
            var cache = new RivalCacheBuilder(ana, bo);
            cache.WriteTo(folder);
            folder.Files.Remove(cache.FolderOf(ana) + "/payload/" + RivalPayloadFiles.GhostOf(ana.Newest.Recordings.Single(r => r.Id == "a3")));

            RivalStore store = Build();

            RivalLoopShip ship = Assert.Single(store.LoopShips);
            Assert.Equal("same/" + ana.Id, ship.AsFlown.RecordingId);
            Assert.Contains(ship.AsFlown, store.Flights);
            Assert.Equal((0, 4.0, 1800.0), (ship.At(1800).Row, ship.At(1800).Number, ship.At(1800).StartUT));
            Assert.Equal((1, 0.0, 2000.0), (ship.At(1999).Row, ship.At(1999).Number, ship.At(1999).StartUT));
            Assert.Contains(" flights=4 unplayable=0 ", BuiltLine());
            Assert.EndsWith(" loopShips=1 notLooped[no-flight]=2 notLooped[not-shared:same]=1 keptOut[files-on-their-way]=1", BuiltLine());
        }

        /// <summary>A loop that tells its launches is drawn too, unless a launch flies an orbit this install cannot.</summary>
        [Theory]
        [InlineData("Kerbin", 700000, true)]
        [InlineData("Gael", 700000, false)]
        [InlineData("Kerbin", 0.001, false)]
        [InlineData("Kerbin", 700000, true, 700000)]
        [InlineData("Kerbin", 700000, false, 0.001)] // where the station was as the ship was recorded
        [InlineData("Kerbin", 700000, false, -100, 1e300)]
        public void ALoopThatListsItsLaunches_HasShipsToo(string body, double sma, bool drawn, double thenSma = 0, double thenAnomaly = 0)
        {
            ana.Says(s =>
            {
                var loop = new StandingLoop { TreeId = s.Recordings.Single(r => r.Id == "same").TreeId, FromUT = 1000 };
                var way = new StandingLoopWay();
                foreach (string id in new[] { "a3", "same" })
                {
                    var ship = new StandingLoopWayShip { RecordingId = id };
                    ship.Parts.Add(new StandingLoopPart { RecordedUT = 110, Seconds = 30, Orbit = id == "same" ? 0 : -1 });
                    if (thenSma != 0)
                        ship.Besides.Add(new StandingLoopBeside
                        {
                            ComesFromUT = 120, ComesUntilUT = 121,
                            Then = new OrbitSegment { bodyName = body, semiMajorAxis = thenSma, eccentricity = thenSma < 0 ? 1.5 : 0.1, meanAnomalyAtEpoch = thenAnomaly },
                        });
                    way.Ships.Add(ship);
                }
                loop.LoopWays.Add(way);
                var launch = new StandingLoopLaunch { UT = 1000, TurnDegrees = 30 };
                launch.Orbits.Add(new OrbitSegment { bodyName = body, semiMajorAxis = sma, eccentricity = 0.1 });
                loop.Launches.Add(launch);
                s.Loops.Add(loop);
            });
            new RivalCacheBuilder(ana, bo).WriteTo(folder);
            RivalStore store = Build();
            Assert.Equal(drawn ? new[] { "a3", "same" } : new string[0], store.LoopShips.Select(s => s.AsFlown.Header.RecordingId).OrderBy(id => id));
            Assert.EndsWith(drawn ? " loopShips=2" : " notLooped[orbit]=1", BuiltLine());
            Assert.All(store.LoopShips, s => Assert.Equal((1000.0, 1030.0), (s.At(0).StartUT, s.At(0).EndUT)));
        }

        /// <summary>A standing may be 5 MB, room for a made-up loop whose parts and launches would hold up every scene load.</summary>
        [Fact]
        public void ALoopWithTooMuchToLookAt_IsLeftOutByName_AndCostsNoTime()
        {
            ana.Says(s =>
            {
                s.Loops.Add(Made(s, "late", 20000, null, 1, 1));
                foreach (double from in new[] { 20000.0, 40000.0, 60000.0 })
                    s.Loops.Add(Made(s, "a3", from, from + 20000, 200, 100));
            });
            new RivalCacheBuilder(ana, bo).WriteTo(folder);
            Assert.Equal(4, Verdicts().Single(v => v.PlayerId == ana.Id).Shared.Loops.Count);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            RivalStore store = Build();
            Assert.True(watch.Elapsed.TotalSeconds < 2.0, watch.Elapsed.ToString());
            Assert.Equal(new[] { "a3", "late" }, store.LoopShips.Select(s => s.AsFlown.Header.RecordingId).OrderBy(id => id));
            Assert.EndsWith(" loopShips=2 notLooped[too-many]=1", BuiltLine());
        }

        /// <summary>Each part flies an orbit of its own.</summary>
        private static StandingLoop Made(Standing s, string rec, double fromUT, double? untilUT, int parts, int launches)
        {
            var loop = new StandingLoop { TreeId = s.Recordings.Single(r => r.Id == rec).TreeId, FromUT = fromUT, UntilUT = untilUT };
            var ship = new StandingLoopWayShip { RecordingId = rec };
            for (int p = 0; p < parts; p++)
                ship.Parts.Add(new StandingLoopPart { AfterSeconds = p * 0.1, RecordedUT = 110 + p * 0.1, Seconds = 0.1, Orbit = p });
            var way = new StandingLoopWay();
            way.Ships.Add(ship);
            loop.LoopWays.Add(way);
            for (int n = 0; n < launches; n++)
            {
                var launch = new StandingLoopLaunch { UT = fromUT + 100 * n };
                for (int p = 0; p < parts; p++)
                    launch.Orbits.Add(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 700000, eccentricity = 0.1 });
                loop.Launches.Add(launch);
            }
            return loop;
        }

        private static StandingLoop Loop(Standing s, string missionOf, double fromUT, double? untilUT, params string[] ships)
        {
            var loop = new StandingLoop
            {
                TreeId = s.Recordings.Single(r => r.Id == missionOf).TreeId, FirstUT = fromUT, EverySeconds = 200, StartUT = 100, FromUT = fromUT, UntilUT = untilUT,
            };
            foreach (string id in ships)
                loop.Ships.Add(new StandingLoopShip { RecordingId = id, StartUT = id == "a3" ? 110 : 100, EndUT = 140, DrawnUntilUT = 140 });
            loop.Ships.Sort((a, b) => string.CompareOrdinal(a.RecordingId, b.RecordingId));
            return loop;
        }

        [Fact]
        public void ManyLoopShips_StopAtTheLimitOfAPlayer()
        {
            int over = RivalStore.MaxLoopShipsPerRival + 1;
            string[] ids = Enumerable.Range(0, over).Select(i => "c" + i).ToArray();
            RacePlayerBuilder cora = race.Player("Cora").Fly(ids.Select(id => RaceFolderBuilder.Flight(id, 100, 150)).ToArray())
                .Share("2026-12-22T19:00:00Z").Says(s => s.Loops.Add(Loop(s, "c0", 1000, null, ids)));
            new RivalCacheBuilder(cora).WriteTo(folder);

            Assert.Equal(RivalStore.MaxLoopShipsPerRival, Build().LoopShips.Count);
            Assert.EndsWith(" loopShips=300 notLooped[too-many]=1", BuiltLine());
        }

        [Fact]
        public void AtTheLimit_ALoopThatHasEndedGivesWay()
        {
            string[] ids = Enumerable.Range(0, RivalStore.MaxLoopShipsPerRival).Select(i => "c" + i).ToArray();
            RacePlayerBuilder cora = race.Player("Cora").Fly(ids.Select(id => RaceFolderBuilder.Flight(id, 100, 150)).ToArray())
                .Fly(RaceFolderBuilder.Flight("flies", 100, 150)).Share("2026-12-22T19:00:00Z").Says(s =>
                {
                    s.Loops.Add(Loop(s, "c0", 1000, 3000, ids));
                    s.Loops.Add(Loop(s, "flies", 1000, null, "flies"));
                });
            new RivalCacheBuilder(cora).WriteTo(folder);

            Assert.Contains(Build().LoopShips, s => s.AsFlown.RecordingId == "flies/" + cora.Id);
            Assert.EndsWith(" loopShips=300 notLooped[too-many]=1", BuiltLine());
        }

        [Fact]
        public void AFlightTakenBack_IsGone()
        {
            ana.TakeBack("late").Share("2026-12-22T19:10:00Z");
            new RivalCacheBuilder(ana).WriteTo(folder);

            Assert.Equal(new[] { "same/" + ana.Id, "a3/" + ana.Id }, Names(Build()));
        }

        [Fact]
        public void AFlightWhoseFilesAreOnTheirWay_IsLeftOut_AndTheStandingCounts()
        {
            var cache = new RivalCacheBuilder(ana);
            cache.WriteTo(folder);
            StandingRecording late = ana.Newest.Recordings.Single(r => r.Id == "late");
            folder.Files.Remove(cache.FolderOf(ana) + "/payload/" + RivalPayloadFiles.GhostOf(late));

            RivalStandingVerdict verdict = Verdicts().Single();
            Assert.Equal(RivalStandingOutcome.Applied, verdict.Outcome);
            Assert.Equal(2, verdict.AppliedSeq);
            Assert.Equal(8, verdict.FilesTotal);
            Assert.Equal(7, verdict.FilesDone);

            Assert.Equal(new[] { "same/" + ana.Id, "a3/" + ana.Id }, Names(Build()));
            Assert.EndsWith(" keptOut[files-on-their-way]=1", BuiltLine());
        }

        [Fact]
        public void AMissionWhoseFileIsOnItsWay_OrIsNotListed_KeepsItsFlightsOut()
        {
            var cache = new RivalCacheBuilder(ana);
            cache.WriteTo(folder);
            Standing newest = ana.Newest;
            StandingTree Of(string id) => newest.Trees.Single(t => t.Id == newest.Recordings.Single(r => r.Id == id).TreeId);
            folder.Files.Remove(cache.FolderOf(ana) + "/payload/trees/" + RivalPayloadFiles.NameOf(Of("same")));
            List<RivalStandingVerdict> verdicts = Verdicts();
            verdicts[0].Shared.Trees.RemoveAll(t => t.Id == Of("late").Id);

            RivalStore store = RivalStore.Build(verdicts, folder, RivalFlightFlattenTests.Body, GameCalendar.StockKerbin);

            Assert.Empty(store.Flights);
            Assert.EndsWith(" keptOut[no-tree]=1 keptOut[tree-on-its-way]=2", BuiltLine());
        }

        [Fact]
        public void AFlightThisInstallCannotPlay_IsThereWithItsReason_AndNeedsNoFiles()
        {
            var cache = new RivalCacheBuilder(ana);
            cache.WriteTo(folder);
            foreach (string path in folder.Files.Keys.Where(p => p.EndsWith(".prec")).ToList())
                folder.Files.Remove(path);
            foreach (string path in folder.Files.Keys.Where(p => p.Contains("/trees/")).ToList())
                folder.Files[path] = new byte[] { 1, 2, 3 };

            RivalStore store = Build();

            Assert.Equal(3, store.Flights.Count);
            Assert.All(store.Flights, f => Assert.Equal(RivalFlightLoader.ReasonUnreadable, f.UnplayableReason));
            Assert.Contains("built rivals=1 flights=3 unplayable=3", BuiltLine());
        }

        [Fact]
        public void WhatTheFlightsLeft_IsOnThem_ButNotOnALaunchPad()
        {
            const double pad = -74.5575;
            RacePlayerBuilder cy = race.Player("Cy")
                .Fly(RaceFolderBuilder.Flight("orbit", 10, 20).WithTerminalState((int)TerminalState.Orbiting)
                    .WithTerminalOrbit("Kerbin", 700000, 0.01, 5, 0, 0, 0.2, 20))
                .Fly(RaceFolderBuilder.Flight("pad", 30, 40).WithTerminalState((int)TerminalState.Landed)
                    .WithTerminalPosition("Kerbin", -0.0972, pad, 70))
                .Fly(RaceFolderBuilder.Flight("near", 50, 60).WithTerminalState((int)TerminalState.Landed)
                    .WithTerminalPosition("Kerbin", 0.0, pad, 70))
                .Fly(RaceFolderBuilder.Flight("gone", 70, 80).WithTerminalState((int)TerminalState.Recovered))
                .Fly(RaceFolderBuilder.Flight("quiet", 90, 100).WithTerminalState((int)TerminalState.Orbiting)
                    .WithTerminalOrbit("Kerbin", 700000, 0.01, 5, 0, 0, 0.2, 100))
                .Share("2026-12-22T19:20:00Z").Says(s =>
                {
                    s.Leftovers.Clear();
                    foreach (string id in new[] { "gone", "near", "orbit", "pad" })
                        s.Leftovers.Add(new StandingLeftover
                        {
                            RecordingId = id, FromUT = 100, UntilUT = id == "near" ? 500 : (double?)null, TypeName = "Lander",
                        });
                });
            new RivalCacheBuilder(cy).WriteTo(folder);

            RivalStore store = Build();

            Assert.Equal(new double?[] { RivalLeftover.OpenEndUT, null, 500, null, null }, store.Flights.Select(f => f.Header.LeftoverUntilUT));
            Assert.All(store.Flights, f => Assert.True(f.Playable, f.UnplayableReason));
            Assert.Equal(VesselType.Lander, store.Flights[0].Header.LeftoverType);
            Assert.DoesNotContain(folder.Reads, p => p.EndsWith(".prec") || p.EndsWith(".craft"));
            Assert.EndsWith(" leftovers=2 flags=0 notLeft[ending]=1 notLeft[launch-area]=1", BuiltLine());
        }

        [Fact]
        public void AShipOnAPad_StaysWithThePilotOfItsOwnMission()
        {
            const double pad = -74.5575;
            RacePlayerBuilder cy = race.Player("Cy").Fly(new[] { "ship", "pilot" }.Select((id, i) => RaceFolderBuilder.Flight(id, 10 + i, 20 + 30 * i)
                    .WithTerminalState((int)TerminalState.Landed).WithTerminalPosition("Kerbin", -0.0972, pad, 70)).ToArray())
                .Share("2026-12-22T19:20:00Z").Says(s =>
                {
                    s.Leftovers.Clear();
                    s.Leftovers.Add(new StandingLeftover { RecordingId = "ship", FromUT = 20, TypeName = "Ship" });
                });
            new RivalCacheBuilder(cy).WriteTo(folder);

            Assert.Equal(new double?[] { 50, null }, Build().Flights.Select(f => f.Header.LeftoverUntilUT));
        }

        [Fact]
        public void LeftoversPastTheLimitOfARival_AreNotShown()
        {
            int count = RivalStore.MaxLeftoversPerRival + 2;
            string[] ids = Enumerable.Range(0, count).Select(i => "f" + i.ToString("D3")).ToArray();
            RacePlayerBuilder cy = race.Player("Cy").Fly(ids.Select((id, i) => RaceFolderBuilder.Flight(id, 10 * i, 10 * i + 5)
                    .WithTerminalState((int)TerminalState.Orbiting).WithTerminalOrbit("Kerbin", 700000, 0.01, 5, 0, 0, 0.2, 10 * i + 5)).ToArray())
                .Share("2026-12-22T19:20:00Z").Says(s =>
                {
                    s.Leftovers.Clear();
                    s.Leftovers.AddRange(ids.Select(id => new StandingLeftover { RecordingId = id, FromUT = 0 }));
                });
            new RivalCacheBuilder(cy).WriteTo(folder);

            Assert.Equal(count, Build().Flights.Count);
            Assert.EndsWith(" leftovers=300 flags=0 notLeft[too-many]=2", BuiltLine());
        }

        [Fact]
        public void TheFlagsOfARival_AreThere_WithTheirFlightOrWithout()
        {
            RacePlayerBuilder cy = race.Player("Cy").Fly(RaceFolderBuilder.Flight("walk", 10, 20)).Share("2026-12-22T19:20:00Z").Says(s =>
            {
                s.Flags.Clear();
                foreach (string id in new[] { "other", "walk", "walk" })
                    s.Flags.Add(new StandingFlag
                    {
                        RecordingId = id, SiteName = "Hill", PlacedBy = "Jeb", Plaque = "Hi", FlagUrl = "", BodyName = "Mun",
                        Latitude = 1.0 + s.Flags.Count, Longitude = 2.0, Altitude = 3.0, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }, UT = 15.0 + s.Flags.Count,
                    });
                s.Flags.Add(new StandingFlag
                {
                    RecordingId = "walk", SiteName = "", PlacedBy = "", Plaque = "", FlagUrl = "", BodyName = "Kerbin",
                    Latitude = -0.0972, Longitude = -74.5575, Altitude = 3.0, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }, UT = 19.0,
                });
            });
            new RivalCacheBuilder(cy).WriteTo(folder);

            RivalStore store = Build();

            Assert.Equal(new[] { "other", "walk", "walk" }, store.Flags.Select(f => f.RecordingId));
            Assert.All(store.Flags, f => Assert.Equal(cy.Id, f.PlayerId));
            Assert.Equal("Hi\n\nPlanted by Jeb\nPlayer: Cy\nDay 1, 0:00:15", store.Flags[0].PlaqueText);
            Assert.EndsWith(" flags=3 notPlanted[launch-area]=1", BuiltLine());
        }

        [Fact]
        public void MissionFilesPastTheLimitOfARival_AreNotRead()
        {
            var cache = new RivalCacheBuilder(ana);
            cache.WriteTo(folder);
            foreach (string path in folder.Files.Keys.Where(p => p.Contains("/trees/")).ToList())
                folder.Files[path] = new byte[StandingCodec.MaxBytes + 1];

            Assert.Empty(Build().Flights);
            Assert.EndsWith(" keptOut[too-much]=3", BuiltLine());
        }

        [Fact]
        public void NoRivalsYet_IsAnEmptyStore()
        {
            Assert.Empty(Build().Flights);
            Assert.Contains("built rivals=0 flights=0 unplayable=0", BuiltLine());
            Assert.DoesNotContain(logLines, l => l.Contains("passed over"));
        }

        // ------------------------------------------------------------------ the verdicts

        [Fact]
        public void ARefusedNewestStanding_StaysRefused_AndTheOneBeforeItCounts()
        {
            new RivalCacheBuilder(ana, bo).Refused(ana, 2, "files-changed").WriteTo(folder);

            // Each scene load reads it anew.
            for (int load = 0; load < 2; load++)
            {
                List<RivalStandingVerdict> verdicts = Verdicts();
                Assert.Equal(RivalStandingOutcome.KeptPrevious, verdicts[0].Outcome);
                Assert.Equal(1, verdicts[0].AppliedSeq);
                Assert.Equal(new[] { "files-changed" }, verdicts[0].Marks);
                Assert.Equal(RivalStandingOutcome.Applied, verdicts[1].Outcome);
                Assert.Empty(verdicts[1].Marks);
            }
            Assert.Equal(new[] { "late/" + ana.Id, "same/" + bo.Id, "b2/" + bo.Id }, Names(Build()));
        }

        [Fact]
        public void ARefusalOfOtherBytesUnderAKnownNumber_KeepsTheGoodCopyInEffect_AndTheMark()
        {
            // Ana's second file was changed after this PC had it; Bo's first one, behind the newest.
            var cache = new RivalCacheBuilder(ana, bo).Refused(ana, 2, "files-changed").Refused(bo, 1, "history-changed");
            ana.Says(s => s.ShareNote = "as it was seen first");
            bo.Says(s => s.ShareNote = "untouched");
            cache.WriteTo(folder);

            for (int load = 0; load < 2; load++)
            {
                List<RivalStandingVerdict> verdicts = Verdicts();
                Assert.All(verdicts, v => Assert.Equal(2, v.AppliedSeq));
                Assert.Equal("as it was seen first", verdicts[0].Shared.ShareNote);
                Assert.All(verdicts, v => Assert.Equal(RivalStandingOutcome.KeptPrevious, v.Outcome));
                Assert.Equal(new[] { "files-changed" }, verdicts[0].Marks);
                Assert.Equal(new[] { "history-changed" }, verdicts[1].Marks);
            }
        }

        [Fact]
        public void ARefusalWithNothingElseToUse_IsRefused_AndNothingAtAll_IsNot()
        {
            var cache = new RivalCacheBuilder(ana, bo).Refused(ana, 1, "files-changed").Refused(ana, 2, "bad-number:startUT");
            cache.WriteTo(folder);
            foreach (string path in folder.Files.Keys.Where(p => p.StartsWith(cache.FolderOf(bo) + "/standings/")).ToList())
                folder.Files.Remove(path);

            List<RivalStandingVerdict> verdicts = Verdicts();

            Assert.Equal(RivalStandingOutcome.Refused, verdicts[0].Outcome);
            Assert.Equal(new[] { "files-changed", "bad-number:startUT" }, verdicts[0].Marks);
            Assert.Equal(RivalStandingOutcome.KeptPrevious, verdicts[1].Outcome);
            Assert.All(verdicts, v => Assert.Null(v.Shared));
            Assert.All(verdicts, v => Assert.Equal(0, v.AppliedSeq));
            Assert.Equal("Bo", verdicts[1].Manifest.DisplayName);
            Assert.Empty(Build().Flights);
        }

        [Fact]
        public void AStandingDamagedOnThisPC_IsPassedOver_WithoutAMark()
        {
            var cache = new RivalCacheBuilder(ana);
            cache.WriteTo(folder);
            string newest = cache.FolderOf(ana) + "/standings/000002.pstd";
            folder.Files[newest] = folder.Files[newest].Take(200).ToArray();

            RivalStandingVerdict verdict = Verdicts().Single();

            Assert.Equal(RivalStandingOutcome.KeptPrevious, verdict.Outcome);
            Assert.Equal(1, verdict.AppliedSeq);
            Assert.Empty(verdict.Marks);
            Assert.Contains(logLines, l => l.Contains("[WARN][RivalStore] rival cache: passed over 1 files: " + newest + ":still-arriving"));
        }

        [Fact]
        public void AStandingOfAnotherPlayerOrNumber_IsNotUsed()
        {
            var cache = new RivalCacheBuilder(ana, bo);
            cache.WriteTo(folder);
            folder.Files[cache.FolderOf(ana) + "/standings/000009.pstd"] = folder.Files[cache.FolderOf(ana) + "/standings/000002.pstd"];
            folder.Files[cache.FolderOf(bo) + "/standings/000001.pstd"] = folder.Files[cache.FolderOf(ana) + "/standings/000001.pstd"];
            folder.Files.Remove(cache.FolderOf(bo) + "/standings/000002.pstd");

            List<RivalStandingVerdict> verdicts = Verdicts();

            Assert.Equal(2, verdicts[0].AppliedSeq);
            Assert.Null(verdicts[1].Shared);
        }

        [Fact]
        public void AStandingOfANewerRaceFormat_IsSaid_AndTheOneBeforeItCounts()
        {
            ana.Says(s => s.RaceFormat = RaceFormat.Current + 1);
            new RivalCacheBuilder(ana).WriteTo(folder);

            RivalStandingVerdict verdict = Verdicts().Single();

            Assert.Equal(RivalStandingOutcome.NewerFormat, verdict.Outcome);
            Assert.Equal(1, verdict.AppliedSeq);
        }

        [Fact]
        public void NamesFromAnotherPlayer_AreMadeSafeToShow()
        {
            ana.Says(s =>
            {
                s.Look.DisplayName = "<b>Ana";
                s.VesselNames["same"] = "<color=red>" + new string('x', 500);
                s.VesselNames["a3"] = "";
                s.MissionNames[s.Trees[0].Id] = "<b>Mun";
            });
            new RivalCacheBuilder(ana).WriteTo(folder);

            RivalStandingVerdict verdict = Verdicts().Single();

            Assert.Equal("bAna", verdict.Shared.Look.DisplayName);
            Assert.Equal("bMun", verdict.Shared.MissionNames[verdict.Shared.Trees[0].Id]);
            RivalStore store = Build();
            Assert.Equal(("color=red" + new string('x', 500)).Substring(0, RaceText.MaxVesselNameLength), store.Flights[0].Header.VesselName);
            // The one it was recorded with.
            Assert.Equal("Probe", store.Flights[1].Header.VesselName);
        }

        [Theory]
        [InlineData("p_111111", true)]
        [InlineData("p_1111", false)]
        [InlineData("p_222222", false)]
        [InlineData("../../../x", false)]
        [InlineData("", false)]
        public void AnIndexRow_NamesTheStartOfItsPlayerId(string name, bool taken)
        {
            string id = InMemoryRaceFolder.PlayerId('1');
            folder.With(RacePaths.RivalIndex, "indexVersion = 1\nRIVAL\n{\n\tplayerId = " + id + "\n\tfolder = " + name + "\n}\n");

            Assert.Equal(taken ? new[] { "rivals/" + name } : new string[0], Verdicts().Select(v => v.CacheDir));
            Assert.Equal(!taken, logLines.Any(l => l.Contains("rivals/index.cfg:bad-row")));
        }

        [Fact]
        public void AnIndexOfAnotherVersion_OrThatIsNoText_NamesNobody()
        {
            folder.With(RacePaths.RivalIndex, "indexVersion = 2\n");
            Assert.Empty(Verdicts());
            Assert.Contains(logLines, l => l.Contains("rivals/index.cfg:other-version"));

            folder.Files[RacePaths.RivalIndex] = new byte[] { 0, 1, 2 };
            Assert.Empty(Verdicts());
            Assert.Contains(logLines, l => l.Contains("rivals/index.cfg:not-text"));
        }
    }

    /// <summary>The rival cache of the tests, on a real disk: a store built from it plays.</summary>
    [Collection("Sequential")]
    public class RivalCacheBuilderTests : IDisposable
    {
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-rival-cache-" + Guid.NewGuid().ToString("N"));

        public RivalCacheBuilderTests()
        {
            Reset();
            Directory.CreateDirectory(temp);
        }

        public void Dispose()
        {
            Reset();
            Directory.Delete(temp, true);
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
        }

        [Fact]
        public void TheFlightOfAWrittenCache_LoadsWithThePathsOfTheStore()
        {
            RacePlayerBuilder ana = new RaceFolderBuilder().Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Hopper")).Share("2026-12-22T18:30:00Z");
            var folder = new RaceFolder(temp);
            new RivalCacheBuilder(ana).WriteTo(folder);

            RivalStore store = RivalStore.Build(RivalCache.ReadVerdicts(folder), folder, RivalFlightFlattenTests.Body, GameCalendar.StockKerbin);

            RivalFlight flight = Assert.Single(store.Flights);
            Assert.Equal("Hopper", flight.Header.VesselName);
            string reason;
            Assert.True(RivalFlightLoader.TryLoadPayload(flight, store.PathsOf(flight), RivalFlightFlattenTests.Body, part => true, out reason), reason);
            Assert.Equal(6, flight.Points.Count);
        }
    }
}
