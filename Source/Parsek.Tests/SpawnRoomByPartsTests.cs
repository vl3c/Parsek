using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that becomes real beside the player leaves them where they are while there is air between
    /// the real parts, its open panels included, and the spawn check agrees with what the click decided
    /// (todo WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION).
    /// </summary>
    [Collection("Sequential")]
    public class SpawnRoomByPartsTests : IDisposable
    {
        private static readonly Vector3 Track = new Vector3(0f, 0f, 1f);

        public SpawnRoomByPartsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static PartCube Cube(string name, Vector3 center, Vector3 size, float weight = 1f)
            => new PartCube { Name = name, Center = center, Size = size, Weight = weight };

        // A 2.5 m module, 4 m long along z; a fixed panel that opens to 1 m x 12 m x 3 m along +y; and a
        // panel that follows the Sun, 0.2 m x 10 m x 3 m along +y, turning about y.
        private static List<PartCube> Cubes(string name)
        {
            switch (name)
            {
                case "module":
                    return new List<PartCube> { Cube("Default", Vector3.zero, new Vector3(2.5f, 2.5f, 4f)) };
                case "panel":
                    return new List<PartCube>
                    {
                        Cube("RETRACTED", new Vector3(0f, 0.5f, 0f), Vector3.one),
                        Cube("EXTENDED_A", new Vector3(0f, 6f, 0f), new Vector3(1f, 12f, 3f)),
                    };
                case "tracker":
                    return new List<PartCube>
                    {
                        Cube("RETRACTED", new Vector3(0f, 0.5f, 0f), Vector3.one),
                        Cube("EXTENDED_A", new Vector3(0f, 5f, 0f), new Vector3(0.2f, 10f, 3f)),
                        Cube("EXTENDED_B", new Vector3(0f, 5f, 0f), new Vector3(3f, 10f, 0.2f)),
                    };
                default:
                    return null;
            }
        }

        private static ConfigNode Ship(params (string name, string pos, string deploy)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", p.name);
                part.AddValue("position", p.pos);
                part.AddValue("rotation", "0,0,0,1");
                if (p.deploy != null)
                    Module(part, "ModuleDeployableSolarPanel", "deployState", p.deploy);
            }
            return vessel;
        }

        private static ConfigNode Module(ConfigNode part, string name, string key, string value)
        {
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", name);
            module.AddValue(key, value);
            return module;
        }

        private static StandingShape Shape(ConfigNode ship) => SpawnCollisionDetector.ReadOrbitShape(ship, Cubes);

        // Two arms of modules 20 m apart, joined 30 m ahead: the middle of the ship is open.
        private static StandingShape TwoArms() => Shape(Ship(
            ("module", "10,0,0", null), ("module", "-10,0,0", null), ("module", "0,0,30", null)));

        private static SpawnRoomCheck Check(StandingShape station, params Vector3[] players)
        {
            var members = players.Select((at, i) => new SpawnRoomMember
            {
                Offset = new Vector3d(at.x, at.z, at.y),
                HalfExtent = 3.0,
                Name = "M" + i,
                Boxes = SpawnRoomCheck.Place(Shape(Ship(("module", "0,0,0", null))), Quaternion.identity, at),
            }).ToList();
            return new SpawnRoomCheck(members, 32.0, 5f,
                SpawnRoomCheck.Place(station, Quaternion.identity, Vector3.zero), Track);
        }

        // The spawn check, as Physics.OverlapBox runs it: each of the ship's boxes grown by the margin
        // against the player's.
        private static bool SpawnCheckMoves(StandingShape station, Vector3 player)
        {
            ShapeBox own = SpawnRoomCheck.Place(Shape(Ship(("module", "0,0,0", null))), Quaternion.identity, player)[0];
            return station.Boxes.Any(b => SpawnCollisionDetector.BoxesMeet(new ShapeBox
            {
                Center = b.Center,
                Rotation = b.Rotation,
                HalfExtents = b.HalfExtents + Vector3.one * SpawnCollisionDetector.OrbitShapeMarginMeters,
            }, own, 0f));
        }

        private static void StaysClear(StandingShape station, Vector3 player)
        {
            SlideResult slide = Check(station, player).Slide(player.z);
            Assert.True(slide.Cleared);
            Assert.Equal(0.0, slide.ShiftMeters);
            Assert.False(SpawnCheckMoves(station, player));
        }

        private static double Moves(StandingShape station, Vector3 player)
        {
            SlideResult slide = Check(station, player).Slide(player.z);
            Assert.True(slide.Cleared);
            Assert.NotEqual(0.0, slide.ShiftMeters);
            Assert.False(SpawnCheckMoves(station, player + Track * (float)slide.ShiftMeters));
            return slide.ShiftMeters;
        }

        // ---- the two halves of the move ----

        /// <summary>The slide for ships whose parts are not known: one cube each.</summary>
        internal static SlideResult CubeSlide(
            double spawnHalfExtent, IList<SpawnRoomMember> members, double alongTrackOffset, float padding)
            => new SpawnRoomCheck(members, spawnHalfExtent, padding, null, Vector3.right).Slide(alongTrackOffset);

        // catches: the cube around the whole station, which moved this player 40 m.
        [Fact]
        public void BetweenTwoArms_ThePlayerStaysAndSoDoesTheStation()
        {
            StandingShape station = TwoArms();
            var inTheMiddle = new Vector3(0f, 0f, -1f);
            StaysClear(station, inTheMiddle);

            var cubes = new List<SpawnRoomMember> { new SpawnRoomMember { Offset = new Vector3d(0, -1, 0), HalfExtent = 3.0 } };
            Assert.True(Math.Abs(CubeSlide(32.0, cubes, -1.0, 5f).ShiftMeters) > 40.0);
        }

        [Fact]
        public void InsideAnArm_ThePlayerMovesJustClearOfIt()
        {
            // 4 m of wall against wall, 2 m of air and 3 m more, less the 1 m they are apart, in 1 m steps.
            double shift = Moves(TwoArms(), new Vector3(10f, 0f, -1f));
            Assert.Equal(-9.0, shift);
        }

        [Fact]
        public void TheWholeGroupMovesTogether_UntilTheLastOneIsClear()
        {
            SpawnRoomCheck check = Check(TwoArms(), new Vector3(0f, 0f, -1f), new Vector3(10f, 0f, 3f));
            Assert.True(check.Overlaps(0.0, out string first));
            Assert.Equal("M1", first);
            SlideResult slide = check.Slide(-1.0);
            Assert.True(slide.Cleared);
            Assert.Equal(-13.0, slide.ShiftMeters);
            Assert.False(check.Overlaps(slide.ShiftMeters, out _));
        }

        // catches: a panel read at its folded size, so the two ships overlap.
        [Theory]
        [InlineData("EXTENDED", true)]
        [InlineData("EXTENDING", true)]
        [InlineData("RETRACTING", true)]
        [InlineData("RETRACTED", false)]
        [InlineData("BROKEN", false)]
        public void InFrontOfAPanel_OnlyAnOpenOneMovesThePlayer(string state, bool moves)
        {
            StandingShape station = Shape(Ship(("module", "0,0,0", null), ("panel", "0,1.25,0", state)));
            var atThePanel = new Vector3(0f, 9f, -1f);
            if (moves)
                Moves(station, atThePanel);
            else
                StaysClear(station, atThePanel);
        }

        // catches: a panel that follows the Sun taken only as it stood in one of its two cubes.
        [Fact]
        public void APanelThatFollowsTheSun_TakesItsWholeTurn()
        {
            StandingShape station = Shape(Ship(("tracker", "0,0,0", "EXTENDED")));
            ShapeBox panel = Assert.Single(station.Boxes);
            float radius = (float)Math.Sqrt(1.5 * 1.5 + 0.1 * 0.1);
            Assert.Equal(radius, panel.HalfExtents.x, 1e-3f);
            Assert.Equal(5f, panel.HalfExtents.y, 1e-3f);
            Assert.Equal(radius, panel.HalfExtents.z, 1e-3f);
            Assert.Equal(5f, panel.Center.y, 1e-3f);
        }

        [Fact]
        public void APanelTurningOffItsMiddle_IsCoveredAtEveryAngle()
        {
            // The blade is 2 m x 6 m and hangs 2 m beside the axis, which stands at x = 1, z = 0.
            var pivot = new Vector2(1f, 0f);
            PartCube a = Cube("EXTENDED_A", new Vector3(1f, 3f, 2f), new Vector3(6f, 1f, 2f));
            PartCube b = Cube("EXTENDED_B", new Vector3(3f, 3f, 0f), new Vector3(2f, 1f, 6f));
            GhostPlaybackLogic.GhostSplashBox box = SpawnCollisionDetector.BoxOfCubes(new List<PartCube> { a, b });
            Assert.True(box.found);
            for (int degrees = 0; degrees < 360; degrees += 15)
                foreach (float x in new[] { -3f, 3f })
                    foreach (float z in new[] { 1f, 3f })
                    {
                        double t = degrees * Math.PI / 180.0;
                        double px = pivot.x + x * Math.Cos(t) + z * Math.Sin(t);
                        double pz = pivot.y - x * Math.Sin(t) + z * Math.Cos(t);
                        Assert.InRange(px, box.center.x - box.size.x / 2 - 1e-3, box.center.x + box.size.x / 2 + 1e-3);
                        Assert.InRange(pz, box.center.z - box.size.z / 2 - 1e-3, box.center.z + box.size.z / 2 + 1e-3);
                    }
        }

        // The click leaves 2 m and the spawn check asks for 1 m: the player a hair outside the click's
        // limit is never one the spawn moves the station for.
        [Fact]
        public void WhatTheClickLeavesAlone_TheSpawnCheckLeavesAloneToo()
        {
            StandingShape station = Shape(Ship(
                ("module", "0,0,0", null), ("module", "0,4,0", null), ("panel", "0,-1.25,0", "EXTENDED")));
            int left = 0;
            for (float x = 0f; x <= 9f; x += 0.5f)
                for (float y = -4f; y <= 20f; y += 0.5f)
                    for (float z = -8f; z <= 0f; z += 0.5f)
                    {
                        var player = new Vector3(x, y, z);
                        if (Check(station, player).Overlaps(0.0, out _))
                            continue;
                        left++;
                        Assert.False(SpawnCheckMoves(station, player));
                    }
            Assert.True(left > 1000);
            Assert.True(SpawnRoomCheck.ShapeMarginMeters
                > Math.Sqrt(3.0) * SpawnCollisionDetector.OrbitShapeMarginMeters);
        }

        // ---- unknown parts ----

        [Fact]
        public void WithoutPartsOnEitherSide_TheLargeCubesAndTheirFiveMetresStay()
        {
            var member = new SpawnRoomMember { Offset = new Vector3d(0.0, -6.0, 0.0), HalfExtent = 8.0, Name = "K" };
            var members = new List<SpawnRoomMember> { member };
            SlideResult cubes = CubeSlide(1.5, members, -6.0, 5f);
            List<ShapeBox> station = SpawnRoomCheck.Place(TwoArms(), Quaternion.identity, Vector3.zero);
            var noMember = new SpawnRoomCheck(members, 1.5, 5f, station, Track);
            Assert.False(noMember.ByParts);
            Assert.Equal(cubes.ShiftMeters, noMember.Slide(-6.0).ShiftMeters);

            member.Boxes = SpawnRoomCheck.Place(Shape(Ship(("module", "0,0,0", null))), Quaternion.identity, Vector3.zero);
            var noStation = new SpawnRoomCheck(new List<SpawnRoomMember> { member }, 1.5, 5f, null, Track);
            Assert.False(noStation.ByParts);
            Assert.Equal(cubes.ShiftMeters, noStation.Slide(-6.0).ShiftMeters);
            Assert.Null(SpawnCollisionDetector.ReadOrbitShape(null));
            Assert.Null(SpawnCollisionDetector.ReadOrbitShape(new ConfigNode("VESSEL")));
        }

        // ---- the shape of a ship an orbit places ----

        [Fact]
        public void TheOrbitShapeIsAboutTheCentreOfMass_AndTheSpawnBoxCarriesIt()
        {
            ConfigNode ship = Ship(("module", "0,0,0", null), ("module", "0,0,10", null));
            ship.AddValue("CoM", "0,0,5");
            StandingShape shape = Shape(ship);
            Assert.Equal(new[] { -5f, 5f }, shape.Boxes.Select(b => b.Center.z));
            Assert.Equal(5.0 + Math.Sqrt(1.25 * 1.25 * 2 + 4.0), shape.Reach, 3);

            SpawnBox orbit = SpawnCollisionDetector.BuildSpawnBox(ship, Quaternion.identity, placedByOrbit: true);
            Assert.True(orbit.OrbitShapeKnown);
            Assert.Equal(-5f, orbit.Shape.Boxes[0].Center.z);
            Assert.False(SpawnCollisionDetector.BuildSpawnBox(ship, null, placedByOrbit: true).OrbitShapeKnown);
            Assert.False(SpawnCollisionDetector.BuildSpawnBox(ship, Quaternion.identity, placedByOrbit: false).OrbitShapeKnown);
        }

        [Fact]
        public void AClosedFairingCountsAndAJettisonedOneDoesNot()
        {
            foreach (bool gone in new[] { false, true })
            {
                ConfigNode ship = Ship(("module", "0,0,0", null));
                ConfigNode fairing = Module(ship.GetNode("PART"), "ModuleProceduralFairing", "fsm",
                    gone ? "st_flight_deployed" : "st_idle");
                foreach ((string h, string r) in new[] { ("0", "1.25"), ("2", "3"), ("8", "0.5") })
                {
                    ConfigNode x = fairing.AddNode("XSECTION");
                    x.AddValue("h", h);
                    x.AddValue("r", r);
                }
                StandingShape shape = Shape(ship);
                Assert.Equal(gone ? 1 : 2, shape.Boxes.Count);
                if (gone) continue;
                Assert.Equal(new Vector3(0f, 4f, 0f), shape.Boxes[1].Center);
                Assert.Equal(new Vector3(3f, 4f, 3f), shape.Boxes[1].HalfExtents);
            }
        }

        [Theory]
        [InlineData("ModuleParachute", "persistentState", "STOWED", "PACKED")]
        [InlineData("ModuleParachute", "persistentState", "ACTIVE", "PACKED")]
        [InlineData("ModuleParachute", "persistentState", "DEPLOYED", "PACKED,SEMIDEPLOYED,DEPLOYED")]
        [InlineData("ModuleAnimateGeneric", "animTime", "0", "B")]
        [InlineData("ModuleAnimateGeneric", "animTime", "1", "A")]
        [InlineData("ModuleAnimateGeneric", "animTime", "0.4", "A,B")]
        [InlineData("SomeModdedThing", "state", "open", "A,B")]
        public void ASavedStateLeavesOutTheCubesThePartIsNotIn(string module, string key, string value, string expected)
        {
            string[] names = module == "ModuleParachute"
                ? new[] { "PACKED", "SEMIDEPLOYED", "DEPLOYED" } : new[] { "A", "B" };
            var part = new ConfigNode("PART");
            Module(part, module, key, value);
            List<PartCube> cubes = names.Select(n => Cube(n, Vector3.zero, Vector3.one)).ToList();
            Assert.Equal(expected, string.Join(",", SpawnCollisionDetector.ShownCubes(part, cubes).Select(c => c.Name)));
            if (module != "ModuleAnimateGeneric") return;
            // Two animations in one part: the cubes do not say whose they are.
            Module(part, module, key, value);
            Assert.Equal(2, SpawnCollisionDetector.ShownCubes(part, cubes).Count);
        }

        [Fact]
        public void ALivePartShowsTheStatesItHasWeightIn_AndAnOpenPanelItsWholeTurn()
        {
            List<PartCube> cubes = Cubes("tracker");
            PartCube retracted = cubes[0], a = cubes[1], b = cubes[2];
            b.Weight = 0f;
            retracted.Weight = 0f;
            Assert.Equal(new[] { "EXTENDED_A", "EXTENDED_B" }, SpawnCollisionDetector.ShownCubes(
                new List<PartCube> { retracted, a, b }).Select(c => c.Name));
            retracted.Weight = 1f;
            a.Weight = 0f;
            Assert.Equal("RETRACTED", Assert.Single(SpawnCollisionDetector.ShownCubes(
                new List<PartCube> { retracted, a, b })).Name);
            retracted.Weight = 0f;
            Assert.Equal(3, SpawnCollisionDetector.ShownCubes(new List<PartCube> { retracted, a, b }).Count);
            Assert.Null(SpawnCollisionDetector.ShownCubes(null));
            Assert.False(SpawnCollisionDetector.BoxOfCubes(null).found);
        }

        // ---- the attitude at the spawn ----

        // catches: the station turned the wrong way while the warp passes, with its arms where the
        // player was told there is air. Against stock's own body rotation (CelestialBody.CBUpdate).
        [Theory]
        [InlineData(0.0, 5400.0)]
        [InlineData(1234.5, 9000.0)]
        [InlineData(1234.5, 21549.425)]
        public void TheStationStandsAsTheBodyWillHaveTurnedUnderIt(double now, double ahead)
        {
            const double period = 21549.425;
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            kerbin.rotationPeriod = period;
            kerbin.rotates = true;
            Quaternion overTheBody = TrajectoryMath.PureNormalize(new Quaternion(0.3f, -0.4f, 0.5f, 0.7f));
            Quaternion ours = SpawnRoomCheck.AttitudeAhead(StockBodyRotation(now, period), overTheBody, ahead, kerbin);
            Quaternion stock = TrajectoryMath.PureMultiply(StockBodyRotation(now + ahead, period), overTheBody);
            foreach (Vector3 axis in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) })
                Assert.True((TrajectoryMath.PureRotateVector(ours, axis)
                    - TrajectoryMath.PureRotateVector(stock, axis)).magnitude < 1e-3f);
        }

        // catches: one of the ships left standing as at the click, or put beside the station in other
        // axes. A quarter of an orbit and of a turn of the body pass, so any of it moves an arm by metres.
        [Fact]
        public void BothShipsStandAsTheyWillAtTheSpawn()
        {
            const double period = 21549.425, click = 1000.0, spawn = click + period / 4.0;
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            kerbin.rotationPeriod = period;
            kerbin.rotates = true;
            // Zup, x and y in the plane of the orbit; the world has y and z the other way round.
            var stand = new SpawnRoomCheck.Stand(
                new Vector3d(700000, 0, 0), new Vector3d(0, 2200, 0), click,
                new Vector3d(0, 700000, 0), new Vector3d(-2200, 0, 0), spawn);
            Near(new Vector3(-1f, 0f, 0f), stand.AlongTrack);

            // An arm 10 m out from the middle, away from the planet at the click; the ship 14 m ahead of the
            // station, 5 m above it and 3 m to the side.
            var arm = new StandingShape();
            arm.Boxes.Add(new ShapeBox
            {
                Center = new Vector3(10f, 0f, 0f), HalfExtents = Vector3.one, Rotation = Quaternion.identity,
            });
            Near(new Vector3(-14f, 3f, 15f), stand.Member(arm, Quaternion.identity, new Vector3d(5, 14, 3))[0].Center);

            Quaternion overTheBody = TrajectoryMath.PureNormalize(new Quaternion(0.3f, -0.4f, 0.5f, 0.7f));
            Near(TrajectoryMath.PureRotateVector(
                    TrajectoryMath.PureMultiply(StockBodyRotation(spawn, period), overTheBody), new Vector3(10f, 0f, 0f)),
                stand.Station(arm, StockBodyRotation(click, period), overTheBody, kerbin)[0].Center);
        }

        private static void Near(Vector3 expected, Vector3 actual) => Assert.True(
            (expected - actual).magnitude < 0.02f, "expected " + expected + ", was " + actual);

        // CBUpdate: PlanetaryFrame(0, 90, angle).Rotation.swizzle, whose frame has its x axis at the
        // body's prime meridian: in Unity's axes that is a turn of -angle about the pole.
        private static Quaternion StockBodyRotation(double ut, double period)
        {
            var frame = new Planetarium.CelestialFrame();
            Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, 360.0 * ut / period % 360.0, ref frame);
            return (Quaternion)frame.Rotation.swizzle;
        }

        [Fact]
        public void TheLogLineTellsHowTheRoomWasTested()
        {
            var slide = new SlideResult { Cleared = true, ShiftMeters = -4.0, StepsTried = 2 };
            Assert.EndsWith("padding=2.0m firstOverlap=K by=parts stationParts=12",
                TimeJumpPlacement.FormatSpawnRoomLine("r", slide, 1, 30.0, 2f, "K", 12));
            Assert.EndsWith("padding=5.0m firstOverlap=K by=cube",
                TimeJumpPlacement.FormatSpawnRoomLine("r", slide, 1, 30.0, 5f, "K"));
        }

        // ---- a ship that is not loaded ----

        private static UnloadedShip NotLoaded(ConfigNode ship, Vector3d at, Quaternion attitude)
            => SpawnCollisionDetector.MeasureUnloadedShip(ship, false, at, attitude, "Other", 7u, null, Cubes);

        // A module with its attitude known, put where its orbit has it.
        private static bool Meets(UnloadedShip other, Vector3d at, Quaternion? attitude = null)
        {
            var box = new SpawnBox(new Bounds(Vector3.zero, new Vector3(2.5f, 2.5f, 4f)), attitude ?? Quaternion.identity,
                Shape(Ship(("module", "0,0,0", null))), placedByOrbit: true);
            return SpawnCollisionDetector.TryHitUnloadedShip(new List<UnloadedShip> { other }, at,
                SpawnCollisionDetector.ReachOf(box), SpawnCollisionDetector.RecordedSpotMargin(box, 5f),
                out _, out _, SpawnCollisionDetector.BoxesAbout(box));
        }

        // catches: two ships that had just undocked put metres apart when the first is not loaded, because
        // only its size was known.
        [Fact]
        public void TwoShipsThatHadJustUndocked_ComeBackWhereTheyWere()
        {
            var place = new Vector3d(700000, 1000, -5000);
            UnloadedShip first = NotLoaded(Ship(("module", "0,0,0", null)), place, Quaternion.identity);
            Assert.False(Meets(first, place + new Vector3d(0, 0, 5.5)));   // 1.5 m of air between the two ends
            Assert.True(Meets(first, place + new Vector3d(0, 0, 4.5)));    // half a metre
            Assert.True(Meets(first, place));
            first.Boxes = null;                                            // its size alone
            Assert.True(Meets(first, place + new Vector3d(0, 0, 5.5)));
        }

        [Fact]
        public void AShipThatIsNotLoaded_IsMetByItsOpenPanel_AtItsAttitude()
        {
            ConfigNode Station(string deploy) => Ship(("module", "0,0,0", null), ("panel", "0,1.25,0", deploy));
            var at = new Vector3d(0, 9, 0);
            Assert.True(Meets(NotLoaded(Station("EXTENDED"), Vector3d.zero, Quaternion.identity), at));
            Assert.False(Meets(NotLoaded(Station("RETRACTED"), Vector3d.zero, Quaternion.identity), at));
            // Turned by half a turn the panel points the other way.
            UnloadedShip turned = NotLoaded(Station("EXTENDED"), Vector3d.zero, new Quaternion(0f, 0f, 1f, 0f));
            Assert.False(Meets(turned, at));
            Assert.True(Meets(turned, -at));
            // No attitude: the ball that holds the open panel.
            UnloadedShip unknown = NotLoaded(Station("EXTENDED"), Vector3d.zero, default(Quaternion));
            Assert.Null(unknown.Boxes);
            Assert.True(Meets(unknown, at) && Meets(unknown, -at));
        }

        // The orbit carries the centre of mass, and the parts are saved about the root part.
        [Fact]
        public void AShipThatIsNotLoaded_IsMeasuredAboutItsCentreOfMass()
        {
            ConfigNode ship = Ship(("module", "0,0,0", null), ("module", "0,0,20", null));
            ship.AddValue("CoM", "0,0,10");
            UnloadedShip other = NotLoaded(ship, Vector3d.zero, Quaternion.identity);
            Assert.InRange(other.Radius, 12.0, 13.0);
            Assert.True(Meets(other, new Vector3d(0, 0, -10)) && Meets(other, new Vector3d(0, 0, 10)));
            Assert.False(Meets(other, Vector3d.zero));
            Assert.Equal(SpawnCollisionDetector.UnknownShipRadiusMeters,
                NotLoaded(new ConfigNode("VESSEL"), Vector3d.zero, Quaternion.identity).Radius);
        }

        // ---- wiring ----

        [Fact]
        public void Wiring_BothEndsReadTheSameShapeAndAttitude()
        {
            string click = SourceScanText.ReadCode(ParsekPath("Controllers", "TimeJumpManager.Placement.cs"));
            Assert.Contains("SpawnCollisionDetector.ReadOrbitShape(rec.VesselSnapshot)", click);
            Assert.Contains("VesselSpawner.ResolveSurfaceRelativeSpawnRotation(", click);
            Assert.Contains("stand.Member(SpawnCollisionDetector.ReadLiveShape(v), v.transform.rotation, m.Offset)", click);
            Assert.Contains("new SpawnRoomCheck.Stand(rRef0, vRef0, t0, rRef1, vRef1, t1)", click);
            string box = SourceScanText.ReadCode(ParsekPath("Ghost", "SpawnCollisionDetector.SpawnBox.cs"));
            Assert.Contains("placedByOrbit ? ReadOrbitShape(vesselSnapshot) : ReadStandingShape(vesselSnapshot)", box);
            string clearance = SourceScanText.ReadCode(ParsekPath("Ghost", "SpawnCollisionDetector.OrbitClearance.cs"));
            Assert.Equal(3, clearance.Split(new[] { "= CheckOverlapOffTheGround(" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("byOwnShape: spawnBox.OrbitShapeKnown",
                SourceScanText.ReadCode(ParsekPath("Ghost", "SpawnCollisionDetector.UnloadedShips.cs")));
            Assert.Contains("clear.WorldPos, spawnBox, RecordedSpotMargin(spawnBox, padding), exemptVesselPid", clearance);
            Assert.Contains("? PartCollidersInShape(spawnPos, spawnBox, padding)", clearance);
        }

        private static string ParsekPath(string folder, string file) => System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", folder, file);
    }
}
