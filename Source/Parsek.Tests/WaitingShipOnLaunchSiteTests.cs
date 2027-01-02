using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-31: a waiting ship on the launchpad or at the start of a runway "does not interfere
    /// visually with other launches and flights". In the flight view its model is left out while it waits, except when
    /// a flight comes to it, the camera is on it, or the wait is only a pause (flight recorder design 14.1).
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipOnLaunchSiteTests : IDisposable
    {
        private const double MetersPerDegree = 600000 * Math.PI / 180.0;
        private const double PadLat = HomeSpaceCenter.StockPadLatitude, PadLon = HomeSpaceCenter.StockPadLongitude;

        private readonly CelestialBody kerbin = Body("Kerbin", 600000.0, 3.5316e12, true);
        private readonly CelestialBody mun = Body("Mun", 200000.0, 6.5138398e10, false);
        private readonly ChainPauseCoastTests.StandingWorld world = new ChainPauseCoastTests.StandingWorld();
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();
        private readonly List<int> built = new List<int>();
        private double ut;
        private int watched = -1;

        public WaitingShipOnLaunchSiteTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            LaunchSiteExclusionZones.AltSiteCirclesOverrideForTesting = () => new List<LaunchSiteCircle>();
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = name == "Kerbin" ? kerbin : name == "Mun" ? mun : null;
                return !ReferenceEquals(body, null);
            };
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekScenario.SetInstanceForTesting(null);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            LiveVesselSnapshot.BodyResolverForTesting = null;
            LaunchSiteExclusionZones.ResetForTesting();
        }

        private static CelestialBody Body(string name, double radius, double gm, bool home)
        {
            CelestialBody body = TestBodyRegistry.CreateBody(name, radius, gm);
            typeof(CelestialBody).GetField("isHomeWorld", BindingFlags.Public | BindingFlags.Instance).SetValue(body, home);
            return body;
        }

        // A flight that ends on the ground this far north of the pad.
        private static Recording EndsNearThePad(string id, double start, double end, double metersNorth,
            string guid = null, string body = "Kerbin")
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, guid ?? Guid.NewGuid().ToString("N"));
            rec.TerminalStateValue = TerminalState.Landed;
            rec.TerminalOrbitBody = null;
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = body, latitude = PadLat + 1, longitude = PadLon, altitude = 500 });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = end, bodyName = body, latitude = PadLat + metersNorth / MetersPerDegree, longitude = PadLon, altitude = 70,
            });
            return rec;
        }

        private static Recording RecoveredLater(double metersNorth, double removedUT = 5000)
        {
            Recording rec = EndsNearThePad("lander", 100, 200, metersNorth);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Ledger.AddAction(new GameAction { UT = removedUT, Type = GameActionType.VesselRecovered, RecordingId = "lander" });
            return rec;
        }

        private static void AddToMission(Recording rec, Recording mission)
        {
            rec.TreeId = mission.TreeId;
            RecordingStore.CommittedTrees.First(t => t.Id == mission.TreeId).AddOrReplaceRecording(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
        }

        private GhostPlaybackEngine NewScene(out ParsekPlaybackPolicy policy)
        {
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                ResolvePlaybackDistanceOverride = (i, traj, state, at) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, at) => world.Distance,
                SetStandingGhostVisibleOverrideForTesting = (state, visible) => { calls.Add("shown=" + visible); return true; },
                LoadKeptGhostOverrideForTesting = (i, state) =>
                {
                    built.Add(i);
                    state.ghost = ChainPauseCoastTests.FakeLoadedGhost();
                },
            };
            policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => watched, calls, () => false);
            return engine;
        }

        private string Frame(GhostPlaybackEngine engine, ParsekPlaybackPolicy policy, Recording rec, double at, bool completes = false)
        {
            ut = at;
            calls.Clear();
            engine.RunPastEndFrameTailForTesting(0, rec,
                new TrajectoryPlaybackFlags { recordingId = rec.RecordingId, chainEndUT = rec.EndUT }, ut, queueCompletion: completes);
            policy.UpdateContinuationCoasts();
            return calls.LastOrDefault(c => c.StartsWith("shown="));
        }

        [Theory]
        [InlineData(10, false)]
        [InlineData(45, false)]
        [InlineData(60, true)]
        public void AShipThatWaitsForItsRecovery_IsNotDrawnOnThePad(double metersNorth, bool drawn)
        {
            Recording rec = RecoveredLater(metersNorth);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = ChainPauseCoastTests.FakeLoadedGhost() };
            Assert.Equal("shown=" + drawn, Frame(engine, policy, rec, 200.5, completes: true));
            Assert.Equal("shown=" + drawn, Frame(engine, policy, rec, 3000));
            // Only the picture is left out: the ghost itself stays, for the map, the relay and the hand-over.
            Assert.True(engine.HasGhost(0));
            Assert.True(policy.continuationCoasts["lander"].Stands);
            Assert.Equal(drawn ? 0 : 1, logLines.Count(l => l.Contains("[FlightWaiting]")
                && l.Contains("not drawn, it stands on a launch site: ") && l.Contains("site=KSC pad")));
        }

        // catches: Watch and the far watch go by the distance the ship had when it was last drawn.
        [Fact]
        public void AShipThatIsLeftOut_KeepsItsDistanceCurrent()
        {
            Recording rec = RecoveredLater(10);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            var state = new GhostPlaybackState { ghost = ChainPauseCoastTests.FakeLoadedGhost(), lastDistance = 300 };
            engine.ghostStates[0] = state;
            world.Distance = 300;
            Frame(engine, policy, rec, 200.5, completes: true);
            world.Distance = 900000;
            Assert.Equal("shown=False", Frame(engine, policy, rec, 3000));
            Assert.Equal(900000, state.lastDistance);
        }

        // catches: a model built, and taken apart again, for a ship nobody sees.
        [Fact]
        public void ASceneThatBeginsInTheWait_BuildsNoModelForIt()
        {
            Recording rec = RecoveredLater(10);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            world.Distance = 300;
            Frame(engine, policy, rec, 1000, completes: true);
            Frame(engine, policy, rec, 1001);
            Assert.True(engine.HasGhost(0));
            Assert.Empty(built);
            watched = 0;
            Assert.Equal("shown=True", Frame(engine, policy, rec, 1002));
            Assert.Equal(new[] { 0 }, built);
        }

        [Fact]
        public void TheShipTheCameraIsOn_IsDrawn()
        {
            Recording rec = RecoveredLater(10);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = ChainPauseCoastTests.FakeLoadedGhost() };
            Frame(engine, policy, rec, 200.5, completes: true);
            watched = 0;
            Assert.Equal("shown=True", Frame(engine, policy, rec, 300));
            watched = -1;
            Assert.Equal("shown=False", Frame(engine, policy, rec, 301));
        }

        // A kerbal walks round his parked ship: it does not vanish beside him, and is left out once he is done.
        [Fact]
        public void TheShipAFlightOfItsMissionComesTo_IsDrawnUntilThatFlightEnds()
        {
            Recording rec = RecoveredLater(10);
            AddToMission(EndsNearThePad("walker", 150, 900, 100), rec);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = ChainPauseCoastTests.FakeLoadedGhost() };
            Assert.Equal("shown=True", Frame(engine, policy, rec, 200.5, completes: true));
            Assert.Equal("shown=True", Frame(engine, policy, rec, 899));
            Assert.Equal("shown=False", Frame(engine, policy, rec, 901));
            Assert.Contains(logLines, l => l.Contains("drawn on a launch site (visited)") && l.Contains("visitors=1"));
        }

        [Theory]
        [InlineData(1000, 100, 200, false, null)]        // nobody comes: left out
        [InlineData(1000, 100, 160, false, "short-wait")]
        [InlineData(1000, 100, 9000, true, "watched")]
        [InlineData(5401, 100, 9000, false, "visited")]  // the visitor's last hour
        [InlineData(5399, 100, 9000, false, null)]       // it flies since 50, but is still far from here
        [InlineData(9001, 100, 9999, false, null)]
        public void ShownBecause(double at, double from, double until, bool isWatched, string expected)
        {
            var visitors = new List<Recording> { new Recording { ExplicitStartUT = 50, ExplicitEndUT = 9000 } };
            Assert.Equal(expected, WaitingShipOnLaunchSite.DecideShownBecause(at, from, until, isWatched, visitors));
            visitors[0].PlaybackEnabled = false;
            Assert.Equal(expected == "visited" ? null : expected,
                WaitingShipOnLaunchSite.DecideShownBecause(at, from, until, isWatched, visitors));
        }

        // The tanker of another mission that docks with the ship counts, by the recording of the docking. A flight of a
        // third mission that lands beside it does not: the pad is clear for it as for any launch.
        [Fact]
        public void Visitors_AreTheShipsOwnMissionsAndTheOneThatUsesItNext()
        {
            string launch = Guid.NewGuid().ToString("N");
            Recording Of(string id, string tree, double metersNorth, string body = "Kerbin", string guid = null)
            {
                Recording rec = EndsNearThePad(id, 1000, 2000, metersNorth, guid, body);
                rec.TreeId = tree;
                return rec;
            }
            Recording ship = Of("ship", "own", 10, guid: launch);
            Recording debris = Of("debris", "own", 20);
            debris.IsDebris = true;
            var all = new List<Recording>
            {
                ship, debris, Of("walker", "own", 50), Of("left", "own", 9000), Of("onMun", "own", 10, "Mun"),
                Of("tanker", "use", 40), Of("joined", "use", 10), Of("stranger", "other", 40), null,
            };
            var got = new List<Recording>();
            WaitingShipOnLaunchSite.CollectVisitors(all, ship.VesselPersistentId, launch, "ship", "joined", "Kerbin",
                PadLat, PadLon, 600000, got);
            Assert.Equal(new[] { "walker", "tanker", "joined" }, got.Select(r => r.RecordingId));
            WaitingShipOnLaunchSite.CollectVisitors(all, ship.VesselPersistentId, launch, "ship", null, "Kerbin",
                PadLat, PadLon, 600000, got);
            Assert.Equal(new[] { "walker" }, got.Select(r => r.RecordingId));
        }

        // The stand-in of a held ship asks the same, and the flight that uses it is known from the hold or the chain.
        [Fact]
        public void AHeldShip_IsLeftOut_UntilTheFlightThatUsesItDrivesUp()
        {
            Recording rover = EndsNearThePad("rover", 2000, 2600, 20);
            RecordingStore.AddRecordingWithTreeForTesting(rover);
            var spot = new WaitingShipOnLaunchSite();
            string At(double when, string use = "rover") => spot.LeftOutOn(
                kerbin, PadLat, PadLon, "Kerbal X", 77u, Guid.NewGuid().ToString("N"), use, 2600, when);
            Assert.Equal("KSC pad", At(1000));
            Assert.Equal("KSC pad", At(1999));
            Assert.Null(At(2001));
            Assert.Equal("KSC pad", At(2001, use: null));
            Assert.Null(new WaitingShipOnLaunchSite().LeftOutOn(
                mun, PadLat, PadLon, "Kerbal X", 77u, null, null, 2600, 1000));
        }

        [Fact]
        public void AClaim_NamesTheRecordingOfItsFirstUse()
        {
            var chain = new GhostChain { OriginalVesselPid = 5u, GhostStartUT = 300 };
            chain.Links.Add(new ChainLink { recordingId = "dock", ut = 300 });
            chain.Links.Add(new ChainLink { recordingId = "other", ut = 400 });
            chain.AddClaimedVessel(6u, null, 400);
            chain.AddClaimedVessel(7u, null, 500);
            Assert.Equal(new[] { "dock", "other", null }, chain.HeldBackVessels().Select(c => c.RecordingId));

            ChainClaimedVessel dock = chain.HeldBackVessels()[0];
            ChainClaimedVessel own = new ReFlyHoldEntry { Pid = 5u, FirstClaimUT = 200, RecordingId = "flies" }.ToClaim();
            Assert.Equal("flies", ParsekFlightPlaybackHost.WithEarlierUse(dock, own).RecordingId);
            Assert.Equal("flies", ParsekFlightPlaybackHost.WithEarlierUse(own, dock).RecordingId);
            own.Pid = 9u;
            Assert.Equal("dock", ParsekFlightPlaybackHost.WithEarlierUse(dock, own).RecordingId);
        }

        // The stand-in is placed by Unity calls, so its one question is read from the source.
        [Fact]
        public void TheStandInOfAHeldShip_IsHiddenByTheRule_ButItsModelIsBuiltAndItsMapVesselStays()
        {
            string host = FarWatchMunFixTests.Read("Controllers/ParsekFlightPlaybackHost.cs");
            string place = host.Substring(host.IndexOf("private void PositionClaimedVesselHoldGhost(", StringComparison.Ordinal));
            place = place.Substring(0, place.IndexOf("AddOrReplaceGhostPosEntry", StringComparison.Ordinal));
            Assert.Contains("s.onLaunchSite.LeftOutOn(", place);
            Assert.Contains("s.ghost.SetActive(drawn);", place);
            Assert.Equal(1, host.Split(new[] { "onLaunchSite.LeftOutOn(" }, StringSplitOptions.None).Length - 1);
        }
    }
}
