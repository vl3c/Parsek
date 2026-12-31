using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A friend's supply routes (multiplayer R7-12, step 4): the same launches, told for as long as the route sends its ships.
    public partial class LaunchListTests
    {
        // Fly makes a route of the flight in place of a loop.
        private bool asRoute;
        // The save folder of a forged flight, which has none of its own; null for a committed one.
        private string forgedSave;

        /// <summary>The routes that are told, of those that the committed and the forged flights offer.</summary>
        public static readonly string[] ToldRoutes =
        {
            "bdock-relative-recorded", "depot-route-recorded", "minmus-station-recorded", "miner-launch-recorded", "rover-route-recorded",
            "kerbin-ground-station", "kerbin-ground-orbit-station", "kerbin-ground-station-tilted", "kerbin-ground-station-polar",
            "kerbin-ground-station-stretched", "kerbin-ground-synchronous-station", "kerbin-ground-station-100-500", "kerbin-ground-orbit-station-landing",
            "kerbin-station-ground-station", "kerbin-ground-mun-station", "kerbin-tilted-orbit-mun-station", "kerbin-mun-station-landing",
            "kerbin-oval-orbit-mun-station", "kerbin-duna-station-ike-landing",
            "kerbin-duna-airbrake-station-landing", "kerbin-ground-ike-station", "mun-station-ike-station", "kerbin-orbit-long-wait-station",
            "kerbin-ground-base", "kerbin-ground-mun-base", "kerbin-ground-minmus-base", "kerbin-ground-duna-base", "kerbin-duna-direct-base",
            "kerbin-ground-moho-base", "kerbin-moho-direct-base", "kerbin-ground-gilly-base", "kerbin-ground-orbit-synchronous-station",
            "kerbin-ground-orbit-high-station", "kerbin-ground-orbit-stretched-station", "kerbin-ground-orbit-stretched-station-landing",
            "kerbin-ground-orbit-mun-station", "kerbin-duna-orbit-ike-station", "minmus-station-bop-station", "kerbin-mun-base-and-back",
            "kerbin-duna-base-and-back", "mun-station-ground-station", "mun-station-ground-station-one-lap", "mun-station-ground-station-straight-up",
            "mun-high-station-ground-station", "duna-station-ground-station", "mun-station-ground-tilted-station", "kerbin-ike-tilted-station-and-back",
            "kerbin-past-tylo-jool-station", "kerbin-ground-orbit-tilted-station", "minmus-station-ground-station",
            // Turned into the tilted orbit of a station.
            "kerbin-ground-minmus-station", "kerbin-oval-orbit-minmus-station", "minmus-refinery-run-and-back", "minmus-station-mun-station",
            "mun-station-minmus-station", "kerbin-probe-duna-station", "kerbin-duna-tilted-station-landing", "kerbin-ground-duna-station",
            "kerbin-ground-jool-station", "kerbin-duna-airbrake-station", "kerbin-station-duna-station", "kerbin-station-jool-station",
            "mun-station-duna-station", "kerbin-duna-station-and-back", "minmus-station-duna-station", "ike-station-kerbin-station",
            "ike-tilted-station-kerbin-station", "mun-tilted-station-duna-station", "gilly-station-kerbin-station",
            "bop-station-three-laps-kerbin-station", "pol-station-duna-station", "bop-station-duna-station", "mun-station-ground-duna-station",
            // From a station to another one round the same planet or its moons.
            "station-direct-recorded", "station-phasing-recorded", "kerbin-two-stations", "kerbin-two-stations-down", "kerbin-two-stations-tilted", "mun-two-stations", "mun-low-two-stations",
            "mun-two-stations-tug", "kerbin-station-mun-station", "kerbin-station-low-mun-station", "kerbin-station-mun-ground-mun-station", "kerbin-station-mun-ground-kerbin-station",
            "mun-station-mun-ground-kerbin-station", "mun-station-kerbin-station", "kerbin-station-minmus-station",
            // To and from bases on the ground, and with more than one dock on the way.
            "kerbin-three-stations", "kerbin-station-and-back", "kerbin-ground-two-stations", "kerbin-two-duna-stations", "kerbin-ground-station-duna-station",
            "kerbin-ground-station-jool-station", "kerbin-station-long-stay", "kerbin-station-mun-base", "kerbin-station-minmus-base", "eve-station-gilly-base",
            "eve-base-gilly-base", "gilly-base-eve-base", "kerbin-station-duna-base", "mun-base-mun-station", "mun-station-mun-base", "minmus-base-kerbin-station",
            "laythe-base-vall-station", "moho-base-kerbin-station", "minmus-station-kerbin-base", "minmus-station-mun-base", "kerbin-ground-station-mun-station",
            "kerbin-ground-mun-station-base", "kerbin-ground-minmus-station-base", "kerbin-ground-station-mun-station-base", "kerbin-ground-duna-station-base",
            "kerbin-ground-station-duna-station-base", "kerbin-ground-station-duna-station-ike-base", "kerbin-ground-laythe-vall-tylo-stations",
            "minmus-base-kerbin-station-and-back", "kerbin-station-mun-base-and-back", "kerbin-station-minmus-base-and-back", "mun-station-mun-base-and-back",
            "kerbin-station-kerbin-base-and-back", "mun-station-base-station-home", "kerbin-ground-mun-station-base-station-home",
            "kerbin-ground-station-mun-station-base-station", "kerbin-ground-minmus-station-base-station-home", "kerbin-ground-mun-station-base-station-kerbin-station",
            "mun-station-kerbin-station-and-back", "minmus-station-kerbin-station-and-back", "kerbin-two-stations-mun-station", "kerbin-ground-two-stations-mun-station",
            "mun-station-two-kerbin-stations", "kerbin-duna-station-ike-base-duna-station", "gilly-base-part-lap-duna-station", "gilly-base-one-lap-duna-station",
            "gilly-base-three-laps-kerbin-station", "minmus-base-duna-station", "minmus-base-part-lap-eve-station", "minmus-base-one-lap-bop-station",
            "minmus-base-three-laps-duna-station", "mun-base-duna-station", "duna-base-kerbin-station", "mun-base-station-duna-station", "rover-relay-c-recorded",
            "rover-relay-recorded",
            "kerbin-two-mun-stations-low-orbit-kerbin", "kerbin-two-mun-stations-low-orbit-kerbin-station",
            "docked-kerbin-station-mun-station-same-station-and-another",
            "docked-tilted-kerbin-station-mun-station-same-station-and-another",
            // Docked for longer than a lap, up to months.
            "mun-minmus-stations-and-home", "kerbin-duna-station-ike-station", "kerbin-ground-laythe-tylo-stations", "mun-station-kerbin-station-duna-station",
            // Faster or slower on its way at every launch, to meet its station.
            "bdock-origin-redock-recorded", "bdock-redock-transfer-recorded", "bdock-station-flown-recorded", "station-trio-recorded",
            // Led in along the orbit of their station.
            "duna-depot-undocked", "duna-station-ike-recorded", "duna-station-landing-recorded", "duna-two-stations-recorded", "ike-station-recorded",
            // Past other planets, or home again: every launch is searched for.
            "kerbin-past-eve-duna-station", "kerbin-ground-sun-station", "kerbin-sun-station-and-back", "kerbin-ground-jool-station-eeloo-station",
            "kerbin-station-minmus-station-ground-and-back", "gilly-base-pol-station",
            // Turned into the orbits of two stations of one planet, or into one and then not.
            "duna-station-ike-station-kerbin-station", "kerbin-duna-tilted-station-base",
            // By way of a moon.
            "kerbin-minmus-station-duna-orbit", "kerbin-minmus-base-duna-station", "kerbin-station-minmus-ground-duna-orbit", "kerbin-mun-station-duna-orbit",
            "kerbin-minmus-ground-duna-station", "kerbin-minmus-orbit-station-duna-orbit", "kerbin-past-ike-duna-base", "kerbin-past-ike-duna-laps-base",
            "kerbin-past-ike-two-duna-bases", "kerbin-past-eve-burn-duna-station",
            // Several stops near home before another planet.
            "kerbin-two-stations-duna-orbit", "kerbin-two-stations-duna-station", "kerbin-station-mun-station-duna-orbit",
            "kerbin-station-minmus-station-duna-orbit", "kerbin-station-minmus-base-duna-station", "kerbin-mun-station-mun-ground-duna-orbit",
            "kerbin-mun-backward-station-mun-ground-duna-orbit",
            // A long wait on the way.
            "kerbin-long-docked-landing", "kerbin-long-docked-landing-left-and-flown-on", "kerbin-mun-long-base-kerbin-station",
            "kerbin-mun-long-base-kerbin-station-left-and-flown-on", "kerbin-long-low-orbit-station", "kerbin-long-low-orbit-station-left-and-flown-on",
            "kerbin-mun-long-ground-mun-station",
            // Back to the station it left.
            "kerbin-station-mun-ground-same-station", "kerbin-station-mun-ground-same-station-and-another",
            "low-orbit-kerbin-station-mun-ground-same-station-and-another", "kerbin-station-mun-station-low-orbit-same-station",
            "mun-station-low-orbit-same-station-kerbin-station", "kerbin-station-duna-ground-and-back", "kerbin-station-duna-ground-kerbin-second-station",
            // Waiting at each stop round one moon until the next one is in place.
            "kerbin-two-mun-stations", "kerbin-two-minmus-stations", "kerbin-mun-station-ground-station", "kerbin-minmus-ground-station",
            "kerbin-two-mun-stations-mun-ground", "kerbin-two-mun-stations-kerbin-station", "mun-station-mun-station-kerbin-station", "kerbin-two-mun-stations-tilted",
        };

        public static IEnumerable<object[]> EveryToldRoute() => ToldRoutes.Select(n => new object[] { n });

        /// <summary>Makes the route the game offers of a flight and switches it on, in a scene that plays it.</summary>
        private void FlyRoute(string name, double laterSeconds = 0.0, Action change = null)
        {
            asRoute = true;
            if (IsMadeUp(name))
                PutInStore(name);
            flight = IsMadeUp(name) ? LoopFlight.FromStore(world, name) : LoopFlight.Fixture(world, name);
            change?.Invoke();
            flight.NowUT += laterSeconds;
            flight.AsRoute();
            Assert.True(flight.Refusal == null, flight.Refusal);
            At(flight.EveryUnit, flight.NowUT);
            source = Source();
        }

        private static bool IsMadeUp(string name) => !Directory.Exists(Path.Combine(FixtureCorpus.HarnessSavesRoot(), name));

        private Action<ForgedFlight> asRecorded;

        private ForgedFlight PutInStore(string name)
        {
            ForgedFlight forged = ForgedFlights.Make(world, name);
            forged.AddStationsTo(world);
            asRecorded?.Invoke(forged);
            forged.PutInStore();
            if (forgedSave != null)
                ForgedSave.WriteSidecars(ForgedSave.Prefix + name, forged, Path.Combine(forgedSave, "Parsek", "Recordings"));
            return forged;
        }

        private void FlyMadeUpLoop(string name)
        {
            HashSet<string> leftOut = PutInStore(name).AsLoopMission().ExcludedIntervalKeys;
            flight = LoopFlight.FromStore(world, name).Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut));
            Loop(leftOut);
        }

        /// <summary>Loops that wait long, that go by way of a moon or a planet, and that come home. The first two circle Eve
        /// and Duna for up to three years, lap after lap, until their window.</summary>
        [Theory]
        [InlineData("kerbin-eve-orbit-duna-ground-and-back", 3)]
        [InlineData("kerbin-eve-orbit-duna-orbit-and-back", 3)]
        [InlineData("kerbin-past-eve-burn-duna", 3)]
        [InlineData("kerbin-duna-laps-landing", 3)]
        [InlineData("kerbin-past-ike-duna-ground-and-back", 6)]
        [InlineData("kerbin-station-mun-ground-same-station", 12)]
        [InlineData("kerbin-station-minmus-station-duna-orbit", 3)]
        [InlineData("kerbin-two-stations-duna-station", 3)]
        [InlineData("kerbin-two-mun-stations", 3)]
        [InlineData("kerbin-two-minmus-stations", 3)]
        [InlineData("kerbin-mun-station-ground-station", 3)]
        [InlineData("kerbin-minmus-ground-station", 3)]
        [InlineData("kerbin-two-mun-stations-mun-ground", 3)]
        [InlineData("kerbin-two-mun-stations-kerbin-station", 3)]
        [InlineData("mun-station-mun-station-kerbin-station", 3)]
        [InlineData("kerbin-two-mun-stations-tilted", 3)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin", 3)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", 3)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", 12)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", 12)]
        [InlineData("mun-orbit-landing", 0)]
        public void AFriendSeesTheShipsOfAMadeUpLoop_WhereItsOwnerDoes(string name, int launches)
            => InASave(name, () =>
            {
                asRoute = false;
                Drawn drawn = FlyBeside(name);
                Assert.Equal(launches, rows.Sum(r => r.Launches.Count));
                Assert.True(drawn.Places >= 40, "only " + drawn.Places + " places compared");
                Assert.True(drawn.Worst <= Within(name), drawn.Worst + " m: " + drawn.Where);
                Assert.True(drawn.WorstHull <= HullWithin, drawn.WorstHull + " m between the hulls: " + drawn.WhereHull);
                Assert.True(drawn.WorstOnMap <= WithinOnMap(name), drawn.WorstOnMap + " m on the map: " + drawn.WhereOnMap);
                Assert.True(drawn.WorstHanging < 1000.0, drawn.WorstHanging + " m where it hangs in space");
                Assert.DoesNotContain(log, l => l.Contains("launch left out") || l.Contains("loop not shared"));
            });

        /// <summary>A recording may be cut anywhere in the lap that is flown again and again; the ship is on the same orbit before
        /// and after.</summary>
        [Fact]
        public void ALapRecordedInTwoPieces_IsToldLikeOneInOnePiece()
        {
            int cuts = 0;
            asRecorded = forged =>
            {
                foreach (Recording rec in forged.Committed)
                {
                    cuts += Cut(rec.OrbitSegments);
                    foreach (TrackSection section in rec.TrackSections)
                        Cut(section.checkpoints);
                }
            };
            AFriendSeesTheShipsOfAMadeUpLoop_WhereItsOwnerDoes("kerbin-eve-orbit-duna-ground-and-back", 3);
            Assert.True(cuts > 0, "no orbit round Eve was cut");

            int Cut(List<OrbitSegment> orbits)
            {
                int cut = 0;
                for (int i = 0; orbits != null && i < orbits.Count; i++)
                {
                    OrbitSegment whole = orbits[i];
                    if (whole.bodyName != "Eve" || whole.eccentricity >= 1.0)
                        continue;
                    double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(whole.semiMajorAxis, 3.0) / world.Bodies.GravParameter("Eve"));
                    OrbitSegment first = whole, rest = whole;
                    first.endUT = rest.startUT = whole.endUT - 0.4 * lap;
                    if (first.endUT <= whole.startUT)
                        continue;
                    orbits[i] = first;
                    orbits.Insert(++i, rest);
                    cut++;
                }
                return cut;
            }
        }

        // Neither what a route carries, what its stations hold, what it costs or why it waits, nor that it is one.
        private void SaysNothingOfTheRoute(string text)
        {
            Assert.DoesNotMatch(new Regex("cargo|stock|stor(e|age)|fund|cost|money|price|full|empty|room|h[oe]ld|wait|reason|route|resource|amount|deliver|pick|dispatch|paus|send|home|supply",
                RegexOptions.IgnoreCase), text);
            Route route = flight.Route;
            var carried = route.Stops.SelectMany(s => (s.DeliveryManifest ?? new Dictionary<string, double>()).Keys).Concat((route.CostManifest ?? new Dictionary<string, double>()).Keys);
            foreach (string word in carried.Concat(new[] { "LiquidFuel", "Oxidizer", "Ore", "MonoPropellant", route.Id, route.Name }).Where(w => !string.IsNullOrEmpty(w)))
                Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The ship of every route that is told, from the written standing and the shared files, beside the one its
        /// owner sees.</summary>
        [Theory]
        [MemberData(nameof(EveryToldRoute))]
        public void AFriendSeesTheShipsOfEachRoute_WhereItsOwnerDoes(string name)
        {
            InASave(name, () =>
            {
                Drawn drawn = FlyBeside(name);
                SaysNothingOfTheRoute(StandingCodec.LoopsText(rows));
                Assert.All(rows, r => Assert.True(r.IsListed));
                Assert.True(drawn.Places >= rows.Sum(r => Math.Min(DrawnLaunches, r.Launches.Count)) * DrawnDates / 2, "only " + drawn.Places + " places compared");
                Assert.True(drawn.Worst <= Within(name), drawn.Worst + " m: " + drawn.Where);
                Assert.True(drawn.WorstHull <= HullWithin, drawn.WorstHull + " m between the hulls: " + drawn.WhereHull);
                Assert.True(drawn.WorstOnMap <= WithinOnMap(name), drawn.WorstOnMap + " m on the map: " + drawn.WhereOnMap);
                Assert.True(drawn.WorstFading < 500.0, drawn.WorstFading + " m while an offset fades out");
                // This one hangs in space for 30 days while Kerbin turns under it: with 7,200 samples the ground turns 6 degrees between two, and the
                // line between them is 5.5 km off at most (1.4 km with twice as many).
                Assert.True(drawn.WorstHanging < (name == "duna-two-stations-recorded" ? 6000.0 : 1000.0), drawn.WorstHanging + " m where it hangs in space");
                // Told once, it is no news: also where only some of the launches can be told.
                string token = source.LoopsToken(rows);
                log.Clear();
                for (int looks = 0; looks < 5; looks++)
                    Assert.Equal(token, source.LoopsToken(rows));
                Assert.DoesNotContain(log, l => l.Contains("launch left out") || l.Contains("launch worked out"));
            });
        }

        /// <summary>Which dates a ship reaches its station at goes by the date the route is switched on. No rounding of them
        /// takes a ship from the friend.</summary>
        [Theory]
        [InlineData("kerbin-ground-orbit-station-landing", 5000.0)]
        [InlineData("kerbin-ground-orbit-station-landing", 33000.0)]
        [InlineData("kerbin-ground-orbit-station-landing", 60000.0)]
        [InlineData("kerbin-ground-mun-station", 0.0)]
        [InlineData("kerbin-mun-station-landing", 34010.0)]
        public void EveryShipOfARoute_IsTold_WheneverTheRouteIsSwitchedOn(string name, double laterSeconds)
            => InASave(name, () =>
            {
                FlyRoute(name, laterSeconds);
                Share(flight.NowUT);
                for (int more = 0; more < 3; more++)
                    Share(rows[0].Launches.Max(l => l.UT) + 1.0);
                Assert.True(rows[0].Launches.Count >= 4 * LaunchList.MostAhead, "only " + rows[0].Launches.Count + " launches");
                Assert.DoesNotContain(log, l => l.Contains("launch left out"));
            });

        /// <summary>A launch to come that circles beside its station is read past that wait, with the station where it is now. The scenes
        /// know nothing of it: they aim each ship when it leaves.</summary>
        // catches: the station of today kept as the one a ship of tomorrow left (StationsLeft), so that it circles beside the wrong place.
        [Fact]
        public void ReadingAhead_LeavesNoShipUnderWay()
        {
            FlyRoute("station-direct-recorded");
            StationsLeft.Forget();
            Share(flight.NowUT);
            Assert.Contains(rows.Single().Launches, l => l.Asides.Count > 0);
            Assert.Equal(0, StationsLeft.CountForTesting);
        }

        // A route of a forged flight, with a folder for its files.
        private void InASave(string name, Action test)
        {
            asRoute = true;
            forgedSave = Directory.Exists(Path.Combine(FixtureCorpus.HarnessSavesRoot(), name)) ? null : Path.Combine(Path.GetTempPath(), "parsek-route-" + Guid.NewGuid().ToString("N"));
            try
            {
                test();
            }
            finally
            {
                if (forgedSave != null && Directory.Exists(forgedSave))
                    Directory.Delete(forgedSave, true);
            }
        }

        /// <summary>At the dock, beside the friend's station as the viewer's game draws it.</summary>
        [Theory]
        [InlineData("bdock-relative-recorded")]
        [InlineData("kerbin-ground-station")]
        [InlineData("kerbin-ground-orbit-station")]
        [InlineData("kerbin-ground-mun-station")]
        [InlineData("mun-two-stations")]
        [InlineData("kerbin-station-mun-station")]
        [InlineData("station-phasing-recorded")]
        public void TheShipOfARoute_DocksWithTheStationTheViewerSees(string name)
            => InASave(name, () => TheShipDocks_WithTheStationTheViewerSees(name));

        [Theory]
        [InlineData("station-stay-recorded", LaunchStretchReader.BesideAnother)]
        public void ARouteThatCannotBeSaid_IsLeftOut_AndLogged(string name, string why)
        {
            FlyRoute(name);
            Share(flight.NowUT);
            Assert.Empty(rows);
            Assert.Contains(log, l => l.Contains("[INFO][RaceExport] loop not shared: tree=" + flight.Tree.Id + " reason=" + why)
                || l.Contains("launch left out") && l.Contains(why));
        }

        /// <summary>While it is docked on its way the recording of the ship has the station too, which stands there by itself: a friend
        /// sees the ship alone, as its owner does.</summary>
        [Theory]
        [InlineData("rover-relay-recorded")]
        [InlineData("mun-station-mun-base-and-back")]
        [InlineData("kerbin-ground-mun-station-base-station-home")]
        public void WhileDockedOnItsWay_TheShipIsDrawnWithoutTheStation(string name)
            => InASave(name, () =>
            {
                FlyRoute(name);
                Share(flight.NowUT);
                GhostPlaybackLogic.LoopUnit unit = UnitOf(0);
                StandingLoop loop = ThroughAFile(out _).Single();
                int docked = 0;
                foreach (int index in unit.MemberIndices)
                {
                    string id = PlaybackRows.WithoutTails[index].RecordingId;
                    if (!loop.RecordingIds().Contains(id))
                        continue;
                    HashSet<uint> own = unit.TryGetMemberHiddenPartPids(index, out HashSet<uint> pids) ? pids : new HashSet<uint>();
                    docked += own.Count > 0 ? 1 : 0;
                    var ship = new RivalLoopShip(FriendsOf(id));
                    ship.AddListed(loop);
                    RivalFlight copy = ship.AsFlown.MovedCopy(ship.At(loop.Launches[0].UT).Move, world.BridgeBodyOf);
                    Assert.Equal(own.OrderBy(p => p), copy.PartEvents.TakeWhile(e => e.eventType == PartEventType.InventoryPartRemoved && own.Contains(e.partPersistentId)).Select(e => e.partPersistentId));
                    // They are parts of the craft that is shared, and not all of it.
                    HashSet<uint> shared = GhostVisualBuilder.BuildSnapshotPartIdSet(copy.GhostVisualSnapshot);
                    Assert.True(own.IsProperSubsetOf(shared), id + ": " + own.Count + " hidden of " + shared.Count);
                }
                Assert.True(docked > 0, "docked nowhere on its way");
            });

        /// <summary>From the route's own state through the exporter: full, sending again, paused, on again and deleted.</summary>
        [Fact]
        public void ARouteThatWaits_TellsNoShipToCome_AndAPausedOrDeletedOneNoneAtAll()
        {
            FlyRoute("bdock-relative-recorded");
            Route route = flight.Route;
            Share(flight.NowUT);
            List<double> at = rows.Single().Launches.Select(l => l.UT).ToList();
            Assert.Equal(LaunchList.MostAhead, at.Count);

            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = at[1] } };
            string token = source.LoopsToken(rows);
            Share(at[1] + 5.0);
            Assert.NotEqual(token, source.LoopsToken(rows));
            Assert.Equal(new[] { at[0] }, rows.Single().Launches.Select(l => l.UT));
            Assert.Null(rows[0].UntilUT);
            string text = StandingCodec.LoopsText(rows);
            SaysNothingOfTheRoute(text);
            token = source.LoopsToken(rows);
            Share(at[1] + 500.0);
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            Assert.Equal(token, source.LoopsToken(rows));

            // The next one leaves.
            route.HeldLaunches[0] = new HeldLaunch { LaunchUT = at[1], Passed = true };
            Share(at[2] + 5.0);
            Assert.Equal(new[] { at[0], at[2], at[3] }, rows.Single().Launches.Take(3).Select(l => l.UT));
            Assert.Equal(LaunchList.MostAhead, LoopLaunches.Ahead(rows[0], at[2] + 5.0));

            // Paused: the scenes have no unit of it.
            route.Status = RouteStatus.Paused;
            PlannedLoops.Note(GhostPlaybackLogic.LoopUnitSet.Empty, world.Bodies, at[2] + 50.0, new Mission[0]);
            source.LoopsToken(rows);
            rows = Next();
            Assert.Equal(at[2] + 50.0, rows.Single().UntilUT);
            Assert.Equal(new[] { at[0], at[2] }, rows[0].Launches.Select(l => l.UT));
            SaysNothingOfTheRoute(StandingCodec.LoopsText(rows));

            route.Status = RouteStatus.Active;
            At(Set(), at[2] + 60.0);
            Share(at[2] + 60.0);
            Assert.Equal(2, rows.Count);
            Assert.Null(rows[1].UntilUT);

            RouteStore.RemoveRoute(route.Id);
            PlannedLoops.Note(GhostPlaybackLogic.LoopUnitSet.Empty, world.Bodies, at[3] + 5.0, new Mission[0]);
            source.LoopsToken(rows);
            rows = Next();
            Assert.Equal(at[3] + 5.0, rows[1].UntilUT);
            SaysNothingOfTheRoute(StandingCodec.LoopsText(rows));
        }

        // catches: twelve arcs of every ship of a waiting route worked out in every scene, with none of them told, and a route that sends
        // again and tells two.
        [Fact]
        public void ARouteBetweenPlanetsThatWaits_ReadsTwo_AndTellsTwelveWhenItSendsAgain()
        {
            LaunchList.BetweenPlanetsForTesting = null;
            FlyRoute("kerbin-ground-duna-base");
            Route route = flight.Route;
            Share(flight.NowUT);
            Assert.Equal(12, LoopLaunches.Ahead(rows.Single(), flight.NowUT));
            // The first one left, the next one stays home.
            double next = rows[0].Launches.Where(l => l.UT > flight.NowUT).ElementAt(1).UT, now = next + 5.0;
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = next } };
            Share(now);
            Assert.True(rows.Single().Launches.Last().UT < next);
            string text = StandingCodec.LoopsText(rows);

            source = Source();
            Share(now);
            Assert.Contains(" ahead=2 ", log.Last(l => l.Contains("loop launches read")));
            Assert.Equal(text, StandingCodec.LoopsText(rows));

            route.HeldLaunches[0] = new HeldLaunch { LaunchUT = next, Passed = true };
            Share(now);
            Assert.Equal(12, rows.Where(r => r.UntilUT == null).Sum(r => LoopLaunches.Ahead(r, now)));
        }

        // catches: on a slow PC, a list cut short whose launches all stayed home, so that it is never told and never goes on.
        [Fact]
        public void ARouteThatWaits_OnASlowPC_IsToldAgainWhenAShipLeaves()
        {
            Take(n => 200.0);
            FlyRoute("kerbin-ground-duna-base");
            Route route = flight.Route;
            Share(flight.NowUT);
            Share(flight.NowUT);
            List<double> at = rows.Single().Launches.Select(l => l.UT).Where(ut => ut > flight.NowUT).ToList();
            Assert.InRange(at.Count, 11, 12);
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = at[1] } };
            Share(at[1] + 5.0);
            string text = StandingCodec.LoopsText(rows);

            source = Source();
            Share(at[1] + 5.0);
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            // The one after it stays home too, and the next one leaves.
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = at[1], Passed = true }, new HeldLaunch { LaunchUT = at[2], Passed = true } };
            Share(at[3] + 5.0);
            Assert.Contains(rows, r => r.UntilUT == null && r.Launches.Exists(l => Math.Abs(l.UT - at[3]) < 1.0));
            Share(at[3] + 5.0);
            Assert.InRange(rows.Where(r => r.UntilUT == null).Sum(r => LoopLaunches.Ahead(r, at[3] + 5.0)), 11, 12);
        }

        // catches: on a slow PC, a route whose first ship is under way and that is told a minute late, after twelve launches.
        // The list may still have a launch ahead that was read during the wait, and it was never told.
        [Theory]
        [InlineData(200.0)]
        [InlineData(0.0)]
        public void ARouteThatNeverSent_OnASlowPC_IsToldWithItsFirstShips(double msWhileItWaits)
        {
            LaunchList.BetweenPlanetsForTesting = null;
            FlyRoute("kerbin-ground-duna-base");
            Route route = flight.Route;
            Share(flight.NowUT);
            List<double> at = rows.Single().Launches.Select(l => l.UT).Where(ut => ut > flight.NowUT).ToList();

            double ms = msWhileItWaits;
            Take(n => ms);
            source = Source();
            rows = new List<StandingLoop>();
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = at[0] } };
            LookOn(at[0] + 5.0);
            rows = Next();
            Assert.Empty(rows);
            route.HeldLaunches[0] = new HeldLaunch { LaunchUT = at[0], Passed = true };
            asked = 0;
            ms = 200.0;
            LookOn(at[1] + 5.0);
            Assert.InRange(asked, 1, 3);
            rows = Next();
            Assert.Contains(rows.Single().Launches, l => Math.Abs(l.UT - at[1]) < 1.0);
        }

        private void LookOn(double nowUT)
        {
            At(PlannedLoops.Units, nowUT);
            for (int looks = 0; looks == 0 || source.Loops().NotRead.Count > 0; looks++)
            {
                Assert.True(looks < 100, "it never ends");
                source.LoopsToken(rows);
            }
        }

        private List<StandingLoop> Next()
            => LoopRows.Next(rows, source.Loops(), flight.Tree.Recordings.Keys.ToDictionary(id => id, id => flight.Tree.Id), new string[0]);

        /// <summary>The game binds a flight to its route and takes its loop off. Should one be both, the scenes give the loop
        /// the ships, and it is told once, as that loop.</summary>
        [Fact]
        public void AFlightThatIsLoopedAndARoute_IsToldOnce()
        {
            FlyRoute("bdock-relative-recorded");
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            Mission loop = MissionStore.Missions.First(m => m.TreeId == flight.Tree.Id && !m.IsRouteOwned);
            loop.LoopPlayback = true;
            loop.LoopTimeUnit = LoopTimeUnit.Auto;
            loop.LoopAnchorUT = loop.LoopTrueWindowsFromUT = flight.NowUT;
            var both = new List<Mission> { loop, flight.Mission };
            GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(both, flight.Trees, flight.Committed, 30.0, world.Bodies, flight.Mode);
            Assert.Single(units.UnitsByOwner);
            PlannedLoops.Note(units, world.Bodies, flight.NowUT, both);
            LoopTails.Show(units.LiveAt(flight.NowUT, new List<int>()));
            // A route that sends nothing says nothing of a loop's launches.
            flight.Route.PauseAfterCurrentCycle = true;
            for (int looks = 0; looks == 0 || source.Loops().NotRead.Count > 0; looks++)
            {
                Assert.True(looks < 100, "it never ends");
                source.LoopsToken(rows);
            }
            rows = Next();
            Assert.Equal(LaunchList.MostAhead, rows.Single().Launches.Count);
        }

        /// <summary>The own game draws its routes' ships, and saves its routes, as if nobody asked.</summary>
        [Theory]
        [InlineData("bdock-relative-recorded")]
        [InlineData("kerbin-ground-duna-base")]
        public void TellingARoute_LeavesTheOwnGameAsItWas(string name)
        {
            asRoute = true;
            List<string> alone = OwnGame(name, false, out string kept);
            List<string> read = OwnGame(name, true, out string keptToo);
            Assert.Equal(kept, keptToo);
            Assert.True(alone.Count > DrawnLaunches * DrawnDates, "only " + alone.Count + " lines");
            Assert.Equal(alone, read);
            string saved = Saved();
            Share(flight.NowUT);
            Share(rows[0].Launches[0].UT + 5.0);
            Assert.Equal(saved, Saved());
        }

        private static string Saved()
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            return node.ToString();
        }
    }
}
