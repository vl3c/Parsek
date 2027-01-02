using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship comes back exactly where it stood; beside it, on the nearest level spot, only when
    /// something stands in that very place; and it is never left out (owner ruling 2026-12-29).
    /// </summary>
    [Collection("Sequential")]
    public class SpawnPlaceTakenTests : IDisposable
    {
        private const double R = 600000.0;
        private const double MinSep = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;
        private const double PerDegree = Math.PI * R / 180.0;
        private const double Lat = 12.0, Lon = 47.0;
        private readonly List<string> logLines = new List<string>();

        public SpawnPlaceTakenTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        // A base module: 2.5 m wide, 4 m long along its own y, the root in the middle.
        private static GhostPlaybackLogic.GhostSplashBox? ModuleSize(string name) => name == "module"
            ? new GhostPlaybackLogic.GhostSplashBox { center = Vector3.zero, size = new Vector3(2.5f, 4f, 2.5f), found = true }
            : (GhostPlaybackLogic.GhostSplashBox?)null;

        private static ConfigNode Ship(params (string name, string pos, string rot)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", p.name);
                part.AddValue("position", p.pos);
                if (p.rot != null) part.AddValue("rotation", p.rot);
            }
            return vessel;
        }

        private static StandingShape Module() =>
            SpawnCollisionDetector.ReadStandingShape(Ship(("module", "0,0,0", "0,0,0,1")), ModuleSize);

        /// <summary>The attitude that lays the ship's x east, its y up and its z north at a spot.</summary>
        private static Quaternion Upright(double lat, double lon)
        {
            Vector3 up = VesselSpawner.GroundNormal(lat, lon, default);
            Vector3 north = Vector3.Cross(new Vector3((float)-Math.Sin(lon * Math.PI / 180), 0f,
                (float)Math.Cos(lon * Math.PI / 180)), up);
            return TrajectoryMath.PureLookRotation(-north, up);
        }

        private static PlacedShape At(StandingShape shape, double east, double north, double alt = 70.0)
        {
            double lat = Lat + north / PerDegree, lon = Lon + east / (PerDegree * Math.Cos(Lat * Math.PI / 180));
            return new PlacedShape { Shape = shape, Rotation = Upright(lat, lon), Lat = lat, Lon = lon, Alt = alt };
        }

        private static bool? Meet(PlacedShape a, PlacedShape b)
        {
            bool? ab = SpawnCollisionDetector.StandingShapesMeet(a, b, R, SpawnCollisionDetector.OwnShapeMarginMeters);
            Assert.Equal(ab, SpawnCollisionDetector.StandingShapesMeet(b, a, R, SpawnCollisionDetector.OwnShapeMarginMeters));
            return ab;
        }

        // ---- the place itself ----

        [Theory]
        [InlineData(6.0, 0.0)]
        [InlineData(0.0, 6.0)]
        [InlineData(3.0, 0.0)]  // half a metre between the walls
        public void TwoModulesNearEachOther_BothComeBackWhereTheyStood(double east, double north)
        {
            PlacedShape own = At(Module(), 0, 0), other = At(Module(), east, north);
            Assert.False(Meet(own, other));

            var by15m = new List<LandedSpot> { new LandedSpot(other.Lat, other.Lon) };
            var byShape = new List<LandedSpot> { new LandedSpot(other.Lat, other.Lon, default, Meet(own, other)) };
            // The 15 m rule, kept for ships of unknown shape, moved it.
            Assert.True(SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(Lat, Lon, by15m, MinSep, R).Nudged);
            var place = VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, byShape, new List<LandedSpot>(), R, default);
            Assert.False(place.Nudged);
            Assert.Equal(Lat, place.Latitude);
            Assert.Equal(Lon, place.Longitude);
            Assert.Contains("own shapes clear by more than 0.25m", VesselSpawner.FormatClearDistance(place));
        }

        [Theory]
        [InlineData(0.0, 0.0)]   // two deliveries to one spot
        [InlineData(2.0, 0.0)]
        [InlineData(2.7, 0.0)]   // 0.2 m between the walls: as good as touching
        public void AShipInTheVeryPlace_SendsItBeside(double east, double north)
        {
            PlacedShape own = At(Module(), 0, 0), other = At(Module(), east, north);
            Assert.True(Meet(own, other));
            var existing = new List<LandedSpot> { new LandedSpot(other.Lat, other.Lon, default, true) };
            var place = VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, existing, new List<LandedSpot>(), R, default);
            Assert.True(place.Nudged && !place.Exhausted && !place.NudgedForSize);
            Assert.True(place.NearestBlockerMeters >= MinSep - 1e-3);
        }

        [Fact]
        public void AShipFarOffByItsRoot_ButReachingIntoThePlace_CountsAsSize()
        {
            var existing = new List<LandedSpot> { new LandedSpot(Lat + 20 / PerDegree, Lon, default, true) };
            var place = SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(Lat, Lon, existing, MinSep, R);
            Assert.True(place.Nudged && place.NudgedForSize);
        }

        [Fact]
        public void AShipOnADeckAboveOrUnderAnArch_IsNotInThePlace()
        {
            Assert.False(Meet(At(Module(), 0, 0), At(Module(), 0, 0, alt: 75.0)));
            Assert.True(Meet(At(Module(), 0, 0), At(Module(), 0, 0, alt: 73.0)));

            // Two legs 8 m apart and a beam over them: the box around it all is full, the gap is free.
            StandingShape arch = SpawnCollisionDetector.ReadStandingShape(Ship(
                ("module", "0,6,0", null), ("module", "-6,0,0", null), ("module", "6,0,0", null)), ModuleSize);
            Assert.False(Meet(At(Module(), 0, 0), At(arch, 0, 0)));
            Assert.True(Meet(At(Module(), 6, 0), At(arch, 0, 0)));
        }

        [Fact]
        public void AnUnknownShapeOrPlaceDecidesNothing()
        {
            Assert.Null(Meet(At(Module(), 0, 0), default));
            Assert.Null(Meet(At(Module(), 0, 0), At(Module(), 0, 0, alt: double.NaN)));
            Assert.Null(SpawnCollisionDetector.ReadStandingShape(null));
            Assert.Null(SpawnCollisionDetector.ReadStandingShape(new ConfigNode("VESSEL")));
        }

        [Fact]
        public void APartIsAsLargeAsItsModel_TurnedAsItSitsOnTheShip()
        {
            float h = (float)Math.Sqrt(0.5);
            string quarter = string.Format(CultureInfo.InvariantCulture, "0,0,{0:R},{0:R}", h); // y onto -x
            StandingShape shape = SpawnCollisionDetector.ReadStandingShape(Ship(
                ("module", "1,2,3", quarter), ("nobody-knows", "0,0,0", null)), ModuleSize);
            Assert.Equal(2, shape.Boxes.Count);
            Assert.Equal(2.0, (double)shape.Boxes[0].HalfExtents.y, 4);
            Vector3 along = TrajectoryMath.PureRotateVector(shape.Boxes[0].Rotation, new Vector3(0, 1, 0));
            Assert.Equal(1.0, (double)Math.Abs(along.x), 3);
            Assert.Equal(1.25, (double)shape.Boxes[1].HalfExtents.x, 4); // the size every unknown part has
            Assert.Contains(logLines, l => l.Contains("ReadStandingShape: 2/2 parts, 1 by their own size"));
        }

        [Fact]
        public void TurnedBoxes_AreAsCloseAsTheirNearestCorners()
        {
            ShapeBox Box(float x, float degrees) => new ShapeBox
            {
                Center = new Vector3(x, 0, 0), HalfExtents = Vector3.one,
                Rotation = TrajectoryMath.PureAngleAxis(degrees, new Vector3(0, 1, 0)),
            };
            Assert.False(SpawnCollisionDetector.BoxesMeet(Box(0, 0), Box(2.2f, 0), 0.1f));
            Assert.True(SpawnCollisionDetector.BoxesMeet(Box(0, 0), Box(2.2f, 45), 0.1f)); // the corner reaches 1.41
            Assert.False(SpawnCollisionDetector.BoxesMeet(Box(0, 0), Box(2.6f, 45), 0.1f));
            // Edge against edge: only the cross of two edges tells them apart.
            var a = new ShapeBox { HalfExtents = new Vector3(5, 0.1f, 0.1f),
                Rotation = TrajectoryMath.PureAngleAxis(45, new Vector3(1, 0, 0)) };
            var b = new ShapeBox { Center = new Vector3(0, 0.4f, 0), HalfExtents = new Vector3(0.1f, 0.1f, 5),
                Rotation = TrajectoryMath.PureAngleAxis(45, new Vector3(0, 0, 1)) };
            Assert.False(SpawnCollisionDetector.BoxesMeet(a, b, 0.05f));
            b.Center = new Vector3(0, 0.25f, 0);
            Assert.True(SpawnCollisionDetector.BoxesMeet(a, b, 0.05f));
        }

        [Theory]
        [InlineData(6.0, false)]
        [InlineData(1.0, true)]
        public void AnUnloadedVesselIsReadPartByPart(double east, bool taken)
        {
            PlacedShape own = At(SpawnCollisionDetector.ReadStandingShape(Ship(("x", "0,0,0", null))), 0, 0);
            PlacedShape at = At(own.Shape, east, 0);
            var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            pps.partName = "x";
            pps.rotation = Quaternion.identity;
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.rotation = at.Rotation;
            pv.protoPartSnapshots = new List<ProtoPartSnapshot> { pps };
            Assert.Equal(taken, VesselSpawner.TakesPlace(own, pv, at.Lat, at.Lon, at.Alt, R));
            Assert.Null(VesselSpawner.TakesPlace(default, pv, at.Lat, at.Lon, at.Alt, R));
            Assert.False(VesselSpawner.TakesPlace(own, pv, at.Lat + 1, at.Lon, at.Alt, R));
        }

        // ---- the spot beside it ----

        private static (double east, double north) Metres(double lat, double lon)
            => ((lon - Lon) * PerDegree * Math.Cos(Lat * Math.PI / 180), (lat - Lat) * PerDegree);

        private static SpawnCollisionDetector.DeOverlapResult Beside(
            Func<double, double, SpawnCollisionDetector.SideSpot> byMetres)
            => VesselSpawner.ResolveLandedDeOverlap(Lat, Lon, new List<LandedSpot> { new LandedSpot(Lat, Lon) },
                new List<LandedSpot>(), R, default,
                (la, lo) => { var m = Metres(la, lo); return byMetres(m.east, m.north); });

        private static SpawnCollisionDetector.SideSpot Spot(double tilt, bool usable = true)
            => new SpawnCollisionDetector.SideSpot { Usable = usable, TiltDegrees = tilt };

        [Fact]
        public void TheNearestLevelSpot_IsTakenBeforeANearerSteepOne()
        {
            Assert.Equal(15.0, Beside((e, n) => Spot(0)).NudgeMeters, 3);
            // A 12 degree slope that levels out 40 m to the north.
            var r = Beside((e, n) => Spot(n > 40 ? 2 : 12));
            Assert.Equal(45.0, r.NudgeMeters, 3);
            Assert.True(Metres(r.Latitude, r.Longitude).north > 40);
            Assert.Equal(2.0, r.TiltDegrees);
        }

        [Fact]
        public void WithoutLevelGroundNearby_TheLeastSteepSpotIsTaken()
        {
            var r = Beside((e, n) => Spot(20 - n / 10)); // 90 m past the first free spot is the limit
            Assert.False(r.Exhausted);
            Assert.InRange(r.NudgeMeters, 104.0, 106.0);
            Assert.True(Metres(r.Latitude, r.Longitude).north > 100);
        }

        [Fact]
        public void ASpotThatCannotHoldTheShip_IsPassedOver_ButTheShipIsNeverLeftOut()
        {
            var r = Beside((e, n) => Spot(0, usable: e < -20)); // water, a building or a loaded ship to the east
            Assert.True(Metres(r.Latitude, r.Longitude).east < -20 && !r.Exhausted);

            var nowhere = Beside((e, n) => Spot(0, usable: false));
            Assert.True(nowhere.Nudged && !nowhere.Exhausted);
            Assert.Equal(15.0, nowhere.NudgeMeters, 3);
        }

        [Fact]
        public void ShipsStillToComeBack_KeepTheirPlaces()
        {
            Recording Rec(string id, double north, Action<Recording> set = null)
            {
                var rec = new Recording
                {
                    RecordingId = id, VesselName = id, TerminalStateValue = TerminalState.Landed,
                    TerminalPosition = new SurfacePosition { body = "Mun", latitude = Lat + north / PerDegree, longitude = Lon },
                };
                set?.Invoke(rec);
                return rec;
            }
            Recording self = Rec("self", 0);
            var places = VesselSpawner.PlacesStillToComeBack(new[]
            {
                self, Rec("module-b", 15), Rec("module-c", 30),
                Rec("back-already", 45, x => x.VesselSpawned = true),
                Rec("lost", 45, x => x.TerminalStateValue = TerminalState.Destroyed),
                Rec("tank", 45, x => x.IsDebris = true),
                Rec("far", 5000),
                Rec("elsewhere", 45, x => x.TerminalPosition = new SurfacePosition { body = "Minmus", latitude = Lat, longitude = Lon }),
            }, self, "Mun", Lat, Lon, R);
            Assert.Equal(2, places.Count);

            var r = VesselSpawner.ResolveLandedDeOverlap(Lat, Lon,
                new List<LandedSpot> { new LandedSpot(Lat, Lon) }, places, R, default);
            Assert.All(places, p => Assert.True(
                SpawnCollisionDetector.SurfaceDistance(r.Latitude, r.Longitude, p.Lat, p.Lon, R) >= MinSep - 1e-3));
        }

        // ---- the ground there ----

        /// <summary>A plane that rises <paramref name="riseEast"/> and <paramref name="riseNorth"/> per metre.</summary>
        private static Func<double, double, double> Slope(double riseEast, double riseNorth, double height = 100)
            => (la, lo) => { var m = Metres(la, lo); return height + m.east * riseEast + m.north * riseNorth; };

        [Fact]
        public void TheLieOfTheGround_IsReadAcrossTheShip()
        {
            GroundLie lie = VesselSpawner.ReadGroundLie(Slope(0.1, -0.2), Lat, Lon, 4.0, R);
            Assert.Equal(0.1, lie.RiseEast, 6);
            Assert.Equal(-0.2, lie.RiseNorth, 6);
            Assert.Equal(Math.Atan(0.2) * 180 / Math.PI, lie.TiltDegrees, 4);
            Assert.Equal(100.0, lie.Height, 6);
            Assert.Equal(100.8, lie.Highest, 4);
            // A ditch under the middle has no slope across, and is not level.
            GroundLie ditch = VesselSpawner.ReadGroundLie(
                (la, lo) => Math.Abs(la - Lat) + Math.Abs(lo - Lon) < 1e-9 ? 99 : 100, Lat, Lon, 4.0, R);
            Assert.Equal(0.0, ditch.RiseEast, 6);
            Assert.True(ditch.TiltDegrees > SpawnCollisionDetector.LevelGroundMaxTiltDegrees);
        }

        [Fact]
        public void AShipFromASlope_IsTurnedUprightOnTheLevelSpotBesideIt()
        {
            GroundLie slope = VesselSpawner.ReadGroundLie(Slope(0.2, 0.1), Lat, Lon, 3, R);
            double toLat = Lat + 30 / PerDegree;
            Quaternion? turn = VesselSpawner.ResolveGroundTurn(Lat, Lon, slope, toLat, Lon, default);
            Assert.True(turn.HasValue);
            Vector3 mast = VesselSpawner.GroundNormal(Lat, Lon, slope); // it stood square on the slope
            Vector3 turned = TrajectoryMath.PureRotateVector(turn.Value, mast);
            Assert.True(Vector3.Dot(turned.normalized, VesselSpawner.GroundNormal(toLat, Lon, default)) > 0.99999f);
            // The slope falls to the south-west, so its normal leans that way.
            Vector3 up = VesselSpawner.GroundNormal(Lat, Lon, default);
            Assert.InRange(Vector3.Dot(mast, up), 0.95f, 0.99f);
            var east = new Vector3((float)-Math.Sin(Lon * Math.PI / 180), 0f, (float)Math.Cos(Lon * Math.PI / 180));
            Assert.InRange(Vector3.Dot(mast, east), -0.3f, -0.1f);

            Assert.Null(VesselSpawner.ResolveGroundTurn(Lat, Lon, slope, Lat, Lon, slope));
            Quaternion recorded = Upright(Lat, Lon);
            Assert.Equal(recorded, VesselSpawner.TurnWithGround(null, recorded));
            Vector3 both = TrajectoryMath.PureRotateVector(VesselSpawner.TurnWithGround(turn, recorded), new Vector3(0, 1, 0));
            Assert.True((both - TrajectoryMath.PureRotateVector(turn.Value,
                TrajectoryMath.PureRotateVector(recorded, new Vector3(0, 1, 0)))).magnitude < 1e-5f);
        }

        [Theory]
        [InlineData(TerminalState.Landed, true, 5.0, 3.0, 4.0, true)]
        [InlineData(TerminalState.Landed, true, 5.0, -1.0, 4.0, false)]   // a lander is not put into the sea
        [InlineData(TerminalState.Landed, true, -20.0, -22.0, -18.0, true)] // it stood on the sea floor, or a floating ship
        [InlineData(TerminalState.Landed, true, -20.0, -2.0, 1.0, false)]
        [InlineData(TerminalState.Landed, false, 5.0, -300.0, -290.0, true)] // the Mun's basins are not water
        [InlineData(TerminalState.Splashed, true, -200.0, -90.0, -80.0, true)]
        [InlineData(TerminalState.Splashed, true, -200.0, -90.0, -0.5, false)] // the shallows are over its keel
        [InlineData(TerminalState.Splashed, true, -200.0, double.NaN, double.NaN, false)]
        public void AShipStaysOnItsSideOfTheShore(
            TerminalState terminal, bool ocean, double stoodOn, double lowest, double highest, bool suits)
        {
            Assert.Equal(suits, VesselSpawner.GroundSuits(terminal, ocean, -1.0,
                new GroundLie { Height = stoodOn }, new GroundLie { Lowest = lowest, Highest = highest }));
        }

        [Fact]
        public void AShipPutBeside_KeepsItsPlaceInTheRecording()
        {
            ConfigNode Snapshot(string lat, string rot)
            {
                ConfigNode node = Ship(("module", "0,0,0", "0,0,0,1"));
                node.AddValue("lat", lat); node.AddValue("lon", "47"); node.AddValue("alt", "80.5");
                if (rot != null) node.AddValue("rot", rot);
                return node;
            }
            foreach (string rot in new[] { "0,0,0,1", null })
            {
                ConfigNode snapshot = Snapshot("12", rot);
                RecordedPlaceValues place = RecordedPlaceValues.Read(snapshot);
                VesselSnapshotOps.OverrideSnapshotPosition(snapshot, 12.5, 47.5, 90.0, 0, "Lander");
                snapshot.SetValue("rot", "0.5,0.5,0.5,0.5", true);
                place.RestoreTo(snapshot, 0, "Lander");
                Assert.Equal("12", snapshot.GetValue("lat"));
                Assert.Equal("47", snapshot.GetValue("lon"));
                Assert.Equal("80.5", snapshot.GetValue("alt"));
                Assert.Equal(rot, snapshot.GetValue("rot"));
                Assert.Single(snapshot.GetNodes("PART"));
            }
            RecordedPlaceValues.Read(null).RestoreTo(null, 0, "none");
        }

        // ---- the wiring ----

        [Theory]
        [InlineData(false, true, true, true, SpawnCollisionDetector.OwnShapeMarginMeters)]
        [InlineData(false, false, true, true, VesselGhoster.SpawnCollisionPadding)]  // not an end on the surface
        [InlineData(false, true, false, true, VesselGhoster.SpawnCollisionPadding)]  // attitude unknown
        [InlineData(false, true, true, false, VesselGhoster.SpawnCollisionPadding)]  // shape unknown
        [InlineData(true, false, true, true, SpawnCollisionDetector.OrbitShapeMarginMeters)]
        [InlineData(true, false, false, true, VesselGhoster.SpawnCollisionPadding)]
        [InlineData(true, false, true, false, VesselGhoster.SpawnCollisionPadding)]
        public void ALoadedShip_IsTestedAgainstTheShipsOwnShape(
            bool byOrbit, bool standing, bool attitude, bool shape, float padding)
        {
            var box = new SpawnBox(new Bounds(Vector3.zero, Vector3.one),
                attitude ? (Quaternion?)Quaternion.identity : null, shape ? Module() : null, byOrbit);
            if (byOrbit)
                Assert.Equal(padding, SpawnCollisionDetector.RecordedSpotMargin(box, VesselGhoster.SpawnCollisionPadding));
            try
            {
                SpawnCollisionDetector.CheckRecordedPlace(default, box, standing, 0u, null, "test", null, double.NaN);
            }
            catch (Exception ex) when (VesselSpawner.IsHeadlessKspAccessFailure(ex) || ex is TypeInitializationException)
            {
                // Physics is not there headless; the line before it names what was asked.
            }
            string line = Assert.Single(logLines, l => l.Contains("CheckOverlapAgainstLoadedVessels: Physics.OverlapBox"));
            Assert.Contains("padding=" + padding.ToString("F1", CultureInfo.InvariantCulture) + "m", line);
            Assert.Equal(padding < 5f, line.Contains("own shape (1 parts)"));
        }

        [Fact]
        public void EverySurfaceSpawnPathAsksForThePlaceFirst()
        {
            string Read(string module, string file) => SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", module, file));
            string eor = Read("Controllers", "VesselSpawner.EndOfRecording.cs");
            string tips = Read("Ghost", "VesselGhoster.cs");
            string beside = Read("Controllers", "VesselSpawner.SpotBeside.cs");
            string ksc = Read("Controllers", "ParsekKSC.cs");
            int Count(string text, string what) => text.Split(new[] { what }, StringSplitOptions.None).Length - 1;
            Assert.Equal(2, Count(eor, "SpawnCollisionDetector.CheckRecordedPlace("));
            // A chain tip and a held ship ask for the place of the loaded and the unloaded ships in one.
            Assert.Equal(2, Count(tips, "VesselSpawner.AskPlace("));
            Assert.Equal(0, Count(tips, "CheckRecordedPlace("));
            string held = Read("Controllers", "VesselSpawner.HeldShipPlace.cs");
            Assert.Equal(1, Count(held, "= NotInTheWay.Without(beside, () => AskPlace(")); // standing
            Assert.Equal(1, Count(held, "= AskPlace(")); // flying
            Assert.Equal(1, Count(beside, "SpawnCollisionDetector.CheckRecordedPlace("));
            Assert.Equal(2, Count(beside, "= ShipsAtPlace("));
            Assert.Equal(1, Count(eor, "ResolveSurfaceSpawnPlace(rec, index, body, rec.VesselSnapshot,"));
            Assert.Equal(1, Count(ksc, "VesselSpawner.ResolveSurfaceSpawnPlace("));
            Assert.Equal(1, Count(eor, "TryResolveSpotForTakenPlace(rec, index, body, spawnBox,"));
            // The turn reaches the snapshot and the direct spawn on both paths.
            Assert.Equal(2, Count(eor, "groundTurn: groundTurn"));
            Assert.Equal(1, Count(eor, "TurnWithGround(groundTurn, preferredSurfaceRelativeRotation)"));
            Assert.Equal(2, Count(ksc, "groundTurn: groundTurn"));
            Assert.Equal(1, Count(eor, "RecordedPlaceValues.Read(rec.VesselSnapshot);"));
            Assert.Equal(1, Count(eor, "recordedPlace.RestoreTo(rec.VesselSnapshot,"));
            // The way back along the track sees the ships that have no colliders too.
            Assert.Equal(1, Count(eor, "SpawnCollisionDetector.IsRecordedPlaceTaken(atLat, atLon,"));
            Assert.Equal(1, Count(tips, "VesselSpawner.TryResolveSpotForTakenPlace(tip, -1, body, spawnBox,"));
            Assert.Equal(1, Count(beside, "shipsNotLoaded: notLoaded, footprint: footprint"));
            // A spot beside is searched with every ship an obstacle again.
            Assert.Contains("GatherExistingLandedVesselPositions(body, 0u, null, lat, lon,", beside);
            Assert.Equal(2, Count(beside, "PlacesStillToComeBack(EffectiveState.ComputeERS(), rec,"));
        }
    }
}
