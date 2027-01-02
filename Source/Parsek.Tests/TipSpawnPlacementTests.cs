using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Where an end-of-recording ("tip") vessel is placed: the collision walkback reads only
    /// points that place on the spawn body (never a Relative-section anchor offset as
    /// lat/lon), a Splashed spawn keeps its recorded depth on every path (never into the sea
    /// floor; owner ruling 2026-11-17), a sea spawn is
    /// seen as over water, and a chain tip follows the end-of-recording rules for dead
    /// crew and for where an orbital tip is collision-checked.
    /// </summary>
    [Collection("Sequential")]
    public class TipSpawnPlacementTests : IDisposable
    {
        private const double R = 600000.0;
        private readonly List<string> logLines = new List<string>();

        public TipSpawnPlacementTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            SpawnWarpOutcomeWatch.ClearAbandonNote("tip-dead-crew");
            SpawnWarpOutcomeWatch.ClearAbandonNote("tip-eva");
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Vector3d ToWorld(double lat, double lon, double alt)
        {
            double la = lat * Math.PI / 180.0, lo = lon * Math.PI / 180.0, r = R + alt;
            return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Sin(la), r * Math.Cos(la) * Math.Sin(lo));
        }

        private static TrajectoryPoint Pt(double ut, double lat, double lon, double alt, string body = "Kerbin")
        {
            return new TrajectoryPoint { ut = ut, bodyName = body, latitude = lat, longitude = lon, altitude = alt };
        }

        // A lander that approached a base inside a RELATIVE section (anchor-local metre
        // offsets in the lat/lon/alt fields) and landed: the recorder leaves Relative on
        // landing, so the last points are body-fixed surface points.
        private static (List<TrajectoryPoint> points, List<TrackSection> sections) LanderNearBase(
            bool withShadow)
        {
            var rel0 = Pt(100, 12.0, -35.0, 8.0);
            var rel1 = Pt(101, 11.5, -34.0, 4.0);
            var surface = new List<TrajectoryPoint>
            {
                Pt(102, -0.09720, -74.55700, 70.0),
                Pt(103, -0.09722, -74.55705, 70.0),
                Pt(104, -0.09724, -74.55710, 70.0),
            };
            var relative = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100,
                endUT = 101,
                frames = new List<TrajectoryPoint> { rel0, rel1 },
                bodyFixedFrames = withShadow
                    ? new List<TrajectoryPoint>
                    {
                        // ~110 m and ~55 m north of the landing site
                        Pt(100, -0.08724, -74.55700, 90.0),
                        Pt(101, -0.09224, -74.55700, 80.0),
                    }
                    : null,
            };
            var absolute = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 102,
                endUT = 104,
                frames = new List<TrajectoryPoint>(surface),
            };
            var points = new List<TrajectoryPoint> { rel0, rel1 };
            points.AddRange(surface);
            return (points, new List<TrackSection> { relative, absolute });
        }

        // ---- G: the walkback never reads a Relative anchor offset as lat/lon ----

        [Fact]
        public void Walkback_RelativeOffsetsWithoutShadow_AreNotWalkedInto()
        {
            var (points, sections) = LanderNearBase(withShadow: false);
            Vector3d end = ToWorld(points[4].latitude, points[4].longitude, points[4].altitude);
            Func<Vector3d, bool> overlaps = p => (p - end).magnitude < 30.0;

            List<TrajectoryPoint> walkable = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                points, sections, "Kerbin", "test");
            var result = SpawnCollisionDetector.WalkbackAlongTrajectorySubdivided(
                walkable, R, SpawnCollisionDetector.DefaultWalkbackStepMeters, ToWorld, overlaps);

            // Before the fix the walk interpolated toward (12, -35) read as degrees and
            // returned a candidate 885 m off the path. Now the walk ends with the surface run.
            Assert.Equal(3, walkable.Count);
            Assert.Equal(102, walkable[0].ut);
            Assert.False(result.found,
                "walkback found a candidate off the surface run at lat=" + result.lat + " lon=" + result.lon);
            Assert.Contains(logLines, l => l.Contains("[SpawnCollision]")
                && l.Contains("Walkback points resolved")
                && l.Contains("stop=relative-no-shadow")
                && l.Contains("kept=3/5"));
        }

        [Fact]
        public void Walkback_RelativeOffsetsWithShadow_WalkTheBodyFixedShadow()
        {
            var (points, sections) = LanderNearBase(withShadow: true);
            Vector3d end = ToWorld(points[4].latitude, points[4].longitude, points[4].altitude);
            Func<Vector3d, bool> overlaps = p => (p - end).magnitude < 30.0;

            List<TrajectoryPoint> walkable = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                points, sections, "Kerbin", "test");
            var result = SpawnCollisionDetector.WalkbackAlongTrajectorySubdivided(
                walkable, R, SpawnCollisionDetector.DefaultWalkbackStepMeters, ToWorld, overlaps);

            Assert.Equal(5, walkable.Count);
            Assert.Equal(-0.08724, walkable[0].latitude);
            Assert.Equal(-0.09224, walkable[1].latitude);
            Assert.True(result.found);
            double dist = (result.worldPos - end).magnitude;
            Assert.True(dist >= 30.0 && dist < 120.0,
                "walkback candidate is " + dist.ToString("F0") + " m from the landing site");
            Assert.Contains(logLines, l => l.Contains("relativeShadowsUsed=2") && l.Contains("stop=none"));
        }

        [Fact]
        public void Walkback_StopsAtAnSoiCrossing()
        {
            var points = new List<TrajectoryPoint>
            {
                Pt(10, 3.0, 40.0, 5000.0, "Mun"),
                Pt(11, 3.1, 40.1, 4000.0, "Mun"),
                Pt(12, -0.0972, -74.5570, 70.0),
                Pt(13, -0.0973, -74.5571, 70.0),
            };

            List<TrajectoryPoint> walkable = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                points, null, "Kerbin", "test");

            Assert.Equal(2, walkable.Count);
            Assert.All(walkable, p => Assert.Equal("Kerbin", p.bodyName));
            Assert.Contains(logLines, l => l.Contains("stop=body-change(Mun)") && l.Contains("stopIndex=1"));
        }

        [Fact]
        public void Walkback_RelativeEndpoint_LeavesNothingToWalk()
        {
            var rel = Pt(5, 2.0, -3.0, 1.0);
            var points = new List<TrajectoryPoint> { Pt(4, -0.0972, -74.5570, 70.0), rel };
            var sections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    startUT = 5,
                    endUT = 5,
                    frames = new List<TrajectoryPoint> { rel },
                },
            };

            Assert.Empty(SpawnCollisionDetector.ResolveWalkbackPointsOnBody(points, sections, "Kerbin", "test"));
        }

        [Fact]
        public void Walkback_PlainAbsoluteTrajectory_IsKeptWholeAndSilent()
        {
            var points = new List<TrajectoryPoint>
            {
                Pt(1, -0.0970, -74.5570, 70.0),
                new TrajectoryPoint { ut = 2, latitude = -0.0971, longitude = -74.5571, altitude = 70.0 },
                Pt(3, -0.0972, -74.5572, 70.0),
            };

            List<TrajectoryPoint> walkable = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                points, new List<TrackSection>(), "Kerbin", "test");

            Assert.Equal(3, walkable.Count);
            for (int i = 0; i < 3; i++)
                Assert.Equal(points[i].ut, walkable[i].ut);
            Assert.DoesNotContain(logLines, l => l.Contains("Walkback points resolved"));
        }

        [Fact]
        public void Walkback_ResolvedSummary_IsRateLimitedPerRecording()
        {
            var (points, sections) = LanderNearBase(withShadow: false);

            for (int i = 0; i < 5; i++)
                SpawnCollisionDetector.ResolveWalkbackPointsOnBody(points, sections, "Kerbin", "rec-a");
            SpawnCollisionDetector.ResolveWalkbackPointsOnBody(points, sections, "Kerbin", "rec-b");

            Assert.Single(logLines.FindAll(l => l.Contains("Walkback points resolved for rec-a")));
            Assert.Single(logLines.FindAll(l => l.Contains("Walkback points resolved for rec-b")));
        }

        [Fact]
        public void Wiring_BothWalkbacks_ReadOnlyTheResolvedPoints()
        {
            string eor = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.EndOfRecording.cs")));
            string eorWalk = ExtractMethodBody(eor, "internal static bool TryWalkbackForEndOfRecordingSpawn(");
            Assert.Contains("SpawnCollisionDetector.ResolveWalkbackPointsOnBody(", eorWalk);
            Assert.DoesNotContain("WalkbackAlongTrajectorySubdivided(\n                rec.Points", eorWalk.Replace("\r", ""));
            string collisions = ExtractMethodBody(eor, "Vector3d pos) CheckSpawnCollisions(");
            Assert.Contains("SpawnCollisionDetector.ResolveWalkbackPointsOnBody(", collisions);

            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string chainWalk = ExtractMethodBody(ghoster, "private uint TryWalkbackSpawn(");
            Assert.Contains("SpawnCollisionDetector.ResolveWalkbackPointsOnBody(", chainWalk);
            Assert.DoesNotContain("tipRecording.Points,\n                    walkbackBody.Radius", chainWalk.Replace("\r", ""));
            // Without a body there is no place to ask for, so nothing is put down.
            Assert.Contains("WalkbackAlongTrajectorySubdividedDetailed(", chainWalk);
            Assert.DoesNotContain("WalkbackAlongTrajectory(", chainWalk);
        }

        [Fact]
        public void Wiring_BothWalkbacks_TestEachSpotAtTheAltitudeTheySpawnAt()
        {
            string eor = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.EndOfRecording.cs")));
            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string eorWalk = ExtractMethodBody(eor, "internal static bool TryWalkbackForEndOfRecordingSpawn(");
            string chainWalk = ExtractMethodBody(ghoster, "private uint TryWalkbackSpawn(");
            foreach (string walk in new[] { eorWalk, chainWalk })
            {
                Assert.Contains("BuildWalkbackAltitudeRule(", walk);
                Assert.Contains("spot.LogChosen(", walk);
                Assert.Matches(new Regex(@"\(lat, lon, alt, candidateRotation\) =>\s*\(spot = spotAt\(lat, lon, alt, "), walk);
            }
            // Nothing moves the ship after its spot was tested.
            Assert.Single(Regex.Matches(eorWalk, @"walkAlt = walkResult\.point\.altitude;"));
            Assert.Equal(2, Regex.Matches(eorWalk, @"walkAlt = ").Count);
            Assert.Contains("heightChosen: true);", chainWalk);
        }

        // ---- Splashed spawns keep their recorded depth (owner ruling 2026-11-17), on every path ----

        [Fact]
        public void SplashedDepth_RecordedDepthAboveTheSeaFloor_IsKept()
        {
            double alt = VesselSpawner.ResolveSplashedSpawnAltitude(-50.0, -400.0, 7, "Sub", "walkback");

            Assert.Equal(-50.0, alt);
            Assert.DoesNotContain(logLines, l => l.Contains("Clamped altitude for SPLASHED"));
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Splashed spawn #7 (Sub) keeps its recorded depth alt=-50.0 (seaFloor=-400.0, site=walkback)"));
        }

        [Fact]
        public void SplashedDepth_AboveSeaLevel_GoesToZero()
        {
            Assert.Equal(0.0, VesselSpawner.ResolveSplashedSpawnAltitude(2.0, -400.0, 7, "Boat", "endpoint"));
            Assert.Contains(logLines, l => l.Contains("Clamped altitude for SPLASHED spawn #7 (Boat): 2.0 -> 0 (above-sea-level, site=endpoint)"));
        }

        [Theory]
        [InlineData(-50.0, -30.0, -28.0)]   // a shallower spot: raised to the floor plus 2 m
        [InlineData(-50.0, -1.0, 0.0)]      // a floor within 2 m of the surface: never above sea level
        [InlineData(-3.0, 5.0, 0.0)]        // dry land under the spot: sea level
        public void SplashedDepth_IntoTheSeaFloor_IsRaisedAboveIt(double alt, double seaFloor, double expected)
        {
            Assert.Equal(expected, VesselSpawner.ResolveSplashedSpawnAltitude(alt, seaFloor, 8, "Sub", "de-overlap"), 6);
            Assert.Contains(logLines, l => l.Contains("Clamped altitude for SPLASHED spawn #8 (Sub)")
                && l.Contains("below-sea-floor"));
        }

        [Fact]
        public void SplashedDepth_SeaLevelOrUnknownFloor_IsUnchanged()
        {
            Assert.Equal(0.0, VesselSpawner.ResolveSplashedSpawnAltitude(0.0, -400.0, 7, "Boat", "endpoint"));
            Assert.Equal(-12.0, VesselSpawner.ResolveSplashedSpawnAltitude(-12.0, double.NaN, 7, "Sub", "endpoint"));
            Assert.Equal(0.0, VesselSpawner.ResolveSplashedSpawnAltitude(double.NaN, -400.0, 7, "Sub", "endpoint"));
            Assert.DoesNotContain(logLines, l => l.Contains("below-sea-floor"));
        }

        [Fact]
        public void Wiring_EverySplashedSpawnPath_SharesTheDepthRuleWithTheSeaFloorUnderIt()
        {
            string eor = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.EndOfRecording.cs")));
            string walk = ExtractMethodBody(eor, "internal static bool TryWalkbackForEndOfRecordingSpawn(");
            string endpoint = ExtractMethodBody(eor, "internal static void ResolveSpawnPosition(");
            string refloor = ExtractMethodBody(eor, "internal static double ReFloorNudgedSurfaceSpawnAltitude(");
            string rule = ExtractMethodBody(eor, "WalkbackSpot> BuildWalkbackAltitudeRule(");
            Assert.Contains("double seaFloor = body.TerrainAltitude(lat, lon, true);", rule);
            Assert.Contains("ResolveSplashedSpawnAltitude(alt, seaFloor,", rule);
            Assert.Contains("BuildWalkbackAltitudeRule(", walk);
            Assert.DoesNotContain("walkAlt > 0", walk);
            Assert.Contains("TryReadSeaFloorAltitude(endpointBodyName, lat, lon)", endpoint);
            Assert.Contains("ResolveSplashedEndAltitude(rec, endpointBodyName, lat, lon, alt, seaFloor,", endpoint);
            Assert.Contains("ResolveSplashedSpawnAltitude(alt, body.TerrainAltitude(lat, lon, true),", refloor);
            Assert.DoesNotContain("ClampSplashedSpawnAltitude", eor);

            string helper = ExtractMethodBody(eor, "private static bool ApplyEndOfRecordingLandedDeOverlap(");
            Assert.Contains("spawnAlt = place.Altitude;", helper);
            string ksc = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "ParsekKSC.cs")));
            Assert.Contains("spawnAlt = place.Altitude;", ksc);
            string beside = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.SpotBeside.cs")));
            Assert.Contains("ReFloorNudgedSurfaceSpawnAltitude(", beside);
        }

        [Fact]
        public void ChainTipSplashedAltitude_SurfaceSpawnKeepsItsRecordedDepth()
        {
            var splashed = new Recording { RecordingId = "tip-sub", VesselName = "Sub", TerminalStateValue = TerminalState.Splashed };
            var landed = new Recording { RecordingId = "tip-rover", VesselName = "Rover", TerminalStateValue = TerminalState.Landed };

            Assert.Equal(-3.5, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(splashed, false, "Kerbin", 0.0, 0.0, -3.5, -40.0, "walkback chain tip"));
            Assert.Equal(-18.0, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(splashed, false, "Kerbin", 0.0, 0.0, -45.0, -20.0, "walkback chain tip"));
            Assert.Equal(0.0, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(splashed, false, "Kerbin", 0.0, 0.0, 1.5, -40.0, "ctx"));
            Assert.Equal(-60.0, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(splashed, true, "Kerbin", 0.0, 0.0, -60.0, -20.0, "ctx"));
            Assert.Equal(-3.5, VesselGhoster.ResolveChainTipSurfaceSpawnAltitude(landed, false, "Kerbin", 0.0, 0.0, -3.5, -40.0, "ctx"));
            Assert.Contains(logLines, l => l.Contains("Clamped altitude for SPLASHED spawn #-1 (Sub): -45.0 -> -18.0")
                && l.Contains("site=walkback chain tip"));
        }

        [Fact]
        public void Wiring_ChainTipSpawn_FloorsASplashedTipBeforeWritingTheSnapshot()
        {
            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string body = ExtractMethodBody(ghoster, "private uint SpawnChainTipWithResolvedState(");
            int floor = body.IndexOf("body.TerrainAltitude(spawnLat, spawnLon, true)", StringComparison.Ordinal);
            int clamp = body.IndexOf("spawnAlt = ResolveChainTipSurfaceSpawnAltitude(", StringComparison.Ordinal);
            int write = body.IndexOf("VesselSpawner.ApplyResolvedSpawnStateToSnapshot(", StringComparison.Ordinal);
            Assert.True(floor >= 0 && floor < clamp && clamp < write,
                "SpawnChainTipWithResolvedState must apply the Splashed depth rule, with the sea floor under the tip, before it writes the spawn position");
        }

        [Fact]
        public void ChainTipSplashed_TerrainCorrectionNeverLiftsTheRecordedDepth()
        {
            // The chain tip's underground correction must never run for a Splashed tip: its
            // depth already went through the Splashed rule (owner ruling 2026-11-17).
            Assert.False(TerrainCorrector.ShouldCorrectTerrain(TerminalState.Splashed, -50.0));
            Assert.True(TerrainCorrector.ShouldCorrectTerrain(TerminalState.Landed, 65.0));

            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string body = ExtractMethodBody(ghoster, "private uint SpawnChainTipWithResolvedState(");
            int gate = body.IndexOf("TerrainCorrector.ShouldCorrectTerrain(", StringComparison.Ordinal);
            int apply = body.IndexOf("ApplyTerrainCorrection(tipRecording, spawnSnapshot)", StringComparison.Ordinal);
            Assert.True(gate >= 0 && apply > gate,
                "the chain tip's terrain correction must stay behind ShouldCorrectTerrain");
            Assert.Equal(1, Regex.Matches(ghoster, @"ApplyTerrainCorrection\(").Count - 1);
        }

        // ---- a chain tip that walked back keeps the height its spot was tested at ----

        private static ConfigNode respawned;

        // ApplyTerrainCorrection reads FlightGlobals, which cannot load headless: its floor over the
        // recorded end is written by this stand-in, and everything around it is the real spawn.
        public static void TerrainFloorPrefix(Recording rec, ConfigNode vesselSnapshot)
        {
            vesselSnapshot.SetValue("alt", (rec.TerrainHeightAtEnd + VesselSpawner.UndergroundSafetyFloorMeters)
                .ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        public static IEnumerable<CodeInstruction> EmptyBody(IEnumerable<CodeInstruction> instructions)
        {
            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
        }

        public static bool RespawnVesselPrefix(ConfigNode vesselNode, ref uint __result)
        {
            respawned = vesselNode;
            __result = 77u;
            return false;
        }

        /// <summary>Runs the real chain-tip spawn of a landed rover up to stock's vessel load and
        /// returns the altitude it would load at. The ground under the recorded end is
        /// <paramref name="endGround"/> and the rover's root ended 0.6 m over it.</summary>
        private static double SpawnChainTipRover(double endGround, double spawnLat, double spawnAlt, bool heightChosen, Quaternion? groundTurn = null)
        {
            const string owner = "parsek.tests.chaintipheight";
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("rot", "0,0,0,1");
            snapshot.AddNode("PART").AddValue("name", "roverBody");
            var tip = new Recording
            {
                RecordingId = "tip-rover", VesselName = "Rover", VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed, TerrainHeightAtEnd = endGround,
                TerminalPosition = new SurfacePosition
                {
                    body = "Mun", latitude = 1.0, longitude = 2.0, altitude = endGround + 0.6,
                    rotation = new Quaternion(0f, 0f, 0f, 1f), rotationRecorded = true,
                },
            };
            var harmony = new Harmony(owner);
            harmony.Patch(AccessTools.Method(typeof(VesselGhoster), "ApplyTerrainCorrection"),
                prefix: new HarmonyMethod(typeof(TipSpawnPlacementTests), nameof(TerrainFloorPrefix)),
                transpiler: new HarmonyMethod(typeof(TipSpawnPlacementTests), nameof(EmptyBody)));
            harmony.Patch(AccessTools.Method(typeof(VesselSpawner), nameof(VesselSpawner.RespawnVessel)),
                prefix: new HarmonyMethod(typeof(TipSpawnPlacementTests), nameof(RespawnVesselPrefix)));
            harmony.Patch(AccessTools.Method(typeof(VesselSpawner), nameof(VesselSpawner.BuildValidatedRespawnSnapshot),
                    new[] { typeof(ConfigNode), typeof(Recording), typeof(double), typeof(string), typeof(string).MakeByRefType() }),
                prefix: new HarmonyMethod(typeof(TipSpawnPlacementTests), nameof(ValidatePrefix)));
            respawned = null;
            try
            {
                return WithGround(endGround, mun =>
                {
                    MethodInfo spawn = AccessTools.Method(typeof(VesselGhoster), "SpawnChainTipWithResolvedState");
                    ParameterInfo[] wanted = spawn.GetParameters();
                    var args = new object[wanted.Length];
                    for (int i = 0; i < wanted.Length; i++)
                        args[i] = wanted[i].Name == "tipRecording" ? tip
                            : wanted[i].Name == "vesselSnapshot" ? snapshot
                            : wanted[i].Name == "logContext" ? "test"
                            : wanted[i].Name == "spawnUT" ? 1000.0
                            : wanted[i].Name == "spawnLat" ? spawnLat
                            : wanted[i].Name == "spawnLon" ? 2.0
                            : wanted[i].Name == "spawnAlt" ? spawnAlt
                            : wanted[i].Name == "spawnVelocity" ? Vector3d.zero
                            : wanted[i].Name == "body" ? mun
                            : wanted[i].Name == "heightChosen" ? heightChosen
                            : wanted[i].Name == "groundTurn" ? groundTurn
                            : (object)null;
                    Assert.Equal(77u, spawn.Invoke(new VesselGhoster(), args));
                    return double.Parse(respawned.GetValue("alt"), System.Globalization.CultureInfo.InvariantCulture);
                });
            }
            finally
            {
                harmony.UnpatchAll(owner);
            }
        }

        public static bool ValidatePrefix(ConfigNode sourceSnapshot, ref ConfigNode __result)
        {
            __result = sourceSnapshot;
            return false;
        }

        // catches: the 2 m floor over the ground at the RECORDED end written at the spot the rover
        // walked back to, which stands 10 m lower (dropped) or 10 m higher (buried).
        [Theory]
        [InlineData(100.0)]
        [InlineData(80.0)]
        public void ChainTipThatWalkedBack_SpawnsAtTheHeightItsSpotWasTestedAt(double endGround)
        {
            Assert.Equal(90.6, SpawnChainTipRover(endGround, 1.001, 90.6, heightChosen: true), 6);
        }

        // A tip put beside its place turns with the ground there (owner ruling 2026-12-29).
        [Fact]
        public void ChainTipBesideItsPlace_TurnsWithTheGround_AtTheHeightTheSearchChose()
        {
            SpawnChainTipRover(100.0, 1.001, 90.6, heightChosen: true);
            string level = respawned.GetValue("rot");
            Assert.Equal(90.6, SpawnChainTipRover(100.0, 1.001, 90.6, heightChosen: true,
                groundTurn: new Quaternion(0f, 0.6f, 0f, 0.8f)), 6);
            Assert.NotEqual(level, respawned.GetValue("rot"));
        }

        // Mirror: a tip that did not move keeps its floor over the ground it ended on.
        [Fact]
        public void ChainTipAtItsRecordedEnd_IsStillFlooredOverTheGroundThere()
        {
            Assert.Equal(102.0, SpawnChainTipRover(100.0, 1.0, 100.6, heightChosen: false), 6);
        }

        // ---- S2: a sea spawn is seen as over water and written SPLASHED ----

        // Stock CelestialBody.TerrainAltitude(lat, lon, allowNegative = false): a negative
        // PQS height is clamped to 0 unless allowNegative.
        private static Func<double, double, bool, double> StockTerrain(double height)
        {
            return (lat, lon, allowNegative) => !allowNegative && height < 0 ? 0.0 : height;
        }

        [Fact]
        public void OverWater_SeaFloorBelowSeaLevel_IsOverWater()
        {
            Assert.True(VesselSpawner.IsSpawnOverWater(true, -0.5, -80.0, StockTerrain(-120.0)));
        }

        [Fact]
        public void OverWater_LandOrNoOcean_IsNotOverWater()
        {
            Assert.False(VesselSpawner.IsSpawnOverWater(true, -0.09, -74.5, StockTerrain(70.0)));
            Assert.False(VesselSpawner.IsSpawnOverWater(false, -0.5, -80.0, StockTerrain(-120.0)));
            Assert.False(VesselSpawner.IsSpawnOverWater(true, -0.5, -80.0, null));
        }

        [Fact]
        public void SplashedTerminalAtSeaLevel_IsWrittenSplashed()
        {
            bool overWater = VesselSpawner.IsSpawnOverWater(true, -0.5, -80.0, StockTerrain(-120.0));
            var node = new ConfigNode("VESSEL");

            string sit = VesselSpawner.PrepareSpawnNodeAtPosition(
                node, "Kerbin", null,
                -0.5, -80.0, 0.0, 0.0, 2200.0,
                overWater, TerminalState.Splashed, null);

            Assert.Equal("SPLASHED", sit);
            Assert.Equal("SPLASHED", node.GetValue("sit"));
        }

        [Fact]
        public void Wiring_SpawnAtPosition_ReadsOverWaterThroughTheSeam()
        {
            string spawner = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.cs")));
            string body = ExtractMethodBody(spawner, "public static uint SpawnAtPosition(");
            Assert.Contains("IsSpawnOverWater(body.ocean, lat, lon, body.TerrainAltitude)", body);
            Assert.DoesNotContain("TerrainAltitude(lat, lon) < 0", body);
        }

        // ---- H: the chain tip follows the end-of-recording dead-crew and orbit rules ----

        [Fact]
        public void ChainTipDeadCrew_AllDead_SettlesTheTipAbandoned()
        {
            var tip = new Recording { RecordingId = "tip-dead-crew", VesselName = "Chain Pod" };

            bool abandoned = VesselSpawner.ApplyChainTipDeadCrewAbandon(
                tip, allCrewDead: true, "total=1 strictlyDead=1", "chain tip 'tip-dead-crew'");

            Assert.True(abandoned);
            Assert.True(tip.VesselSpawned);
            Assert.True(tip.SpawnAbandoned);
            Assert.Equal(0u, tip.SpawnedVesselPersistentId);
            Assert.Equal(SpawnWarpOutcomeWatch.ReasonNoLivingCrew,
                SpawnWarpOutcomeWatch.GetAbandonNote("tip-dead-crew"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Spawner]")
                && l.Contains("Spawn ABANDONED for chain tip")
                && l.Contains("no spawnable crew - total=1 strictlyDead=1"));
        }

        [Fact]
        public void ChainTipDeadCrew_LivingCrewOrEvaTip_DoesNotAbandon()
        {
            var living = new Recording { RecordingId = "tip-living", VesselName = "Chain Pod" };
            Assert.False(VesselSpawner.ApplyChainTipDeadCrewAbandon(living, false, null, "ctx"));
            Assert.False(living.SpawnAbandoned);
            Assert.False(living.VesselSpawned);

            var eva = new Recording { RecordingId = "tip-eva", VesselName = "Jeb", EvaCrewName = "Jebediah Kerman" };
            Assert.False(VesselSpawner.ApplyChainTipDeadCrewAbandon(eva, true, "total=1", "ctx"));
            Assert.False(eva.SpawnAbandoned);
            Assert.Null(SpawnWarpOutcomeWatch.GetAbandonNote("tip-eva"));
        }

        [Fact]
        public void Wiring_ChainTipSpawn_RunsTheDeadCrewGuardBeforeSpawning()
        {
            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string body = ExtractMethodBody(ghoster, "private uint SpawnChainTipWithResolvedState(");
            int guard = body.IndexOf("VesselSpawner.TryAbandonChainTipForDeadCrew(", StringComparison.Ordinal);
            int spawnAtPosition = body.IndexOf("VesselSpawner.SpawnAtPosition(", StringComparison.Ordinal);
            int respawn = body.IndexOf("VesselSpawner.RespawnVessel(", StringComparison.Ordinal);
            Assert.True(guard >= 0, "SpawnChainTipWithResolvedState does not run the dead-crew guard");
            Assert.True(guard < spawnAtPosition && guard < respawn,
                "the dead-crew guard must run before either spawn call");
        }

        [Fact]
        public void ChainTipSettledWithoutVessel_OnlyForADeliberateSettle()
        {
            Assert.False(VesselGhoster.IsChainTipSettledWithoutVessel(null));
            Assert.False(VesselGhoster.IsChainTipSettledWithoutVessel(new Recording()));
            Assert.True(VesselGhoster.IsChainTipSettledWithoutVessel(
                new Recording { VesselSpawned = true, SpawnAbandoned = true }));
            Assert.False(VesselGhoster.IsChainTipSettledWithoutVessel(
                new Recording { VesselSpawned = true, SpawnAbandoned = true, SpawnedVesselPersistentId = 77u }));
            Assert.False(VesselGhoster.IsChainTipSettledWithoutVessel(
                new Recording { VesselSpawned = true }));
        }

        [Fact]
        public void EndOfRecordingDeadCrew_EvaOrNoSnapshot_IsNeverAbandoned()
        {
            var eva = new Recording { RecordingId = "eor-eva", EvaCrewName = "Jebediah Kerman", VesselSnapshot = new ConfigNode("VESSEL") };
            var noSnapshot = new Recording { RecordingId = "eor-none" };

            Assert.False(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(eva, 1));
            Assert.False(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(noSnapshot, 2));
            Assert.False(eva.SpawnAbandoned);
            Assert.False(noSnapshot.SpawnAbandoned);
        }

        [Fact]
        public void Wiring_EveryRespawnFallback_RunsTheDeadCrewGuardFirst()
        {
            string eor = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "VesselSpawner.EndOfRecording.cs")));
            string spawn = ExtractMethodBody(eor.Replace("\r", ""),
                "public static void SpawnOrRecoverIfTooClose(\n            Recording rec,");
            AssertGuardBeforeEachCall(spawn, "TryAbandonEndOfRecordingSpawnForDeadCrew(rec, index)",
                "RespawnValidatedRecording(", "SpawnOrRecoverIfTooClose");

            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            foreach (string sig in new[] { "internal uint SpawnAtChainTip(", "private uint RetryBlockedTipFromSnapshot(" })
            {
                AssertGuardBeforeEachCall(ExtractMethodBody(ghoster, sig),
                    "VesselSpawner.TryAbandonChainTipForDeadCrew(", "VesselSpawner.RespawnValidatedRecording(", sig);
            }
        }

        private static void AssertGuardBeforeEachCall(string body, string guard, string call, string where)
        {
            int count = 0;
            int windowStart = 0;
            int at = body.IndexOf(call, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                int g = body.IndexOf(guard, windowStart, at - windowStart, StringComparison.Ordinal);
                Assert.True(g >= 0, where + ": respawn call #" + count + " is not preceded by the dead-crew guard");
                windowStart = at + call.Length;
                at = body.IndexOf(call, windowStart, StringComparison.Ordinal);
            }
            Assert.True(count > 0, where + " has no " + call);
        }

        [Fact]
        public void Wiring_ChainTipSpawn_CollisionChecksAnOrbitalTipAtItsPropagatedPosition()
        {
            string ghoster = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Ghost", "VesselGhoster.cs")));
            string body = ExtractMethodBody(ghoster, "internal uint SpawnAtChainTip(");
            int resolve = body.IndexOf("VesselSpawner.TryResolveRecordedTerminalOrbitSpawnState(", StringComparison.Ordinal);
            // The overlap check lives in ResolveChainTipSpawnOverlap, which an orbital tip
            // reaches with its propagated orbit (the orbit-route clearance).
            int check = body.IndexOf("ResolveChainTipSpawnOverlap(", StringComparison.Ordinal);
            Assert.Contains("VesselSpawner.AskPlace(",
                ExtractMethodBody(ghoster, "Vessel blocker) ResolveChainTipSpawnOverlap("));
            Assert.True(resolve >= 0 && check >= 0);
            Assert.True(resolve < check,
                "SpawnAtChainTip must resolve the propagated orbit state before the collision check");
            // One place for both: the orbit state or the tip's end is resolved first, asked about, and is
            // where the ship is put. The place its snapshot names is asked only when that is where it goes.
            int start = body.IndexOf("double spawnLat = orbitLat, spawnLon = orbitLon, spawnAlt = orbitAlt;", StringComparison.Ordinal);
            int end = body.IndexOf("VesselSpawner.ResolveSpawnPosition(", StringComparison.Ordinal);
            int place = body.IndexOf("spawnBody.GetWorldSurfacePosition(spawnLat, spawnLon, spawnAlt)", StringComparison.Ordinal);
            int put = body.IndexOf("SpawnChainTipWithResolvedState(", StringComparison.Ordinal);
            Assert.True(resolve < start && start < end && end < place && place < check && check < put);
            Assert.Equal(end, body.LastIndexOf("VesselSpawner.ResolveSpawnPosition(", StringComparison.Ordinal));
            Assert.DoesNotContain("ResolveSpawnPosition(vesselSnapshot", ghoster);
        }

        // ---- landed de-overlap on the end-of-recording spawn (SPAWN-TS-STACK-NO-DE-OVERLAP) ----

        [Fact]
        public void EndOfRecordingDeOverlap_OnlyForASurfaceEndAtItsEndpoint()
        {
            Assert.True(VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(false, TerminalState.Landed));
            Assert.True(VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(false, TerminalState.Splashed));
            Assert.False(VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(true, TerminalState.Landed));
            Assert.False(VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(false, TerminalState.Orbiting));
            Assert.False(VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(false, null));
        }

        [Fact]
        public void EndOfRecordingDeOverlap_SecondDeliveryOnOneSpot_IsPlacedClear()
        {
            // TSS-3's spot: the first delivery already stands there as an unloaded proto.
            var existing = new List<LandedSpot> { new LandedSpot(-0.1000, -74.8300) };
            var result = SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(
                -0.1000, -74.8300, existing,
                SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters, R);

            Assert.True(result.Nudged);
            Assert.False(result.Exhausted);
            Assert.True(result.NearestBlockerMeters >= 10.0,
                "nearest after the nudge was " + result.NearestBlockerMeters + " m");
        }

        [Fact]
        public void EndOfRecordingDeOverlapLine_IsInvariantAndMatchesTheLanesNudgePattern()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                var nudged = new SpawnCollisionDetector.DeOverlapResult
                {
                    Latitude = -0.099865, Longitude = -74.83, Nudged = true,
                    NudgeMeters = 15.0, NearestBlockerMeters = 15.0,
                };
                string line = VesselSpawner.FormatEndOfRecordingDeOverlapLine(
                    7, "Stack Probe B", nudged, 1, -0.1, -74.83, 66.0, 67.5);
                Assert.Contains("De-overlap for #7 \"Stack Probe B\": nudged 15.0m", line);
                Assert.Contains("site=end-of-recording, existing unloaded landed=1", line);
                Assert.Contains("lat -0.100000->-0.099865", line);
                Assert.Contains("alt 66.0->67.5", line);
                // The forbidden-nudge pattern EVA-6 / EVA-9 / EVA-10 pin covers this site too.
                Assert.Matches("De-overlap for #[0-9]+ \\\"Stack Probe B\\\": nudged", line);

                var clear = new SpawnCollisionDetector.DeOverlapResult
                {
                    Latitude = -0.1, Longitude = -74.83, NearestBlockerMeters = 42.2,
                };
                string clearLine = VesselSpawner.FormatEndOfRecordingDeOverlapLine(
                    7, "Stack Probe A", clear, 0, -0.1, -74.83, 66.0, 66.0);
                Assert.Contains("De-overlap for #7 \"Stack Probe A\": clear", clearLine);
                Assert.Contains("nearest=42.2m >= min=15m", clearLine);
                Assert.DoesNotContain("nudged", clearLine);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void Wiring_EndOfRecordingSpawn_DeOverlapsAgainstUnloadedLandedVesselsBeforeTheCollisionCheck()
        {
            string eor = StripLineComments(SourceTextCache.ReadAllText(
                ParsekSource("Controllers", "VesselSpawner.EndOfRecording.cs"))).Replace("\r", "");
            string spawn = ExtractMethodBody(eor,
                "public static void SpawnOrRecoverIfTooClose(\n            Recording rec,");
            int orbit = spawn.IndexOf("TryResolveRecordedTerminalOrbitSpawnState(", StringComparison.Ordinal);
            int decide = spawn.IndexOf(
                "ShouldDeOverlapEndOfRecordingSpawn(useRecordedTerminalOrbit, rec.TerminalStateValue)",
                StringComparison.Ordinal);
            int apply = spawn.IndexOf(
                "ApplyEndOfRecordingLandedDeOverlap(\n                    rec, index, body, ref spawnLat, ref spawnLon, ref spawnAlt, ref groundTurn)",
                StringComparison.Ordinal);
            int pos = spawn.IndexOf("body.GetWorldSurfacePosition(spawnLat, spawnLon, spawnAlt)", StringComparison.Ordinal);
            // The collision check runs through ResolveEndOfRecordingSpawnCollision, which keeps
            // CheckSpawnCollisions for every spawn without an orbit override.
            int check = spawn.IndexOf("ResolveEndOfRecordingSpawnCollision(", StringComparison.Ordinal);
            Assert.Contains("CheckSpawnCollisions(", ExtractMethodBody(eor,
                "Vector3d pos) ResolveEndOfRecordingSpawnCollision("));
            Assert.True(orbit >= 0 && decide >= 0 && apply >= 0 && pos >= 0 && check >= 0);
            Assert.True(orbit < decide && decide < apply && apply < pos && pos < check,
                "the de-overlap must run after the endpoint is resolved and before the spawn position and collision check");

            string helper = ExtractMethodBody(eor, "private static bool ApplyEndOfRecordingLandedDeOverlap(");
            Assert.Contains("ResolveSurfaceSpawnPlace(rec, index, body, rec.VesselSnapshot,", helper);
            Assert.Contains("includeLoadedVessels: false", helper);

            string gather = ExtractMethodBody(eor,
                "internal static List<LandedSpot> GatherExistingLandedVesselPositions(");
            Assert.Contains("if (!includeLoadedVessels && v.loaded)", gather);

            // The Space Center spawn keeps every landed vessel, loaded ones included.
            string ksc = StripLineComments(SourceTextCache.ReadAllText(ParsekSource("Controllers", "ParsekKSC.cs")));
            Assert.Contains("VesselSpawner.ResolveSurfaceSpawnPlace(", ksc);
            Assert.Contains("includeLoadedVessels: true", ksc);
        }

        // ---- ground below the sea-level datum (todo SPAWN-BELOW-ZERO-ALTITUDE) ----

        private static double rawGround;

        // Stock CelestialBody.TerrainAltitude's own contract: no PQS headless, so the ground is
        // the test's, and the default form clamps it at the datum.
        public static bool TerrainAltitudePrefix(bool allowNegative, ref double __result)
        {
            __result = allowNegative ? rawGround : Math.Max(0.0, rawGround);
            return false;
        }

        private static T WithGround<T>(double ground, Func<CelestialBody, T> read)
        {
            const string owner = "parsek.tests.groundbelowdatum";
            var harmony = new Harmony(owner);
            harmony.Patch(
                AccessTools.Method(typeof(CelestialBody), nameof(CelestialBody.TerrainAltitude),
                    new[] { typeof(double), typeof(double), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(TipSpawnPlacementTests), nameof(TerrainAltitudePrefix)));
            rawGround = ground;
            try
            {
                CelestialBody mun = BackgroundRecorderCharacterizationSupport.Alive<CelestialBody>();
                mun.bodyName = "Mun";
                mun.Radius = 200000.0;
                return read(mun);
            }
            finally
            {
                harmony.UnpatchAll(owner);
            }
        }

        // catches: a fall over a basin ended at the datum instead of its ground (CRW-3).
        [Theory]
        [InlineData(-200.0)]
        [InlineData(1500.0)]
        public void LiveGroundAltitude_IsNotClampedAtTheDatum(double ground)
        {
            Assert.Equal(ground, WithGround(ground, mun => LiveGround.ReadAltitude(mun, 35.3, -76.6)));
        }

        // catches: a new clamped read (stock's two-argument form answers 0 for ground below the
        // datum). The two exemptions ask whether a spot is sea, where the clamp is the question.
        [Fact]
        public void Wiring_NoClampedTerrainRead_OutsideTheTwoSeaTests()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            var exempt = new HashSet<string> { "GhostPlaybackLogic.Splash.cs", "GhostPlaybackEngine.LaunchDust.cs" };
            int files = 0;
            var found = new List<string>();
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = path.Substring(root.Length + 1).Replace('\\', '/');
                if (relative.StartsWith("InGameTests/", StringComparison.Ordinal)
                    || relative.StartsWith("TestCommands/", StringComparison.Ordinal)
                    || relative.StartsWith("bin/", StringComparison.Ordinal)
                    || relative.StartsWith("obj/", StringComparison.Ordinal))
                    continue;
                files++;
                string code = StripLineComments(SourceTextCache.ReadAllText(path));
                bool hit = HasClampedTerrainRead(code);
                if (exempt.Contains(Path.GetFileName(path)))
                    Assert.True(hit, relative + " no longer needs its exemption");
                else if (hit)
                    found.Add(relative);
            }
            Assert.True(files > 100, "source not found under " + root);
            Assert.True(found.Count == 0,
                "read LiveGround.ReadAltitude instead: " + string.Join("; ", found.ToArray()));
        }

        // ---- source helpers ----

        /// <summary>A <c>.TerrainAltitude(</c> call with exactly two arguments.</summary>
        private static bool HasClampedTerrainRead(string code)
        {
            const string call = ".TerrainAltitude(";
            for (int at = code.IndexOf(call, StringComparison.Ordinal); at >= 0;
                at = code.IndexOf(call, at + 1, StringComparison.Ordinal))
            {
                int depth = 1, commas = 0;
                for (int i = at + call.Length; i < code.Length && depth > 0; i++)
                {
                    if (code[i] == '(') depth++;
                    else if (code[i] == ')') depth--;
                    else if (code[i] == ',' && depth == 1) commas++;
                }
                if (commas == 1)
                    return true;
            }
            return false;
        }

        private static string ParsekSource(string folder, string file)
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", folder, file));
        }

        private static string StripLineComments(string source)
            => SourceScanText.StripCSharpComments(source);

        private static string ExtractMethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " not found");
            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(start, i - start + 1);
            }
            throw new InvalidOperationException(signature + " body is unterminated");
        }
    }
}
