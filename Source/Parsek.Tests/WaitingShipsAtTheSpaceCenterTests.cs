using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-31: a ship that waits for a later saved flight is drawn in the Space Center view too, "but
    /// only if its not on the launchpad or at the start of the runway" (flight recorder design 14.1).
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipsAtTheSpaceCenterTests : IDisposable
    {
        private const double Radius = 600000;
        private const double MetersPerDegree = Radius * Math.PI / 180.0;

        public WaitingShipsAtTheSpaceCenterTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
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
            LiveHomeSpaceCenter.CurrentOverrideForTesting = null;
        }

        private static string Place(double lat, double lon, bool home = true, HomeSpaceCenter at = null,
            params LaunchSiteCircle[] sites)
            => ParsekKSC.DecideWaitPlaceRefusal(home ? "Kerbin" : "Mun", home, lat, lon, Radius,
                at ?? HomeSpaceCenter.Stock, LaunchSiteExclusionZones.WithEveryRunwayStart(sites));

        [Theory]
        // The launchpad and 40 m beside it; 60 m beside it is not on it.
        [InlineData(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 0, "KSC pad")]
        [InlineData(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 40, "KSC pad")]
        [InlineData(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 60, null)]
        // Where a plane starts, at every level of the runway; beside the runway a ship is drawn.
        [InlineData(HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude, 0, "KSC runway")]
        [InlineData(HomeSpaceCenter.FirstLevelRunwayStartLatitude, HomeSpaceCenter.FirstLevelRunwayStartLongitude, 0, "KSC runway")]
        [InlineData(HomeSpaceCenter.SecondLevelRunwayStartLatitude, HomeSpaceCenter.SecondLevelRunwayStartLongitude, 0, "KSC runway")]
        [InlineData(HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude, 80, null)]
        // The middle of the runway, the test lanes' rover, and a ship 40 km off.
        [InlineData(-0.0494, -74.61, 0, null)]
        [InlineData(0.0296, -74.7247, 0, null)]
        [InlineData(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 40000, ParsekKSC.WaitPlaceFar)]
        public void AShipIsDrawn_ExceptWhereTheNextLaunchStands(double lat, double lon, double metersNorth, string expected)
            => Assert.Equal(expected, Place(lat + metersNorth / MetersPerDegree, lon));

        [Fact]
        public void NoPlaceOfAnotherWorld_AndNoUnknownPlace_IsDrawn()
        {
            Assert.Equal(ParsekKSC.WaitPlaceFar, Place(0.03, -74.72, home: false));
            Assert.Equal(ParsekKSC.WaitPlaceFar, Place(double.NaN, double.NaN));
        }

        // catches: a ship on a second pad beside the KSC drawn over the launch from it.
        [Fact]
        public void APadAModAddedNearTheKsc_CountsToo()
        {
            var pad = new LaunchSiteCircle { SiteName = "Second_Pad", Kind = KscExclusionZone.Pad, Latitude = 0.03, Longitude = -74.72 };
            Assert.Equal("Second Pad pad", Place(0.03, -74.72, sites: pad));
            Assert.Null(Place(0.03, -74.72));
        }

        // catches: the runway spots of the stock KSC kept as launch places after a mod moved the space center.
        [Fact]
        public void AMovedSpaceCenter_HasItsOwnPlacesOnly()
        {
            var moved = new HomeSpaceCenter(10.0, 20.0, 10.05, 20.0, version: 3);
            LiveHomeSpaceCenter.CurrentOverrideForTesting = () => moved;
            Assert.Equal("KSC pad", Place(10.0, 20.0, at: moved));
            Assert.Equal("KSC runway", Place(10.05, 20.0, at: moved));
            Assert.Null(Place(10.02, 20.0, at: moved));
            Assert.Equal(ParsekKSC.WaitPlaceFar, Place(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, at: moved));
            Assert.Null(LaunchSiteExclusionZones.WithEveryRunwayStart(null));
        }

        // catches: a waiting ship drawn where a plane starts on a lower-level runway of a race's own site, which is the KSC turned about the axis.
        [Fact]
        public void ATurnedSpaceCenter_HasTheRunwayStartsOfEveryLevel()
        {
            const double turned = 140.0;
            var site = new HomeSpaceCenter(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude + turned,
                HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude + turned, version: 3, turnedEastDegrees: turned);
            LiveHomeSpaceCenter.CurrentOverrideForTesting = () => site;
            foreach ((double latitude, double longitude) in HomeSpaceCenter.LowerLevelRunwayStarts)
                Assert.Equal("KSC runway", Place(latitude, longitude + turned, at: site));
        }

        private static bool Stands(Recording rec, double ut, out string refusedAt, string place = null, bool real = false)
            => ParsekKSC.StandsWaitingAtKsc(rec, ut, r => place, r => real, out refusedAt);

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void AShipStands_FromItsEndToTheDayItIsRemoved(TerminalState ending)
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(ending);
            foreach (double ut in new[] { 150.0, 200.0 })
                Assert.False(Stands(rec, ut, out _));
            foreach (double ut in new[] { 200.1, 250.0, 4999.0 })
                Assert.True(Stands(rec, ut, out _));
            Assert.False(Stands(rec, 5000, out _));
        }

        [Fact]
        public void ALaunchSite_IsNamed_OnlyForAShipThatWaits()
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            Assert.False(Stands(rec, 300, out string at, place: "KSC pad"));
            Assert.Equal("KSC pad", at);
            Assert.False(Stands(rec, 5000, out at, place: "KSC pad"));
            Assert.Null(at);
            Assert.False(Stands(rec, 300, out at, place: ParsekKSC.WaitPlaceFar));
            Assert.Null(at);
        }

        // catches: a ghost beside the real ship, before or after its end spawn is stamped; and waiting debris or a loop drawn.
        [Fact]
        public void NeverBesideTheRealShip_NeverDebris_NeverALoop()
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            Assert.True(Stands(rec, 300, out _));
            Assert.False(Stands(rec, 300, out _, real: true));
            rec.SpawnedVesselPersistentId = 5;
            Assert.False(Stands(rec, 300, out _));
            rec.SpawnedVesselPersistentId = 0;
            rec.IsDebris = true;
            Assert.False(Stands(rec, 300, out _));
            rec.IsDebris = false;
            rec.LoopPlayback = true;
            Assert.False(Stands(rec, 300, out _));
            Assert.False(Stands(null, 300, out _));
        }

        // catches: the walk over the later flights done on every frame for every ship that is far away or not landed.
        [Fact]
        public void TheCheapQuestionsComeFirst()
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            rec.TerminalStateValue = TerminalState.Orbiting;
            Assert.False(ParsekKSC.StandsWaitingAtKsc(rec, 300, r => throw new InvalidOperationException(),
                r => throw new InvalidOperationException(), out _));
            rec.TerminalStateValue = TerminalState.Landed;
            Assert.False(ParsekKSC.StandsWaitingAtKsc(rec, 300, r => ParsekKSC.WaitPlaceFar,
                r => throw new InvalidOperationException(), out _));
        }

        // A ship nothing waits for comes back as a real one at its end: no ghost stands there.
        [Fact]
        public void AShipWithNoLaterFlight_DoesNotStand()
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("only", 100, 200, TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.False(Stands(rec, 300, out string at, place: "KSC pad"));
            Assert.Null(at);
        }

        [Fact]
        public void TheHeldShipLine_SaysWhereAndWhyNot()
        {
            var hold = new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry { Pid = 77, FirstClaimUT = 900, Evidence = "rescue" },
                VesselName = "Rover",
            };
            var pose = new ClaimedVesselHoldPose { Landed = true, Lat = 0.0296, Lon = -74.7247 };
            Assert.Equal("Held ship stands at the Space Center: pid=77 name='Rover' lat=0.0296 lon=-74.7247 " +
                "firstClaimUT=900.0 UT=100.0 evidence=rescue", ParsekKSC.FormatHeldShipLine(hold, null, pose, 100));
            Assert.StartsWith("Held ship not drawn at the Space Center (KSC pad): pid=77 ",
                ParsekKSC.FormatHeldShipLine(hold, "KSC pad", pose, 100));
        }

        // catches: two launches of one craft, both held, taken for one ship: each frame would throw one's ghost away and
        // build the other's.
        [Fact]
        public void TwoHeldLaunchesOfOneCraft_AreTwoShips()
        {
            var first = new ReFlyHoldEntry { Pid = 77, LaunchGuid = "11111111111111111111111111111111" };
            var second = new ReFlyHoldEntry { Pid = 77, LaunchGuid = "22222222222222222222222222222222" };
            Assert.NotEqual(ParsekKSC.HeldShipKey(first), ParsekKSC.HeldShipKey(second));
            Assert.Equal(ParsekKSC.HeldShipKey(first),
                ParsekKSC.HeldShipKey(new ReFlyHoldEntry { Pid = 77, LaunchGuid = first.LaunchGuid }));
            Assert.Equal(ParsekKSC.HeldShipKey(new ReFlyHoldEntry { Pid = 77 }),
                ParsekKSC.HeldShipKey(new ReFlyHoldEntry { Pid = 77, LaunchGuid = "" }));
        }

        private static string SourceFile(string name) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", name);

        // catches: the standing ghost, or the held ships' pass, dropped from the scene's frame; and the end spawn of a
        // ship that waits for a hit no longer asked for, so that it never comes back while the player watches.
        [Fact]
        public void TheSceneAsksForBothKinds_EveryFrame()
        {
            string code = SourceScanText.ReadCode(SourceFile("ParsekKSC.cs"));
            Assert.Contains("bool stands = !inRange && UpdateWaitingShipKsc(i, rec, currentUT);", code);
            Assert.Contains("warpRate, suppressGhosts && !stands, suppressVisualFx);", code);
            Assert.True(code.IndexOf("UpdateHeldShipsKsc(currentUT);", StringComparison.Ordinal)
                > code.IndexOf("UpdateKscRecordingPlayback(i, rec, rows,", StringComparison.Ordinal));
            string waiting = SourceScanText.ReadCode(SourceFile("ParsekKSC.WaitingShips.cs"));
            Assert.Contains("TrySpawnAtRecordingEnd(i, rec);", waiting);
        }
    }
}
