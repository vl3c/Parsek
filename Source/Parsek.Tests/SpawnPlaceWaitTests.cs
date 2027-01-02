using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2027-01-02: a ship never becomes real where another one stands. It waits, for as long as it
    /// takes, is asked about every few seconds, and "not known" is not "free".
    /// </summary>
    [Collection("Sequential")]
    public class SpawnPlaceWaitTests : IDisposable
    {
        private const double R = 600000.0;
        private const string TreeId = "tree-own";
        private readonly List<string> logLines = new List<string>();
        private float now = 100f;
        private int vessels = 7;

        public SpawnPlaceWaitTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            SpawnPlaceWait.RealTimeOverrideForTesting = () => now;
            SpawnPlaceWait.VesselCountOverrideForTesting = () => vessels;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            SpawnPlaceWait.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        private static Recording Lander(string id = "rec-lander") => new Recording
        {
            RecordingId = id, VesselName = "Lander", TreeId = TreeId, TerminalStateValue = TerminalState.Landed,
        };

        // ---- when it is asked about again ----

        [Fact]
        public void AWaitingShip_IsAskedEveryFiveSeconds_AndSoonAfterAVesselLeft()
        {
            Assert.True(SpawnPlaceWait.IsDue("a"));
            SpawnPlaceWait.NoteAsked("a");
            Assert.True(SpawnPlaceWait.IsDue("b"));
            now += 1.5f;
            Assert.False(SpawnPlaceWait.IsDue("a"));
            vessels++; // one more ship frees no place
            Assert.False(SpawnPlaceWait.IsDue("a"));
            now += 3.5f;
            Assert.True(SpawnPlaceWait.IsDue("a"));

            SpawnPlaceWait.NoteAsked("a");
            vessels--;
            now += 0.5f;
            Assert.False(SpawnPlaceWait.IsDue("a"));
            now += 0.5f;
            Assert.True(SpawnPlaceWait.IsDue("a"));
            SpawnPlaceWait.NoteAsked("a");
            SpawnPlaceWait.Forget("a");
            Assert.True(SpawnPlaceWait.IsDue("a"));
        }

        [Fact]
        public void AnEndSpawnWhosePlaceIsTaken_IsNeverSettledAndNeverGivenUp()
        {
            Recording rec = Lander();
            for (int i = 1; i <= 500; i++)
            {
                Assert.False(VesselSpawner.WaitsForNextAsk(rec));
                VesselSpawner.WaitForItsPlace(rec, 3, "Base", "no clear spot");
                Assert.True(VesselSpawner.WaitsForNextAsk(rec));
                now += SpawnPlaceWait.RetrySeconds;
            }
            Assert.True(VesselSpawner.WaitsForItsPlace(rec));
            Assert.False(rec.VesselSpawned);
            Assert.False(rec.SpawnAbandoned);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("[INFO][Spawner]")
                && l.Contains("Spawn of #3 (Lander) rec=rec-lander waits: its place is taken by 'Base'"));
            rec.VesselSpawned = true;
            Assert.False(VesselSpawner.WaitsForItsPlace(rec));
        }

        // ---- "not known" is not "free" ----

        [Fact]
        public void APlaceThatIsNotKnown_IsNotFree_AndIsNamedOnce()
        {
            for (int i = 0; i < 3; i++)
            {
                var answer = VesselSpawner.AskPlace(Lander(), null, null, default, new Vector3d(1, 2, 3), "test");
                Assert.True(answer.taken);
                Assert.Null(answer.blocker);
            }
            Assert.Single(logLines.FindAll(l => l.Contains("[WARN]") && l.Contains("Place of 'Lander' rec=rec-lander is not known (no body at test)")));
            VesselSpawner.AskPlace(Lander("rec-2"), null, null, default, new Vector3d(1, 2, 3), "test");
            Assert.Equal(2, logLines.FindAll(l => l.Contains("is not known (no body at test)")).Count);
        }

        [Theory]
        [InlineData(1, 2, 3, true)]
        [InlineData(0, 0, 0, false)]
        [InlineData(double.NaN, 2, 3, false)]
        [InlineData(1, 2, double.NaN, false)]
        public void APositionIsKnown(double x, double y, double z, bool known)
            => Assert.Equal(known, VesselSpawner.IsKnownPosition(new Vector3d(x, y, z)));

        [Fact]
        public void ASnapshotWhosePlaceCannotBeAskedFor_Waits()
        {
            Recording rec = Lander();
            ConfigNode snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            ConfigNode given = snapshot;
            // No body to ask about (and, in this test, no game either).
            Assert.False(VesselSpawner.TakeCopyPlace(rec, 0, ref given, "test"));
            Assert.Same(snapshot, given);
            Assert.True(VesselSpawner.WaitsForItsPlace(rec));
            Assert.False(rec.VesselSpawned);
        }

        // ---- no spot beside it ----

        [Fact]
        public void WithNoClearSpotAtAll_TheSearchSaysSo_AndNeverNamesATakenOne()
        {
            var there = new List<LandedSpot> { new LandedSpot(0, 0, default, takesPlace: true) };
            var none = new List<LandedSpot>();
            SpawnCollisionDetector.SideSpot Nowhere(double lat, double lon) => default;

            Assert.True(VesselSpawner.ResolveLandedDeOverlap(0, 0, there, none, R, default, Nowhere, (lat, lon) => true).Exhausted);

            // Mirror: only the ground is bad everywhere. It still gets a spot clear of every ship.
            SpawnCollisionDetector.DeOverlapResult clear =
                VesselSpawner.ResolveLandedDeOverlap(0, 0, there, none, R, default, Nowhere, (lat, lon) => false);
            Assert.False(clear.Exhausted);
            Assert.True(clear.Nudged);
            Assert.True(SpawnCollisionDetector.SurfaceDistance(0, 0, clear.Latitude, clear.Longitude, R)
                >= SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters);

            // And a free place is kept, whatever the ground.
            Assert.False(VesselSpawner.ResolveLandedDeOverlap(0, 0, none, none, R, default, Nowhere, (lat, lon) => true).Nudged);
        }

        // F7: a ship moved onto a launch site keeps the name of the place it came from, so stock would not clear it.
        [Fact]
        public void TheSpotBesideIsNeverOnALaunchSite()
        {
            // A taken place just outside the circle of the launch pad, on each side: nearest spots are in it.
            const double padLat = HomeSpaceCenter.StockPadLatitude, padLon = HomeSpaceCenter.StockPadLongitude;
            const double off = (SpawnCollisionDetector.DefaultKscExclusionRadiusMeters + 2.0) * 180.0 / (Math.PI * R);
            LaunchSiteExclusionZones.AltSiteCirclesOverrideForTesting = () => new List<LaunchSiteCircle>();
            try
            {
                int refused = 0;
                bool OnSite(double la, double lo)
                {
                    bool on = VesselSpawner.IsOnLaunchSite("Kerbin", true, R, la, lo);
                    if (on) refused++;
                    return on;
                }
                Assert.True(OnSite(padLat, padLon));
                Assert.False(VesselSpawner.IsOnLaunchSite("Mun", false, R, padLat, padLon));
                refused = 0;
                foreach (var side in new[] { (off, 0.0), (-off, 0.0), (0.0, off), (0.0, -off) })
                    foreach (bool goodGround in new[] { true, false })
                    {
                        double lat = padLat + side.Item1, lon = padLon + side.Item2;
                        var there = new List<LandedSpot> { new LandedSpot(lat, lon, default, takesPlace: true) };
                        SpawnCollisionDetector.DeOverlapResult spot = VesselSpawner.ResolveLandedDeOverlap(
                            lat, lon, there, new List<LandedSpot>(), R, default,
                            (la, lo) => new SpawnCollisionDetector.SideSpot { Usable = !OnSite(la, lo) && goodGround }, OnSite);
                        Assert.True(spot.Nudged && !spot.Exhausted);
                        Assert.False(VesselSpawner.IsOnLaunchSite("Kerbin", true, R, spot.Latitude, spot.Longitude));
                    }
                Assert.True(refused > 0);
            }
            finally { LaunchSiteExclusionZones.AltSiteCirclesOverrideForTesting = null; }

            // Text only: the live search asks that question of each spot.
            string beside = Code("Controllers", "VesselSpawner.SpotBeside.cs");
            Assert.Contains("if (IsOnLaunchSite(body, atLat, atLon)) { onLaunchSite++; return spot; }", beside);
            Assert.Contains("=> IsOnLaunchSite(body, atLat, atLon) || MeetsLoadedShip(", beside);
            Assert.Contains("search.Judge, search.IsNoSpot)", beside);
            Assert.Contains("&& !IsOnLaunchSite(body, walkLat, walkLon))", beside);
        }

        // ---- ships that are not loaded, off the ground ----

        [Theory]
        // A station, wreckage and a stranger's kerbal stand in the way.
        [InlineData(VesselType.Station, false, false, false, true)]
        [InlineData(VesselType.Ship, false, false, true, true)]
        [InlineData(VesselType.Debris, false, false, false, true)]
        [InlineData(VesselType.EVA, false, false, false, true)]
        // What the ship's own flight left beside it, its own ship, a ghost, a flag and a rock do not.
        [InlineData(VesselType.Debris, false, false, true, false)]
        [InlineData(VesselType.EVA, false, false, true, false)]
        [InlineData(VesselType.Ship, false, true, true, false)]
        [InlineData(VesselType.Ship, true, false, false, false)]
        [InlineData(VesselType.Flag, false, false, false, false)]
        [InlineData(VesselType.SpaceObject, false, false, false, false)]
        public void AShipThatIsNotLoaded_IsAnObstacle(VesselType type, bool ghost, bool exempt, bool ownFlight, bool obstacle)
            => Assert.Equal(obstacle, SpawnCollisionDetector.IsUnloadedObstacle(type, ghost, exempt, ownFlight));

        [Fact]
        public void AnUnloadedStationIsMetByBothShipsSizesAndTheMargin()
        {
            var ships = new List<UnloadedShip>
            {
                new UnloadedShip { Centre = new Vector3d(700000, 0, 0), Radius = 20, Name = "Station" },
                new UnloadedShip { Centre = new Vector3d(700012, 0, 0), Radius = 3, Name = "Tug" },
            };
            bool Hit(double x, out string who)
            {
                bool hit = SpawnCollisionDetector.TryHitUnloadedShip(
                    ships, new Vector3d(x, 0, 0), 5, 5, out UnloadedShip by, out double _);
                who = by.Name;
                return hit;
            }
            Assert.True(Hit(699971, out string blocker));   // 29 m: 20 + 5 + 5
            Assert.Equal("Station", blocker);
            Assert.False(Hit(699970, out _));               // 30 m
            Assert.True(Hit(700013, out blocker));
            Assert.Equal("Tug", blocker);                   // the nearer of the two
            Assert.False(SpawnCollisionDetector.TryHitUnloadedShip(null, default, 5, 5, out _, out _));
        }

        [Fact]
        public void WhatItsOwnFlightLeft_IsKnownByLaunch_NotByTheCraftsNumber()
        {
            const string stageGuid = "11111111111111111111111111111111", other = "22222222222222222222222222222222";
            Recording ship = Lander();
            var stage = new Recording
            {
                RecordingId = "stage", TreeId = TreeId, VesselPersistentId = 50u, RecordedVesselGuid = stageGuid, IsDebris = true,
            };
            var tree = new RecordingTree { Id = TreeId, TreeName = "own" };
            tree.Recordings[ship.RecordingId] = ship;
            tree.Recordings[stage.RecordingId] = stage;
            RecordingStore.AddCommittedTreeForTesting(tree);
            Assert.True(CoexistingTreeSiblingSpawn.IsOfOwnFlight(ship, 50u, stageGuid));
            Assert.False(CoexistingTreeSiblingSpawn.IsOfOwnFlight(ship, 50u, other));     // the same craft, launched again
            Assert.False(CoexistingTreeSiblingSpawn.IsOfOwnFlight(ship, 51u, other));
            Assert.False(CoexistingTreeSiblingSpawn.IsOfOwnFlight(null, 50u, stageGuid));
        }

        // ---- the Space Center ----

        [Fact]
        public void AtTheSpaceCenter_AWaitingShipIsTriedAgainEveryFiveSeconds_AnyOtherOnce()
        {
            var attempted = new HashSet<string>();
            Recording waits = Lander(), once = Lander("rec-once");
            int spawns = 0;
            bool taken = true;
            void Frame(Recording rec)
            {
                if (!ParsekKSC.TakeEndSpawnTurn(rec, attempted)) return;
                spawns++;
                if (rec == waits && taken) VesselSpawner.WaitForItsPlace(rec, 0, "Base", "no clear spot");
                ParsekKSC.GiveTurnBackWhileItWaits(rec, attempted);
            }
            for (int i = 0; i < 101; i++, now += 0.1f) Frame(waits);
            Assert.InRange(spawns, 2, 3);
            spawns = 0;
            for (int i = 0; i < 101; i++, now += 0.1f) Frame(once);
            Assert.Equal(1, spawns);

            taken = false;
            spawns = 0;
            now += 5f;
            waits.CollisionBlockCount = 0;   // what a free place does
            Frame(waits);
            Frame(waits);
            Assert.Equal(1, spawns);
        }

        // ---- the live halves ----

        private static string Code(string module, string file) => SourceScanText.ReadCode(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", module, file)).Replace("\r\n", "\n");

        [Fact]
        public void NoEndSpawnGivesUpForATakenPlace()
        {
            string eor = Code("Controllers", "VesselSpawner.EndOfRecording.cs");
            int collisions = eor.IndexOf("CheckSpawnCollisions(\n            Recording rec,", StringComparison.Ordinal);
            int end = eor.IndexOf("TryWalkbackForEndOfRecordingSpawn(\n", StringComparison.Ordinal);
            Assert.True(collisions >= 0 && collisions < end);
            Assert.DoesNotContain("SpawnAbandoned = true", eor.Substring(collisions, end - collisions));
            Assert.DoesNotContain("MaxCollisionBlocks", eor);
            // The Space Center asks too, waits when there is no spot, and tries again.
            string ksc = Code("Controllers", "ParsekKSC.cs");
            Assert.Contains("if (deOverlap.Exhausted)", ksc);
            Assert.Contains("VesselSpawner.TakePlaceOffTheGround(", ksc);
            Assert.Contains("VesselSpawner.TakeCopyPlace(", ksc);
            Assert.Contains("RunKscEndSpawn(rec, recIdx);\n            GiveTurnBackWhileItWaits(rec, kscSpawnAttempted);", ksc);
            string respawn = Code("Controllers", "VesselSpawner.Respawn.cs");
            Assert.Contains("if (!placeAsked && !TakeCopyPlace(rec, -1, ref snapshot, \"snapshot-place\"))\n                return 0;", respawn);
        }
    }
}
