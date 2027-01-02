using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    // Lane LSD-12 (run 2026-12-22_2205): 0.25 s after the Tracking Station was asked for from the
    // Space Center both stations of a route read "no live vessel is the station" and the route
    // held its runs and hid its ghost for 0.4 s. Between two scenes KSP has no vessel at all, so
    // the last reading stands while the game itself still has the station.
    [Collection("Sequential")]
    public class StationReadHoldTests : IDisposable
    {
        private const uint Pid = 2710513000u;
        private const string Guid1 = "97813bb6fd9b462288d98258fcff0bbd";

        private readonly List<string> logLines = new List<string>();

        public StationReadHoldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static LiveStationIdentity Station() => new LiveStationIdentity(Pid, Guid1, "TestStation", "test");

        private static StationLiveOrbit Reading(bool packed = false) => new StationLiveOrbit
        {
            Found = true,
            Match = LiveStationMatch.Guid,
            LaunchGuid = Guid1,
            VesselName = "Station B",
            Packed = packed,
            Elements = new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = 692187.2, eccentricity = 0.018216, epoch = 1000.0,
            },
            BodyGravParameter = 3.5316e12,
            BodyRadius = 600000.0,
            BodyHasAtmosphere = true,
            BodyAtmosphereDepth = 70000.0,
        };

        private static bool Hold(StationReadHold hold, LiveStationIdentity station,
            out StationLiveOrbit held, params TestLiveVessel[] gameVessels)
        {
            var set = new TestLiveVesselSet { Vessels = new List<TestLiveVessel>(gameVessels) };
            return hold.TryHold(station, Station().Resolve(ref set, out _, out _) != LiveStationMatch.None, out held);
        }

        [Fact]
        public void BetweenScenes_TheGameStillHasTheStation_TheLastReadingStands()
        {
            var hold = new StationReadHold();
            LiveStationIdentity station = Station();
            hold.Note(station, Reading());
            Assert.True(Hold(hold, station, out StationLiveOrbit held, TestLiveVessel.Of(Pid, Guid1)));
            Assert.True(held.Found);
            Assert.True(held.Packed, "between scenes every vessel is on rails");
            Assert.Equal(692187.2, held.Elements.semiMajorAxis);
            Assert.Equal("Station B", held.VesselName);
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]") && l.Contains("Station reading held")
                && l.Contains("pid=2710513000") && l.Contains("name='Station B'"));
        }

        // catches: a route that holds through every scene change because its station is docked to a bigger ship.
        [Fact]
        public void DockedToABiggerShip_TheReadingIsHeldToo()
        {
            try
            {
                VesselNameStore.ResetForTesting();
                VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
                var hold = new StationReadHold();
                LiveStationIdentity station = Station();
                hold.Note(station, Reading());
                TestLiveVessel ship = TestLiveVessel.Of(77u, "0123456789abcdef0123456789abcdef", parts: new[] { 1u, 2u, 3u });
                Assert.False(Hold(hold, station, out _, ship));
                VesselNameStore.RecordDockAbsorb(2u, Guid1, "test");
                Assert.True(Hold(hold, station, out StationLiveOrbit held, ship));
                Assert.True(held.Found);
                ship.Parts = new[] { 1u, 3u };
                Assert.False(Hold(hold, station, out _, ship));
            }
            finally { VesselNameStore.ResetForTesting(); }
        }

        [Fact]
        public void TheStationLeftTheGame_NothingIsHeld()
        {
            var hold = new StationReadHold();
            LiveStationIdentity station = Station();
            hold.Note(station, Reading());
            Assert.False(Hold(hold, station, out StationLiveOrbit held, TestLiveVessel.Of(77u, "0123456789abcdef0123456789abcdef")));
            Assert.False(held.Found);
            // Another launch of the same craft carries the pid, not the station.
            Assert.False(Hold(hold, station, out _, TestLiveVessel.Of(Pid, "0123456789abcdef0123456789abcdef")));
        }

        [Fact]
        public void NeverRead_OrReallyGone_NothingIsHeld()
        {
            var hold = new StationReadHold();
            LiveStationIdentity station = Station();
            Assert.False(Hold(hold, station, out _, TestLiveVessel.Of(Pid, Guid1)));
            hold.Note(station, Reading());
            hold.Note(station, default(StationLiveOrbit));
            Assert.False(Hold(hold, station, out _, TestLiveVessel.Of(Pid, Guid1)));
        }

        [Fact]
        public void ASceneWithOnlyGhosts_HasNoVessel()
        {
            var ghosts = new TestLiveVesselSet { Vessels = new List<TestLiveVessel> { TestLiveVessel.Of(5u, Guid1, ghost: true) } };
            Assert.False(LiveStationVessels.HasAnyVessel(ref ghosts));
            var real = new TestLiveVesselSet { Vessels = new List<TestLiveVessel>
                { TestLiveVessel.Of(5u, Guid1, ghost: true), TestLiveVessel.Of(6u, null) } };
            Assert.True(LiveStationVessels.HasAnyVessel(ref real));
        }

        [Fact]
        public void TheHeldReadingIsTheSamePhaseAnchor()
        {
            Assert.True(FlightGlobalsBodyInfo.TryAsPhaseAnchor(Reading(), out double period, out string body));
            Assert.Equal("Kerbin", body);
            Assert.InRange(period, 1925.0, 1926.0);
            StationLiveOrbit landed = Reading();
            landed.OnSurface = true;
            Assert.False(FlightGlobalsBodyInfo.TryAsPhaseAnchor(landed, out _, out _));
            StationLiveOrbit inAir = Reading();
            inAir.Elements.eccentricity = 0.05;
            Assert.False(FlightGlobalsBodyInfo.TryAsPhaseAnchor(inAir, out _, out _));
        }

        [Fact]
        public void BothStationReads_AskTheHoldBeforeTheLiveScan()
        {
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Missions"));
            foreach (var (file, method) in new[]
            {
                ("FlightGlobalsBodyInfo.StationGeometry.cs", "public StationLiveOrbit ReadStationOrbit("),
                ("MissionPeriodicity.cs", "public bool TryGetVesselOrbit("),
            })
            {
                string code = SourceScanText.ReadCode(Path.Combine(dir, file));
                int start = code.IndexOf(method, StringComparison.Ordinal);
                int hold = code.IndexOf("TryHoldBetweenScenes(", start, StringComparison.Ordinal);
                int scan = code.IndexOf("Vessel v = FindStationVessel(", start, StringComparison.Ordinal);
                Assert.True(start >= 0 && hold > start && scan > hold, file);
            }
        }
    }
}
