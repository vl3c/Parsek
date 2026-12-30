using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The height a ship is put at on a spot its spawn walked back to (todos
    /// WALKBACK-SNAPS-TALL-SHIP-DOWN, SPAWN-BOX-IGNORES-ROTATION): the pure rule, the ground ray,
    /// and the real walkback over a ground made of altitudes. The three calls that need a running
    /// game (the terrain height, the ray, the overlap box) are stood in for.
    /// </summary>
    [Collection("Sequential")]
    public class WalkbackSpotHeightTests : IDisposable
    {
        private const string HarmonyOwner = "parsek.tests.walkbackspot";
        private const double MetresPerDegree = 600000.0 * Math.PI / 180.0;
        private readonly List<string> logLines = new List<string>();

        // Altitudes at x metres north of the recorded end: the bare terrain, and every piece of
        // scenery a ray can hit there, highest first.
        private static Func<double, double> terrainAt;
        private static Func<double, double[]> sceneryAt;
        private static double blockedMetres;
        private static List<double> testedAltitudes;

        public WalkbackSpotHeightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static double Metres(double lat) => lat * MetresPerDegree;

        public static IEnumerable<CodeInstruction> DefaultBody(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            // The stock and Unity calls of the original body cannot compile headless.
            if (((MethodInfo)original).ReturnType == typeof(double))
                yield return new CodeInstruction(OpCodes.Ldc_R8, double.NaN);
            yield return new CodeInstruction(OpCodes.Ret);
        }

        public static bool TerrainPrefix(double latitude, bool allowNegative, ref double __result)
        {
            double raw = terrainAt(Metres(latitude));
            __result = allowNegative ? raw : Math.Max(0.0, raw);
            return false;
        }

        public static bool RayPrefix(double lat, double startAlt, double length, ref double __result, ref string colliderInfo)
        {
            colliderInfo = "hit=test";
            __result = sceneryAt(Metres(lat))
                .Where(a => a <= startAlt && a >= startAlt - length).DefaultIfEmpty(double.NaN).First();
            return false;
        }

        public static bool OverlapPrefix(Vector3d spawnWorldPos, double candidateUT,
            ref (bool, float, string, Vessel) __result)
        {
            // The equator meets the prime meridian on the x axis, so north is y.
            testedAltitudes.Add(spawnWorldPos.magnitude - 600000.0);
            __result = (spawnWorldPos.y < blockedMetres, 1f, "Parked", null);
            return false;
        }

        private static T InWorld<T>(Func<double, double> terrain, Func<double, double[]> scenery, bool ocean,
            Func<CelestialBody, T> run)
        {
            terrainAt = terrain;
            sceneryAt = scenery;
            testedAltitudes = new List<double>();
            var harmony = new Harmony(HarmonyOwner);
            Type self = typeof(WalkbackSpotHeightTests);
            try
            {
                harmony.Patch(AccessTools.Method(typeof(CelestialBody), nameof(CelestialBody.TerrainAltitude),
                        new[] { typeof(double), typeof(double), typeof(bool) }),
                    prefix: new HarmonyMethod(self, nameof(TerrainPrefix)));
                harmony.Patch(AccessTools.Method(typeof(VesselSpawner), "CastDownOntoScenery"),
                    prefix: new HarmonyMethod(self, nameof(RayPrefix)),
                    transpiler: new HarmonyMethod(self, nameof(DefaultBody)));
                CelestialBody kerbin = BackgroundRecorderCharacterizationSupport.Alive<CelestialBody>();
                kerbin.bodyName = "Kerbin";
                kerbin.Radius = 600000.0;
                kerbin.ocean = ocean;
                kerbin.BodyFrame.X = new Vector3d(1, 0, 0);
                kerbin.BodyFrame.Y = new Vector3d(0, 1, 0);
                kerbin.BodyFrame.Z = new Vector3d(0, 0, 1);
                return run(kerbin);
            }
            finally
            {
                harmony.UnpatchAll(HarmonyOwner);
            }
        }

        /// <summary>A rocket on its tail: the root is its pod, the lowest part 19 m below, and it
        /// stood with the pod 20 m over the ground it ended on.</summary>
        private static Recording Rocket(double endGround, TerminalState end = TerminalState.Landed)
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (string pos in new[] { "0,0,0", "0,-19,0" })
                snapshot.AddNode("PART").AddValue("position", pos);
            return new Recording
            {
                RecordingId = "walkback-rocket", VesselName = "Rocket", VesselSnapshot = snapshot,
                TerminalStateValue = end, TerrainHeightAtEnd = endGround,
                TerminalPosition = new SurfacePosition { body = "Kerbin", altitude = endGround + 20.0 },
            };
        }

        // Up is +x at the prime meridian, so the nose, +y in the ship's axes, is turned onto it.
        private static readonly Quaternion Upright = TrajectoryMath.PureAngleAxis(-90f, Vector3.forward);

        private static WalkbackSpot AskRule(Recording rec, double recordedAlt, double terrain, double[] scenery, bool ocean = true)
        {
            return InWorld(x => terrain, x => scenery, ocean, body =>
                VesselSpawner.BuildWalkbackAltitudeRule(rec, 3, body, null, "walkback")(0.001, 0.0, recordedAlt, Upright));
        }

        // ---- the pure rule ----

        // Root 20 m over the ground at the end, lowest part 19 m below the root: standing height
        // 20.5, needed 19.5; ground at 100 m.
        [Theory]
        [InlineData(119.5, 119.5, WalkbackSpot.PlacedRecorded)]
        [InlineData(120.0, 120.0, WalkbackSpot.PlacedRecorded)]
        [InlineData(124.5, 124.5, WalkbackSpot.PlacedRecorded)]
        [InlineData(119.4, 120.5, WalkbackSpot.PlacedLifted)]
        [InlineData(101.0, 120.5, WalkbackSpot.PlacedLifted)]
        [InlineData(90.0, 120.5, WalkbackSpot.PlacedLifted)]
        [InlineData(124.6, 120.5, WalkbackSpot.PlacedDown)]
        [InlineData(400.0, 120.5, WalkbackSpot.PlacedDown)]
        public void TallShip_KeepsItsHeight_UnlessItIsInTheGroundOrStillComingDown(
            double recordedAlt, double expected, string placed)
        {
            WalkbackSpot spot = VesselSpawner.ResolveLandedWalkbackSpot(recordedAlt, 100.0, 99.0, true, 20.0, 19.0);
            Assert.Equal(expected, spot.Altitude, 6);
            Assert.Equal(placed, spot.Placed);
            Assert.Equal(100.0, spot.Ground);
            Assert.Equal("collider", spot.GroundSource);
        }

        // catches: a recorded clearance just over the lowest part letting the ship keep a height
        // up to 0.5 m short of what that part needs.
        [Fact]
        public void KeptHeight_NeverPutsTheLowestPartUnderTheGround()
        {
            Assert.Equal(119.7, VesselSpawner.ResolveLandedWalkbackSpot(118.8, 100, 100, false, 19.2, 19.0).Altitude, 6);
            Assert.Equal(119.0, VesselSpawner.ResolveLandedWalkbackSpot(119.0, 100, 100, false, 19.2, 19.0).Altitude, 6);
        }

        [Theory]
        [InlineData(true, 0.0, "sea level", 1.0)]
        [InlineData(false, -80.0, "collider", -79.0)]
        public void GroundUnderTheSea_CountsAsTheSea_OnlyWhereThereIsOne(
            bool ocean, double ground, string source, double expected)
        {
            WalkbackSpot spot = VesselSpawner.ResolveLandedWalkbackSpot(60.0, -80.0, -80.5, ocean, 0.26, 0.0);
            Assert.Equal(ground, spot.Ground);
            Assert.Equal(source, spot.GroundSource);
            Assert.Equal(expected, spot.Altitude, 6);
        }

        // Stock lands a hull that touches the sea floor. Lifted to the surface, it would come
        // back above the craft it walks away from and sink onto it.
        [Theory]
        [InlineData(-40.0, -60.0, 20.0, 19.5, -40.0)]  // a sub at rest, its root under water
        [InlineData(-20.0, -60.0, 20.0, 19.5, -39.5)]  // the same sub still on its way down
        [InlineData(-0.9, -1.5, 0.6, 0.5, -0.9)]      // a rover wading, its root under water
        [InlineData(0.4, -0.8, 1.2, 1.1, 0.4)]        // a rover wading, its root over it
        public void ShipOnTheSeaFloor_StaysOnIt(
            double recordedAlt, double floor, double clearance, double below, double expected)
        {
            WalkbackSpot spot = VesselSpawner.ResolveLandedWalkbackSpot(
                recordedAlt, floor, floor - 0.5, true, clearance, below);
            Assert.Equal(expected, spot.Altitude, 6);
            Assert.Equal(floor, spot.Ground);
        }

        [Theory]
        [InlineData(1.0, 0.0, 100.5, 102.0)]     // a rover: the 2 m floor
        [InlineData(20.0, 19.0, 102.0, 120.5)]   // a rocket: 2 m would bury it
        [InlineData(1.0, 0.0, 119.0, 119.0)]     // on a runway 19 m over the bare terrain: never lowered
        [InlineData(1.0, 0.0, 400.0, 400.0)]
        public void NoColliderHit_OnlyLiftsTheShip(double clearance, double lowest, double recordedAlt, double expected)
        {
            WalkbackSpot spot = VesselSpawner.ResolveLandedWalkbackSpot(recordedAlt, double.NaN, 100.0, true, clearance, lowest);
            Assert.Equal(expected, spot.Altitude, 6);
            Assert.Equal("terrain, no collider hit", spot.GroundSource);
        }

        // ---- a de-overlap nudge ----

        // The nudge goes to 100 m north. Red before the fix: the ship kept its altitude, so 30 m
        // downhill left it 30 m up, and uphill only the root was lifted clear (2 m).
        [Theory]
        [InlineData(100.0, 70.0, 120.0, false, 90.0)]    // downhill, no scenery loaded there
        [InlineData(100.0, 70.0, 120.0, true, 90.0)]     // downhill, loaded: the same height
        [InlineData(100.0, 130.0, 120.0, false, 150.0)]  // uphill: the whole rocket, not its pod
        [InlineData(100.0, 100.0, 120.0, false, 120.0)]  // level ground: nothing moves
        [InlineData(100.0, 100.0, 90.0, false, 120.5)]   // buried: lifted to its standing height
        [InlineData(-200.0, -230.0, -180.0, false, -210.0)] // a basin below the datum
        public void NudgedLandedShip_FollowsTheGround(
            double fromGround, double toGround, double recordedAlt, bool loaded, double expected)
        {
            Recording rec = Rocket(fromGround);
            double toLat = 100.0 / MetresPerDegree;
            double alt = InWorld(x => x < 50.0 ? fromGround : toGround,
                x => loaded ? new[] { toGround } : new double[0], false, body =>
                    VesselSpawner.ReFloorNudgedSurfaceSpawnAltitude(
                        rec, 3, body, 0.0, 0.0, toLat, 0.0, recordedAlt, Upright, "test"));
            Assert.Equal(expected, alt, 6);
        }

        // A Landed ship on a floating one, its root 28 m over the sea, moved aside. Red before the
        // fix: it followed the sea floor, 28 -> -2 over ground 30 m deeper.
        [Theory]
        [InlineData(true, true, -230.0, false, 19.0 + 1.0)]  // its lowest part 1 m over the sea
        [InlineData(true, true, -230.0, true, 19.0 + 1.0)]   // the same with the sea floor loaded
        [InlineData(true, true, 5.0, false, 5.0 + 20.0)]     // onto a shore
        [InlineData(true, false, -230.0, false, -2.0)]       // it stood beside a ship, not on it
        [InlineData(false, true, -230.0, false, -2.0)]       // no sea there
        public void ShipMovedOffAFloatingShip_GoesToTheSeaLevel(
            bool ocean, bool touching, double toGround, bool loaded, double expected)
        {
            Recording rec = Rocket(-200.0);
            SurfacePosition end = rec.TerminalPosition.Value;
            end.altitude = 28.0;
            end.standingShips = new List<StandingShipNote> { new StandingShipNote { body = "Kerbin", touching = touching } };
            rec.TerminalPosition = end;
            double alt = InWorld(x => x < 50.0 ? -200.0 : toGround,
                x => loaded ? new[] { toGround } : new double[0], ocean, body =>
                    VesselSpawner.ReFloorNudgedSurfaceSpawnAltitude(
                        rec, 3, body, 0.0, 0.0, 100.0 / MetresPerDegree, 0.0, 28.0, Upright, "test"));
            Assert.Equal(expected, alt, 6);
        }

        [Theory]
        [InlineData(5.0, 2.0, -8.0, true, 3.0)]     // off the beach: to the sea level, not the sea floor
        [InlineData(5.0, 2.0, -8.0, false, -5.0)]   // no sea there
        [InlineData(-5.0, -8.0, -10.0, true, -7.0)] // parked on the sea floor: stays on it
        [InlineData(5.0, double.NaN, 1.0, true, 5.0)]
        public void ShiftAltitudeWithGround_KeepsTheHeight(double alt, double from, double to, bool ocean, double expected)
            => Assert.Equal(expected, VesselSpawner.ShiftAltitudeWithGround(alt, from, to, ocean), 6);

        // ---- the ground ray ----

        [Theory]
        [InlineData(101.0, 100.0)]
        [InlineData(4000.0, 100.0)]
        [InlineData(95.0, 100.0)]     // recorded below the terrain found now: starts over it
        [InlineData(30.0, -900.0)]
        public void GroundRay_StartsJustAboveTheShip_AndReachesPastTheTerrain(double recordedAlt, double terrain)
        {
            VesselSpawner.ResolveWalkbackGroundRay(recordedAlt, terrain, out double start, out double length);
            Assert.Equal(Math.Max(recordedAlt, terrain) + VesselSpawner.SceneryRayStartAboveMeters, start, 6);
            Assert.Equal(terrain - VesselSpawner.WalkbackRayBelowTerrainMeters, start - length, 6);
        }

        // Stock LayerUtil.DefaultEquivalent is 8519681: layers 0, 17 and 23, the ship parts and
        // kerbals. Layer 15 carries the terrain and the buildings.
        [Fact]
        public void GroundRay_SeesTheTerrainLayer_AndNoShipOrKerbal()
        {
            int mask = (int)typeof(VesselSpawner).GetField("SceneryLayerMask", BindingFlags.NonPublic | BindingFlags.Static)
                .GetRawConstantValue();
            Assert.Equal(0, mask & LayerUtil.DefaultEquivalent);
            Assert.NotEqual(0, mask & 0x8000);
        }

        // ---- the rule the walkbacks ask, with its real reads ----

        [Fact]
        public void Rule_RoofOverTheShip_IsNotTheGround()
        {
            WalkbackSpot spot = AskRule(Rocket(100.0), 120.0, 99.0, new[] { 140.0, 100.0 });
            Assert.Equal(100.0, spot.Ground);
            Assert.Equal(120.0, spot.Altitude);
        }

        [Fact]
        public void Rule_HighOnTheDescent_FindsTheGround_AndStandsTheShipOnItsLowestPart()
        {
            WalkbackSpot spot = AskRule(Rocket(100.0), 3500.0, 99.0, new[] { 100.0 });
            Assert.Equal(120.5, spot.Altitude, 4);
            Assert.Equal(19.0, spot.LowestPartBelowRoot, 4);
            Assert.Equal(99.0, spot.Terrain);
            Assert.Equal(3500.0, spot.RecordedAltitude);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Walkback spot tested for #3 (Rocket) site=walkback: alt=120.50 ground=100.00 (collider)")
                && l.Contains("placed=put down on the ground hit=test"));
        }

        [Fact]
        public void Rule_RecordedClearanceDecidesTheStandingHeight()
        {
            // The same shape, recorded 22 m over its ground: a longer lowest part.
            Recording rec = Rocket(100.0);
            rec.TerrainHeightAtEnd = 98.0;
            Assert.Equal(122.5, AskRule(rec, 3500.0, 99.0, new[] { 100.0 }).Altitude, 4);
            // Nothing recorded: the lowest part 1 m over the ground.
            rec.TerrainHeightAtEnd = double.NaN;
            Assert.Equal(120.0, AskRule(rec, 3500.0, 99.0, new[] { 100.0 }).Altitude, 4);
        }

        [Fact]
        public void Rule_OverTheSea_UsesTheSea_NotItsFloor()
        {
            Assert.Equal(20.5, AskRule(Rocket(100.0), 300.0, -400.0, new[] { -400.0 }).Altitude, 4);
            Assert.Equal(-379.5, AskRule(Rocket(100.0), 300.0, -400.0, new[] { -400.0 }, ocean: false).Altitude, 4);
        }

        [Fact]
        public void Rule_SplashedAndUnsettledEnds_KeepTheirOwnRules()
        {
            WalkbackSpot sea = AskRule(Rocket(0.0, TerminalState.Splashed), 12.0, -400.0, new[] { -400.0 });
            Assert.Equal(0.0, sea.Altitude);
            Assert.Equal(-400.0, sea.Ground);
            Assert.Equal("sea floor", sea.GroundSource);
            WalkbackSpot other = AskRule(Rocket(0.0, TerminalState.Orbiting), 12.0, 100.0, new[] { 100.0 });
            Assert.Equal(12.0, other.Altitude);
            Assert.True(double.IsNaN(other.Ground));
        }

        // ---- the whole end-of-recording walkback ----

        [Fact]
        public void EndOfRecordingWalkback_LogsTheGroundAtTheChosenSpot_AndPutsTheShipOnIt()
        {
            // Down a diagonal onto a craft at x = 0, over ground that falls 1 m in 10.
            Recording rec = Rocket(100.0);
            for (int i = 0; i <= 10; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = i, bodyName = "Kerbin", latitude = (10 - i) * 10.0 / MetresPerDegree,
                    altitude = 120.0 + (10 - i) * 10.0, rotation = Quaternion.identity,
                });
            blockedMetres = 40.0;
            Func<double, double> ground = x => 100.0 - x / 10.0;
            var overlap = AccessTools.Method(typeof(SpawnCollisionDetector),
                nameof(SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels));

            var walked = InWorld(x => ground(x) - 1.0, x => new[] { ground(x) }, true, body =>
            {
                var harmony = new Harmony(HarmonyOwner);
                harmony.Patch(overlap, prefix: new HarmonyMethod(typeof(WalkbackSpotHeightTests), nameof(OverlapPrefix)),
                    transpiler: new HarmonyMethod(typeof(WalkbackSpotHeightTests), nameof(OverlapBody)));
                bool found = VesselSpawner.TryWalkbackForEndOfRecordingSpawn(rec, 3,
                    new SpawnBox(new Bounds(Vector3.zero, Vector3.one), Upright), body,
                    out double lat, out _, out double alt);
                return (found, x: Metres(lat), alt);
            });

            Assert.True(walked.found);
            Assert.InRange(walked.x, 40.0, 42.0);
            Assert.Equal(ground(walked.x) + 20.5, walked.alt, 3);
            Assert.Equal(walked.alt, testedAltitudes[testedAltitudes.Count - 1], 1);
            string line = Assert.Single(logLines.FindAll(l => l.Contains("Walkback spot chosen for #3 (Rocket) site=walkback")));
            Assert.Contains(string.Format(CultureInfo.InvariantCulture,
                "alt={0:F2} ground={1:F2} (collider) rootAboveGround=20.50 lowestPartAlt={2:F2} lowestPartAboveGround=1.50",
                walked.alt, ground(walked.x), walked.alt - 19.0), line);
        }

        public static IEnumerable<CodeInstruction> OverlapBody(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            LocalBuilder result = generator.DeclareLocal(((MethodInfo)original).ReturnType);
            yield return new CodeInstruction(OpCodes.Ldloc, result);
            yield return new CodeInstruction(OpCodes.Ret);
        }
    }
}
