using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The spawn box follows the craft's recorded attitude (todo SPAWN-BOX-IGNORES-ROTATION),
    /// checked on the landed and splashed craft of the committed fixture saves. The old box stood
    /// the craft on its tail and turned it about the vertical by an angle that depended on the
    /// planet's rotation, so its answer is sampled over a whole turn here.
    /// </summary>
    [Collection("Sequential")]
    public class SpawnBoxRotationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const float Padding = VesselGhoster.SpawnCollisionPadding;
        private const float PartRadius = 1f;
        private const int OldYawSteps = 24;

        private static readonly Dictionary<string, double> BodyRadius = new Dictionary<string, double>
        {
            ["Kerbin"] = 600000, ["Mun"] = 200000, ["Minmus"] = 60000, ["Moho"] = 250000,
            ["Duna"] = 320000, ["Eve"] = 700000,
        };

        private static List<Craft> cachedEnds;

        public SpawnBoxRotationTests()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>A recorded craft standing where and how its end-of-recording spawn puts it,
        /// in the body's own axes.</summary>
        private sealed class Craft
        {
            public string Fixture, Name, Body;
            public Recording Rec;
            public Vector3d Root;
            public Vector3 Up;
            public Quaternion Rot;

            public Craft Turned(float headingDegrees)
            {
                var c = (Craft)MemberwiseClone();
                c.Rot = TrajectoryMath.PureMultiply(
                    TrajectoryMath.PureAngleAxis(headingDegrees, Up), Rot);
                return c;
            }

            public Craft MovedBy(Vector3 metres)
            {
                var c = (Craft)MemberwiseClone();
                c.Root = Root + metres;
                return c;
            }

            public Vector3 Axis(Vector3 local) => TrajectoryMath.PureRotateVector(Rot, local);

            public List<Vector3> PartOffsets()
                => SpawnCollisionDetector.ParsePartPositions(
                        Rec.VesselSnapshot.GetNodes("PART"), Rec.VesselSnapshot)
                    .Select(p => Axis(p.localPos)).ToList();
        }

        private static List<Craft> LandedEnds()
        {
            if (cachedEnds != null) return cachedEnds;
            var ends = new List<Craft>();
            foreach (string dir in FixtureCorpus.SaveDirs())
            {
                OptimizerRepeatPassSweepTests.Reset();
                RecordingStore.SuppressLogging = true;
                OptimizerRepeatPassSweepTests.LoadFixture(dir);
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                {
                    if (rec.IsDebris || rec.Points.Count == 0
                        || !VesselSpawner.IsSurfaceTerminal(rec.TerminalStateValue))
                        continue;
                    string stem = Path.Combine(dir, "Parsek", "Recordings", rec.RecordingId);
                    if (!File.Exists(stem + "_vessel.craft")) continue;
                    FixtureCorpus.LoadSnapshotSidecars(rec, stem + "_vessel.craft", stem + "_ghost.craft");
                    if (rec.VesselSnapshot == null) continue;

                    TrajectoryPoint last = rec.Points[rec.Points.Count - 1];
                    VesselSpawner.SelectSpawnCoordinates(
                        rec, last, out string body, out double lat, out double lon, out double alt);
                    Assert.True(VesselSpawner.TryGetPreferredSpawnRotationFrame(
                        rec, last, out _, out Quaternion rot, out _), rec.RecordingId);
                    Assert.True(BodyRadius.TryGetValue(body, out double radius), "no radius for " + body);
                    double a = lat * Math.PI / 180.0, o = lon * Math.PI / 180.0;
                    var up = new Vector3d(Math.Cos(a) * Math.Cos(o), Math.Sin(a), Math.Cos(a) * Math.Sin(o));
                    ends.Add(new Craft
                    {
                        Fixture = Path.GetFileName(dir), Name = rec.VesselName, Body = body, Rec = rec,
                        Root = up * (radius + alt), Up = (Vector3)up, Rot = rot,
                    });
                }
            }
            return cachedEnds = ends;
        }

        private static Craft Get(string fixture, string name)
            => LandedEnds().First(c => c.Fixture == fixture && c.Name == name);

        private static SpawnBox NewBox(Craft c)
            => SpawnCollisionDetector.BuildSpawnBox(c.Rec.VesselSnapshot, c.Rot, placedByOrbit: false);

        /// <summary>The retired box: local Y on the vertical, any yaw about it.</summary>
        private static SpawnBox OldBox(Craft c, float yaw)
        {
            Quaternion upright = TrajectoryMath.PureNormalize(new Quaternion(c.Up.z, 0f, -c.Up.x, 1f + c.Up.y));
            return new SpawnBox(
                SpawnCollisionDetector.ComputeVesselBounds(c.Rec.VesselSnapshot),
                TrajectoryMath.PureMultiply(upright, TrajectoryMath.PureAngleAxis(yaw, Vector3.up)));
        }

        /// <summary>Whether the box, padded, meets a sphere of <paramref name="radius"/> at any of
        /// the offsets from the box's own spawn point.</summary>
        private static bool Meets(SpawnBox box, float padding, float radius, IEnumerable<Vector3> offsets)
        {
            SpawnCollisionDetector.ResolveSpawnOverlapBox(
                Vector3d.zero, box, padding, out Vector3 centre, out Vector3 half, out Quaternion rot);
            Quaternion toBox = TrajectoryMath.PureInverse(rot);
            foreach (Vector3 offset in offsets)
            {
                Vector3 l = TrajectoryMath.PureRotateVector(toBox, offset - centre);
                double dx = Math.Max(0f, Math.Abs(l.x) - half.x);
                double dy = Math.Max(0f, Math.Abs(l.y) - half.y);
                double dz = Math.Max(0f, Math.Abs(l.z) - half.z);
                if (dx * dx + dy * dy + dz * dz <= radius * radius) return true;
            }
            return false;
        }

        private static bool Blocks(SpawnBox box, Craft spawn, Craft parked)
        {
            Vector3 apart = (Vector3)(parked.Root - spawn.Root);
            return Meets(box, Padding, PartRadius, parked.PartOffsets().Select(p => apart + p));
        }

        // --- the craft's own extent and attitude ---

        [Fact]
        public void EveryLandedFixtureCraft_BoxHoldsEveryPart_AtEveryHeading()
        {
            Assert.True(LandedEnds().Count >= 40, "fixture ends: " + LandedEnds().Count);
            foreach (Craft end in LandedEnds())
                for (int heading = 0; heading < 360; heading += 45)
                {
                    Craft craft = end.Turned(heading);
                    SpawnBox box = NewBox(craft);
                    foreach (Vector3 part in craft.PartOffsets())
                        Assert.True(Meets(box, 0f, 0.01f, new[] { part }),
                            end.Fixture + "/" + end.Name + " heading " + heading);
                }
        }

        [Fact]
        public void EveryLandedFixtureCraft_ContactOnTheGroundAroundIt_IsBlocked_AndOpenGroundIsNot()
        {
            foreach (Craft craft in LandedEnds().GroupBy(c => c.Name + c.Rot).Select(g => g.First()))
            {
                List<Vector3> parts = craft.PartOffsets();
                SpawnBox box = NewBox(craft);
                float ground = parts.Min(p => Vector3.Dot(p, craft.Up));
                Vector3 east = Vector3.Cross(Vector3.up, craft.Up).normalized;
                Vector3 north = Vector3.Cross(craft.Up, east);
                // The empty corners of a winged craft's box reach further from its nearest part.
                float open = craft.Name == "Mallard" ? 21f : 13f;
                for (int bearing = 0; bearing < 360; bearing += 10)
                    for (float range = 0f; range <= 50f; range += 2f)
                    {
                        double b = bearing * Math.PI / 180.0;
                        Vector3 at = (east * (float)Math.Sin(b) + north * (float)Math.Cos(b)) * range
                            + craft.Up * ground;
                        float gap = parts.Min(p => (p - at).magnitude);
                        bool blocked = Meets(box, Padding, PartRadius, new[] { at });
                        string where = string.Format(IC, "{0}/{1} bearing {2} range {3:F0} gap {4:F1}",
                            craft.Fixture, craft.Name, bearing, range, gap);
                        if (gap <= 2.25f) Assert.True(blocked, "missed contact: " + where);
                        if (gap > open) Assert.False(blocked, "blocked open ground: " + where);
                    }
            }
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(37f)]
        [InlineData(90f)]
        [InlineData(180f)]
        [InlineData(270f)]
        public void Mallard_TwinParkedInLine_IsBlocked_AndClearOfItsLengthOrSpanIsNot(float heading)
        {
            // Lane SB-2's shape: the same craft on the same heading, cockpits 16 m apart.
            Craft plane = Get("air-circuit-recorded", "Mallard").Turned(heading);
            Vector3 forward = plane.Axis(Vector3.up);
            Vector3 right = plane.Axis(Vector3.right);
            Assert.True(Math.Abs(Vector3.Dot(forward, plane.Up)) < 0.1f, "the plane lies along the ground");

            SpawnBox box = NewBox(plane);
            Assert.True(Blocks(box, plane, plane.MovedBy(forward * 16f)));
            Assert.True(Blocks(box, plane, plane.MovedBy(forward * -16f)));
            Assert.False(Blocks(box, plane, plane.MovedBy(forward * 40f)));
            Assert.False(Blocks(box, plane, plane.MovedBy(forward * -40f)));
            Assert.False(Blocks(box, plane, plane.MovedBy(right * 40f)));
            Assert.False(Blocks(box, plane, plane.MovedBy(right * -40f)));
        }

        [Fact]
        public void Mallard_ShipBehindTheTail_WasMissedAtSomeClockTimes_IsNowBlocked()
        {
            Craft plane = Get("air-circuit-recorded", "Mallard");
            Vector3 tail = plane.Axis(Vector3.down) * 24f;
            var parked = new[] { tail };
            int oldBlocks = Enumerable.Range(0, OldYawSteps)
                .Count(k => Meets(OldBox(plane, k * 360f / OldYawSteps), Padding, PartRadius, parked));
            Assert.InRange(oldBlocks, 0, OldYawSteps - 1);
            Assert.True(Meets(NewBox(plane), Padding, PartRadius, parked));
        }

        // --- the sweep: which fixture spawns change their answer ---

        [Fact]
        public void FixtureNeighbours_NoSpawnIsNewlyBlocked_AndOneClockDependentBlockIsGone()
        {
            var changed = new SortedSet<string>(StringComparer.Ordinal);
            int pairs = 0, blocked = 0;
            foreach (Craft spawn in LandedEnds())
                foreach (Craft parked in LandedEnds())
                {
                    if (spawn == parked || spawn.Fixture != parked.Fixture || spawn.Body != parked.Body
                        || !string.IsNullOrEmpty(parked.Rec.EvaCrewName)
                        || (spawn.Root - parked.Root).magnitude > 150.0)
                        continue;
                    if (spawn.Rec.VesselPersistentId == parked.Rec.VesselPersistentId
                        && VesselLaunchIdentity.RecordingsShareLaunch(spawn.Rec, parked.Rec))
                        continue;
                    pairs++;
                    int old = Enumerable.Range(0, OldYawSteps)
                        .Count(k => Blocks(OldBox(spawn, k * 360f / OldYawSteps), spawn, parked));
                    bool now = Blocks(NewBox(spawn), spawn, parked);
                    if (now) blocked++;
                    if (old != (now ? OldYawSteps : 0))
                        changed.Add(spawn.Fixture + ": " + spawn.Name + " beside " + parked.Name
                            + (now ? " blocked" : " clear"));
                }

            Assert.True(pairs >= 15 && blocked >= 8, "pairs=" + pairs + " blocked=" + blocked);
            // A kerbal 9.5 m from the lander: past the 5 m padding on every side, but the corner of
            // the old box swept over the lander at 4 of 24 yaws. No other answer moves.
            Assert.Equal(new[] { "duna-park-recorded: Merger Kerman beside Kerbal X clear" }, changed);
        }

        // --- the walkback: a spot is tested at the height the ship is put at ---

        /// <summary>A landed craft on flat ground, and how its walkback puts it down.</summary>
        private sealed class Landing
        {
            public Craft Craft;
            public double EndAlt, Clearance;
            public double Lowest => LowestBelowRoot(Craft);
            public double Surface => EndAlt - Clearance;
            public double Standing => VesselSpawner.ResolveStandingRootHeight(Clearance, Lowest, out _);
            public double Put(double alt)
                => VesselSpawner.ResolveLandedWalkbackSpot(alt, Surface, Surface, false, Clearance, Lowest).Altitude;
        }

        private static double LowestBelowRoot(Craft c)
            => SpawnCollisionDetector.LowestPartBelowRoot(
                SpawnCollisionDetector.ReadPartPositions(c.Rec.VesselSnapshot), c.Rot, c.Up);

        private static double RecordedClearance(Craft c)
            => c.Rec.TerminalPosition.Value.altitude - c.Rec.TerrainHeightAtEnd;

        /// <summary>A craft of our own on the equator, part positions in metres, Y up.</summary>
        private static Craft Built(string name, params Vector3[] parts)
        {
            var node = new ConfigNode("VESSEL");
            foreach (Vector3 p in parts)
                node.AddNode("PART").AddValue("position", string.Format(IC, "{0:R},{1:R},{2:R}", p.x, p.y, p.z));
            return new Craft
            {
                Fixture = "built", Name = name, Body = "Kerbin", Rec = new Recording { VesselName = name, VesselSnapshot = node },
                Root = new Vector3d(600070, 0, 0), Up = Vector3.right,
                Rot = TrajectoryMath.PureAngleAxis(-90f, Vector3.forward),
            };
        }

        private static Landing LandingOf(string craft)
        {
            if (craft == "Mallard")
                // Recorded afloat; the same plane on its wheels.
                return new Landing { Craft = Get("air-circuit-recorded", "Mallard"), EndAlt = 70, Clearance = 2.5 };
            if (craft == "flat lander")
                return new Landing
                {
                    Craft = Built(craft, Vector3.zero, new Vector3(8, 0, 0), new Vector3(-8, 0, 0),
                        new Vector3(0, 0, 8), new Vector3(0, 0, -8), new Vector3(6, -1, 6), new Vector3(-6, -1, -6)),
                    EndAlt = 70, Clearance = 1.6,
                };
            if (craft == "rocket")
                return new Landing
                {
                    Craft = Built(craft, Vector3.zero, new Vector3(0, -6, 0), new Vector3(0, -14, 0), new Vector3(0, -19, 0)),
                    EndAlt = 90, Clearance = 20,
                };
            string[] fixture = craft.Split('/');
            Craft c = Get(fixture[0], fixture[1]);
            return new Landing { Craft = c, EndAlt = c.Rec.TerminalPosition.Value.altitude, Clearance = RecordedClearance(c) };
        }

        private static Vector3d ToWorld(double radius, double lat, double lon, double alt)
        {
            double a = lat * Math.PI / 180.0, o = lon * Math.PI / 180.0;
            return new Vector3d(Math.Cos(a) * Math.Cos(o), Math.Sin(a), Math.Cos(a) * Math.Sin(o)) * (radius + alt);
        }

        /// <summary>A straight descent of 400 m along the ground at <paramref name="degrees"/>,
        /// nose first, ending where the craft stands; 90 is straight down from 300 m.</summary>
        private static List<TrajectoryPoint> Descent(Landing l, float degrees)
        {
            double radius = BodyRadius[l.Craft.Body];
            Vector3 forward = l.Craft.Axis(Vector3.up);
            forward -= l.Craft.Up * Vector3.Dot(forward, l.Craft.Up);
            if (forward.magnitude < 0.1f) forward = Vector3.Cross(l.Craft.Up, Vector3.up);
            forward = forward.normalized;
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i <= 20; i++)
            {
                double back = degrees >= 90f ? 0.0 : (20 - i) * 20.0;
                double rise = degrees >= 90f ? (20 - i) * 15.0 : back * Math.Tan(degrees * Math.PI / 180.0);
                Vector3d at = l.Craft.Root - (Vector3d)forward * back;
                Vector3d n = at / at.magnitude;
                points.Add(new TrajectoryPoint
                {
                    ut = i, bodyName = l.Craft.Body, rotation = l.Craft.Rot, altitude = l.EndAlt + rise,
                    latitude = Math.Asin(n.y) * 180.0 / Math.PI, longitude = Math.Atan2(n.z, n.x) * 180.0 / Math.PI,
                });
            }
            return points;
        }

        /// <summary>The walkback of <paramref name="l"/> with its twin parked on its landing spot.
        /// Returns whether a spot was found, its altitude, and the ship standing there.</summary>
        private static bool Walk(Landing l, float degrees, bool lowerAfterTheTest, out double alt, out Craft placed)
        {
            double radius = BodyRadius[l.Craft.Body];
            Craft parked = At(l.Craft, ToWorld(radius, Lat(l.Craft), Lon(l.Craft), l.EndAlt));
            SpawnBox box = NewBox(l.Craft);
            var result = SpawnCollisionDetector.WalkbackAlongTrajectorySubdividedDetailed(
                Descent(l, degrees), radius, SpawnCollisionDetector.DefaultWalkbackStepMeters,
                (la, lo, al) => ToWorld(radius, la, lo, al),
                (Vector3d pos, double ut, Quaternion rot) => Blocks(box, At(l.Craft, pos), parked),
                lowerAfterTheTest ? (Func<double, double, double, Quaternion, double>)null : (la, lo, al, rot) => l.Put(al));
            alt = lowerAfterTheTest ? l.Put(result.point.altitude) : result.point.altitude;
            placed = At(l.Craft, ToWorld(radius, result.point.latitude, result.point.longitude, alt));
            return result.found;
        }

        private static double Lat(Craft c) => Math.Asin(c.Root.y / c.Root.magnitude) * 180.0 / Math.PI;
        private static double Lon(Craft c) => Math.Atan2(c.Root.z, c.Root.x) * 180.0 / Math.PI;
        private static Craft At(Craft c, Vector3d root) => c.MovedBy((Vector3)(root - c.Root));

        [Theory]
        [InlineData("Mallard", 20f)]
        [InlineData("Mallard", 45f)]
        [InlineData("Mallard", 60f)]
        [InlineData("flat lander", 20f)]
        [InlineData("flat lander", 45f)]
        [InlineData("flat lander", 60f)]
        public void DiagonalDescentOntoAParkedTwin_IsPutClearOfIt_OnTheGround(string craft, float degrees)
        {
            Landing l = LandingOf(craft);
            Craft parked = At(l.Craft, ToWorld(BodyRadius["Kerbin"], Lat(l.Craft), Lon(l.Craft), l.EndAlt));

            Assert.True(Walk(l, degrees, false, out double alt, out Craft placed));
            Assert.False(Blocks(NewBox(placed), placed, parked), "the spot it stands on is clear of the parked craft");
            Assert.InRange(alt - l.Surface, l.Lowest, l.Standing + VesselSpawner.WalkbackSurfaceSnapThresholdMeters);

            // The retired order, box tested up in the air and the ship lowered after it. On a
            // shallow descent the ship is still low where it clears, so only the steep ones hit.
            Assert.True(Walk(l, degrees, true, out _, out Craft lowered));
            if (degrees >= 45f)
                Assert.True(Meets(NewBox(lowered), 0f, PartRadius,
                    parked.PartOffsets().Select(p => (Vector3)(parked.Root - lowered.Root) + p)), "premise: the old order puts it inside");
        }

        [Fact]
        public void SplashedDiagonalDescentOntoAParkedTwin_IsTestedAtTheWaterline()
        {
            Craft plane = Get("air-circuit-recorded", "Mallard");
            var l = new Landing { Craft = plane, EndAlt = 0, Clearance = 2.5 };
            double radius = BodyRadius["Kerbin"];
            Craft parked = At(plane, ToWorld(radius, Lat(plane), Lon(plane), 0));
            var result = SpawnCollisionDetector.WalkbackAlongTrajectorySubdividedDetailed(
                Descent(l, 45f), radius, SpawnCollisionDetector.DefaultWalkbackStepMeters,
                (la, lo, al) => ToWorld(radius, la, lo, al),
                (Vector3d pos, double ut, Quaternion rot) => Blocks(NewBox(plane), At(plane, pos), parked),
                (la, lo, al, rot) => VesselSpawner.ResolveSplashedSpawnAltitude(al, -900, 0, "Mallard", "walkback"));
            Assert.True(result.found);
            Assert.Equal(0.0, result.point.altitude);
            Craft placed = At(plane, result.worldPos);
            Assert.False(Blocks(NewBox(placed), placed, parked));
        }

        [Theory]
        [InlineData("Mallard")]
        [InlineData("rocket")]
        public void StraightDescentOntoAParkedTwin_FindsNoSpot_RatherThanOneInsideIt(string craft)
        {
            Assert.False(Walk(LandingOf(craft), 90f, false, out _, out _));
        }

        [Theory]
        [InlineData("rocket")]
        [InlineData("mun-landing-recorded/Kerbal X")]
        [InlineData("duna-direct-landing-recorded/DD1 Duna Direct Probe")]
        [InlineData("Mallard")]
        public void WalkedBackShip_StandsOnItsLowestPart_NotOnItsRoot(string craft)
        {
            Landing l = LandingOf(craft);
            // Coming down 30 m up: its lowest part ends over the ground, by less than 2 m.
            double lowest = l.Put(l.EndAlt + 30) - l.Lowest - l.Surface;
            Assert.InRange(lowest, 0.5, 2.0 + l.Clearance - l.Lowest);
            // Where it stood or rolled, its recorded altitude is kept.
            Assert.Equal(l.EndAlt, l.Put(l.EndAlt));
            // A recorded altitude that would bury it is raised.
            Assert.Equal(l.Surface + l.Standing, l.Put(l.EndAlt - 1.5));
        }

        [Fact]
        public void StandingRootHeight_TakesARecordedClearanceOnlyWhenTheShapeAllowsIt()
        {
            string source;
            Assert.Equal(20.5, VesselSpawner.ResolveStandingRootHeight(20.0, 19.0, out source), 6);
            Assert.Equal("recorded clearance", source);
            // Bare terrain under a runway, the ship's own top read as ground, nothing recorded.
            foreach (double clearance in new[] { 33.0, -0.62, 18.0, double.NaN })
            {
                Assert.Equal(20.0, VesselSpawner.ResolveStandingRootHeight(clearance, 19.0, out source), 6);
                Assert.Equal("lowest part", source);
            }
            // A kerbal, or an attitude nobody knows: 1 m, as before.
            Assert.Equal(1.0, VesselSpawner.ResolveStandingRootHeight(0.26, 0.0, out _), 6);
            Assert.Equal(0.0, SpawnCollisionDetector.LowestPartBelowRoot(
                new List<Vector3> { new Vector3(0, -19, 0) }, null, Vector3.up));
        }

        [Fact]
        public void EveryLandedFixtureCraft_KeepsItsRecordedHeight_AndIsNeverPutUnderTheGround()
        {
            int recorded = 0;
            foreach (Craft c in LandedEnds())
            {
                if (c.Rec.TerminalStateValue != TerminalState.Landed || !c.Rec.TerminalPosition.HasValue) continue;
                double low = LowestBelowRoot(c), clearance = RecordedClearance(c);
                double standing = VesselSpawner.ResolveStandingRootHeight(clearance, low, out string source);
                string where = c.Fixture + "/" + c.Name;
                Assert.True(standing >= low + 0.5, where);
                if (source != "recorded clearance") continue;
                recorded++;
                Assert.True(standing <= Math.Max(1.0, clearance + 0.5), where);
                Assert.True(VesselSpawner.ResolveLandedWalkbackSpot(clearance, 0.0, 0.0, false, clearance, low).Altitude == clearance, where);
            }
            Assert.True(recorded >= 30, "with a usable recorded clearance: " + recorded);
        }

        // --- the attitude ---

        [Fact]
        public void WorldRotation_IsBodyTimesSpawnRotation_ElseTheSnapshotsOwn()
        {
            Quaternion body = TrajectoryMath.PureAngleAxis(70f, Vector3.up);
            Quaternion written = TrajectoryMath.PureAngleAxis(90f, Vector3.right);
            Quaternion stored = TrajectoryMath.PureAngleAxis(90f, Vector3.forward);
            ConfigNode snapshot = Snapshot(stored);

            AssertSame(TrajectoryMath.PureMultiply(body, written),
                SpawnCollisionDetector.ResolveSpawnWorldRotation(snapshot, written, body));
            AssertSame(TrajectoryMath.PureMultiply(body, stored),
                SpawnCollisionDetector.ResolveSpawnWorldRotation(snapshot, null, body));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("0,0,0,0")]
        [InlineData("NaN,0,0,1")]
        [InlineData("sideways")]
        public void WorldRotation_NoUsableAttitude_IsUnknown(string rot)
        {
            var snapshot = new ConfigNode("VESSEL");
            if (rot != null) snapshot.AddValue("rot", rot);
            Assert.Null(SpawnCollisionDetector.ResolveSpawnWorldRotation(snapshot, null, Quaternion.identity));
        }

        [Fact]
        public void WorldRotation_NoBody_IsUnknown()
        {
            Assert.Null(SpawnCollisionDetector.ResolveSpawnWorldRotation(
                Snapshot(Quaternion.identity), Quaternion.identity, null));
            Assert.Null(SpawnCollisionDetector.ResolveSpawnWorldRotation(null, null, Quaternion.identity));
        }

        [Fact]
        public void UnknownAttitude_BoxHoldsTheCraftAtEveryAttitude()
        {
            Craft plane = Get("air-circuit-recorded", "Mallard");
            SpawnBox unknown = SpawnCollisionDetector.BuildSpawnBox(plane.Rec.VesselSnapshot, null, false);
            for (int angle = 0; angle < 360; angle += 30)
                foreach (Vector3 axis in new[] { Vector3.up, Vector3.right, Vector3.forward })
                {
                    Craft turned = plane.Turned(0f);
                    turned.Rot = TrajectoryMath.PureAngleAxis(angle, axis);
                    foreach (Vector3 part in turned.PartOffsets())
                        Assert.True(Meets(unknown, 0f, 0.01f, new[] { part }), axis + " " + angle);
                }
        }

        [Fact]
        public void PlacedByOrbit_BoxIsAboutTheCentreOfMass_ALandedOneAboutTheRootPart()
        {
            ConfigNode snapshot = Snapshot(Quaternion.identity);
            snapshot.AddValue("CoM", "0,-8,0");
            Vector3 landed = SpawnCollisionDetector.BuildSpawnBox(snapshot, Quaternion.identity, false).Local.center;
            Vector3 orbit = SpawnCollisionDetector.BuildSpawnBox(snapshot, Quaternion.identity, true).Local.center;
            Assert.Equal(-10f, landed.y, 0.001f);
            Assert.Equal(-2f, orbit.y, 0.001f);

            snapshot.SetValue("CoM", "NaN,0,0");
            Assert.Equal(-10f, SpawnCollisionDetector.BuildSpawnBox(
                snapshot, Quaternion.identity, true).Local.center.y, 0.001f);
        }

        [Fact]
        public void Walkback_TestsEachSpotWithTheAttitudeRecordedThere()
        {
            Quaternion first = TrajectoryMath.PureAngleAxis(0f, Vector3.up);
            Quaternion second = TrajectoryMath.PureAngleAxis(90f, Vector3.up);
            var points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 0, latitude = 0, longitude = 0, rotation = first, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 10, latitude = 0, longitude = 0.001, rotation = second, bodyName = "Kerbin" },
            };
            var angles = new List<float>();
            SpawnCollisionDetector.WalkbackAlongTrajectorySubdividedDetailed(
                points, 600000.0, 1.5f, (lat, lon, alt) => new Vector3d(lat, lon, alt),
                (Vector3d pos, double ut, Quaternion rot) =>
                {
                    angles.Add(2f * (float)(Math.Acos(Math.Min(1.0, Math.Abs(rot.w))) * 180.0 / Math.PI));
                    return true;
                });
            Assert.True(angles.Count >= 5, "spots tested: " + angles.Count);
            for (int i = 1; i < angles.Count; i++)
                Assert.True(angles[i] < angles[i - 1], string.Join(" ", angles.Select(a => a.ToString("F1", IC))));
            Assert.InRange(angles[angles.Count - 1], 0f, 0.5f);
        }

        [Fact]
        public void EverySpawnCaller_BuildsItsBoxFromTheRecordedAttitude()
        {
            string src = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            string spawner = SourceScanText.StripCSharpComments(VesselSpawnerSourceFiles.ReadAll(src));
            string ghoster = SourceScanText.ReadCode(Path.Combine(src, "Ghost", "VesselGhoster.cs"));
            foreach (string text in new[] { spawner, ghoster })
            {
                Assert.Contains("ResolveSpawnBox(", text);
                Assert.DoesNotContain("ComputeVesselBounds(", text);
            }
        }

        private static ConfigNode Snapshot(Quaternion rot)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("rot", string.Format(IC, "{0:R},{1:R},{2:R},{3:R}", rot.x, rot.y, rot.z, rot.w));
            foreach (string pos in new[] { "0,0,0", "0,-20,0" })
                node.AddNode("PART").AddValue("position", pos);
            return node;
        }

        private static void AssertSame(Quaternion expected, Quaternion? actual)
        {
            Assert.True(actual.HasValue);
            Quaternion a = actual.Value;
            double dot = expected.x * a.x + expected.y * a.y + expected.z * a.z + expected.w * a.w;
            Assert.InRange(Math.Abs(dot), 0.99999, 1.00001);
        }
    }
}
