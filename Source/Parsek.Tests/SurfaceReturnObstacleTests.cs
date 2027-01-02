using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What stands in the way of a ship or kerbal that comes back on the surface: wreckage and standing
    /// kerbals too, whoever comes back; and what stands on a launch site without the site's name.
    /// </summary>
    [Collection("Sequential")]
    public class SurfaceReturnObstacleTests : IDisposable
    {
        private const double R = 600000.0, PerDegree = Math.PI * R / 180.0;
        private const double Lat = 12.0, Lon = 47.0, Alt = 70.0;
        private const double PadLat = HomeSpaceCenter.StockPadLatitude, PadLon = HomeSpaceCenter.StockPadLongitude;
        private const uint ShipPid = 501u;
        private const string ShipGuid = "aaaabbbbccccddddeeeeffff00001111", OtherGuid = "11112222333344445555666677778888";
        private readonly List<string> logLines = new List<string>();

        public SurfaceReturnObstacleTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            LaunchSiteExclusionZones.AltSiteCirclesOverrideForTesting = () => LaunchSiteExclusionZones.FallbackAltSiteCircles;
        }

        public void Dispose()
        {
            LaunchSiteExclusionZones.AltSiteCirclesOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ---- F1: what is an obstacle ----

        [Theory]
        [InlineData(VesselType.Debris, true, false)]
        [InlineData(VesselType.EVA, true, false)]
        [InlineData(VesselType.Flag, true, true)]
        [InlineData(VesselType.SpaceObject, true, true)]
        [InlineData(VesselType.Ship, false, false)]
        public void WreckageAndKerbals_BlockASurfaceReturnOnly(VesselType type, bool skippedInOrbit, bool skippedOnGround)
        {
            Assert.Equal(skippedInOrbit, SpawnCollisionDetector.ShouldSkipVesselType(type));
            Assert.Equal(skippedOnGround, SpawnCollisionDetector.ShouldSkipVesselType(type, surfaceReturn: true));
            SpawnCollisionDetector.LoadedVesselHitVerdict Hit(bool ground) =>
                SpawnCollisionDetector.ClassifyLoadedVesselHit(true, false, 9u, 0u, type, surfaceReturn: ground);
            Assert.Equal(skippedInOrbit, Hit(false) == SpawnCollisionDetector.LoadedVesselHitVerdict.SkippedVesselType);
            Assert.Equal(skippedOnGround, Hit(true) == SpawnCollisionDetector.LoadedVesselHitVerdict.SkippedVesselType);
            // A ghost on the map and a kerbal's own ship stay out of the way.
            Assert.Equal(SpawnCollisionDetector.LoadedVesselHitVerdict.GhostMapVessel,
                SpawnCollisionDetector.ClassifyLoadedVesselHit(true, true, 9u, 0u, type, surfaceReturn: true));
            Assert.Equal(SpawnCollisionDetector.LoadedVesselHitVerdict.ExemptParent,
                SpawnCollisionDetector.ClassifyLoadedVesselHit(true, false, 9u, 9u, type, surfaceReturn: true));
        }

        private static (double lat, double lon) At(double east, double north)
            => (Lat + north / PerDegree, Lon + east / (PerDegree * Math.Cos(Lat * Math.PI / 180)));

        private static Quaternion Upright => TrajectoryMath.PureLookRotation(
            new Vector3(1f, 0f, 0f), VesselSpawner.GroundNormal(Lat, Lon, default));

        private static ConfigNode OnePart()
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", "x");
            part.AddValue("position", "0,0,0");
            return vessel;
        }

        private static ProtoVessel OnePartVessel()
        {
            var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            pps.partName = "x";
            pps.rotation = Quaternion.identity;
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.rotation = Upright;
            pv.protoPartSnapshots = new List<ProtoPartSnapshot> { pps };
            return pv;
        }

        private static VesselSpawner.StandingVesselGather Gather(Recording rec = null) =>
            new VesselSpawner.StandingVesselGather
            {
                BodyName = "Kerbin", BodyRadius = R, SpawnLat = Lat, SpawnLon = Lon, SpawnAlt = Alt,
                ExemptionRangeMeters = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters,
                SpawningRecording = rec, Exempt = new List<LandedSpot>(),
                SpawnFootprint = SpawnCollisionDetector.BuildLandedFootprint(OnePart(), Upright, Lat, Lon),
                SpawnShape = new PlacedShape
                {
                    Shape = SpawnCollisionDetector.ReadStandingShape(OnePart()),
                    Rotation = Upright, Lat = Lat, Lon = Lon, Alt = Alt,
                },
            };

        private static bool Consider(VesselSpawner.StandingVesselGather g, VesselType type,
            double east = 0.5, double north = 0.0, uint pid = 77u, string guid = OtherGuid)
        {
            (double lat, double lon) = At(east, north);
            return g.Consider(type, pid, guid, "Thing", OnePartVessel(), lat, lon, Alt);
        }

        private static SpawnCollisionDetector.DeOverlapResult PlaceOf(VesselSpawner.StandingVesselGather g)
            => VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, g.Result, g.Exempt, R, g.SpawnFootprint);

        [Theory]
        [InlineData(VesselType.Debris)]
        [InlineData(VesselType.EVA)]
        public void AShipWhosePlaceWreckageOrAKerbalStandsIn_GoesBeside(VesselType type)
        {
            VesselSpawner.StandingVesselGather g = Gather();
            Assert.True(Consider(g, type));
            Assert.Equal("'Thing' (pid=77)", g.Result[0].Who);
            Assert.Contains("wreckageAndKerbals=1", g.DescribeCounts());
            SpawnCollisionDetector.DeOverlapResult place = PlaceOf(g);
            Assert.True(place.Nudged && !place.Exhausted);
            Assert.Equal(SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters, place.NudgeMeters, 3);
        }

        [Theory]
        [InlineData(VesselType.Debris)]
        [InlineData(VesselType.EVA)]
        [InlineData(VesselType.Ship)]
        public void OneThatOnlyStandsNearThePlace_LeavesTheShipWhereItStood(VesselType type)
        {
            VesselSpawner.StandingVesselGather g = Gather();
            Assert.True(Consider(g, type, east: 4.0));
            Assert.False(PlaceOf(g).Nudged);
        }

        [Theory]
        [InlineData(VesselType.Flag)]
        [InlineData(VesselType.SpaceObject)]
        public void FlagsAndRocks_AreNoObstacle(VesselType type)
        {
            VesselSpawner.StandingVesselGather g = Gather();
            Assert.False(Consider(g, type));
            Assert.Empty(g.Result);
        }

        [Fact]
        public void AFieldOfWreckage_KeepsTheShipOffItsOwnGroundOnly()
        {
            double Aside(VesselType type)
            {
                VesselSpawner.StandingVesselGather g = Gather();
                Consider(g, type);
                for (int i = 0; i < 8; i++)
                    Consider(g, type, 22.0 * Math.Cos(i * Math.PI / 4), 22.0 * Math.Sin(i * Math.PI / 4), pid: 100u + (uint)i);
                return PlaceOf(g).NudgeMeters;
            }
            Assert.Equal(45.0, Aside(VesselType.Ship), 3);
            Assert.InRange(Aside(VesselType.Debris), 29.0, 31.0);
        }

        [Fact]
        public void WreckageOfUnknownSize_KeepsTheRootPartsApart()
        {
            VesselSpawner.StandingVesselGather g = Gather();
            (double lat, double lon) = At(4.0, 0.0);
            Assert.True(g.Consider(VesselType.Debris, 77u, null, "Thing", null, lat, lon, Alt));
            Assert.False(g.Result[0].BySizeOnly);
            Assert.True(PlaceOf(g).Nudged);
        }

        [Theory]
        [InlineData(true, 3, true)]
        [InlineData(true, 0, false)]
        [InlineData(false, 3, false)] // the Space Center and the Tracking Station read the saved list too
        public void InFlight_TheSavedListIsNotAsked(bool inFlight, int live, bool liveOnly)
        {
            // It still has the kerbal who boarded and the ship that drove off since the last save.
            Assert.Equal(liveOnly, VesselSpawner.LiveVesselsAreAll(inFlight, live));
            string eor = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", "VesselSpawner.EndOfRecording.cs"));
            Assert.Contains("if (protoVessels != null && !LiveVesselsAreAll(HighLogic.LoadedSceneIsFlight,", eor);
        }

        // ---- F2: a kerbal who ended standing ----

        private static Recording KerbalOf(string shipGuid)
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "Kerbal X" };
            tree.Recordings["ship"] = new Recording
            {
                RecordingId = "ship", TreeId = "tree", VesselName = "Kerbal X",
                VesselPersistentId = ShipPid, RecordedVesselGuid = shipGuid,
            };
            var bob = new Recording
            {
                RecordingId = "bob", TreeId = "tree", VesselName = "Bob Kerman", EvaCrewName = "Bob Kerman",
                ParentRecordingId = "ship", TerminalStateValue = TerminalState.Landed,
            };
            tree.Recordings["bob"] = bob;
            RecordingStore.AddCommittedTreeForTesting(tree);
            return bob;
        }

        [Theory]
        [InlineData(TerminalState.Landed, false, true)]
        [InlineData(TerminalState.Splashed, false, true)]
        [InlineData(TerminalState.Landed, true, false)]
        [InlineData(TerminalState.Orbiting, false, false)]
        public void AStandingKerbalIsCheckedLikeAShip(TerminalState end, bool byOrbit, bool asked)
        {
            Assert.Equal(asked, VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(byOrbit, end));
            string ksc = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", "ParsekKSC.cs"));
            int ask = ksc.IndexOf("VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(", StringComparison.Ordinal);
            int place = ksc.IndexOf("VesselSpawner.ResolveSurfaceSpawnPlace(", StringComparison.Ordinal);
            Assert.True(ask >= 0 && ask < place);
            Assert.DoesNotContain("isEva", ksc.Substring(ask - 60, place - ask + 60));
        }

        [Fact]
        public void HisOwnShipIsNoObstacleForAKerbal_ButTheNextLaunchOfThatCraftIs()
        {
            Recording bob = KerbalOf(ShipGuid);
            VesselSpawner.StandingVesselGather g = Gather(bob);
            Assert.False(Consider(g, VesselType.Ship, pid: ShipPid, guid: ShipGuid));
            Assert.Single(g.Exempt); // an obstacle again for a spot beside
            Assert.Contains("ownShip=1", g.DescribeCounts());
            Assert.False(PlaceOf(g).Nudged);

            // The same craft file keeps its pid on every launch; the launch guid tells them apart.
            Assert.True(Consider(g, VesselType.Ship, pid: ShipPid, guid: OtherGuid));
            Assert.True(PlaceOf(g).Nudged);
            Assert.True(VesselSpawner.IsRelaunchOfParentShip(bob, ShipPid, OtherGuid));
            Assert.False(VesselSpawner.IsRelaunchOfParentShip(bob, ShipPid, ShipGuid));
        }

        [Fact]
        public void AnUnknownLaunchGuid_KeepsTheKerbalsShipExempt()
        {
            Recording bob = KerbalOf(null);
            Assert.True(VesselSpawner.IsKerbalsOwnShip(bob, ShipPid, OtherGuid));
            Assert.False(VesselSpawner.IsRelaunchOfParentShip(bob, ShipPid, OtherGuid));
            Assert.False(VesselSpawner.IsKerbalsOwnShip(bob, ShipPid + 1, OtherGuid));
            // A ship has no ship of its own.
            bob.EvaCrewName = null;
            Assert.False(VesselSpawner.IsKerbalsOwnShip(bob, ShipPid, OtherGuid));
            Assert.False(VesselSpawner.IsRelaunchOfParentShip(null, ShipPid, OtherGuid));
        }

        // ---- F2b: what stands on a launch site without its name ----

        private static LaunchSiteUnnamedVessels.Row Row(double lat, double lon, VesselType type = VesselType.EVA,
            string landedAt = "", string name = "Bob Kerman") => new LaunchSiteUnnamedVessels.Row
        {
            Name = name, LandedAt = landedAt, Type = type, OnSurface = true,
            BodyName = "Kerbin", BodyIsHome = true, BodyRadius = R, Latitude = lat, Longitude = lon,
        };

        private static bool StandsOn(string site, LaunchSiteUnnamedVessels.Row row, float runwayLevel = 1f) =>
            LaunchSiteUnnamedVessels.StandsUnnamed(row,
                LaunchSiteExclusionZones.CirclesOfSite(site, LaunchSiteExclusionZones.GetAltSiteCircles(), runwayLevel));

        [Fact]
        public void AKerbalOnThePad_IsFoundForThePadOnly()
        {
            LaunchSiteUnnamedVessels.Row bob = Row(PadLat + 10.0 / PerDegree, PadLon);
            Assert.True(StandsOn("LaunchPad", bob));
            Assert.False(StandsOn("Runway", bob));
            Assert.False(StandsOn("Desert_Launch_Site", bob));
            Assert.False(StandsOn("VehicleAssemblyBuilding", bob)); // no launch site
            Assert.False(StandsOn("KSC", bob));
            Assert.False(StandsOn(null, bob));
            Assert.False(StandsOn("LaunchPad", Row(PadLat + 60.0 / PerDegree, PadLon)));
        }

        // A ship parked on the start of another level of the runway is an ordinary parked one.
        [Theory]
        [InlineData(1f, HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude)]
        [InlineData(0f, HomeSpaceCenter.FirstLevelRunwayStartLatitude, HomeSpaceCenter.FirstLevelRunwayStartLongitude)]
        [InlineData(0.5f, HomeSpaceCenter.SecondLevelRunwayStartLatitude, HomeSpaceCenter.SecondLevelRunwayStartLongitude)]
        public void OnlyTheStartOfTheRunwaysPresentLevelCounts(float level, double lat, double lon)
        {
            Assert.True(StandsOn("Runway", Row(lat, lon), level));
            Assert.False(StandsOn("LaunchPad", Row(lat, lon), level));
            if (level == 1f)
            {
                Assert.False(StandsOn("Runway", Row(lat, lon), 0f));
                Assert.False(StandsOn("Runway", Row(lat, lon), 0.5f));
            }
            else
                Assert.False(StandsOn("Runway", Row(lat, lon), 1f));
            string patch = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Patches", "LaunchSiteUnnamedVesselPatches.cs"));
            Assert.Contains("LaunchSiteExclusionZones.RunwayLevel()", patch);
        }

        [Theory]
        [InlineData(VesselType.Base, false)]
        [InlineData(VesselType.DeployedScienceController, false)]
        [InlineData(VesselType.DeployedSciencePart, false)]
        [InlineData(VesselType.DeployedGroundPart, false)]
        [InlineData(VesselType.DroppedPart, true)]
        [InlineData(VesselType.Rover, true)]
        [InlineData(VesselType.Ship, true)]
        [InlineData(VesselType.EVA, true)]
        public void WhatThePlayerPlacedToStay_IsNotCleared(VesselType type, bool cleared)
        {
            Assert.Equal(cleared, StandsOn("LaunchPad", Row(PadLat, PadLon, type)));
        }

        [Fact]
        public void AnotherSiteHasItsOwnCircle_AndOnlyOnItsBody()
        {
            LaunchSiteCircle desert = LaunchSiteExclusionZones.FallbackAltSiteCircles[0];
            Assert.True(StandsOn("Desert_Launch_Site", Row(desert.Latitude, desert.Longitude)));
            LaunchSiteUnnamedVessels.Row onDuna = Row(desert.Latitude, desert.Longitude);
            onDuna.BodyName = "Duna";
            onDuna.BodyIsHome = false;
            Assert.False(StandsOn("Desert_Launch_Site", onDuna));
        }

        [Fact]
        public void WhatStockFindsItself_FlagsRocksGhostsAndFlyingOnes_AreNotAdded()
        {
            Assert.True(StandsOn("LaunchPad", Row(PadLat, PadLon, VesselType.Debris)));
            Assert.False(StandsOn("LaunchPad", Row(PadLat, PadLon, landedAt: "LaunchPad")));
            Assert.False(StandsOn("LaunchPad", Row(PadLat, PadLon, landedAt: "Runway")));
            Assert.False(StandsOn("LaunchPad", Row(PadLat, PadLon, VesselType.Flag)));
            Assert.False(StandsOn("LaunchPad", Row(PadLat, PadLon, VesselType.SpaceObject)));
            LaunchSiteUnnamedVessels.Row row = Row(PadLat, PadLon);
            row.IsGhost = true;
            Assert.False(StandsOn("LaunchPad", row));
            row = Row(PadLat, PadLon);
            row.OnSurface = false;
            Assert.False(StandsOn("LaunchPad", row));
        }

        [Fact]
        public void TheReport_IsStocksOwn_OverBothLists()
        {
            var rows = new List<LaunchSiteUnnamedVessels.Row>
            {
                Row(0, 0, VesselType.Ship, "Runway", "Plane"),
                Row(PadLat, PadLon, VesselType.Debris, "LaunchPad", "Tank"),
                Row(PadLat, PadLon, VesselType.EVA, "", "Bob Kerman"),
                Row(PadLat, PadLon, VesselType.Debris, "KSC_LaunchPad_Platform LaunchPad", "Fin"),
            };
            void Is(ICollection<int> added, int expectedCount, string expectedName, int expectedIndex, VesselType expectedType)
            {
                LaunchSiteUnnamedVessels.Report(rows, "LaunchPad", added, out int count, out string name, out int index, out VesselType type);
                Assert.Equal((expectedCount, expectedName, expectedIndex, expectedType), (count, name, index, type));
            }
            Is(new[] { 2 }, 3, "Bob Kerman", 2, VesselType.EVA);
            // Stock's own answer without him: the first one, and wreckage never replaces it.
            Is(new int[0], 2, "Tank", 1, VesselType.Debris);
            rows.RemoveAt(1);
            Is(new[] { 1 }, 2, "Bob Kerman", 1, VesselType.EVA);
        }

        [Fact]
        public void BothStockSearchesArePatched_AndNeitherNeedsTheScenario()
        {
            foreach (Type patch in new[] { typeof(LaunchSiteUnnamedVesselListPatch), typeof(LaunchSiteUnnamedVesselCountPatch) })
            {
                HarmonyMethod target = HarmonyMethod.Merge(HarmonyMethodExtensions.GetFromType(patch));
                Type[] args = target.argumentTypes;
                Assert.NotNull(AccessTools.Method(target.declaringType, target.methodName, args));
                Assert.Equal(patch == typeof(LaunchSiteUnnamedVesselListPatch) ? 2 : 6, args.Length);
            }
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Patches", "LaunchSiteUnnamedVesselPatches.cs"));
            Assert.DoesNotContain("ParsekScenario.", code);
            Assert.DoesNotContain("RecordingStore.", code);
        }

        [Fact]
        public void AReadThatFails_LeavesStocksAnswer()
        {
            // No planets headless: the read of the flight state's vessels throws.
            var state = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            state.protoVessels = new List<ProtoVessel> { OnePartVessel() };
            Assert.Empty(LaunchSiteUnnamedVessels.Find(state, "LaunchPad", out _));
            Assert.Empty(LaunchSiteUnnamedVessels.Find(state, "Administration", out _));
            Assert.Empty(LaunchSiteUnnamedVessels.Find(null, "LaunchPad", out _));
            Assert.Single(logLines, l => l.Contains("[LaunchSiteClear]") && l.Contains("not read"));
        }
    }
}
